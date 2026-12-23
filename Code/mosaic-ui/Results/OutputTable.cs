using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Mosaic.Project;

namespace Mosaic.Ui
{
    /// <summary>A column of an output file: its long name, its unit, its short code, where it sits.</summary>
    public sealed class TableColumn
    {
        public int Index { get; init; }
        public string Name { get; init; } = "";
        public string Unit { get; init; } = "";
        public string Code { get; init; } = "";
        public bool IsNumeric { get; set; }

        /// <summary>Added by <see cref="OutputTable.ExpandLists"/> — not in the file: the charts offer it, the table view hides it.</summary>
        public bool FromList => ListOf >= 0;

        /// <summary>For a column added by <see cref="OutputTable.ExpandLists"/>: the list column it comes from; -1 otherwise.</summary>
        public int ListOf { get; init; } = -1;

        /// <summary>The list's head — its sum, or the mean of an hourly list — the one row shown while the list is folded.</summary>
        public bool IsListHead { get; init; }

        /// <summary>Where it sits among the variables to tick: an expanded column just under the list it comes from.</summary>
        public int Place => FromList ? ListOf : Index;

        /// <summary>A column of dates — a stage's date on the summary: compared in days after sowing.</summary>
        public bool IsDate { get; set; }

        /// <summary>What a reader calls it: the long name, else the code, else its place.</summary>
        public string Label => Name.Length > 0 ? Name : Code.Length > 0 ? Code : $"column {Index + 1}";

        public string Detail => string.Join(" · ", new[] { Unit, Code }.Where(s => s.Length > 0 && s != Name));

        public override string ToString() => Label;
    }

    /// <summary>
    /// An output file read for a screen: the model's pages, the plan, the components' table.
    ///
    /// <para><b>The model's pages have three heading rows</b> — the long name, the unit, the code — and
    /// write a decimal comma, <c>na</c> for nothing, and a trailing tab. The heading rows can be shorter
    /// than the data: a layered value such as the soil temperature names its first cell only.</para>
    ///
    /// <para><b>Two shapes beyond one row a step.</b> An hourly canopy file has 24 rows per date, told by
    /// its <c>hours</c> column; a layered file has one row per date and layer, told by its extension, and
    /// its second column says which layer.</para>
    /// </summary>
    public sealed class OutputTable
    {
        /// <summary>The kinds of tables an observation file is compared with, in words.</summary>
        public static readonly IReadOnlyDictionary<string, string> Kinds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [ObservationKind.Summary] = "Summary, one line per treatment",
            [ObservationKind.Canopy] = "Crop, step by step",
            [ObservationKind.CanopyLayers] = "Leaf layers",
            [ObservationKind.SoilLayers] = "Soil layers",
            [ObservationKind.RootLayers] = "Root layers",
        };

        public string Path { get; private init; } = "";
        public List<TableColumn> Columns { get; } = new();
        public List<string[]> Rows { get; } = new();

        /// <summary>The first column is a date, yyyy-mm-dd.</summary>
        public bool HasDates { get; private set; }

        /// <summary>The column of the hour within the step; -1 for a file with one row a step.</summary>
        public int HourColumn { get; private set; } = -1;

        /// <summary>The column that says which layer a row is about; -1 for a file that is not layered.</summary>
        public int LayerColumn { get; private set; } = -1;

        /// <summary>The column of the sowing date, from which a stage's date counts in steps; -1 when there is none.</summary>
        public int SowingColumn { get; private set; } = -1;

        /// <summary>What the reading had to make of the file — an ANSI encoding, dates written day/month — to be said.</summary>
        public List<string> Notes { get; } = new();

