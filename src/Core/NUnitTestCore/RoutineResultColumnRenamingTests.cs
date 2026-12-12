using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.SqlServer.Design.Internal;
using Microsoft.Extensions.DependencyInjection;
using RevEng.Common;
using RevEng.Core;
using RevEng.Core.Abstractions;
using RevEng.Core.Abstractions.Metadata;
using RevEng.Core.Routines;
using RevEng.Core.Routines.Extensions;
using RevEng.Core.Routines.Functions;
using RevEng.Core.Routines.Procedures;
using Xunit;

namespace UnitTests
{
    [SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "Test method names")]
    public class RoutineResultColumnRenamingTests
    {
        [Fact]
        public void ScaffoldModel_WhenFunctionResultColumnIsRenamed_UsesNewPropertyNameAndMapsColumn()
        {
            var function = new Function
            {
                Schema = "dbo",
                Name = "testtext",
                HasValidResultSet = true,
                Results = new List<List<ModuleResultElement>>
                {
                    new() { new ModuleResultElement { Name = "resultcolumn", StoreType = "nvarchar", Ordinal = 1, Nullable = true } },
                },
            };

            ReverseEngineerScaffolder.ApplyRenamers(new[] { function }, Renamers("testtext", "TestText", ("resultcolumn", "ResultColumn")));

            var code = ResultClass(CreateFunctionScaffolder(), function, CreateScaffolderOptions(), "TestTextResult");

            Assert.Contains("[Column(\"resultcolumn\")]", code);
            Assert.Contains("public string ResultColumn { get; set; }", code);
            Assert.DoesNotContain(" resultcolumn {", code);
        }

        [Fact]
        public void ScaffoldModel_WhenProcedureResultColumnIsRenamed_UsesNewPropertyNameAndMapsColumn()
        {
            var procedure = new Procedure
            {
                Schema = "dbo",
                Name = "GetThings",
                HasValidResultSet = true,
                Results = new List<List<ModuleResultElement>>
                {
                    new()
                    {
                        new ModuleResultElement { Name = "thing_id", StoreType = "int", Ordinal = 1 },
                        new ModuleResultElement { Name = "Unchanged", StoreType = "int", Ordinal = 2 },
                    },
                },
            };

            AddReturnValue(procedure);
            ReverseEngineerScaffolder.ApplyRenamers(new[] { procedure }, Renamers("GetThings", null, ("thing_id", "ThingId")));

            var code = ResultClass(CreateProcedureScaffolder(), procedure, CreateScaffolderOptions(), "GetThingsResult");

            Assert.Contains("[Column(\"thing_id\")]", code);
            Assert.Contains("public int ThingId { get; set; }", code);
            Assert.Contains("public int Unchanged { get; set; }", code);
            Assert.DoesNotContain("[Column(\"Unchanged\")]", code);
        }

        [Theory]
        [InlineData("Result-Column", "ResultColumn")]
        [InlineData("class", "@class")]
        [InlineData("1st Value", "_1stValue")]
        public void ScaffoldModel_WhenResultColumnNewNameIsNotAValidIdentifier_EmitsValidPropertyName(string newName, string expectedPropertyName)
        {
            var procedure = new Procedure
            {
                Schema = "dbo",
                Name = "GetThings",
                HasValidResultSet = true,
                Results = new List<List<ModuleResultElement>>
                {
                    new() { new ModuleResultElement { Name = "thing_value", StoreType = "int", Ordinal = 1 } },
                },
            };

            AddReturnValue(procedure);
            ReverseEngineerScaffolder.ApplyRenamers(new[] { procedure }, Renamers("GetThings", null, ("thing_value", newName)));

            var code = ResultClass(CreateProcedureScaffolder(), procedure, CreateScaffolderOptions(), "GetThingsResult");

            Assert.Contains("[Column(\"thing_value\")]", code);
            Assert.Contains($"public int {expectedPropertyName} {{ get; set; }}", code);
        }

        [Fact]
        public void ScaffoldModel_WhenProcedureHasMultipleResultSets_KeepsDatabaseColumnNames()
        {
            var procedure = new Procedure
            {
                Schema = "dbo",
                Name = "GetThings",
                HasValidResultSet = true,
                Results = new List<List<ModuleResultElement>>
                {
                    new() { new ModuleResultElement { Name = "thing_id", StoreType = "int", Ordinal = 1 } },
                    new() { new ModuleResultElement { Name = "thing_id", StoreType = "int", Ordinal = 1 } },
                },
            };

            AddReturnValue(procedure);
            ReverseEngineerScaffolder.ApplyRenamers(new[] { procedure }, Renamers("GetThings", null, ("thing_id", "ThingId")));

            var scaffolder = CreateProcedureScaffolder();
            var options = CreateScaffolderOptions();

            foreach (var className in new[] { "GetThingsResult1", "GetThingsResult2" })
            {
                var code = ResultClass(scaffolder, procedure, options, className);

                Assert.Contains("public int thing_id { get; set; }", code);
                Assert.DoesNotContain("[Column(", code);
            }
        }

        [Fact]
        public void ScaffoldModel_WhenRenamedColumnIsDecimalWithDataAnnotations_KeepsTypeNameColumnAttributeOnly()
        {
            var procedure = new Procedure
            {
                Schema = "dbo",
                Name = "GetPrice",
                HasValidResultSet = true,
                Results = new List<List<ModuleResultElement>>
                {
                    new() { new ModuleResultElement { Name = "unit_price", StoreType = "decimal", Precision = 18, Scale = 2, Ordinal = 1 } },
                },
            };

            AddReturnValue(procedure);
            ReverseEngineerScaffolder.ApplyRenamers(new[] { procedure }, Renamers("GetPrice", null, ("unit_price", "UnitPrice")));

            var options = CreateScaffolderOptions();
            options.UseDecimalDataAnnotation = true;
            var code = ResultClass(CreateProcedureScaffolder(), procedure, options, "GetPriceResult");

            Assert.Contains("[Column(\"unit_price\", TypeName = \"decimal(18,2)\")]", code);
            Assert.DoesNotContain("[Column(\"unit_price\")]", code);
            Assert.Contains("public decimal UnitPrice { get; set; }", code);
        }

        [Fact]
        public void ApplyRenamers_WhenRenamerHasNoMatchingColumns_LeavesResultColumnsAlone()
        {
            var procedure = new Procedure
            {
                Schema = "dbo",
                Name = "GetThings",
                HasValidResultSet = true,
                Results = new List<List<ModuleResultElement>>
                {
                    new() { new ModuleResultElement { Name = "thing_id", StoreType = "int", Ordinal = 1 } },
                },
            };

            AddReturnValue(procedure);
            ReverseEngineerScaffolder.ApplyRenamers(new[] { procedure }, Renamers("GetThings", "Things", ("other", "Other"), ("thing_id", string.Empty)));

            Assert.Equal("Things", procedure.NewName);
            Assert.Null(procedure.Results[0][0].NewName);
        }

        private static List<Schema> Renamers(string routineName, string newRoutineName, params (string Name, string NewName)[] columns)
        {
            return new List<Schema>
            {
                new()
                {
                    SchemaName = "dbo",
                    Tables = new List<TableRenamer>
                    {
                        new()
                        {
                            Name = routineName,
                            NewName = newRoutineName,
                            Columns = columns.Select(c => new ColumnNamer { Name = c.Name, NewName = c.NewName }).ToList(),
                        },
                    },
                },
            };
        }

        private static void AddReturnValue(Procedure procedure)
        {
            procedure.Parameters.Add(new ModuleParameter
            {
                Name = "returnValue",
                StoreType = "int",
                Output = true,
                Nullable = false,
                IsReturnValue = true,
            });
        }

        private static string ResultClass(IRoutineScaffolder scaffolder, Routine routine, ModuleScaffolderOptions options, string className)
        {
            var model = new RoutineModel
            {
                Routines = new List<Routine> { routine },
                Errors = new List<string>(),
            };
            var errors = new List<string>();
            var schemas = new List<string>();

            var result = scaffolder.ScaffoldModel(model, options, schemas, ref errors);

            var file = result.AdditionalFiles.SingleOrDefault(f => Path.GetFileNameWithoutExtension(f.Path) == className);
            Assert.NotNull(file);
            return file.Code;
        }

        private static ServiceProvider CreateServices()
        {
            var services = new ServiceCollection();
            services.AddEntityFrameworkDesignTimeServices();
#pragma warning disable EF1001
            new SqlServerDesignTimeServices().ConfigureDesignTimeServices(services);
#pragma warning restore EF1001
            services.AddSingleton<IClrTypeMapper, SqlServerClrTypeMapper>();
            return services.BuildServiceProvider();
        }

        private static SqlServerFunctionScaffolder CreateFunctionScaffolder()
        {
            var provider = CreateServices();
            return new SqlServerFunctionScaffolder(provider.GetRequiredService<ICSharpHelper>(), provider.GetRequiredService<IClrTypeMapper>());
        }

        private static SqlServerStoredProcedureScaffolder CreateProcedureScaffolder()
        {
            var provider = CreateServices();
            return new SqlServerStoredProcedureScaffolder(provider.GetRequiredService<ICSharpHelper>(), provider.GetRequiredService<IClrTypeMapper>());
        }

        private static ModuleScaffolderOptions CreateScaffolderOptions()
        {
            return new ModuleScaffolderOptions
            {
                ContextName = "TestContext",
                ContextDir = Path.GetTempPath(),
                ContextNamespace = "TestNamespace",
                ModelNamespace = "TestNamespace",
            };
        }
    }
}