using System;
using System.IO;
using System.Linq;
using Mosaic.Import.Icasa;
using Mosaic.Orchestration;
using Mosaic.Registry;

namespace Mosaic.CommandLine
{
    /// <summary>
    /// The import of an ICASA workbook from the console: the application's own (<see cref="IcasaImporter"/>), its report
    /// written to the console. The project goes into a folder of its own, named after it, under the folder given.
    /// </summary>
    internal static class IcasaImport
    {
        /// <summary>The project written (its experiment document), or null when the report holds an error: nothing is written then.</summary>
        public static string Run(ImportOptions options, bool quiet, bool replace)
        {
            if (Path.GetExtension(options.Workbook).Equals(".json", StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine($"{options.Workbook}: the import reads the ICASA workbook itself (.xlsx), no longer its JSON translation.");
                return null;
            }

            var plan = IcasaImporter.Analyse(options);
            var report = plan.Report;

            // quiet: what stops the import, or may not mean what the workbook meant; the whole report is beside the project
            foreach (var line in report.Lines.Where(l => !quiet || l.Severity <= Severity.Warning))
                Console.WriteLine($"{line.SeverityText,-8} {line.Domain,-12} {line.Subject}: {line.Message}");
            Console.WriteLine($"{plan.Name}: {plan.Runs.Count} treatments, {plan.Managements.Count} managements, {plan.Sites.Count} sites, "
                              + $"{plan.Soils.Count} soils, {plan.Varieties.Count} varieties; {report.Count(Severity.Error)} errors, "
                              + $"{report.Count(Severity.Warning)} warnings, {report.Count(Severity.Default)} default values.");
            if (!plan.CanWrite)
            {
                Console.WriteLine(report.HasErrors ? "The workbook cannot be imported as it is: correct the errors." : "No treatment to create.");
                return null;
            }

            var project = ProjectWriter.DocumentOf(plan);
            if (File.Exists(project) && !replace)
            {
                Console.WriteLine($"{project} already exists: add {ReplaceOption} to replace it.");
                return null;
            }

            project = ProjectWriter.Write(plan, replace);
            Console.WriteLine($"Project created: {project}");
            return project;
        }

        public const string ReplaceOption = "--replace";

        /// <summary>The model the project starts from: the option, then its name.</summary>
        public const string ModelOption = "--model";
    }
}
