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
    /// <summary>One treatment's stages, in days after sowing, simulated and observed.</summary>
    public sealed class PhenologyRow
    {
        public string Treatment { get; init; } = "";
        public Dictionary<string, double> Simulated { get; } = new();
        public Dictionary<string, double> Observed { get; } = new();

        /// <summary>A stage's cell: the simulated days, and the observed beside them with the gap, when observed.</summary>
        public string this[string stage]
        {
            get
            {
                if (!Simulated.TryGetValue(stage, out var s) || double.IsNaN(s))
                    return Observed.TryGetValue(stage, out var only) && !double.IsNaN(only) ? $"— (obs. {only:0})" : "";
                if (!Observed.TryGetValue(stage, out var o) || double.IsNaN(o)) return $"{s:0}";
                var gap = s - o;
                return $"{s:0}  (obs. {o:0}, {(gap >= 0 ? "+" : "−")}{Math.Abs(gap):0})";
            }
        }
    }

    /// <summary>
    /// A run's phenology at a glance: its treatments down, its stages across, in days after sowing — the observed beside
    /// the simulated when the summary is compared with observations — and the same as a frieze, one line per treatment
    /// from sowing to its last stage, a mark per stage.
    /// </summary>
    public sealed class PhenologyView : DockPanel
    {
        private static readonly Brush Faint = new SolidColorBrush(Color.FromRgb(0x6B, 0x6B, 0x76));
        private static readonly Color[] Palette =
        {
            Color.FromRgb(0x16, 0xA3, 0x4A), Color.FromRgb(0x25, 0x63, 0xEB), Color.FromRgb(0x93, 0x33, 0xEA), Color.FromRgb(0xD9, 0x77, 0x06),
            Color.FromRgb(0xDC, 0x26, 0x26), Color.FromRgb(0x08, 0x91, 0xB2), Color.FromRgb(0xDB, 0x27, 0x77), Color.FromRgb(0x65, 0xA3, 0x0D),
            Color.FromRgb(0x47, 0x55, 0x69), Color.FromRgb(0xB4, 0x53, 0x09), Color.FromRgb(0x7C, 0x3A, 0xED), Color.FromRgb(0x0E, 0x74, 0x90),
        };

        /// <summary>A stage's name as a phenologist says it, from the summary's column name.</summary>
        public static string StageName(TableColumn column)
        {
            var name = column.Name;
            var z = Regex.Match(name, @"zadoks_(\d+)");
            if (z.Success) return "Z" + z.Groups[1].Value;
            return name switch
            {
                "emergence_date" => "emergence",
                "verna_sat_date" => "end of vernalisation",
                "flo_initi_date" => "floral initiation",
                "terminal_spikelet_date" => "terminal spikelet",
                "heading_date" => "heading",
                "anthesis_date" => "anthesis",
                "physiologic_mat_date" => "maturity",
                _ => name.Replace("_date", "").Replace('_', ' '),
            };
        }

        /// <summary>The stages of a summary: its date columns but the sowing and a harvest set by hand, in the crop's order.</summary>
        public static List<TableColumn> StagesOf(OutputTable summary)
        {
            var stages = summary.Columns.Where(c => c.IsDate && c.Index != summary.SowingColumn && !c.Name.Contains("harvest")).ToList();
            double Mean(TableColumn c)
            {
                var days = Enumerable.Range(0, summary.Rows.Count).Select(r => summary.DaysAfterSowing(r, c.Index)).Where(d => !double.IsNaN(d)).ToList();
                return days.Count == 0 ? double.MaxValue : days.Average();
            }
            return stages.Where(c => Mean(c) < double.MaxValue).OrderBy(Mean).ToList();
        }

        public PhenologyView(OutputTable summary, TableComparison comparison)
        {
            var stages = StagesOf(summary);
            var rows = new List<PhenologyRow>();
            var observed = comparison?.IsObservation == true ? comparison : null;
            var pairs = stages.ToDictionary(s => s, s => observed?.Pairs(s, null, true) ?? new List<(double X, double Value, double Compared)>());

            for (int r = 0; r < summary.Rows.Count; r++)
            {
                var row = new PhenologyRow { Treatment = summary.Cell(r, 0).Trim() };
                foreach (var stage in stages)
                {
                    row.Simulated[StageName(stage)] = summary.DaysAfterSowing(r, stage.Index);
                    // the pairs come in the summary's row order, keyed by the row's place
                    var pair = pairs[stage].FirstOrDefault(p => (int)p.X == r);
                    if (pairs[stage].Any(p => (int)p.X == r)) row.Observed[StageName(stage)] = pair.Compared;
                }
                rows.Add(row);
            }

            var head = new TextBlock
            {
                Text = $"{stages.Count} stages, in days after sowing, for {rows.Count} treatment(s)"
                       + (observed == null ? " — compare with observations to see them side by side." : " — the observed in brackets, with the difference."),
                Foreground = Faint, Margin = new Thickness(0, 4, 0, 6), TextWrapping = TextWrapping.Wrap,
            };
            SetDock(head, Dock.Top);
            Children.Add(head);

            // a line per treatment, legible however many: the frieze scrolls rather than squeezes them
            var frieze = new PhenologyFrieze(rows, stages.Select(StageName).ToList(), Palette) { Height = 34 + 16 * rows.Count };
            var scroller = new ScrollViewer { Content = frieze, MaxHeight = 340, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var friezeBox = new Border { BorderBrush = new SolidColorBrush(Color.FromRgb(0xE3, 0xE3, 0xE8)), BorderThickness = new Thickness(1), Child = scroller, Margin = new Thickness(0, 0, 0, 8) };
            SetDock(friezeBox, Dock.Top);
            Children.Add(friezeBox);

            var grid = new DataGrid
            {
                AutoGenerateColumns = false, IsReadOnly = true, HeadersVisibility = DataGridHeadersVisibility.Column, FontSize = 12,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, ItemsSource = rows, CanUserSortColumns = false,
                HorizontalGridLinesBrush = new SolidColorBrush(Color.FromRgb(0xE3, 0xE3, 0xE8)),
            };
            grid.Columns.Add(new DataGridTextColumn { Header = "Treatment", Binding = new Binding(nameof(PhenologyRow.Treatment)) });
            for (int s = 0; s < stages.Count; s++)
            {
                var name = StageName(stages[s]);
                grid.Columns.Add(new DataGridTextColumn
                {
                    Header = new TextBlock { Text = name, Foreground = new SolidColorBrush(Palette[s % Palette.Length]), FontWeight = FontWeights.SemiBold, ToolTip = stages[s].Name },
                    Binding = new Binding($"[{name}]"),
                });
            }
            Children.Add(grid);
        }
    }

    /// <summary>One line per treatment from sowing to its last stage, a coloured mark per stage, a ring for the observed.</summary>
    public sealed class PhenologyFrieze : FrameworkElement
    {
        private readonly List<PhenologyRow> _rows;
        private readonly List<string> _stages;
        private readonly Color[] _palette;
        private static readonly Typeface Face = new("Segoe UI");

        public PhenologyFrieze(List<PhenologyRow> rows, List<string> stages, Color[] palette)
        {
            _rows = rows;
            _stages = stages;
            _palette = palette;
            ClipToBounds = true;
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(RenderSize));
            if (_rows.Count == 0 || _stages.Count == 0) return;
            double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            const double left = 240, right = 20, top = 8, bottom = 22;
            var all = _rows.SelectMany(r => r.Simulated.Values.Concat(r.Observed.Values)).Where(v => !double.IsNaN(v)).ToList();
            double max = all.Count == 0 ? 1 : Math.Max(1, all.Max());
            double width = Math.Max(10, RenderSize.Width - left - right);
            double line = Math.Max(4, (RenderSize.Height - top - bottom) / _rows.Count);
            double X(double days) => left + days / max * width;
            var axis = new Pen(new SolidColorBrush(Color.FromRgb(0xC8, 0xC8, 0xD0)), 1);

            for (int i = 0; i < _rows.Count; i++)
            {
                double y = top + (i + 0.5) * line;
                var label = new FormattedText(_rows[i].Treatment, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 10, Brushes.DimGray, dip);
                label.MaxTextWidth = left - 10;
                label.MaxLineCount = 1;
                label.Trimming = TextTrimming.CharacterEllipsis;
                dc.DrawText(label, new Point(4, y - label.Height / 2));
                var last = _rows[i].Simulated.Values.Where(v => !double.IsNaN(v)).DefaultIfEmpty(0).Max();
                dc.DrawLine(axis, new Point(X(0), y), new Point(X(last), y));
                for (int s = 0; s < _stages.Count; s++)
                {
                    var colour = new SolidColorBrush(_palette[s % _palette.Length]);
                    if (_rows[i].Simulated.TryGetValue(_stages[s], out var d) && !double.IsNaN(d))
                        dc.DrawEllipse(colour, null, new Point(X(d), y), 3.2, 3.2);
                    if (_rows[i].Observed.TryGetValue(_stages[s], out var o) && !double.IsNaN(o))
                        dc.DrawEllipse(null, new Pen(colour, 1.3), new Point(X(o), y), 5.5, 5.5);
                }
            }

            // the days, every 20 or 50
            double step = max > 200 ? 50 : 20;
            for (double t = 0; t <= max; t += step)
            {
                var tick = new FormattedText(t.ToString("0"), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 10, Brushes.Gray, dip);
                dc.DrawText(tick, new Point(X(t) - tick.Width / 2, RenderSize.Height - bottom + 4));
            }
        }
    }
}
