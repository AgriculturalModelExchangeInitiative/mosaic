using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Mosaic.Import.Icasa
{
    /// <summary>What a cell holds, as the workbook says it: a number, a date (a number in a date format), a text, a
    /// boolean, an error (#VALUE!, #REF!...; a formula with no value computed) — a formula by the value Excel last computed.</summary>
    public enum CellKind { Empty, Number, Date, Text, Boolean, Error }

    public sealed class Cell
    {
        public static readonly Cell None = new() { Kind = CellKind.Empty, Text = "" };

        /// <summary>The error text of a formula Excel never computed (a file written by another program, not saved by Excel).</summary>
        public const string NotComputed = "#SANS_VALEUR";

        /// <summary>The ICASA / DSSAT codes for « no value ».</summary>
        private static readonly double[] Missing = { -99, -99.9, -999, -9999 };

        public string Reference { get; init; } = "";
        public CellKind Kind { get; init; }
        public double Number { get; init; }
        public string Text { get; init; } = "";
        /// <summary>Days added to the serial number for the 1904 date system (1462), else 0.</summary>
        public double DateOffset { get; init; }

        public bool IsEmpty => Kind == CellKind.Empty || Kind == CellKind.Text && Text.Trim().Length == 0;

        /// <summary>The cell holds an ICASA missing-value code (-99, -999…): no value.</summary>
        public bool IsMissingCode =>
            (Kind == CellKind.Number || Kind == CellKind.Date) && Missing.Contains(Number)
            || Kind == CellKind.Text && double.TryParse(Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && Missing.Contains(v);

        /// <summary>A non-empty text that is neither a number nor a date (« 0,25 », « na »…).</summary>
        public bool IsUnreadableNumber => Kind == CellKind.Text && !IsEmpty && !IsMissingCode && ParseText(Text) == null && TextDate(Text) == null;

        /// <summary>A date cell, or a text written yyyy-mm-dd; null otherwise, and for a serial below 1 (an empty date).</summary>
        public DateTime? Date
        {
            get
            {
                if (IsMissingCode) return null;
                var serial = Number + DateOffset;
                if ((Kind == CellKind.Date || Kind == CellKind.Number) && Number >= 1 && serial < 2958466) return DateTime.FromOADate(serial).Date;
                return Kind == CellKind.Text ? TextDate(Text) : null;
            }
        }

        /// <summary>A finite number, or a text that reads as one (invariant culture); null otherwise and for a missing-value code.</summary>
        public double? Value
        {
            get
            {
                if (IsMissingCode) return null;
                if (Kind == CellKind.Number || Kind == CellKind.Date) return double.IsFinite(Number) ? Number : null;
                return Kind == CellKind.Text ? ParseText(Text) : null;
            }
        }

        private static double? ParseText(string text) =>
            double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;

        private static DateTime? TextDate(string text) =>
            DateTime.TryParseExact(text.Trim(), new[] { "yyyy-MM-dd", "yyyy/MM/dd", "yyyy-M-d", "yyyy/M/d", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm:ss" },
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.Date : null;

        public override string ToString() => Kind switch
        {
            CellKind.Number => Number.ToString("R", CultureInfo.InvariantCulture),
            CellKind.Date => Date?.ToString("yyyy-MM-dd") ?? Number.ToString(CultureInfo.InvariantCulture),
            _ => Text,
        };
    }

    /// <summary>
    /// A .xlsx read as what it is, a zip of XML: its sheets by name, each its rows of cells by column letter. Shared
    /// strings, inline strings, ISO date cells, cached formula values, errors, the number formats that make a number a
    /// date, and the 1904 date system.
    /// </summary>
    public sealed class XlsxReader
    {
        // the built-in date formats (times alone — 18-21, 45-47 — are not dates; 27-36, 50-58 are the East Asian dates)
        private static readonly HashSet<int> BuiltInDates = new() { 14, 15, 16, 17, 22, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 50, 51, 52, 53, 54, 55, 56, 57, 58 };

        private readonly Dictionary<string, string> _sheetPaths = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _sheetNames = new();
        private readonly List<string> _strings = new();
        private readonly List<bool> _dateStyles = new();
        private readonly double _dateOffset;
        private readonly byte[] _bytes;

        public XlsxReader(string path)
        {
            // read once, shared: the file may stay open in Excel
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var copy = new MemoryStream())
            {
                stream.CopyTo(copy);
                _bytes = copy.ToArray();
            }

            using var zip = new ZipArchive(new MemoryStream(_bytes), ZipArchiveMode.Read);
            var workbookPath = Target("", Relationships(zip, "_rels/.rels").FirstOrDefault(r => r.Type.EndsWith("/officeDocument")).Target ?? "xl/workbook.xml");
            var workbookFolder = Path.GetDirectoryName(workbookPath)?.Replace('\\', '/') ?? "xl";
            var rels = Relationships(zip, $"{workbookFolder}/_rels/{Path.GetFileName(workbookPath)}.rels");

            var workbook = XDocument.Load(Entry(zip, workbookPath)!.Open());
            var pr = workbook.Descendants().FirstOrDefault(e => e.Name.LocalName == "workbookPr");
            var date1904 = (string)pr?.Attribute("date1904");
            _dateOffset = date1904 == "1" || string.Equals(date1904, "true", StringComparison.OrdinalIgnoreCase) ? 1462 : 0;

            foreach (var sheet in workbook.Descendants().Where(e => e.Name.LocalName == "sheet"))
            {
                var name = (string)sheet.Attribute("name")!;
                var id = (string)sheet.Attributes().FirstOrDefault(a => a.Name.LocalName == "id" && a.Name.NamespaceName.Length > 0);
                var target = rels.FirstOrDefault(r => r.Id == id).Target;
                if (target == null) continue;
                _sheetNames.Add(name);
                _sheetPaths[name] = Target(workbookFolder, target);
            }

            var strings = Entry(zip, Target(workbookFolder, rels.FirstOrDefault(r => r.Type.EndsWith("/sharedStrings")).Target ?? "sharedStrings.xml"));
            if (strings != null)
                foreach (var si in Elements(strings.Open(), "si"))
                    // the text runs, not the phonetic ones
                    _strings.Add(Unescape(string.Concat(si.Descendants().Where(e => e.Name.LocalName == "t" && e.Parent?.Name.LocalName != "rPh").Select(e => e.Value))));

            var styles = Entry(zip, Target(workbookFolder, rels.FirstOrDefault(r => r.Type.EndsWith("/styles")).Target ?? "styles.xml"));
            if (styles != null)
            {
                var root = XDocument.Load(styles.Open()).Root!;
                var formats = new Dictionary<int, string>();
                // the cell formats' own number formats, not the conditional formats' (dxfs)
                foreach (var f in root.Elements().Where(e => e.Name.LocalName == "numFmts").Elements().Where(e => e.Name.LocalName == "numFmt"))
                    formats[(int)f.Attribute("numFmtId")!] = (string)f.Attribute("formatCode") ?? "";
                var xfs = root.Elements().FirstOrDefault(e => e.Name.LocalName == "cellXfs");
                if (xfs != null)
                    foreach (var xf in xfs.Elements().Where(e => e.Name.LocalName == "xf"))
                    {
                        int fid = (int?)xf.Attribute("numFmtId") ?? 0;
                        _dateStyles.Add(formats.TryGetValue(fid, out var code) ? IsDateFormat(code) : BuiltInDates.Contains(fid));
                    }
            }
        }

        public IReadOnlyList<string> SheetNames => _sheetNames;

        private static ZipArchiveEntry Entry(ZipArchive zip, string path) =>
            zip.GetEntry(path) ?? zip.Entries.FirstOrDefault(e => string.Equals(e.FullName, path, StringComparison.OrdinalIgnoreCase));

        private static List<(string Id, string Type, string Target)> Relationships(ZipArchive zip, string path)
        {
            var entry = Entry(zip, path);
            if (entry == null) return new List<(string, string, string)>();
            return XDocument.Load(entry.Open()).Root!.Elements()
                .Select(e => ((string)e.Attribute("Id") ?? "", (string)e.Attribute("Type") ?? "", (string)e.Attribute("Target") ?? ""))
                .ToList();
        }

        /// <summary>A relationship's target as a path in the package: absolute (« /xl/… ») or relative to its folder, « .. » resolved.</summary>
        private static string Target(string folder, string target)
        {
            var parts = new List<string>();
            var path = target.StartsWith("/") ? target.TrimStart('/') : (folder.Length > 0 ? folder + "/" : "") + target;
            foreach (var part in path.Replace('\\', '/').Split('/'))
            {
                if (part == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); }
                else if (part != "." && part.Length > 0) parts.Add(part);
            }

            return string.Join("/", parts);
        }

        /// <summary>The elements of a name, each read whole — the reader left exactly after it.</summary>
        private static IEnumerable<XElement> Elements(Stream stream, string localName)
        {
            using var r = XmlReader.Create(stream);
            r.MoveToContent();
            while (!r.EOF)
            {
                if (r.NodeType == XmlNodeType.Element && r.LocalName == localName) yield return (XElement)XNode.ReadFrom(r);
                else r.Read();
            }
        }

        /// <summary>A date format: one that shows a day or a year, outside quotes, brackets and escapes.</summary>
        private static bool IsDateFormat(string code) =>
            Regex.Replace(code, "\"[^\"]*\"|\\[[^\\]]*\\]|\\\\.", "").IndexOfAny(new[] { 'd', 'y', 'D', 'Y' }) >= 0;

        /// <summary>The OOXML escapes of characters XML cannot carry: _x000D_ is a carriage return.</summary>
        private static string Unescape(string text) =>
            text.Contains("_x") ? Regex.Replace(text, "_x([0-9A-Fa-f]{4})_", m => ((char)int.Parse(m.Groups[1].Value, NumberStyles.HexNumber)).ToString()) : text;

        private static string ColumnName(int index)
        {
            var name = "";
            for (int n = index; n > 0; n = (n - 1) / 26) name = (char)('A' + (n - 1) % 26) + name;
            return name;
        }

        private static int ColumnIndex(string letters) => letters.Aggregate(0, (n, c) => n * 26 + (char.ToUpperInvariant(c) - 'A' + 1));

        /// <summary>A sheet's rows, by row number, each its cells by column letter; empty cells left out.</summary>
        public SortedDictionary<int, Dictionary<string, Cell>> Read(string sheet)
        {
            var rows = new SortedDictionary<int, Dictionary<string, Cell>>();
            if (!_sheetPaths.TryGetValue(sheet, out var path)) return rows;

            using var zip = new ZipArchive(new MemoryStream(_bytes), ZipArchiveMode.Read);
            var entry = Entry(zip, path);
            if (entry == null) return rows;
            int rowNumber = 0;
            foreach (var row in Elements(entry.Open(), "row"))
            {
                // r is optional: a row without one follows the previous, a cell without one follows its neighbour
                rowNumber = int.TryParse((string)row.Attribute("r"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var r) ? r : rowNumber + 1;
                Dictionary<string, Cell> cells = null;
                int column = 0;
                foreach (var c in row.Elements().Where(e => e.Name.LocalName == "c"))
                {
                    var reference = (string)c.Attribute("r");
                    var letters = reference == null ? "" : new string(reference.Where(char.IsLetter).ToArray());
                    column = letters.Length > 0 ? ColumnIndex(letters) : column + 1;
                    var name = ColumnName(column);
                    var cell = Make(name + rowNumber.ToString(CultureInfo.InvariantCulture), (string)c.Attribute("t") ?? "n", (int?)c.Attribute("s") ?? 0,
                        c.Elements().FirstOrDefault(e => e.Name.LocalName == "v")?.Value,
                        c.Elements().FirstOrDefault(e => e.Name.LocalName == "is") is { } inline
                            ? Unescape(string.Concat(inline.Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value))) : null,
                        c.Elements().Any(e => e.Name.LocalName == "f"));
                    if (cell.Kind == CellKind.Empty) continue;
                    cells ??= new Dictionary<string, Cell>();
                    cells[name] = cell;
                }

                if (cells != null) rows[rowNumber] = cells;
            }

            return rows;
        }

        private Cell Make(string reference, string type, int style, string value, string inline, bool formula)
        {
            // a formula whose value Excel never computed: said, not taken for empty
            if (formula && value == null && type != "inlineStr")
                return new Cell { Reference = reference, Kind = CellKind.Error, Text = Cell.NotComputed };
            switch (type)
            {
                case "s":
                    return int.TryParse(value, out var i) && i >= 0 && i < _strings.Count
                        ? new Cell { Reference = reference, Kind = CellKind.Text, Text = _strings[i] }
                        : Cell.None;
                case "inlineStr":
                    return inline == null ? Cell.None : new Cell { Reference = reference, Kind = CellKind.Text, Text = inline };
                case "str":
                    return value == null ? Cell.None : new Cell { Reference = reference, Kind = CellKind.Text, Text = Unescape(value) };
                case "b":
                    return new Cell { Reference = reference, Kind = CellKind.Boolean, Text = value == "1" ? "TRUE" : "FALSE", Number = value == "1" ? 1 : 0 };
                case "e":
                    return new Cell { Reference = reference, Kind = CellKind.Error, Text = value ?? "#ERROR" };
                case "d":
                    // an ISO 8601 date cell (written by other programs than Excel)
                    return value != null && DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var iso)
                        ? new Cell { Reference = reference, Kind = CellKind.Date, Number = iso.ToOADate() }
                        : Cell.None;
                default:
                    if (value == null || !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return Cell.None;
                    bool date = style >= 0 && style < _dateStyles.Count && _dateStyles[style];
                    return new Cell { Reference = reference, Kind = date ? CellKind.Date : CellKind.Number, Number = n, DateOffset = _dateOffset };
            }
        }
    }
}