        /// <summary>Files this screen reads as a table rather than as text.</summary>
        public static bool IsTable(string path)
        {
            if (Directory.Exists(path)) return Parts(path).Any();
            var extension = System.IO.Path.GetExtension(path);
            return extension.Equals(".csv", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(Mosaic.Outputs.Declared.TableFile.Extension, StringComparison.OrdinalIgnoreCase)
                   || ObservationKind.Of(path) != null;
        }

        /// <summary>
        /// What kind of table a file is (<see cref="ObservationKind"/>): what an observation file is paired with. An observation
        /// file is told by its name, a declared table by its shape (dates, layers, hours). An hourly table is
        /// <c>hourly</c>, which no observation file pairs with.
        /// </summary>
        public static string Kind(string path)
        {
            bool folder = Directory.Exists(path);
            if (!folder && !System.IO.Path.GetExtension(path).Equals(Mosaic.Outputs.Declared.TableFile.Extension, StringComparison.OrdinalIgnoreCase))
                return ObservationKind.Of(path) ?? System.IO.Path.GetExtension(path);
            var first = folder ? Parts(path).FirstOrDefault() : path;
            if (first == null) return "";
            IReadOnlyList<Mosaic.Outputs.Declared.FileColumn> columns;
            try { columns = Mosaic.Outputs.Declared.TableFile.ColumnsOf(first); }
            catch (Exception) { return ""; }
            if (columns.All(c => c.Name != "date")) return ObservationKind.Summary;
            if (columns.Any(c => c.Name == "layer_top_cm")) return ObservationKind.SoilLayers;
            if (columns.Any(c => c.Name == "hour")) return "hourly";
            var keyed = columns.SkipWhile(c => c.Name is "run" or "date").FirstOrDefault();
            return keyed != null && IsKey(keyed) ? ObservationKind.CanopyLayers : ObservationKind.Canopy;
        }

        /// <summary>What a file is, in words: an observation file by its kind, a declared table by its folder's name.</summary>
        public static string Title(string path)
        {
            if (Directory.Exists(path)) return System.IO.Path.GetFileName(path.TrimEnd('\\', '/')) + ", every run";
            var extension = System.IO.Path.GetExtension(path);
            if (extension.Equals(Mosaic.Outputs.Declared.TableFile.Extension, StringComparison.OrdinalIgnoreCase))
                return System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(path)) ?? extension;
            return ObservationKind.Of(path) is { } kind ? "Observed — " + Kinds[kind].ToLowerInvariant() : extension;
        }

        // the files of one declared table, one per run
        private static IEnumerable<string> Parts(string folder)
        {
            try { return Directory.GetFiles(folder, "*" + Mosaic.Outputs.Declared.TableFile.Extension).OrderBy(f => f, StringComparer.Ordinal); }
            catch (Exception) { return Enumerable.Empty<string>(); }
        }

        public static OutputTable Read(string path)
        {
            if (Directory.Exists(path)) return ReadTableFolder(path);
            if (System.IO.Path.GetExtension(path).Equals(Mosaic.Outputs.Declared.TableFile.Extension, StringComparison.OrdinalIgnoreCase))
                return ReadTables(path, new[] { path });
            // the observation files carry notes: lines of « # », « last », « comment » are not rows
            // Excel saves « Text (Tab delimited) » in the machine's ANSI page, not in UTF-8: read as such
            var bytes = File.ReadAllBytes(path);
            string text;
            var notes = new List<string>();
            try { text = new System.Text.UTF8Encoding(false, true).GetString(bytes); }
            catch (System.Text.DecoderFallbackException)
            {
                text = System.Text.Encoding.Latin1.GetString(bytes);
                notes.Add("read as an ANSI file (Windows)");
            }

            var lines = text.Split('\n').Select(l => l.TrimEnd('\r'))
                .Where(l => l.Length > 0)
                .Where(l => !l.StartsWith("#") && !l.StartsWith("last", StringComparison.OrdinalIgnoreCase)
                            && !l.StartsWith("comment", StringComparison.OrdinalIgnoreCase))
                .ToList();
            var table = new OutputTable { Path = path };
            table.Notes.AddRange(notes);
            if (lines.Count == 0) return table;

            char separator = lines[0].Contains('\t') ? '\t' : lines[0].Contains(';') ? ';' : ',';
            // an observation file's three heading rows: long name, unit, code
            var observed = ObservationKind.Of(path);
            int headings = observed != null ? Math.Min(3, lines.Count) : 1;

            var heads = lines.Take(headings).Select(l => Split(l, separator)).ToList();
            foreach (var line in lines.Skip(headings)) table.Rows.Add(Split(line, separator));

            int width = heads.Concat(table.Rows).Select(r => r.Length).DefaultIfEmpty(0).Max();
            for (int i = 0; i < width; i++)
                table.Columns.Add(new TableColumn
                {
                    Index = i,
                    Name = Cell(heads, 0, i),
                    Unit = headings == 3 ? Cell(heads, 1, i) : "",
                    Code = headings == 3 ? Cell(heads, 2, i) : "",
                });

            // a trailing separator makes an empty last column; nothing in it, nothing to show
            while (table.Columns.Count > 0
                   && table.Columns[^1].Label.StartsWith("column")
                   && table.Rows.All(r => r.Length <= table.Columns.Count - 1 || r[table.Columns.Count - 1].Length == 0))
                table.Columns.RemoveAt(table.Columns.Count - 1);

            foreach (var column in table.Columns)
            {
                column.IsNumeric = table.Numeric(column.Index);
                column.IsDate = !column.IsNumeric && table.Dated(column.Index);
            }

            table.HasDates = table.Rows.Count > 0 && Date(table.Rows[0].ElementAtOrDefault(0)) != null;
            table.SowingColumn = table.Columns.FindIndex(c => c.IsDate && (c.Code.Equals("PDATE", StringComparison.OrdinalIgnoreCase)
                || Regex(c.Name, "planting|sowing|semis")));

            int stepFirst = table.Columns.Where(c => c.IsDate || c.Index == 0 && table.HasDates)
                .Sum(c => table.Rows.Count(r => r.ElementAtOrDefault(c.Index) is { } cell && cell.Contains('/')));
            if (stepFirst > 0) table.Notes.Add($"{stepFirst} date(s) dd/mm/yyyy read day first");
            table.HourColumn = table.Columns.FindIndex(c =>
                c.Name.Equals("hours", StringComparison.OrdinalIgnoreCase) || c.Code.Equals("HOU", StringComparison.OrdinalIgnoreCase));
            table.LayerColumn = ObservationKind.IsLayered(observed) && table.Columns.Count > 1 ? 1 : -1;
            return table;
        }

