using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Infrastructure;
using NetTopologySuite.Geometries;
using RevEng.Common;
using RevEng.Core.Abstractions;
using RevEng.Core.Abstractions.Metadata;
using RevEng.Core.Routines.Extensions;

namespace RevEng.Core.Routines;

public class Scaffolder
{
    private readonly IClrTypeMapper typeMapper;

    public Scaffolder([System.Diagnostics.CodeAnalysis.NotNull] ICSharpHelper code, IClrTypeMapper typeMapper)
    {
        ArgumentNullException.ThrowIfNull(code);

        Code = code;
        this.typeMapper = typeMapper;
    }

    internal ICSharpHelper Code { get; }

    internal IndentedStringBuilder Sb { get; set; }

    public string WriteResultClass(List<ModuleResultElement> resultElements, ModuleScaffolderOptions options, string name, string schemaName)
    {
        ArgumentNullException.ThrowIfNull(resultElements);
        ArgumentNullException.ThrowIfNull(options);

        var @namespace = options.ModelNamespace;

        Sb = new IndentedStringBuilder();

        Sb.AppendLine(PathHelper.Header);

        if (resultElements.Exists(p => typeMapper.GetClrType(p) == typeof(Geometry)))
        {
            Sb.AppendLine("using NetTopologySuite.Geometries;");
        }

        Sb.AppendLine("using System;");
        Sb.AppendLine("using System.Collections.Generic;");

        if (options.UseDecimalDataAnnotation)
        {
            Sb.AppendLine("using System.ComponentModel.DataAnnotations;");
        }

        Sb.AppendLine("using System.ComponentModel.DataAnnotations.Schema;");
        Sb.AppendLine();

        if (options.NullableReferences)
        {
            Sb.AppendLine("#nullable enable");
            Sb.AppendLine();
        }

        Sb.AppendLine($"namespace {@namespace}{(options.UseSchemaNamespaces ? $".{schemaName}Schema" : string.Empty)}");
        Sb.AppendLine("{");

        using (Sb.Indent())
        {
            GenerateClass(resultElements, name, options.NullableReferences, options.UseDecimalDataAnnotation, options.UsePascalIdentifiers);
        }

        Sb.AppendLine("}");

        return Sb.ToString();
    }

    private void GenerateClass(List<ModuleResultElement> resultElements, string name, bool nullableReferences, bool useDecimalDataAnnotation, bool usePascalCase)
    {
        Sb.AppendLine($"public partial class {name}");
        Sb.AppendLine("{");

        using (Sb.Indent())
        {
            GenerateProperties(resultElements, nullableReferences, useDecimalDataAnnotation, usePascalCase);
        }

        Sb.AppendLine("}");
    }

    private void GenerateProperties(List<ModuleResultElement> resultElements, bool nullableReferences, bool useDecimalDataAnnotation, bool usePascalCase)
    {
        var propertyNames = new List<string>();

        var i = 0;

        foreach (var property in resultElements.OrderBy(e => e.Ordinal))
        {
            Tuple<string, string> propertyNameAndAttribute;
            if (string.IsNullOrEmpty(property.NewName))
            {
                propertyNameAndAttribute = ScaffoldHelper.GeneratePropertyName(property.Name, Code, usePascalCase);
            }
            else
            {
                // A renamed column keeps the name chosen in efpt.renaming.json, made into a valid C# identifier.
                var newName = ScaffoldHelper.CreateIdentifier(property.NewName).Item1;
                propertyNameAndAttribute = new Tuple<string, string>(
                    newName,
                    newName.Equals(property.Name, StringComparison.Ordinal) ? null : $"[Column(\"{property.Name}\")]");
            }

            if (property.StoreType == "decimal" && useDecimalDataAnnotation)
            {
                Sb.AppendLine($"[Column(\"{property.Name}\", TypeName = \"{property.StoreType}({property.Precision},{property.Scale})\")]");
            }
            else if (property.StoreType == "money" && useDecimalDataAnnotation)
            {
                Sb.AppendLine($"[Column(\"{property.Name}\", TypeName = \"{property.StoreType}\")]");
            }
            else
            {
                if (!string.IsNullOrEmpty(propertyNameAndAttribute.Item2))
                {
                    Sb.AppendLine(propertyNameAndAttribute.Item2);
                }
            }

            if (useDecimalDataAnnotation
                && (property.StoreType.StartsWith("varchar", StringComparison.OrdinalIgnoreCase)
                    || property.StoreType.StartsWith("nvarchar", StringComparison.OrdinalIgnoreCase))
                && property.MaxLength > 0)
            {
                Sb.AppendLine($"[StringLength({property.MaxLength})]");
            }

            var propertyType = typeMapper.GetClrType(property);
            var nullableAnnotation = string.Empty;
            var defaultAnnotation = string.Empty;

            if (nullableReferences && !propertyType.IsValueType)
            {
                if (property.Nullable)
                {
                    nullableAnnotation = "?";
                }
                else
                {
                    defaultAnnotation = $" = default!;";
                }
            }

            var propertyName = propertyNameAndAttribute.Item1;

            if (propertyNames.Contains(propertyName, StringComparer.Ordinal))
            {
                propertyName = $"{propertyName}_Duplicate{i++}";
            }

            propertyNames.Add(propertyNameAndAttribute.Item1);

            Sb.AppendLine($"public {Code.Reference(propertyType)}{nullableAnnotation} {propertyName} {{ get; set; }}{defaultAnnotation}");
        }
    }
}