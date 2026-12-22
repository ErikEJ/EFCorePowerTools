using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Scaffolding;
using Microsoft.EntityFrameworkCore.Scaffolding.Metadata;
using Microsoft.Extensions.DependencyInjection;
using RevEng.Common;
using RevEng.Core;
using Xunit;

namespace UnitTests
{
    public class PatchedSqlServerDatabaseModelFactoryTests
    {
        // sys.tables has no temporal_type column before SQL Server 2016 (compatibility level 130).
        [Theory]
        [InlineData(110, false)]
        [InlineData(120, false)]
        [InlineData(130, true)]
        public void TemporalTypeColumnIsOnlyReadWhenTemporalTablesAreSupported(byte compatibilityLevel, bool expected)
        {
            var options = new ReverseEngineerCommandOptions { DatabaseType = DatabaseType.SQLServer };
            using var services = new ServiceCollection()
                .AddLogging()
                .AddEfpt(options, new List<string>(), new List<string>(), new List<string>())
                .BuildServiceProvider();
            using var connection = new RecordingConnection(compatibilityLevel);

            services.GetRequiredService<IDatabaseModelFactory>().Create(connection, new DatabaseModelFactoryOptions());

            var indexQuery = Assert.Single(connection.CommandTexts, c => c.Contains("FROM [sys].[indexes] AS [i]"));
            Assert.Equal(expected, indexQuery.Contains("[c].[is_hidden] = 1"));
            Assert.Equal(expected, connection.CommandTexts.Any(ReadsTemporalType));
        }

        [Theory]
        [InlineData(110)]
        [InlineData(130)]
        [InlineData(170)]
        public void IndexQueryOnlyIncludesTablesWhileViewsAreStillScaffolded(byte compatibilityLevel)
        {
            var options = new ReverseEngineerCommandOptions { DatabaseType = DatabaseType.SQLServer };
            using var services = new ServiceCollection()
                .AddLogging()
                .AddEfpt(options, new List<string>(), new List<string>(), new List<string>())
                .BuildServiceProvider();
            using var connection = new RecordingConnection(compatibilityLevel);

            services.GetRequiredService<IDatabaseModelFactory>().Create(connection, new DatabaseModelFactoryOptions());

            var indexQuery = Assert.Single(connection.CommandTexts, c => c.Contains("FROM [sys].[indexes] AS [i]"));
            Assert.Contains("JOIN [sys].[tables] AS [t] ON [i].[object_id] = [t].[object_id]", indexQuery);
            Assert.DoesNotContain("[sys].[views]", indexQuery);
            Assert.DoesNotContain("[TablesAndViews]", indexQuery);
            Assert.Contains(connection.CommandTexts, c => c.Contains("FROM [sys].[views] AS [v]") && c.Contains("'view' AS [type]"));
        }

        [Theory]
        [InlineData(110)]
        [InlineData(130)]
        [InlineData(170)]
        public void IndexQueryExcludesHeaps(byte compatibilityLevel)
        {
            var options = new ReverseEngineerCommandOptions { DatabaseType = DatabaseType.SQLServer };
            using var services = new ServiceCollection()
                .AddLogging()
                .AddEfpt(options, new List<string>(), new List<string>(), new List<string>())
                .BuildServiceProvider();
            using var connection = new RecordingConnection(compatibilityLevel);

            services.GetRequiredService<IDatabaseModelFactory>().Create(connection, new DatabaseModelFactoryOptions());

            var indexQuery = Assert.Single(connection.CommandTexts, c => c.Contains("FROM [sys].[indexes] AS [i]"));
            Assert.Contains("AND [i].[index_id] > 0", indexQuery);
        }

