using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErikEJ.EFCorePowerTools.Services;
using Microsoft.Extensions.Hosting;
using RevEng.Common;
using RevEng.Common.Cli;
using RevEng.Core;
using Spectre.Console;

namespace ErikEJ.EFCorePowerTools.HostedServices;

#pragma warning disable CA1812 // Avoid uninstantiated internal classes
internal sealed class ScaffoldHostedService : HostedService
{
    private readonly IFileSystem fileSystem;
    private readonly IHostApplicationLifetime hostApplicationLifetime;
    private readonly ReverseEngineerCommandOptions reverseEngineerCommandOptions;
    private readonly ScaffoldOptions scaffoldOptions;
    private readonly TableListBuilder tableListBuilder;

    public ScaffoldHostedService(
        TableListBuilder tableListBuilder,
        IFileSystem fileSystem,
        IHostApplicationLifetime hostApplicationLifetime,
        ScaffoldOptions scaffoldOptions,
        ReverseEngineerCommandOptions reverseEngineerCommandOptions)
    {
        this.tableListBuilder = tableListBuilder;
        this.fileSystem = fileSystem;
        this.hostApplicationLifetime = hostApplicationLifetime;
        this.scaffoldOptions = scaffoldOptions;
        this.reverseEngineerCommandOptions = reverseEngineerCommandOptions;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            var sw = Stopwatch.StartNew();
            var tableModels = GetTablesAndViews();
            GetProcedures(tableModels);
            GetFunctions(tableModels);
            sw.Stop();

            DisplayService.MarkupLine();
            DisplayService.MarkupLine($"{tableModels.Count} database objects discovered in {sw.Elapsed.TotalSeconds:0.0} seconds", Color.Default);

            if (!CliConfigMapper.TryGetCliConfig(
                    scaffoldOptions.ConfigFile!.FullName,
                    scaffoldOptions.ConnectionString,
                    reverseEngineerCommandOptions.DatabaseType,
                    tableModels,
                    out var config,
                    out var configWarnings))
            {
                Environment.ExitCode = 1;
                return Task.CompletedTask;
            }

            GenerateMermaidContent(
                config.CodeGeneration.GenerateMermaidDiagram,
                new GeneratedFileFormat(config.CodeGeneration.FileLineEndings, config.CodeGeneration.FileCharset));

            var commandOptions = config.ToCommandOptions(
                scaffoldOptions.ConnectionString,
                reverseEngineerCommandOptions.DatabaseType,
                scaffoldOptions.Output ?? Directory.GetCurrentDirectory(),
                scaffoldOptions.IsDacpac,
                scaffoldOptions.ConfigFile?.FullName,
                scaffoldOptions.RenamingFile?.FullName);
            DisplayService.MarkupLine();

#pragma warning disable S2589 // Boolean expressions should not be gratuitous
#pragma warning disable S2583 // Conditionally executed code should be reachable
            if ((commandOptions.UseT4 || commandOptions.UseT4Split) && Constants.Version > 6)
            {
                var t4Result = T4Helper.DropT4Templates(commandOptions.T4TemplatePath ?? commandOptions.ProjectPath, commandOptions.UseT4Split);
                if (!string.IsNullOrEmpty(t4Result))
                {
                    DisplayService.MarkupLine(t4Result, Color.Default);
                }
            }
#pragma warning restore S2583 // Conditionally executed code should be reachable
#pragma warning restore S2589 // Boolean expressions should not be gratuitous

            sw = Stopwatch.StartNew();
            var result = DisplayService.Wait(
                "Generating EF Core DbContext and entity classes...",
                () => ReverseEngineerRunner.GenerateFiles(commandOptions)) ?? new ReverseEngineerResult();
            sw.Stop();
            DisplayService.MarkupLine(
                $"{result.EntityTypeFilePaths.Count + result.ContextConfigurationFilePaths.Count + 1} files generated in {sw.Elapsed.TotalSeconds:0.0} seconds",
                Color.Default);
            DisplayService.MarkupLine();

            var paths = GetPaths(result);
            ShowPaths(paths);

            if (scaffoldOptions.Verbose)
            {
                var files = GetFileNames(result);
                foreach (var file in files)
                {
                    DisplayService.MarkupLine(
                        () => DisplayService.Markup("file:", Color.Green),
                        () => DisplayService.Markup(file, Decoration.Bold));
                }
            }

            DisplayService.MarkupLine();

            result.EntityWarnings.AddRange(configWarnings);

            ShowErrors(result);
            ShowWarnings(result);

            if (scaffoldOptions.NoReadme)
            {
                DisplayService.MarkupLine();
                DisplayService.MarkupLine("Thank you for using EF Core Power Tools!", Color.Cyan1);
                DisplayService.MarkupLine();
            }
            else
            {
                var redactedConnectionString = "The_Connection_String_You_Supplied_With_The_Reverse_Engineering_Command";

                var readmeContent = Providers.GetReadmeContent(
                    commandOptions,
                    Constants.CodeGeneration,
                    redactedConnectionString);
                readmeContent += GetSmartRefreshGuidance(scaffoldOptions.IsDacpac, result.EntityErrors.Count == 0);
                var readmePath = Path.Combine(commandOptions.ProjectPath, "efcpt-readme.md");
                ReverseEngineerRunner.RetryFileWrite(readmePath, readmeContent, GeneratedFileFormat.From(commandOptions));
                var fileUri = new Uri(new Uri("file://"), readmePath);

                DisplayService.MarkupLine();
                DisplayService.MarkupLine(
                    "Thank you for using EF Core Power Tools, please open the readme file for next steps:", Color.Cyan1);
                DisplayService.MarkupLine($"{fileUri}", Color.Blue, DisplayService.Link);
                DisplayService.MarkupLine();
            }

            Environment.ExitCode = result.EntityErrors.Count > 0 ? 1 : 0;
        }
#pragma warning disable CA1031 // Do not catch general exception types
        catch (Exception ex)
        {
            DisplayService.Error(ex.ToString());
            Environment.ExitCode = 1;
        }
#pragma warning restore CA1031 // Do not catch general exception types
        finally
        {
            hostApplicationLifetime.StopApplication();
        }