        /// <summary>
        /// The tables the model declares, under <c>Tables/&lt;table&gt;/&lt;run&gt;.parquet</c>, read in the shape the screens
        /// already know: the date first (or, without dates, the run first: one row per treatment), then what says the
        /// layer or the hour, then the values; the run last when there are dates. A column's long name is its
        /// description, its code is its name in the file — the published codes, which the observation files use too.
        /// Several files of one table are read as one, one after the other: the summary of every treatment.
        /// </summary>
        public static OutputTable ReadTables(string path, IEnumerable<string> files)
        {
            var names = files.ToList();
            var parts = names.Select(Mosaic.Outputs.Declared.TableFile.Read).ToList();
            var table = new OutputTable { Path = path };
            if (parts.Count == 0) return table;

            var columns = parts[0].Columns;
            int Find(string name) => columns.ToList().FindIndex(c => c.Name == name);
            int run = Find("run"), date = Find("date");
            var keys = new List<int>();
            for (int c = 0; c < columns.Count; c++)
                if (c != run && c != date && IsKey(columns[c])) keys.Add(c);
                else if (c != run && c != date) break;
            var values = Enumerable.Range(0, columns.Count).Where(c => c != run && c != date && !keys.Contains(c)).ToList();
            var order = date >= 0
                ? new[] { date }.Concat(keys).Concat(values).Concat(run >= 0 ? new[] { run } : Array.Empty<int>()).ToList()
                : (run >= 0 ? new[] { run } : Array.Empty<int>()).Concat(keys).Concat(values).ToList();

            foreach (var (source, i) in order.Select((source, i) => (source, i)))
            {
                var column = columns[source];
                table.Columns.Add(new TableColumn
                {
                    Index = i,
                    Name = column.Description.Length > 0 && source != run && source != date ? column.Description : column.Name,
                    Unit = column.Unit,
                    Code = column.Name,
                    IsNumeric = column.Holds == typeof(double) && column.Name != "layer_bottom_cm",
                    IsDate = column.Holds == typeof(DateTime) && source != date,
                });
            }

            foreach (var (part, name) in parts.Zip(names))
            {
                if (!part.Columns.Select(c => c.Name).SequenceEqual(columns.Select(c => c.Name)))
                    throw new InvalidDataException($"{name} has not the columns of the other runs of its table");
                foreach (var row in part.Rows) table.Rows.Add(order.Select(source => Text(row[source])).ToArray());
            }

            table.HasDates = date >= 0;
            int Placed(Func<TableColumn, bool> what) => table.Columns.FindIndex(c => what(c));
            table.HourColumn = Placed(c => c.Code == "hour");
            table.LayerColumn = Placed(c => c.Code == "layer_top_cm" || keys.Count > 0 && c.Index == 1 && c.Code != "hour");
            table.SowingColumn = Placed(c => c.IsDate && (c.Code.Equals("PDATE", StringComparison.OrdinalIgnoreCase) || Regex(c.Name, "planting|sowing|semis")));
            return table;
        }

