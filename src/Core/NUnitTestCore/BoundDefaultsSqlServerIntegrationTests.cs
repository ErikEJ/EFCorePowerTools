using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Scaffolding;
using Microsoft.EntityFrameworkCore.Scaffolding.Metadata;
using Microsoft.Extensions.DependencyInjection;
using RevEng.Common;
using RevEng.Core;
using Testcontainers.MsSql;
using Xunit;
using Xunit.Sdk;

namespace UnitTests
{
    public class BoundDefaultsSqlServerIntegrationTests
    {
        [Fact]
        public async Task BoundDefaultsSqlScriptIsReverseEngineeredFromSqlServer()
        {
            if (OperatingSystem.IsWindows())
            {
                throw SkipException.ForSkip("The SQL Server Linux container test runs on Linux only.");
            }

            var cancellationToken = TestContext.Current.CancellationToken;
            await using var container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest")
                .WithPassword("Testcontainers!Sql2026")
                .Build();
            await container.StartAsync(cancellationToken);

            var adminConnectionString = container.GetConnectionString();
            await using (var adminConnection = new SqlConnection(adminConnectionString))
            {
                await adminConnection.OpenAsync(cancellationToken);
                await using var command = adminConnection.CreateCommand();
                command.CommandText = "CREATE DATABASE BoundDefaultsTest";
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            var connectionStringBuilder = new SqlConnectionStringBuilder(adminConnectionString)
            {
                InitialCatalog = "BoundDefaultsTest",
            };
            await using var connection = new SqlConnection(connectionStringBuilder.ConnectionString);
            await connection.OpenAsync(cancellationToken);

            var script = await File.ReadAllTextAsync(
                Path.Combine(AppContext.BaseDirectory, "SqlServer", "BoundDefaults.sql"),
                cancellationToken);
            foreach (var batch in Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(batch))
                {
                    await using var command = connection.CreateCommand();
                    command.CommandText = batch;
                    await command.ExecuteNonQueryAsync(cancellationToken);
                }
            }

            var options = new ReverseEngineerCommandOptions
            {
                DatabaseType = DatabaseType.SQLServer,
                Tables = new List<SerializationTableModel>(),
            };
            using var services = new ServiceCollection()
                .AddLogging()
                .AddEfpt(options, new List<string>(), new List<string>(), new List<string>())
                .BuildServiceProvider();

            var database = services.GetRequiredService<IDatabaseModelFactory>()
                .Create(connection, new DatabaseModelFactoryOptions());
            var experiment = database.Tables.Single(table => table.Name == "NameExperiment");
            var columns = experiment.Columns.ToDictionary(column => column.Name);

            Assert.Equal(ValueGenerated.OnAdd, columns["TypeDefault"].ValueGenerated);
            Assert.Null(columns["TypeDefault"].DefaultValueSql);
            Assert.Equal(ValueGenerated.OnAdd, columns["MiddleName"].ValueGenerated);
            Assert.Equal(ValueGenerated.OnAdd, columns["Suffix"].ValueGenerated);
            Assert.Null(columns["TypeOverride"].ValueGenerated);
            Assert.Contains("override", columns["TypeOverride"].DefaultValueSql);
            Assert.Equal(ValueGenerated.OnAdd, columns["Id"].ValueGenerated);
            var beforeBinding = database.Tables.Single(table => table.Name == "NameExperimentBeforeBinding");
            Assert.Null(beforeBinding.Columns.Single(column => column.Name == "Name").ValueGenerated);

            var model = services.GetRequiredService<IScaffoldingModelFactory>()
                .Create(database, new ModelReverseEngineerOptions());
            var entity = model.GetEntityTypes().Single(entityType => entityType.GetTableName() == "NameExperiment");
            var beforeBindingEntity = model.GetEntityTypes()
                .Single(entityType => entityType.GetTableName() == "NameExperimentBeforeBinding");
            Assert.Equal(ValueGenerated.OnAdd, entity.FindProperty("Id").ValueGenerated);
            Assert.Equal(
                SqlServerValueGenerationStrategy.None,
                entity.FindProperty("Suffix")["SqlServer:ValueGenerationStrategy"]);
            Assert.Equal(ValueGenerated.Never, beforeBindingEntity.FindProperty("Name").ValueGenerated);
            var codeOptions = new ModelCodeGenerationOptions
            {
                Language = "C#",
                ContextName = "TestContext",
                ModelNamespace = "Test",
                ContextNamespace = "Test",
                ConnectionString = string.Empty,
                SuppressOnConfiguring = true,
            };
            var generatedCode = services.GetRequiredService<IModelCodeGeneratorSelector>()
                .Select(codeOptions)
                .GenerateModel(model, codeOptions)
                .ContextFile.Code;

            Assert.Matches(@"entity\.Property\(e => e\.TypeDefault\)[^;]*\.ValueGeneratedOnAdd\(\)", generatedCode);
            Assert.Matches(@"entity\.Property\(e => e\.MiddleName\)[^;]*\.ValueGeneratedOnAdd\(\)", generatedCode);
            Assert.Matches(@"entity\.Property\(e => e\.Suffix\)[^;]*\.ValueGeneratedOnAdd\(\)", generatedCode);
            Assert.DoesNotMatch(@"entity\.Property\(e => e\.Name\)[^;]*\.ValueGeneratedOnAdd\(\)", generatedCode);
            Assert.Matches(@"entity\.Property\(e => e\.TypeOverride\)[^;]*\.HasDefaultValue", generatedCode);
            Assert.Matches(@"entity\.Property\(e => e\.Suffix\)[^;]*\.HasAnnotation\(""SqlServer:ValueGenerationStrategy"", SqlServerValueGenerationStrategy\.None\)", generatedCode);
        }
    }
}
