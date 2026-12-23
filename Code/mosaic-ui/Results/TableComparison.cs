using System;
using System.Collections.Generic;
using System.Linq;

namespace Mosaic.Ui
{
    /// <summary>How far one column is from its counterpart, over the rows both files have.</summary>
    public sealed record ComparisonStats(
        string Variable, string Unit, int N, double Mean, double MeanCompared,
        double Rmse, double RelativeRmse, double Bias, double R2, double Efficiency, double MaxGap)
    {
        public string Shown(double value) => double.IsNaN(value) ? "" : value.ToString("G4", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>A stage's date, compared in days after sowing.</summary>
        public bool IsStage { get; init; }

        public string RmseText => Shown(Rmse);
        public string RelativeRmseText => Shown(RelativeRmse);
        public string BiasText => Shown(Bias);
        public string R2Text => Shown(R2);
        public string EfficiencyText => Shown(Efficiency);
        public string MaxGapText => Shown(MaxGap);
        public string MeanText => Shown(Mean);
        public string MeanComparedText => Shown(MeanCompared);
        public bool Differs => N > 0 && MaxGap > 0;
    }

    /// <summary>
    /// One output file against another — a run against the reference, a run against observations: the
    /// same reading, because an observation file is written as a page is, long name, unit, ICASA code.
    ///
    /// <para><b>Columns are paired by code</b>, and among columns sharing a code by their rank — a page
    /// writes <c>DMSF</c> seven times, once per stage — and by name when a file has no codes.</para>
    ///
    /// <para><b>Rows are paired by what they are about</b>: the date (with the hour, the layer) on a
    /// daily page, the run's identifier on the summary. An observation file covering every treatment is
    /// narrowed to the one compared, by its identifier column.</para>
    ///
    /// <para><b>The file open is the simulation, the other the comparison</b>: the bias is the first
    /// minus the second, the efficiency is Nash–Sutcliffe's against the second.</para>
    /// </summary>
    public sealed class TableComparison
    {
        private static readonly string[] IdCodes = { "ID", "RUID" };
        private static readonly string[] IdNames = { "run_id" };

        private readonly Dictionary<TableColumn, TableColumn> _pairs = new();

        public TableComparison(OutputTable table, OutputTable compared)
        {
            Table = table;
            Compared = compared;

            var theirs = Ranked(compared);
            foreach (var pair in Ranked(table))
                if (theirs.TryGetValue(pair.Key, out var match)) _pairs[pair.Value] = match;

            // a quantity the two files code differently but name the same (tiller_number: TNOAD observed, SnoAD written
            // by the model): paired by its name, when the name is unique on both sides and neither column is paired yet
            var paired = _pairs.Values.ToHashSet();
            var free = compared.Columns.Where(c => !paired.Contains(c) && c.Name.Length > 0)
                .GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() == 1)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            foreach (var same in table.Columns.Where(c => !_pairs.ContainsKey(c) && c.Name.Length > 0)
                         .GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() == 1))
                if (free.TryGetValue(same.Key, out var named)) _pairs[same.First()] = named;

            TreatmentId = IdOf(table);
        }

        public OutputTable Table { get; }
        public OutputTable Compared { get; }

        /// <summary>The treatment the open file is about: its identifier column, else its file name.</summary>
        public string TreatmentId { get; }

        public bool IsObservation =>
            Mosaic.Project.ObservationKind.Of(Compared.Path) != null;

        public TableColumn Match(TableColumn column) => _pairs.TryGetValue(column, out var match) ? match : null;

        public int Matched => _pairs.Count;

        /// <summary>The compared column's points, on the rows of the compared file that are about the same treatment.</summary>
        public List<(double X, double Y)> ComparedPoints(TableColumn column, string layer, bool daily)
        {
            var match = Match(column);
            if (match == null) return new List<(double X, double Y)>();
            return Compared.HasDates
                ? Compared.Points(match.Index, layer, daily, SameTreatment())
                : Keyed(Compared, match.Index, SameTreatment()).Select((p, i) => ((double)i, p.Value)).ToList();
        }