        /// <summary>A whole table: every run of <c>Tables/&lt;table&gt;</c>, one after the other.</summary>
        public static OutputTable ReadTableFolder(string folder) => ReadTables(folder, Parts(folder));

        /// <summary>
        /// One treatment's step-by-step tables put side by side, matched on the date: the crop, its stresses, the weather,
        /// the soil — what one page of the model used to hold. Tables by layer or by hour are not in it; a code already
        /// read from an earlier table is not read twice. Null when the treatment has no such table.
        /// </summary>
        public static OutputTable ReadDaily(string resultFolder, string treatment)
        {
            var tables = TablesFolder(resultFolder);
            if (!Directory.Exists(tables)) return null;
            OutputTable joined = null;
            foreach (var folder in Directory.GetDirectories(tables).OrderBy(DailyRank).ThenBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                var file = System.IO.Path.Combine(folder, treatment + Mosaic.Outputs.Declared.TableFile.Extension);
                if (!File.Exists(file)) continue;
                var table = Read(file);
                if (!table.HasDates || table.LayerColumn >= 0 || table.HourColumn >= 0) continue;
                if (joined == null) { joined = table; continue; }

                var added = table.Columns.Where(c => c.Index > 0 && c.Code != "run" && joined.Columns.All(j => j.Code != c.Code)).ToList();
                var byDate = new Dictionary<string, string[]>();
                foreach (var row in table.Rows) byDate[row[0]] = row;
                int width = joined.Columns.Count;
                foreach (var column in added)
                    joined.Columns.Add(new TableColumn { Index = joined.Columns.Count, Name = column.Name, Unit = column.Unit, Code = column.Code,
                                                         IsNumeric = column.IsNumeric, IsDate = column.IsDate });
                for (int r = 0; r < joined.Rows.Count; r++)
                {
                    var row = joined.Rows[r];
                    var other = byDate.TryGetValue(row[0], out var found) ? found : null;
                    joined.Rows[r] = row.Concat(added.Select(c => other != null && c.Index < other.Length ? other[c.Index] : "")).ToArray();
                }
            }
            return joined;
        }

