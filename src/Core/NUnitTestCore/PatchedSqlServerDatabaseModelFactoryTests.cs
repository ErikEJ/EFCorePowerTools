using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Scaffolding;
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

        private static bool ReadsTemporalType(string commandText)
            => commandText.Replace("0 AS [temporal_type]", string.Empty).Replace("1 AS [temporal_type]", string.Empty)
                .Contains("temporal_type");

        private sealed class RecordingConnection : DbConnection
        {
            private readonly byte compatibilityLevel;

            public RecordingConnection(byte compatibilityLevel)
            {
                this.compatibilityLevel = compatibilityLevel;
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
                    return new DataTable().CreateDataReader();
                }
            }
        }
    }
}