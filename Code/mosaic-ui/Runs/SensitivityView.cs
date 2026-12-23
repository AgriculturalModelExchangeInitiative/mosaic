using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace Mosaic.Ui
{
    /// <summary>One parameter of a sensitivity run: its base value, and what the output does at the ends of its sweep.</summary>
    public sealed record SensitivityRow(string Parameter, double Base, double Low, double High, double AtLow, double AtBase, double AtHigh)
    {
        private static string F(double v) => double.IsNaN(v) ? "" : v.ToString("G4", CultureInfo.CurrentCulture);
        public double ChangeLow => AtBase == 0 || double.IsNaN(AtLow) ? double.NaN : 100 * (AtLow - AtBase) / Math.Abs(AtBase);
        public double ChangeHigh => AtBase == 0 || double.IsNaN(AtHigh) ? double.NaN : 100 * (AtHigh - AtBase) / Math.Abs(AtBase);
        public double Span => Math.Max(Math.Abs(double.IsNaN(ChangeLow) ? 0 : ChangeLow), Math.Abs(double.IsNaN(ChangeHigh) ? 0 : ChangeHigh));
        public string BaseText => F(Base);
        public string LowText => $"{F(Low)} → {F(AtLow)} ({F(ChangeLow)} %)";
        public string HighText => $"{F(High)} → {F(AtHigh)} ({F(ChangeHigh)} %)";
    }

    /// <summary>
    /// A sensitivity run read back from its summary: each simulation's parameters are in its run identifier
    /// (« …_Dse_72_AreaPL_30_… »), its treatment in its own column. For an output chosen, the response of each
    /// parameter — the others at their base — as a curve in % of its base value, and the tornado of the changes at the
    /// ends of the sweeps, averaged over the treatments.
    /// </summary>
    public sealed class SensitivityView : DockPanel
    {
        private static readonly Regex Assignment = new(@"(?<=_)([A-Za-z][A-Za-z0-9]*)_(-?\d+(?:[.,]\d+)?)(?=_)");

        private sealed record Simulation(string Treatment, Dictionary<string, double> Values, int Row);

        private readonly OutputTable _summary;
        private readonly List<Simulation> _simulations;
        private readonly List<string> _parameters;
        private readonly Dictionary<string, double> _base;
        private readonly ComboBox _output = new() { MinWidth = 320, Margin = new Thickness(6, 0, 0, 0) };
        private readonly LineChart _curves = new() { Height = 300 };
        private readonly TornadoChart _tornado = new() { Height = 180 };
        private readonly DataGrid _table = new()
        {
            AutoGenerateColumns = false, IsReadOnly = true, HeadersVisibility = DataGridHeadersVisibility.Column, FontSize = 12,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, CanUserSortColumns = false, MaxHeight = 200,
        };

        /// <summary>Whether a summary is a sensitivity run's: parameters in its identifiers, at least one taking two values.</summary>
        public static bool Applies(OutputTable summary) => Parse(summary).Parameters.Count > 0;

        private static (List<Simulation> Simulations, List<string> Parameters) Parse(OutputTable summary)
        {
            int treatmentColumn = summary.Columns.FindIndex(c => c.Code == "TRT_NAME");
            // a model's table no longer says the treatment: the platform's table « Run », beside it, does
            var treatments = treatmentColumn >= 0 ? null : TreatmentsBeside(summary);
            var simulations = new List<Simulation>();
            for (int r = 0; r < summary.Rows.Count; r++)
            {
                var id = summary.Cell(r, 0);
                var values = new Dictionary<string, double>(StringComparer.Ordinal);
                foreach (Match m in Assignment.Matches(id))
                    if (double.TryParse(m.Groups[2].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                        values[m.Groups[1].Value] = v;
                simulations.Add(new Simulation(treatmentColumn >= 0 ? summary.Cell(r, treatmentColumn).Trim()
                                               : treatments != null && treatments.TryGetValue(id, out var t) ? t : "", values, r));
            }

            // a parameter: named in every identifier, and given at least two values
            var parameters = simulations.SelectMany(s => s.Values.Keys).Distinct()
                .Where(p => simulations.All(s => s.Values.ContainsKey(p)) && simulations.Select(s => s.Values[p]).Distinct().Count() > 1)
                .ToList();
            return (simulations, parameters);
        }

        /// <summary>The treatment of each run, from the platform's table « Run » beside a table folder; null when there is none.</summary>
        private static Dictionary<string, string> TreatmentsBeside(OutputTable summary)
        {
            try
            {
                var folder = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(summary.Path.TrimEnd('\\', '/')) ?? "", "Run");
                if (!System.IO.Directory.Exists(folder)) return null;
                var run = OutputTable.ReadTableFolder(folder);
                int column = run.Columns.FindIndex(c => c.Code == "TRT_NAME");
                if (column < 0) return null;
                var treatments = new Dictionary<string, string>(StringComparer.Ordinal);
                for (int r = 0; r < run.Rows.Count; r++) treatments[run.Cell(r, 0)] = run.Cell(r, column).Trim();
                return treatments;
            }
            catch (Exception) { return null; }
        }

        public SensitivityView(OutputTable summary)
        {
            _summary = summary;
            (_simulations, _parameters) = Parse(summary);
            // the base: the value each parameter takes most often — every other parameter's sweep holds it there
            _base = _parameters.ToDictionary(p => p, p => _simulations.GroupBy(s => s.Values[p]).OrderByDescending(g => g.Count()).First().Key);

            var head = new StackPanel { Margin = new Thickness(0, 4, 0, 6) };
            head.Children.Add(new TextBlock
            {
                Text = $"{_parameters.Count} parameter(s) varied: {string.Join(", ", _parameters.Select(p => $"{p} (base {_base[p]:G4})"))} · "
                       + $"{_simulations.Select(s => s.Treatment).Distinct().Count()} treatment(s), {_simulations.Count} simulations.",
                Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap,
            });
            var choose = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            choose.Children.Add(new TextBlock { Text = "Output studied", VerticalAlignment = VerticalAlignment.Center });
            choose.Children.Add(_output);
            head.Children.Add(choose);
            SetDock(head, Dock.Top);
            Children.Add(head);

            var numeric = summary.Columns.Where(c => c.IsNumeric).ToList();
            _output.ItemsSource = numeric;
            _output.DisplayMemberPath = nameof(TableColumn.Label);
            // a yield first, a biomass then — what a sensitivity is usually about
            _output.SelectedItem = numeric.FirstOrDefault(c => c.Code is "GWAM" or "GYAM") ?? numeric.FirstOrDefault(c => c.Code == "CWAM") ?? numeric.FirstOrDefault();
            _output.SelectionChanged += (_, _) => Show();

            _table.Columns.Add(new DataGridTextColumn { Header = "Parameter", Binding = new Binding(nameof(SensitivityRow.Parameter)) });
            _table.Columns.Add(new DataGridTextColumn { Header = "Base", Binding = new Binding(nameof(SensitivityRow.BaseText)) });
            _table.Columns.Add(new DataGridTextColumn { Header = "At the bottom of the sweep → output", Binding = new Binding(nameof(SensitivityRow.LowText)) });
            _table.Columns.Add(new DataGridTextColumn { Header = "At the top of the sweep → output", Binding = new Binding(nameof(SensitivityRow.HighText)) });

            var body = new StackPanel();
            body.Children.Add(new TextBlock { Text = "Response curves (mean of the treatments)", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 2) });
            body.Children.Add(new Border { BorderBrush = Brushes.Gainsboro, BorderThickness = new Thickness(1), Child = _curves });
            body.Children.Add(new TextBlock { Text = "Tornado: change in the output at each parameter's bounds", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 2) });
            body.Children.Add(new Border { BorderBrush = Brushes.Gainsboro, BorderThickness = new Thickness(1), Child = _tornado });
            body.Children.Add(new Border { Child = _table, Margin = new Thickness(0, 8, 0, 0) });
            Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            Show();
        }

        /// <summary>The output averaged over the treatments, for the simulations that set a parameter to a value, the others at base.</summary>
        private double Mean(int column, string parameter, double value)
        {
            var values = _simulations
                .Where(s => s.Values[parameter] == value && _parameters.Where(p => p != parameter).All(p => s.Values[p] == _base[p]))
                .GroupBy(s => s.Treatment)
                .Select(g => g.Select(s => OutputTable.Number(_summary.Cell(s.Row, column))).Where(v => !double.IsNaN(v)).DefaultIfEmpty(double.NaN).Average())
                .Where(v => !double.IsNaN(v))
                .ToList();
            return values.Count == 0 ? double.NaN : values.Average();
        }

        private void Show()
        {
            if (_output.SelectedItem is not TableColumn output) return;
            var series = new List<ChartSeries>();
            var rows = new List<SensitivityRow>();
            for (int i = 0; i < _parameters.Count; i++)
            {
                var p = _parameters[i];
                var sweep = _simulations.Where(s => _parameters.Where(o => o != p).All(o => s.Values[o] == _base[o])).Select(s => s.Values[p]).Distinct().OrderBy(v => v).ToList();
                var points = sweep.Select(v => (X: _base[p] == 0 ? v : 100 * v / _base[p], Y: Mean(output.Index, p, v))).Where(q => !double.IsNaN(q.Y)).ToList();
                series.Add(new ChartSeries(p, output.Unit, points) { Colour = i });
                series.Add(new ChartSeries("", output.Unit, points) { Colour = i, Style = ChartStyle.Points });
                rows.Add(new SensitivityRow(p, _base[p], sweep.First(), sweep.Last(), Mean(output.Index, p, sweep.First()), Mean(output.Index, p, _base[p]), Mean(output.Index, p, sweep.Last())));
            }

            _curves.XLabel = "% of the base value";
            _curves.Show(series, false);
            var ordered = rows.OrderByDescending(r => r.Span).ToList();
            _tornado.Show(ordered);
            _table.ItemsSource = ordered;
        }
    }

    /// <summary>The tornado: a bar per parameter, from the change at the bottom of its sweep to the change at its top, around zero.</summary>
    public sealed class TornadoChart : FrameworkElement
    {
        private IReadOnlyList<SensitivityRow> _rows = Array.Empty<SensitivityRow>();
        private static readonly Typeface Face = new("Segoe UI");
        private static readonly Brush Low = new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB));
        private static readonly Brush High = new SolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26));

        public void Show(IReadOnlyList<SensitivityRow> rows)
        {
            _rows = rows;
            Height = Math.Max(80, 34 + 26 * rows.Count);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(RenderSize));
            if (_rows.Count == 0) return;
            double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            const double left = 140, right = 70, top = 8, bottom = 22;
            double width = Math.Max(10, RenderSize.Width - left - right);
            double extent = Math.Max(1e-9, _rows.Max(r => r.Span));
            double X(double change) => left + width / 2 + change / extent * width / 2;
            double line = (RenderSize.Height - top - bottom) / _rows.Count;

            dc.DrawLine(new Pen(Brushes.Gray, 1), new Point(X(0), top), new Point(X(0), RenderSize.Height - bottom));
            for (int i = 0; i < _rows.Count; i++)
            {
                var row = _rows[i];
                double y = top + i * line + line * 0.2, h = line * 0.6;
                var name = new FormattedText(row.Parameter, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 11, Brushes.DimGray, dip);
                dc.DrawText(name, new Point(left - 8 - name.Width, y + h / 2 - name.Height / 2));
                foreach (var (change, brush) in new[] { (row.ChangeLow, Low), (row.ChangeHigh, High) })
                {
                    if (double.IsNaN(change)) continue;
                    double a = X(0), b = X(change);
                    dc.DrawRectangle(brush, null, new Rect(Math.Min(a, b), y, Math.Abs(b - a), h));
                    var label = $"{change:+0.#;−0.#;0} %";
                    var text = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 10, Brushes.DimGray, dip);
                    double tx = change >= 0 ? b + 4 : b - 4 - text.Width;
                    // a bar that reaches an edge: its figure inside it, in white, rather than over the parameter's name
                    if (tx < left + 2 || tx + text.Width > RenderSize.Width - 2)
                    {
                        text = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 10, Brushes.White, dip);
                        tx = change >= 0 ? b - 4 - text.Width : b + 4;
                    }
                    dc.DrawText(text, new Point(tx, y + h / 2 - text.Height / 2));
                }
            }

            var legend = new FormattedText("blue: bottom of the sweep · red: top", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 10, Brushes.Gray, dip);
            dc.DrawText(legend, new Point(left, RenderSize.Height - bottom + 5));
        }
    }
}