        [Fact]
        public void BoundDefaultsAreScaffoldedAsGeneratedOnAdd()
        {
            var options = new ReverseEngineerCommandOptions
            {
                DatabaseType = DatabaseType.SQLServer,
                Tables = new List<SerializationTableModel>(),
            };
            using var services = new ServiceCollection()
                .AddLogging()
                .AddEfpt(options, new List<string>(), new List<string>(), new List<string>())
                .BuildServiceProvider();
            using var connection = new RecordingConnection(110, includeColumns: true);

            var database = services.GetRequiredService<IDatabaseModelFactory>().Create(connection, new DatabaseModelFactoryOptions());
            var columns = Assert.Single(database.Tables).Columns;
            Assert.Equal(ValueGenerated.OnAdd, columns.Single(c => c.Name == "Bound").ValueGenerated);
            Assert.Null(columns.Single(c => c.Name == "Bound").DefaultValueSql);
            Assert.Equal(ValueGenerated.OnAdd, columns.Single(c => c.Name == "Inherited").ValueGenerated);
            Assert.Null(columns.Single(c => c.Name == "Inherited").DefaultValueSql);
            Assert.Null(columns.Single(c => c.Name == "BeforeBinding").ValueGenerated);
            Assert.Null(columns.Single(c => c.Name == "Plain").ValueGenerated);
            Assert.Null(columns.Single(c => c.Name == "Constrained").ValueGenerated);
            Assert.Equal("('ordinary')", columns.Single(c => c.Name == "Constrained").DefaultValueSql);
            Assert.Equal(ValueGenerated.OnAdd, columns.Single(c => c.Name == "Id").ValueGenerated);
            Assert.Equal(ValueGenerated.OnAdd, columns.Single(c => c.Name == "NumericBound").ValueGenerated);
            Assert.Null(columns.Single(c => c.Name == "NumericBound").DefaultValueSql);

            var table = Assert.Single(database.Tables);
            table.PrimaryKey = new DatabasePrimaryKey { Table = table };
            table.PrimaryKey.Columns.Add(columns.Single(c => c.Name == "Id"));

            var query = Assert.Single(connection.CommandTexts, c => c.Contains("AS [has_bound_default]"));
            Assert.Contains("[c].[default_object_id] <> 0 AND [dc].[object_id] IS NULL", query);
            Assert.DoesNotContain("[tp].[default_object_id]", query);

            var model = services.GetRequiredService<IScaffoldingModelFactory>().Create(database, new ModelReverseEngineerOptions());
            var entity = Assert.Single(model.GetEntityTypes());
            Assert.Equal(ValueGenerated.OnAdd, entity.FindProperty("Bound").ValueGenerated);
            Assert.Equal(ValueGenerated.OnAdd, entity.FindProperty("Inherited").ValueGenerated);
            Assert.Equal(ValueGenerated.Never, entity.FindProperty("BeforeBinding").ValueGenerated);
            Assert.Equal(ValueGenerated.Never, entity.FindProperty("Plain").ValueGenerated);
            Assert.Null(entity.FindProperty("Id")["SqlServer:ValueGenerationStrategy"]);
            Assert.Equal(SqlServerValueGenerationStrategy.None, entity.FindProperty("NumericBound")["SqlServer:ValueGenerationStrategy"]);

            var codeOptions = new ModelCodeGenerationOptions
            {
                Language = "C#",
                ContextName = "TestContext",
                ModelNamespace = "Test",
                ContextNamespace = "Test",
                ConnectionString = string.Empty,
                SuppressOnConfiguring = true,
            };
            var code = services.GetRequiredService<IModelCodeGeneratorSelector>().Select(codeOptions)
                .GenerateModel(model, codeOptions).ContextFile.Code;
            Assert.Matches(@"entity\.Property\(e => e\.Bound\)[^;]*\.ValueGeneratedOnAdd\(\)", code);
            Assert.Matches(@"entity\.Property\(e => e\.Inherited\)[^;]*\.ValueGeneratedOnAdd\(\)", code);
            Assert.DoesNotMatch(@"entity\.Property\(e => e\.BeforeBinding\)[^;]*\.ValueGeneratedOnAdd\(\)", code);
            Assert.Matches(@"entity\.Property\(e => e\.Constrained\)[^;]*\.HasDefaultValue", code);
            Assert.Matches(@"entity\.Property\(e => e\.NumericBound\)[^;]*\.ValueGeneratedOnAdd\(\)[^;]*\.HasAnnotation\(""SqlServer:ValueGenerationStrategy"", SqlServerValueGenerationStrategy\.None\)", code);

            using var context = new BoundDefaultContext();
            var runtimeEntity = context.Model.FindEntityType(typeof(BoundDefaultEntity));
            Assert.Equal(SqlServerValueGenerationStrategy.IdentityColumn, SqlServerPropertyExtensions.GetValueGenerationStrategy(runtimeEntity.FindProperty("Id")));
            Assert.Equal(SqlServerValueGenerationStrategy.None, SqlServerPropertyExtensions.GetValueGenerationStrategy(runtimeEntity.FindProperty("NumericBound")));
            var createScript = context.Database.GenerateCreateScript();
            Assert.Contains("[Id] int NOT NULL IDENTITY", createScript);
            Assert.Contains("[NumericBound] int NOT NULL", createScript);
            Assert.DoesNotContain("[NumericBound] int NOT NULL IDENTITY", createScript);
        }

        private sealed class BoundDefaultEntity
        {
            public int Id { get; set; }

            public int NumericBound { get; set; }
        }

        private sealed class BoundDefaultContext : DbContext
        {
            protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
                => optionsBuilder.UseSqlServer("Server=localhost;Database=Test;Integrated Security=true;TrustServerCertificate=true");

            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                modelBuilder.Entity<BoundDefaultEntity>().Property(e => e.NumericBound)
                    .ValueGeneratedOnAdd()
                    .HasAnnotation("SqlServer:ValueGenerationStrategy", SqlServerValueGenerationStrategy.None);
            }
        }