        return Task.CompletedTask;
    }

    internal static string GetSmartRefreshGuidance(bool isDacpac, bool succeeded) =>
        isDacpac && succeeded
            ? "\n\n### Optional: refresh models on build\n\n" +
              "The third-party [JD.Efcpt.Build](https://github.com/JerrettDavis/JD.Efcpt.Build/blob/main/docs/user-guide/getting-started.md) " +
              "package can regenerate models when your SQL project changes. Install and configure it in the application project only if you want build-time generation.\n"
            : string.Empty;

    private static void ShowPaths(List<string> paths)
    {
        foreach (var path in paths.Distinct())
        {
            DisplayService.MarkupLine(
                () => DisplayService.Markup("output folder:", Color.Green),
                () => DisplayService.Markup(path, Decoration.Bold));
        }
    }

    private static void ShowWarnings(ReverseEngineerResult result)
    {
        if (result.EntityWarnings.Exists(w => w.Contains("could not find type mapping", StringComparison.OrdinalIgnoreCase)))
        {
            result.EntityWarnings.Add("Consider enabling more mappings in the 'type-mappings' configuration section.");
        }

        foreach (var warning in result.EntityWarnings)
        {
            DisplayService.MarkupLine(
                () => DisplayService.Markup("warning:", Color.Yellow),
                () => DisplayService.Markup(
                    warning
                    .Replace("[", "[[", StringComparison.OrdinalIgnoreCase)
                    .Replace("]", "]]", StringComparison.OrdinalIgnoreCase),
                    Decoration.None));
        }
    }

    private static void ShowErrors(ReverseEngineerResult result)
    {
        foreach (var error in result.EntityErrors)
        {
            DisplayService.Error(error);
        }
    }

    private static List<string> GetFileNames(ReverseEngineerResult result)
    {
        var paths = new List<string> { result.ContextFilePath };
        paths = [.. paths, .. result.ContextConfigurationFilePaths, .. result.EntityTypeFilePaths];
        return paths;
    }

    private List<string> GetPaths(ReverseEngineerResult result)
    {
        var paths = new List<string?> { Path.GetDirectoryName(result.ContextFilePath) };
        paths = paths.Concat(result.ContextConfigurationFilePaths.Select(p => fileSystem.Path.GetDirectoryName(p))
            .Distinct()).ToList();
        paths = paths.Concat(result.EntityTypeFilePaths.Select(p => fileSystem.Path.GetDirectoryName(p)).Distinct())
            .ToList();
        return paths.Where(p => !string.IsNullOrEmpty(p)).Select(p => p!).Distinct().ToList();
    }

    private void GenerateMermaidContent(bool generate, GeneratedFileFormat fileFormat)
    {
        if (!generate)
        {
            return;
        }

        // Options are validated later, so use defaults for unsupported values until warnings are reported.
        var validatedFormat = new GeneratedFileFormat(
            ReverseEngineerRunner.IsSupportedLineEndingStyle(fileFormat.LineEndingStyle) ? fileFormat.LineEndingStyle : "native",
            ReverseEngineerRunner.IsSupportedCharset(fileFormat.Charset) ? fileFormat.Charset : "utf-8-bom");

        var content = tableListBuilder.GetMermaidDiagram();

        var file = fileSystem.Path.Combine(scaffoldOptions.Output ?? Directory.GetCurrentDirectory(), "dbdiagram.md");

        ReverseEngineerRunner.RetryFileWrite(file, content, validatedFormat);
        DisplayService.MarkupLine();
        DisplayService.MarkupLine("db diagram:", Color.Green);
        var fileUri = new Uri(new Uri("file://"), file);
        DisplayService.MarkupLine($"{fileUri}", Color.Blue, DisplayService.Link);
    }

    private List<TableModel> GetTablesAndViews()
    {
        var tableModels = DisplayService.Wait("Getting database objects...", tableListBuilder.GetTableModels) ??
                          new List<TableModel>();

        var tableCount = tableModels.Count(t => t.ObjectType == ObjectType.Table);
        if (tableCount > 0)
        {
            DisplayService.MarkupLine($"{tableCount} tables found", Color.Default);
        }

        var viewCount = tableModels.Count(t => t.ObjectType == ObjectType.View);
        if (viewCount > 0)
        {
            DisplayService.MarkupLine($"{viewCount} views found", Color.Default);
        }

        return tableModels;
    }

    private void GetFunctions(List<TableModel> tableModels)
    {
        var functions = tableListBuilder.GetFunctions();
        tableModels.AddRange(functions);
        if (functions.Count > 0)
        {
            DisplayService.MarkupLine($"{functions.Count} functions found", Color.Default);
        }
    }

    private void GetProcedures(List<TableModel> tableModels)
    {
        var procedures = tableListBuilder.GetProcedures();
        tableModels.AddRange(procedures);
        if (procedures.Count > 0)
        {
            DisplayService.MarkupLine($"{procedures.Count} stored procedures found", Color.Default);
        }
    }
}
#pragma warning restore CA1812 // Avoid uninstantiated internal classes