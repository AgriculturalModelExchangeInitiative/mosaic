using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
namespace Mosaic.Import.Icasa
{
    /// <summary>One data row of an ICASA sheet: its cells by ICASA code, each knowing its address for the report.</summary>
    public sealed class IcasaRow
    {
        private readonly Dictionary<string, Cell> _cells;

        internal IcasaRow(IcasaSheet sheet, int number, Dictionary<string, Cell> cells)
        {
            Sheet = sheet;
            Number = number;
            _cells = cells;
        }

        public IcasaSheet Sheet { get; }
        public int Number { get; }

        public Cell this[string code] => _cells.TryGetValue(code.ToUpperInvariant(), out var c) ? c : Cell.None;

        public bool Has(string code) => !this[code].IsEmpty && !this[code].IsMissingCode;
        public string Text(string code) => Has(code) ? this[code].ToString().Trim() : "";

        /// <summary>A number; a text that does not read as one is noted on the sheet, for the report.</summary>
        public double? Value(string code)
        {
            var c = this[code];
            if (c.IsUnreadableNumber || c.Kind == CellKind.Error) Sheet.NoteUnreadable(code.ToUpperInvariant(), c);
            else if (c.IsMissingCode) Sheet.NoteMissing(code.ToUpperInvariant(), c);
            return c.Value;
        }

        /// <summary>A date; a cell that does not read as one is noted on the sheet, for the report.</summary>
        public DateTime? Date(string code)
        {
            var c = this[code];
            var d = c.Date;
            if (d == null && !c.IsEmpty)
            {
                if (c.IsMissingCode) Sheet.NoteMissing(code.ToUpperInvariant(), c);
                else Sheet.NoteUnreadable(code.ToUpperInvariant(), c);
            }

            return d;
        }

        /// <summary>Where a value is, as the report says it: Sheet!H32.</summary>
        public string Source(string code)
        {
            var c = this[code];
            return c.Kind != CellKind.Empty ? $"{Sheet.Name}!{c.Reference}" : $"{Sheet.Name}, row {Number}, {code.ToUpperInvariant()}";
        }

        public IEnumerable<(string Code, Cell Cell)> Cells => _cells.Select(p => (p.Key, p.Value));
    }

    /// <summary>
    /// An ICASA sheet: the long names, the units, then the ICASA codes on one row (row 3 in the template; looked for in the
    /// first five), the data after. A code given twice is read from its first column.
    /// </summary>
    public sealed class IcasaSheet
    {
        private static readonly string[] KeyCodes = { "TREAT_ID", "EID", "SOIL_ID", "WST_ID", "WST_DATASET", "PLTID", "CUL_NAME", "SUITEID" };

        private readonly Dictionary<string, (int Count, string Example)> _unreadable = new();
        private readonly Dictionary<string, (int Count, string Example)> _missing = new();
        private readonly HashSet<string> _noted = new();

        public string Name { get; }
        public int CodeRow { get; }
        public IReadOnlyList<string> Codes { get; }
        public IReadOnlyDictionary<string, string> Units { get; }
        public IReadOnlyDictionary<string, string> LongNames { get; }
        public IReadOnlyList<IcasaRow> Rows { get; }

        internal IcasaSheet(string name, SortedDictionary<int, Dictionary<string, Cell>> raw)
        {
            Name = name;
            // the codes' row: the first of the first five that holds a key code, else the template's third
            CodeRow = raw.Where(p => p.Key <= 5)
                .Where(p => p.Value.Values.Any(c => KeyCodes.Contains(c.ToString().Trim().ToUpperInvariant())))
                .Select(p => p.Key).DefaultIfEmpty(3).First();

            var codeOf = new Dictionary<string, string>();           // column letter -> code
            var codes = new List<string>();
            var units = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (raw.TryGetValue(CodeRow, out var header))
                foreach (var (column, cell) in header.OrderBy(p => p.Key.Length).ThenBy(p => p.Key, StringComparer.Ordinal))
                {
                    var code = Flat(cell.ToString()).ToUpperInvariant();
                    if (code.Length == 0 || codes.Contains(code)) continue;
                    codeOf[column] = code;
                    codes.Add(code);
                    units[code] = raw.TryGetValue(CodeRow - 1, out var u) && u.TryGetValue(column, out var uc) ? Flat(uc.ToString()) : "";
                    names[code] = raw.TryGetValue(CodeRow - 2, out var n) && n.TryGetValue(column, out var nc) ? Flat(nc.ToString()) : code;
                }

            Codes = codes;
            Units = units;
            LongNames = names;
            Rows = raw.Where(p => p.Key > CodeRow)
                .Select(p => new IcasaRow(this, p.Key, p.Value.Where(c => codeOf.ContainsKey(c.Key)).ToDictionary(c => codeOf[c.Key], c => c.Value)))
                .Where(r => r.Cells.Any(c => !c.Cell.IsEmpty))
                .ToList();
        }

        /// <summary>A heading on one line: line breaks and tabs made spaces.</summary>
        private static string Flat(string text) => string.Join(" ", text.Split(new[] { '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries)).Trim();

        public bool HasCode(string code) => Codes.Contains(code.ToUpperInvariant());
        public string Unit(string code) => Units.TryGetValue(code, out var u) ? u : "";

        internal void NoteUnreadable(string code, Cell cell) => Note(_unreadable, code, cell);
        internal void NoteMissing(string code, Cell cell) => Note(_missing, code, cell);

        private void Note(Dictionary<string, (int Count, string Example)> notes, string code, Cell cell)
        {
            if (!_noted.Add(cell.Reference + "|" + code)) return;
            notes[code] = notes.TryGetValue(code, out var n) ? (n.Count + 1, n.Example) : (1, $"{Name}!{cell.Reference} '{cell}'");
        }

        /// <summary>The values read as numbers or dates that were not, by code: count and first example.</summary>
        public IReadOnlyDictionary<string, (int Count, string Example)> Unreadable => _unreadable;

        /// <summary>The ICASA missing-value codes met (-99, -999…), by code: count and first example.</summary>
        public IReadOnlyDictionary<string, (int Count, string Example)> MissingCodes => _missing;
    }

    /// <summary>The workbook as ICASA sheets, read on demand.</summary>
    public sealed class IcasaWorkbook
    {
        private readonly XlsxReader _xlsx;
        private readonly Dictionary<string, IcasaSheet> _read = new(StringComparer.OrdinalIgnoreCase);

        public IcasaWorkbook(string path)
        {
            Path = path;
            _xlsx = new XlsxReader(path);
        }

        public string Path { get; }
        public IReadOnlyList<string> SheetNames => _xlsx.SheetNames;
        public IEnumerable<IcasaSheet> ReadSheets => _read.Values;

        /// <summary>A sheet's cells as they are, row by row — for the sheets that are not laid out as ICASA data (Codes).</summary>
        public SortedDictionary<int, Dictionary<string, Cell>> Raw(string name)
        {
            var real = _xlsx.SheetNames.FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
            return real == null ? new SortedDictionary<int, Dictionary<string, Cell>>() : _xlsx.Read(real);
        }

        /// <summary>A sheet by its exact name (any case), or null.</summary>
        public IcasaSheet Sheet(string name)
        {
            var real = _xlsx.SheetNames.FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
            if (real == null) return null;
            if (!_read.TryGetValue(real, out var sheet)) _read[real] = sheet = new IcasaSheet(real, _xlsx.Read(real));
            return sheet;
        }
    }
}