        /// <summary>The pairs (open file, compared file) of a column, over the rows both have.</summary>
        public List<(double X, double Value, double Compared)> Pairs(TableColumn column, string layer, bool daily)
        {
            var match = Match(column);
            var pairs = new List<(double X, double Value, double Compared)>();
            if (match == null) return pairs;

            if (Table.HasDates && Compared.HasDates)
            {
                var theirs = new Dictionary<double, double>();
                foreach (var (x, y) in Compared.Points(match.Index, layer, daily, SameTreatment()))
                    theirs.TryAdd(Math.Round(x, 6), y);

                foreach (var (x, y) in Table.Points(column.Index, layer, daily))
                    if (theirs.TryGetValue(Math.Round(x, 6), out var other) && !double.IsNaN(y) && !double.IsNaN(other))
                        pairs.Add((x, y, other));
                return pairs;
            }

            // a table without dates — the summary: one row per run, paired by the run's identifier. A stage's date is
            // counted in days after sowing, each file from its own sowing — or, when the compared file has none, from
            // the open file's, the same treatment's
            var ownRows = Rows(Table).GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.First().Row);
            var compared = new Dictionary<string, double>();
            var comparedSowing = new Dictionary<string, DateTime?>();
            foreach (var (key, row) in Rows(Compared))
            {
                if (compared.ContainsKey(key)) continue;
                comparedSowing[key] = Compared.SowingOf(row);
                double value;
                if (column.IsDate && match.IsDate)
                {
                    var sowing = Compared.SowingOf(row) ?? (ownRows.TryGetValue(key, out var own) ? Table.SowingOf(own) : null);
                    value = Compared.DaysAfterSowing(row, match.Index, sowing);
                }
                else value = OutputTable.Number(Compared.Cell(row, match.Index));
                compared[key] = value;
            }

            int i = 0;
            foreach (var (key, row) in Rows(Table))
            {
                // the open file without a sowing date (a summary format that leaves it out): the compared file's, the same treatment's
                var value = column.IsDate
                    ? Table.DaysAfterSowing(row, column.Index, Table.SowingOf(row) ?? (comparedSowing.TryGetValue(key, out var s) ? s : null))
                    : OutputTable.Number(Table.Cell(row, column.Index));
                if (compared.TryGetValue(key, out var other) && !double.IsNaN(value) && !double.IsNaN(other))
                    pairs.Add((i, value, other));
                i++;
            }

