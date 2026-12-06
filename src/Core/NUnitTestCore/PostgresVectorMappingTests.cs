using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Scaffolding;
using Microsoft.EntityFrameworkCore.Scaffolding.Metadata;
using Microsoft.Extensions.DependencyInjection;
using RevEng.Common;
using RevEng.Common.Cli;
using RevEng.Common.Cli.Configuration;
using RevEng.Core;
using Xunit;

namespace UnitTests
{
    public class PostgresVectorMappingTests
    {
        [Fact]
        public void VectorColumnsAreSkippedWithoutPgvector()
        {
            var warnings = new List<string>();

            var entity = Scaffold(usePgvector: false, warnings);

            Assert.Null(entity.FindProperty("Embedding"));
            Assert.Empty(entity.GetIndexes());
            Assert.Contains(warnings, w => w.Contains("vector(3)"));
        }

        [Fact]
        public void VectorColumnsAndTheirIndexesAreScaffoldedWithPgvector()
        {
            var warnings = new List<string>();

            var entity = Scaffold(usePgvector: true, warnings);

            var embedding = entity.FindProperty("Embedding");
            Assert.NotNull(embedding);
            Assert.Equal(typeof(Pgvector.Vector), embedding.ClrType);
            Assert.Equal("vector(3)", embedding.GetColumnType());
            Assert.Equal(typeof(Pgvector.HalfVector), entity.FindProperty("Half").ClrType);
            Assert.Single(entity.GetIndexes());
            Assert.DoesNotContain(warnings, w => w.Contains("vector"));
        }

        [Fact]
        public void PgvectorPackageIsNeededOnlyWhenEnabled()
        {
            var without = Providers.GetNeededPackages(DatabaseType.Npgsql, false, false, false, false, false, CodeGenerationMode.EFCore10, usePgvector: false);
            var with = Providers.GetNeededPackages(DatabaseType.Npgsql, false, false, false, false, false, CodeGenerationMode.EFCore10, usePgvector: true);

            Assert.DoesNotContain(without, p => p.PackageId == "Pgvector.EntityFrameworkCore");
            var pgvector = Assert.Single(with, p => p.PackageId == "Pgvector.EntityFrameworkCore");
            Assert.Equal("Vector", pgvector.UseMethodName);
            Assert.False(pgvector.IsMainProviderPackage);
        }

        [Theory]
        [InlineData("{}", false)]
        [InlineData("{\"type-mappings\":{\"use-pgvector\":false}}", false)]
        [InlineData("{\"type-mappings\":{\"use-pgvector\":true}}", true)]
        public void CliConfigOptionIsMapped(string cliJson, bool expected)
        {
            var config = JsonSerializer.Deserialize<CliConfig>(cliJson);

            var commandOptions = config.ToCommandOptions(
                "Host=localhost;Database=test",
                DatabaseType.Npgsql,
                AppContext.BaseDirectory,
                isDacpac: false,
                Path.Combine(AppContext.BaseDirectory, "pgvector.efcpt-config.json"),
                "efpt.renaming.json");

            Assert.Equal(expected, commandOptions.UsePgvector);
            Assert.Equal(expected, JsonSerializer.Deserialize<CliConfig>(JsonSerializer.Serialize(config)).TypeMappings?.UsePgvector ?? false);
        }

        private static Microsoft.EntityFrameworkCore.Metadata.IEntityType Scaffold(bool usePgvector, List<string> warnings)
        {
            var options = new ReverseEngineerCommandOptions
            {
                DatabaseType = DatabaseType.Npgsql,
                UsePgvector = usePgvector,
                Tables = new List<SerializationTableModel>
                {
                    new SerializationTableModel("public.document", ObjectType.Table, null, null),
                },
            };
            using var services = new ServiceCollection()
                .AddLogging()
                .AddEfpt(options, new List<string>(), warnings, new List<string>())
                .BuildServiceProvider();

            var model = services.GetRequiredService<IScaffoldingModelFactory>()
                .Create(CreateDatabase(), new ModelReverseEngineerOptions());

            return model.GetEntityTypes().Single(e => e.GetTableName() == "document");
        }

        private static DatabaseModel CreateDatabase()
        {
            var database = new DatabaseModel { DatabaseName = "VectorTests", DefaultSchema = "public" };
            var document = new DatabaseTable { Database = database, Name = "document", Schema = "public" };
            database.Tables.Add(document);

            var id = new DatabaseColumn { Table = document, Name = "id", StoreType = "integer" };
            var embedding = new DatabaseColumn { Table = document, Name = "embedding", StoreType = "vector(3)", IsNullable = true };
            document.Columns.Add(id);
            document.Columns.Add(embedding);
            document.Columns.Add(new DatabaseColumn { Table = document, Name = "half", StoreType = "halfvec(3)", IsNullable = true });
            document.PrimaryKey = new DatabasePrimaryKey { Table = document, Name = "pk_document" };
            document.PrimaryKey.Columns.Add(id);

            var index = new DatabaseIndex { Table = document, Name = "ix_document_embedding" };
            index.Columns.Add(embedding);
            document.Indexes.Add(index);

            return database;
        }
    }
}