        /// <summary>The treatments of a result folder that have step-by-step tables, by name.</summary>
        public static List<string> DailyTreatments(string resultFolder)
        {
            var tables = TablesFolder(resultFolder);
            if (!Directory.Exists(tables)) return new List<string>();
            return Directory.GetDirectories(tables)
                .SelectMany(f => Directory.GetFiles(f, "*" + Mosaic.Outputs.Declared.TableFile.Extension))
                .Select(System.IO.Path.GetFileNameWithoutExtension)
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The run summary of a result folder: the table with one row per treatment and no dates. Null without one.</summary>
        public static OutputTable ReadSummary(string resultFolder)
        {
            var tables = TablesFolder(resultFolder);
            if (!Directory.Exists(tables)) return null;
            foreach (var folder in Directory.GetDirectories(tables).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                var first = Directory.GetFiles(folder, "*" + Mosaic.Outputs.Declared.TableFile.Extension).OrderBy(f => f, StringComparer.Ordinal).FirstOrDefault();
                if (first == null) continue;
                if (Read(first).HasDates) continue;
                return ReadTableFolder(folder);
            }
            return null;
        }

        /// <summary>The folder of the tables of a result folder.</summary>
        public static string TablesFolder(string resultFolder) => System.IO.Path.Combine(resultFolder ?? "", Mosaic.Outputs.Declared.OutputTables.Folder);

        // the crop's own table first: its columns come first when the tables are put side by side
        private static int DailyRank(string folder) => System.IO.Path.GetFileName(folder).Contains("crop", StringComparison.OrdinalIgnoreCase) ? 0 : 1;

        // a column that says where a row is rather than what it holds: the soil layer's depths, the leaf layer, the hour
        private static bool IsKey(Mosaic.Outputs.Declared.FileColumn column) =>
            column.Name is "layer_top_cm" or "layer_bottom_cm" || column.Description.Length == 0 && column.Unit.Length == 0;

        // the values whole, as the model's pages wrote them: a point, dates yyyy-mm-dd
        private static string Text(object cell) => cell switch
        {
            null => "",
            double number => double.IsNaN(number) ? "" : number.ToString("R", CultureInfo.InvariantCulture),
            DateTime date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            _ => cell.ToString() ?? "",
        };

        public string Cell(int row, int column) =>
            column < Rows[row].Length ? Rows[row][column] : "";

        /// <summary>
        /// Each column of lists — a value per hour, per leaf, per layer, written <c>a|b|c</c> as the component tables write
        /// them — made numbers a chart can draw: a head column and, when it has <paramref name="elementsAtMost"/> elements
        /// or fewer, one column per element (« [1] », « [2] »…). The head is the mean of an hourly list (« mean »: 24
        /// values every step — a pressure or a temperature, which a sum would not mean) and the sum of the others (« Σ »:
        /// lengths, areas, amounts by leaf or by layer). The columns are added after the file's own; nothing else
        /// changes. For the charts: the table view shows the file as it is.
        /// </summary>
        public OutputTable ExpandLists(int elementsAtMost = 40)
        {
            int width = Columns.Count;
            var added = new List<(int Source, Func<double[], double> Of)>();
            for (int c = 0; c < width; c++)
            {
                int longest = 0;
                bool hourly = true;
                for (int r = 0; r < Rows.Count; r++)
                {
                    var cell = Cell(r, c);
                    if (string.IsNullOrEmpty(cell)) continue;
                    int length = cell.Split('|').Length;
                    longest = Math.Max(longest, length);
                    hourly &= length == 24;
                }
                if (longest < 2) continue;

                var name = Columns[c].Label;
                Columns.Add(new TableColumn { Index = Columns.Count, Name = name + (hourly ? " mean" : " Σ"), Unit = Columns[c].Unit,
                                              IsNumeric = true, ListOf = c, IsListHead = true });
                added.Add(hourly
                    ? (c, values => values.Where(v => !double.IsNaN(v)).DefaultIfEmpty(double.NaN).Average())
                    : (c, values => values.Length == 0 ? double.NaN : values.Where(v => !double.IsNaN(v)).Sum()));
                if (longest > elementsAtMost) continue;
                for (int i = 0; i < longest; i++)
                {
                    int at = i;
                    Columns.Add(new TableColumn { Index = Columns.Count, Name = $"{name} [{i + 1}]", Unit = Columns[c].Unit, IsNumeric = true, ListOf = c });
                    added.Add((c, values => at < values.Length ? values[at] : double.NaN));
                }
            }
            if (added.Count == 0) return this;

            for (int r = 0; r < Rows.Count; r++)
            {
                var row = new string[Columns.Count];
                for (int c = 0; c < width; c++) row[c] = Cell(r, c);
                var lists = new Dictionary<int, double[]>();
                for (int a = 0; a < added.Count; a++)
                {
                    int source = added[a].Source;
                    if (!lists.TryGetValue(source, out var values))
                    {
                        var cell = row[source];
                        lists[source] = values = string.IsNullOrEmpty(cell) ? Array.Empty<double>() : cell.Split('|').Select(Number).ToArray();
                    }
                    var value = added[a].Of(values);
                    row[width + a] = double.IsNaN(value) ? "" : value.ToString("R", CultureInfo.InvariantCulture);
                }
                Rows[r] = row;
            }
            return this;
        }

        /// <summary>
        /// A cell as a number: a decimal comma or point, thousands spaced (« 1 234,5 », as French Excel writes them);
        /// NaN for <c>na</c>, <c>NA</c>, blanks and text.
        /// </summary>
        public static double Number(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return double.NaN;
            var cleaned = text.Trim().Replace("\u00A0", "").Replace("\u202F", "").Replace(" ", "").Replace(',', '.');
            return double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                ? value
                : double.NaN;
        }

        /// <summary>
        /// The dates a file can hold: the model's yyyy-mm-dd, with or without a time, and what Excel writes on a French
        /// post — dd/mm/yyyy, day first. A date written month first is read as day first, as the post would.
        /// </summary>
        private static readonly string[] DateFormats =
        {
            "yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm:ss", "yyyy/MM/dd",
            "dd/MM/yyyy", "d/M/yyyy", "dd/MM/yyyy HH:mm:ss", "d/M/yyyy H:mm:ss", "dd/MM/yyyy HH:mm", "dd-MM-yyyy", "dd.MM.yyyy",
        };

        public static DateTime? Date(string text) =>
            DateTime.TryParseExact(text?.Trim(), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date
                : null;

        /// <summary>A stage's date in days after the row's sowing; NaN when either is missing.</summary>
        public double DaysAfterSowing(int row, int column, DateTime? sowing = null)
        {
            var date = Date(Cell(row, column));
            sowing ??= SowingColumn >= 0 ? Date(Cell(row, SowingColumn)) : null;
            return date is { } d && sowing is { } s ? (d - s).TotalDays : double.NaN;
        }

        /// <summary>The row's sowing date, when the file has one.</summary>
        public DateTime? SowingOf(int row) => SowingColumn >= 0 ? Date(Cell(row, SowingColumn)) : null;

        private static bool Regex(string text, string pattern) =>
            System.Text.RegularExpressions.Regex.IsMatch(text ?? "", pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>The layers the file is about, in their order of appearance.</summary>
        public List<string> Layers() =>
            LayerColumn < 0 ? new List<string>() : Rows.Select((_, r) => Cell(r, LayerColumn)).Distinct().ToList();

        /// <summary>
        /// A column as points, X being the date (as an OLE date, the hour added) or the row's place.
        /// <paramref name="layer"/> keeps only that layer's rows; <paramref name="daily"/> averages the
        /// hours of each date into one point; <paramref name="keep"/>, when given, says which rows count.
        /// </summary>
        public List<(double X, double Y)> Points(int column, string layer, bool daily, Func<int, bool> keep = null)
        {
            var points = new List<(double X, double Y)>();
            for (int r = 0; r < Rows.Count; r++)
            {
                if (keep != null && !keep(r)) continue;
                if (LayerColumn >= 0 && layer != null && Cell(r, LayerColumn) != layer) continue;

                double x = r;
                if (HasDates && Date(Cell(r, 0)) is { } date)
                {
                    x = date.ToOADate();
                    if (HourColumn >= 0 && !daily && Number(Cell(r, HourColumn)) is var hour && !double.IsNaN(hour)) x += hour / 24.0;
                }

                points.Add((x, Number(Cell(r, column))));
            }

            if (!daily || HourColumn < 0 || !HasDates) return points;

            return points
                .GroupBy(p => p.X)
                .Select(g =>
                {
                    var values = g.Select(p => p.Y).Where(y => !double.IsNaN(y)).ToList();
                    return (g.Key, values.Count == 0 ? double.NaN : values.Average());
                })
                .ToList();
        }

        /// <summary>A column most of whose filled cells are dates.</summary>
        private bool Dated(int column)
        {
            int dates = 0, others = 0;
            for (int r = 0; r < Rows.Count && dates + others < 400; r++)
            {
                var cell = Cell(r, column).Trim();
                if (cell.Length == 0 || cell.Equals("na", StringComparison.OrdinalIgnoreCase)) continue;
                if (Date(cell) != null) dates++;
                else others++;
            }

            return dates > 0 && dates >= others * 4;
        }

        private bool Numeric(int column)
        {
            int numbers = 0, texts = 0;
            for (int r = 0; r < Rows.Count && numbers + texts < 400; r++)
            {
                var cell = Cell(r, column).Trim();
                if (cell.Length == 0 || cell.Equals("na", StringComparison.OrdinalIgnoreCase)) continue;
                if (double.IsNaN(Number(cell))) texts++;
                else numbers++;
            }

            return numbers > 0 && numbers >= texts * 4;
        }

        private static string[] Split(string line, char separator) =>
            line.TrimStart('﻿').Split(separator);

        private static string Cell(List<string[]> rows, int row, int column) =>
            row < rows.Count && column < rows[row].Length ? rows[row][column].Trim() : "";
    }
}
