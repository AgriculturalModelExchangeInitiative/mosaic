using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
namespace Mosaic.Import.Icasa
{
    /// <summary>
    /// How grave a line of the report is. An error stops the import: the project would not load or not run. A warning
    /// is imported but may not mean what the workbook meant. A default is a value the workbook does not give, taken
    /// from the model. Information says what was read where, or left out.
    /// </summary>
    public enum Severity { Error, Warning, Default, Information }

    /// <summary>One line: how grave, about what (a domain, an object: a treatment, a soil, a site), what was found,
    /// and where in the workbook.</summary>
    public sealed record ReportLine(Severity Severity, string Domain, string Subject, string Message, string Source)
    {
        public string SeverityText => Severity switch
        {
            Severity.Error => "error",
            Severity.Warning => "warning",
            Severity.Default => "default",
            _ => "info",
        };
    }

    /// <summary>
    /// The import's report, written before anything is: every value the model needs is read (with its column), computed,
    /// defaulted or missing; every sheet read or left out. A line said for many objects is one line, its objects listed.
    /// </summary>
    public sealed class ImportReport
    {
        private readonly List<ReportLine> _lines = new();

        public IReadOnlyList<ReportLine> Lines => Gathered();

        /// <summary>The problems of a gravity, one per object (a message said for 36 treatments counts 36).</summary>
        public int Count(Severity severity) => _lines.Count(l => l.Severity == severity);
        public bool HasErrors => _lines.Any(l => l.Severity == Severity.Error);

        public void Add(Severity severity, string domain, string subject, string message, string source = "") =>
            _lines.Add(new ReportLine(severity, domain, subject ?? "", message, source ?? ""));

        public void Error(string domain, string subject, string message, string source = "") => Add(Severity.Error, domain, subject, message, source);
        public void Warn(string domain, string subject, string message, string source = "") => Add(Severity.Warning, domain, subject, message, source);
        public void Default(string domain, string subject, string message, string source = "") => Add(Severity.Default, domain, subject, message, source);
        public void Info(string domain, string subject, string message, string source = "") => Add(Severity.Information, domain, subject, message, source);

        /// <summary>The same message for several objects is one line, its objects (and sources) listed.</summary>
        private List<ReportLine> Gathered() =>
            _lines.GroupBy(l => (l.Severity, l.Domain, l.Message))
                .Select(g => g.Count() == 1 ? g.First() : new ReportLine(g.Key.Severity, g.Key.Domain,
                    Join(g.Select(l => l.Subject)), g.Key.Message, Join(g.Select(l => l.Source))))
                .OrderBy(l => l.Severity).ThenBy(l => l.Domain, StringComparer.Ordinal)
                .ToList();

        private static string Join(IEnumerable<string> parts)
        {
            var distinct = parts.Where(p => p.Length > 0).Distinct().ToList();
            return distinct.Count <= 6 ? string.Join(", ", distinct) : string.Join(", ", distinct.Take(5)) + $" … ({distinct.Count})";
        }

        /// <summary>The report as text, one line per object (nothing gathered, nothing cut): tab-separated, a header — for a file beside the project.</summary>
        public string ToText() =>
            "severity\tdomain\tsubject\tmessage\tsource" + Environment.NewLine +
            string.Join(Environment.NewLine, _lines.OrderBy(l => l.Severity).ThenBy(l => l.Domain, StringComparer.Ordinal)
                .Select(l => $"{l.SeverityText}\t{l.Domain}\t{l.Subject}\t{l.Message}\t{l.Source}"));
    }
}