            return pairs;
        }

        /// <summary>Every column both files have, with how far apart they are.</summary>
        public List<ComparisonStats> All(string layer, bool daily) =>
            // the layer's own depths (top, base) are where the row is, not a quantity
            Table.Columns.Where(c => (c.IsNumeric || Stage(c)) && Match(c) != null && c.Index != Table.LayerColumn
                                     && !(Table.LayerColumn >= 0 && c.Code is "SATL" or "SABL"))
                .Select(c => Stats(c, layer, daily))
                .ToList();

        /// <summary>
        /// A stage's date both files give, on a table without dates (the summary), the sowing known: compared in days
        /// after sowing. The sowing itself is not a stage.
        /// </summary>
        private bool Stage(TableColumn column) =>
            column.IsDate && !Table.HasDates && Match(column)?.IsDate == true && column.Index != Table.SowingColumn
            && (Table.SowingColumn >= 0 || Compared.SowingColumn >= 0);

        /// <summary>
        /// The compared file's columns that pair with none of the open file's — a code the model does not write, a name
        /// misspelled — and the ones it pairs whose cells are all empty or « na ». Said, since they are silently left out.
        /// </summary>
        public (List<TableColumn> Unpaired, List<TableColumn> Empty) Leftovers()
        {
            var paired = _pairs.Values.ToHashSet();
            var id = IdColumn(Compared);
            var unpaired = Compared.Columns.Where(c => !paired.Contains(c) && c.Index != id && c.Index != Compared.SowingColumn
                                                       && !(c.Index == 0 && Compared.HasDates) && c.Label.Length > 0).ToList();
            var empty = paired.Where(c => Compared.Rows.All(r =>
                {
                    var cell = c.Index < r.Length ? r[c.Index].Trim() : "";
                    return cell.Length == 0 || cell.Equals("na", StringComparison.OrdinalIgnoreCase);
                }))
                .OrderBy(c => c.Index).ToList();
            return (unpaired, empty);
        }

        public ComparisonStats Stats(TableColumn column, string layer, bool daily)
        {
            bool stage = Stage(column);
            return Of(column.Label, stage ? "days after sowing" : column.Unit, Pairs(column, layer, daily), stage);
        }

        /// <summary>
        /// Every treatment's pairs put together, column by column — the statistic a calibration is judged on: one RMSE
        /// over all the treatments' observations, not an RMSE per treatment.
        /// </summary>
        public static List<ComparisonStats> Pooled(IReadOnlyList<TableComparison> comparisons, string layer, bool daily)
        {
            var pooled = new Dictionary<string, (string Unit, bool Stage, List<(double X, double Value, double Compared)> Pairs)>(StringComparer.Ordinal);
            var order = new List<string>();
            foreach (var comparison in comparisons)
                foreach (var column in comparison.Table.Columns.Where(c => (c.IsNumeric || comparison.Stage(c)) && comparison.Match(c) != null
                                                                           && c.Index != comparison.Table.LayerColumn))
                {
                    bool stage = comparison.Stage(column);
                    if (!pooled.TryGetValue(column.Label, out var entry))
                    {
                        pooled[column.Label] = entry = (stage ? "days after sowing" : column.Unit, stage, new());
                        order.Add(column.Label);
                    }
                    entry.Pairs.AddRange(comparison.Pairs(column, layer, daily));
                }

            return order.Select(label => Of(label, pooled[label].Unit, pooled[label].Pairs, pooled[label].Stage)).ToList();
        }

        private static ComparisonStats Of(string label, string unit, List<(double X, double Value, double Compared)> pairs, bool stage)
        {
            int n = pairs.Count;
            if (n == 0) return new ComparisonStats(label, unit, 0, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN) { IsStage = stage };

            double mean = pairs.Average(p => p.Value), meanCompared = pairs.Average(p => p.Compared);
            double squares = pairs.Sum(p => (p.Value - p.Compared) * (p.Value - p.Compared));
            double rmse = Math.Sqrt(squares / n);
            double bias = mean - meanCompared;
            double spread = pairs.Sum(p => (p.Compared - meanCompared) * (p.Compared - meanCompared));
            double spreadOwn = pairs.Sum(p => (p.Value - mean) * (p.Value - mean));
            double cross = pairs.Sum(p => (p.Value - mean) * (p.Compared - meanCompared));
            double r2 = spread > 0 && spreadOwn > 0 ? cross * cross / (spread * spreadOwn) : double.NaN;
            double efficiency = spread > 0 ? 1 - squares / spread : double.NaN;
            double relative = Math.Abs(meanCompared) > 1e-12 ? 100 * rmse / Math.Abs(meanCompared) : double.NaN;
            double gap = pairs.Max(p => Math.Abs(p.Value - p.Compared));

            return new ComparisonStats(label, unit, n, mean, meanCompared, rmse, relative, bias, r2, efficiency, gap) { IsStage = stage };
        }

        // ------------------------------------------------------------------ pairing

        /// <summary>Columns by (code, rank among that code) — or by name where there is no code.</summary>
        private static Dictionary<(string, int), TableColumn> Ranked(OutputTable table)
        {
            var ranked = new Dictionary<(string, int), TableColumn>();
            var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var column in table.Columns)
            {
                var key = column.Code.Length > 0 && column.Code != "°" ? "code:" + column.Code
                    : column.Name.Length > 0 ? "name:" + column.Name
                    : "place:" + column.Index;
                seen.TryGetValue(key, out var rank);
                seen[key] = rank + 1;
                ranked.TryAdd((key.ToUpperInvariant(), rank), column);
            }

            return ranked;
        }

        private static int IdColumn(OutputTable table) =>
            table.Columns.FindIndex(c => IdCodes.Contains(c.Code, StringComparer.OrdinalIgnoreCase)
                                         || IdNames.Contains(c.Name, StringComparer.OrdinalIgnoreCase));

        private static string IdOf(OutputTable table)
        {
            int column = IdColumn(table);
            if (column >= 0 && table.Rows.Count > 0 && table.Cell(0, column).Trim().Length > 0) return table.Cell(0, column).Trim();
            return System.IO.Path.GetFileNameWithoutExtension(table.Path);
        }

        /// <summary>The compared file's rows about the open file's treatment — all of them when it says no treatment.</summary>
        private Func<int, bool> SameTreatment()
        {
            int column = IdColumn(Compared);
            if (column < 0 || !Table.HasDates || string.IsNullOrEmpty(TreatmentId)) return null;
            return row => string.Equals(Compared.Cell(row, column).Trim(), TreatmentId, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The rows of a table without dates, by their first cell — the run's identifier on the summary.</summary>
        private static IEnumerable<(string Key, int Row)> Rows(OutputTable table)
        {
            for (int r = 0; r < table.Rows.Count; r++) yield return (table.Cell(r, 0).Trim(), r);
        }

        /// <summary>The rows of a table without dates, by their first cell — the run's identifier on the summary.</summary>
        private static IEnumerable<(string Key, double Value)> Keyed(OutputTable table, int column, Func<int, bool> keep)
        {
            for (int r = 0; r < table.Rows.Count; r++)
                if (keep == null || keep(r))
                    yield return (table.Cell(r, 0).Trim(), OutputTable.Number(table.Cell(r, column)));
        }
    }
}