        private static bool ReadsTemporalType(string commandText)
            => commandText.Replace("0 AS [temporal_type]", string.Empty).Replace("1 AS [temporal_type]", string.Empty)
                .Contains("temporal_type");

        private sealed class RecordingConnection : DbConnection
        {
            private readonly byte compatibilityLevel;
            private readonly bool includeColumns;

            public RecordingConnection(byte compatibilityLevel, bool includeColumns = false)
            {
                this.compatibilityLevel = compatibilityLevel;
                this.includeColumns = includeColumns;
            }

            public List<string> CommandTexts { get; } = new List<string>();

            public override string ConnectionString { get; set; } = string.Empty;

            public override string Database => "Test";

            public override string DataSource => "Test";

            public override string ServerVersion => "Test";

            public override ConnectionState State => ConnectionState.Open;

            public override void ChangeDatabase(string databaseName)
            {
            }

            public override void Close()
            {
            }

            public override void Open()
            {
            }

            protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => null;

            protected override DbCommand CreateDbCommand() => new RecordingCommand(this);

            private sealed class RecordingCommand : DbCommand
            {
                private readonly RecordingConnection connection;
                private readonly SqlCommand parameterSource = new SqlCommand();

                public RecordingCommand(RecordingConnection connection)
                {
                    this.connection = connection;
                }

                public override string CommandText { get; set; }

                public override int CommandTimeout { get; set; }

                public override CommandType CommandType { get; set; }

                public override bool DesignTimeVisible { get; set; }

                public override UpdateRowSource UpdatedRowSource { get; set; }

                protected override DbConnection DbConnection { get; set; }

                protected override DbParameterCollection DbParameterCollection => parameterSource.Parameters;

                protected override DbTransaction DbTransaction { get; set; }

                public override void Cancel()
                {
                }

                public override int ExecuteNonQuery() => 0;

                public override object ExecuteScalar()
                {
                    connection.CommandTexts.Add(CommandText);

                    if (CommandText.Contains("compatibility_level"))
                    {
                        return connection.compatibilityLevel;
                    }

                    return CommandText.Contains("HAS_PERMS_BY_NAME") ? 1 : null;
                }

                public override void Prepare()
                {
                }

                protected override DbParameter CreateDbParameter() => parameterSource.CreateParameter();

                protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
                {
                    connection.CommandTexts.Add(CommandText);
                    if (connection.includeColumns && CommandText.Contains("AS [has_bound_default]"))
                    {
                        var columns = new DataTable();
                        foreach (var name in new[] { "table_schema", "table_name", "column_name", "type_schema", "type_name", "default_sql", "default_constraint_name", "computed_sql", "comment", "collation_name" })
                        {
                            columns.Columns.Add(name, typeof(string));
                        }

                        foreach (var name in new[] { "ordinal", "max_length", "precision", "scale", "vector_dimensions" })
                        {
                            columns.Columns.Add(name, typeof(int));
                        }

                        foreach (var name in new[] { "is_nullable", "is_identity", "default_constraint_is_system_named", "has_bound_default", "computed_is_persisted", "is_sparse" })
                        {
                            columns.Columns.Add(name, typeof(bool));
                        }

                        foreach (var name in new[] { "Id", "NumericBound", "Bound", "Inherited", "BeforeBinding", "Plain", "Constrained" })
                        {
                            var row = columns.NewRow();
                            row["table_schema"] = "dbo";
                            row["table_name"] = "Example";
                            row["column_name"] = name;
                            row["type_schema"] = "sys";
                            row["type_name"] = name == "Id" || name == "NumericBound" ? "int" : "varchar";
                            row["ordinal"] = columns.Rows.Count + 1;
                            row["max_length"] = 50;
                            row["is_identity"] = name == "Id";
                            row["has_bound_default"] = name == "NumericBound" || name == "Bound" || name == "Inherited";
                            if (name == "Constrained")
                            {
                                row["default_sql"] = "('ordinary')";
                            }

                            columns.Rows.Add(row);
                        }

                        return columns.CreateDataReader();
                    }

                    if (connection.includeColumns && CommandText.Contains("'table' AS [type]"))
                    {
                        var tables = new DataTable();
                        tables.Columns.Add("schema", typeof(string));
                        tables.Columns.Add("name", typeof(string));
                        tables.Columns.Add("comment", typeof(string));
                        tables.Columns.Add("type", typeof(string));
                        tables.Rows.Add("dbo", "Example", DBNull.Value, "table");
                        return tables.CreateDataReader();
                    }

                    return new DataTable().CreateDataReader();
                }
            }
        }
    }
}