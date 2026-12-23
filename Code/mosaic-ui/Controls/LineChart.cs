using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Mosaic.Ui
{
    /// <summary>How a series is drawn: a line, a dashed line — a second file over the first — or points, as observations are.</summary>
    public enum ChartStyle { Line, Dashed, Points }

    /// <summary>A curve: what it is, its unit, its points — NaN is a gap.</summary>
    public sealed record ChartSeries(string Label, string Unit, IReadOnlyList<(double X, double Y)> Points)
    {
        public ChartStyle Style { get; init; } = ChartStyle.Line;

        /// <summary>The palette entry; series that share one share a colour — a variable and its comparison.</summary>
        public int? Colour { get; init; }
    }

    /// <summary>
    /// Curves against time, drawn by hand rather than by a charting library, as the order graph is.
    ///
    /// <para><b>One panel per unit.</b> A leaf area index and a biomass on one axis is a flat line and a
    /// curve; curves that share a unit share a panel, and the panels share the time axis.</para>
    ///
    /// <para><b>The mouse reads the values</b> at the date under it, in every panel at once.</para>
    /// </summary>
    public sealed class LineChart : FrameworkElement
    {
        private static readonly Color[] Palette =
        {
            Color.FromRgb(0x25, 0x63, 0xEB), Color.FromRgb(0xDC, 0x26, 0x26), Color.FromRgb(0x16, 0xA3, 0x4A),
            Color.FromRgb(0xD9, 0x77, 0x06), Color.FromRgb(0x93, 0x33, 0xEA), Color.FromRgb(0x08, 0x91, 0xB2),
            Color.FromRgb(0xDB, 0x27, 0x77), Color.FromRgb(0x65, 0xA3, 0x0D), Color.FromRgb(0x47, 0x55, 0x69),
            Color.FromRgb(0xB4, 0x53, 0x09),
        };

        private static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(0x3C, 0x3C, 0x46));
        private static readonly Brush Faint = new SolidColorBrush(Color.FromRgb(0x8A, 0x8A, 0x94));
        private static readonly Pen GridPen = Frozen(Color.FromRgb(0xEC, 0xEC, 0xF0));
        private static readonly Pen AxisPen = Frozen(Color.FromRgb(0xC8, 0xC8, 0xD0));
        private static readonly Pen CursorPen = Frozen(Color.FromArgb(0x90, 0x3C, 0x3C, 0x46));
        private static readonly Pen MarkerPen = Dashed(Color.FromArgb(0xA0, 0x8A, 0x8A, 0x94));

        private static Pen Dashed(Color colour)
        {
            var pen = new Pen(new SolidColorBrush(colour), 1) { DashStyle = new DashStyle(new double[] { 3, 3 }, 0) };
            pen.Freeze();
            return pen;
        }
        private static readonly Typeface Face = new("Segoe UI");
        // the chart's numbers and dates as the machine writes them (Windows' regional settings), like the model's outputs
        private static CultureInfo Display => CultureInfo.CurrentCulture;

        private const double Left = 70, Right = 18, Top = 8, Bottom = 26, Gap = 18, LegendLine = 18;

        private IReadOnlyList<ChartSeries> _series = Array.Empty<ChartSeries>();
        private Point? _mouse;

        public LineChart()
        {
            ClipToBounds = true;
            MouseMove += (_, e) => { _mouse = e.GetPosition(this); InvalidateVisual(); };
            MouseLeave += (_, _) => { _mouse = null; InvalidateVisual(); };

            // the figure out of the application: copied, as PNG or SVG, its series as CSV
            ContextMenu = new System.Windows.Controls.ContextMenu();
            ContextMenuOpening += (_, e) =>
            {
                var menu = ContextMenu;
                menu.Items.Clear();
                bool any = _series.Any(s => s.Points.Any(p => !double.IsNaN(p.Y)));
                void Add(string header, Action act)
                {
                    var item = new System.Windows.Controls.MenuItem { Header = header, IsEnabled = any };
                    item.Click += (_, _) =>
                    {
                        try { act(); }
                        catch (Exception ex)
                        {
                            MessageBox.Show(Window.GetWindow(this), ex.Message, "Export", MessageBoxButton.OK, MessageBoxImage.Error);
                        }
                    };
                    menu.Items.Add(item);
                }

                Add("Copy the image", () => ChartExport.CopyImage(Copy()));
                Add("Save the image (PNG 300 dpi)…", () =>
                {
                    if (Ask("Image PNG|*.png", ".png") is { } path) ChartExport.SavePng(Copy(), path);
                });
                Add("Save as SVG…", () =>
                {
                    if (Ask("SVG vector image|*.svg", ".svg") is { } path)
                        ChartExport.SaveText(path, ChartExport.Svg(Copy(), RenderSize));
                });
                menu.Items.Add(new System.Windows.Controls.Separator());
                Add("Export the series (CSV)…", () =>
                {
                    if (Ask("CSV table (Excel)|*.csv", ".csv") is { } path) ChartExport.SaveText(path, ChartExport.Csv(_series, XIsDate));
                });
                Add("Copy the series", () => Clipboard.SetText(ChartExport.Csv(_series, XIsDate, "\t")));
            };
        }

        /// <summary>
        /// The chart again, laid out at this one's size, without the mouse's readout: what is exported is the figure,
        /// not the moment.
        /// </summary>
        private LineChart Copy()
        {
            var copy = new LineChart { Empty = Empty, Markers = Markers, XLabel = XLabel };
            copy.Show(_series, XIsDate);
            var size = new Size(Math.Max(200, ActualWidth), Math.Max(150, ActualHeight));
            copy.Measure(size);
            copy.Arrange(new Rect(size));
            copy.UpdateLayout();
            return copy;
        }

        private string Ask(string filter, string extension)
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Filter = filter, DefaultExt = extension, AddExtension = true,
                FileName = string.Join("_", _series.Where(s => s.Label.Length > 0).Select(s => s.Label).Distinct().Take(3))
                                 .Split(System.IO.Path.GetInvalidFileNameChars()).Aggregate((a, b) => a + b) is { Length: > 0 } name ? name : "graph",
            };
            return dialog.ShowDialog(Window.GetWindow(this)) == true ? dialog.FileName : null;
        }

        /// <summary>The X values are OLE dates; otherwise they are a row's place.</summary>
        public bool XIsDate { get; set; }

        public string Empty { get; set; } = "Tick variables to draw them.";

        /// <summary>Vertical marks across the panels — the crop's stages — at their abscissa, with a short label.</summary>
        public IReadOnlyList<(double X, string Label)> Markers { get; set; } = Array.Empty<(double, string)>();

        /// <summary>What the abscissa is, under its ticks — « days after sowing », « °Cd since sowing » —; none for dates.</summary>
        public string XLabel { get; set; } = "";

        public void Show(IReadOnlyList<ChartSeries> series, bool xIsDate)
        {
            _series = series ?? Array.Empty<ChartSeries>();
            XIsDate = xIsDate;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            var size = RenderSize;
            dc.DrawRectangle(Brushes.White, null, new Rect(size));
            double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;

            var drawn = _series.Where(s => s.Points.Any(p => !double.IsNaN(p.Y))).ToList();
            if (drawn.Count == 0)
            {
                var text = Text(_series.Count == 0 ? Empty : "Nothing to draw: these columns are empty.", 13, Faint, dip);
                dc.DrawText(text, new Point((size.Width - text.Width) / 2, (size.Height - text.Height) / 2));
                return;
            }

            // ------------------------------------------------------------ the legend, wrapped
            double x = Left, y = Top;
            var colours = new Dictionary<ChartSeries, Pen>();
            for (int i = 0; i < drawn.Count; i++)
            {
                var pen = new Pen(new SolidColorBrush(Palette[(drawn[i].Colour ?? i) % Palette.Length]), 1.6);
                if (drawn[i].Style == ChartStyle.Dashed) pen.DashStyle = DashStyles.Dash;
                pen.Freeze();
                colours[drawn[i]] = pen;
                if (drawn[i].Label.Length == 0) continue;   // a companion series — a curve's points — says nothing of its own

                var label = Text(drawn[i].Label + (drawn[i].Unit.Length > 0 ? $" ({drawn[i].Unit})" : ""), 12, Ink, dip);
                if (x + 26 + label.Width > size.Width - Right && x > Left)
                {
                    x = Left;
                    y += LegendLine;
                }

                if (drawn[i].Style == ChartStyle.Points) dc.DrawEllipse(pen.Brush, null, new Point(x + 9, y + 9), 3, 3);
                else dc.DrawLine(pen, new Point(x, y + 9), new Point(x + 18, y + 9));
                dc.DrawText(label, new Point(x + 24, y + 1));
                x += 24 + label.Width + 20;
            }

            double plotTop = y + LegendLine + 8;

            // ------------------------------------------------------------ the panels, one per unit
            var panels = drawn.GroupBy(s => s.Unit).ToList();
            double xMin = drawn.SelectMany(s => s.Points).Where(p => !double.IsNaN(p.Y)).Min(p => p.X);
            double xMax = drawn.SelectMany(s => s.Points).Where(p => !double.IsNaN(p.Y)).Max(p => p.X);
            if (xMax <= xMin) xMax = xMin + 1;

            double width = Math.Max(10, size.Width - Left - Right);
            double height = Math.Max(10, (size.Height - plotTop - Bottom - (string.IsNullOrEmpty(XLabel) ? 0 : 14) - Gap * (panels.Count - 1)) / panels.Count);
            double ToX(double value) => Left + (value - xMin) / (xMax - xMin) * width;

            var xTicks = XIsDate ? DateTicks(xMin, xMax) : NumberTicks(xMin, xMax).Select(t => (t, Format(t))).ToList();
            double? cursorX = _mouse is { } m && m.X >= Left && m.X <= Left + width && m.Y >= plotTop ? xMin + (m.X - Left) / width * (xMax - xMin) : null;

            for (int p = 0; p < panels.Count; p++)
            {
                double top = plotTop + p * (height + Gap), bottom = top + height;
                var points = panels[p].SelectMany(s => s.Points).Where(q => !double.IsNaN(q.Y)).ToList();
                double yMin = points.Min(q => q.Y), yMax = points.Max(q => q.Y);
                if (yMax - yMin < 1e-12)
                {
                    yMin -= Math.Max(1, Math.Abs(yMin) * 0.1);
                    yMax += Math.Max(1, Math.Abs(yMax) * 0.1);
                }

                var yTicks = NumberTicks(yMin, yMax);
                yMin = Math.Min(yMin, yTicks.First());
                yMax = Math.Max(yMax, yTicks.Last());
                double ToY(double value) => bottom - (value - yMin) / (yMax - yMin) * height;

                foreach (var tick in yTicks)
                {
                    double ty = ToY(tick);
                    dc.DrawLine(GridPen, new Point(Left, ty), new Point(Left + width, ty));
                    var label = Text(Format(tick), 11, Faint, dip);
                    dc.DrawText(label, new Point(Left - 8 - label.Width, ty - label.Height / 2));
                }

                foreach (var (tick, _) in xTicks)
                    dc.DrawLine(GridPen, new Point(ToX(tick), top), new Point(ToX(tick), bottom));

                // the stages, across every panel, named in the first
                foreach (var (mx, name) in Markers)
                {
                    if (mx < xMin || mx > xMax) continue;
                    dc.DrawLine(MarkerPen, new Point(ToX(mx), top), new Point(ToX(mx), bottom));
                    if (p > 0 || string.IsNullOrEmpty(name)) continue;
                    var tag = Text(name, 10, Faint, dip);
                    dc.DrawText(tag, new Point(Math.Min(ToX(mx) + 3, Left + width - tag.Width), top + 1));
                }

                dc.DrawLine(AxisPen, new Point(Left, top), new Point(Left, bottom));
                dc.DrawLine(AxisPen, new Point(Left, bottom), new Point(Left + width, bottom));

                var unit = Text(panels[p].Key, 11, Faint, dip);
                dc.PushTransform(new RotateTransform(-90, 12, top + height / 2));
                dc.DrawText(unit, new Point(12 - unit.Width / 2, top + height / 2 - unit.Height / 2));
                dc.Pop();

                dc.PushClip(new RectangleGeometry(new Rect(Left, top - 1, width, height + 2)));
                foreach (var series in panels[p])
                {
                    if (series.Style != ChartStyle.Points)
                    {
                        dc.DrawGeometry(null, colours[series], Line(series.Points, ToX, ToY));
                        continue;
                    }

                    foreach (var (px, py) in series.Points)
                        if (!double.IsNaN(py)) dc.DrawEllipse(colours[series].Brush, null, new Point(ToX(px), ToY(py)), 3, 3);
                }
                dc.Pop();

                if (cursorX is { } cx)
                    Readout(dc, panels[p].ToList(), colours, cx, ToX, ToY, top, bottom, width, dip);

                if (p == panels.Count - 1)
                {
                    foreach (var (tick, text) in xTicks)
                    {
                        var label = Text(text, 11, Faint, dip);
                        dc.DrawText(label, new Point(ToX(tick) - label.Width / 2, bottom + 5));
                    }

                    if (!string.IsNullOrEmpty(XLabel))
                    {
                        var title = Text(XLabel, 11, Faint, dip);
                        dc.DrawText(title, new Point(Left + width - title.Width, bottom + 5 + title.Height));
                    }
                }
            }

            if (cursorX is { } at)
            {
                var label = Text(XIsDate ? DateTime.FromOADate(at).ToString("dd/MM/yyyy", Display) : Format(at), 11, Ink, dip);
                double lx = Math.Min(Math.Max(Left, ToX(at) - label.Width / 2), Left + width - label.Width);
                dc.DrawRectangle(Brushes.White, null, new Rect(lx - 3, plotTop - 16, label.Width + 6, 15));
                dc.DrawText(label, new Point(lx, plotTop - 16));
            }
        }

        /// <summary>The vertical line under the mouse, and each curve's value there.</summary>
        private static void Readout(DrawingContext dc, List<ChartSeries> series, Dictionary<ChartSeries, Pen> colours,
                                    double at, Func<double, double> toX, Func<double, double> toY,
                                    double top, double bottom, double width, double dip)
        {
            double cx = toX(at);
            dc.DrawLine(CursorPen, new Point(cx, top), new Point(cx, bottom));

            var lines = new List<(Pen Pen, FormattedText Text)>();
            foreach (var s in series.Where(s => s.Label.Length > 0))
            {
                var nearest = Nearest(s.Points, at);
                if (nearest is not { } point || double.IsNaN(point.Y)) continue;
                dc.DrawEllipse(colours[s].Brush, null, new Point(toX(point.X), toY(point.Y)), 3, 3);
                lines.Add((colours[s], Text($"{s.Label}: {Format(point.Y)}", 11, Ink, dip)));
            }

            if (lines.Count == 0) return;
            double boxWidth = lines.Max(l => l.Text.Width) + 24, boxHeight = lines.Count * 16 + 6;
            double bx = cx + 12 + boxWidth > Left + width ? cx - 12 - boxWidth : cx + 12;
            var box = new Rect(bx, top + 4, boxWidth, boxHeight);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xEE, 0xFF, 0xFF, 0xFF)), AxisPen, box, 3, 3);
            for (int i = 0; i < lines.Count; i++)
            {
                double ly = box.Top + 4 + i * 16;
                dc.DrawLine(lines[i].Pen, new Point(box.Left + 6, ly + 8), new Point(box.Left + 16, ly + 8));
                dc.DrawText(lines[i].Text, new Point(box.Left + 20, ly));
            }
        }

        private static (double X, double Y)? Nearest(IReadOnlyList<(double X, double Y)> points, double x)
        {
            (double X, double Y)? best = null;
            double distance = double.MaxValue;
            foreach (var p in points)
            {
                var d = Math.Abs(p.X - x);
                if (d < distance && !double.IsNaN(p.Y))
                {
                    distance = d;
                    best = p;
                }
            }

            return best;
        }

        private static Geometry Line(IReadOnlyList<(double X, double Y)> points, Func<double, double> toX, Func<double, double> toY)
        {
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                bool open = false;
                foreach (var (px, py) in points)
                {
                    if (double.IsNaN(py))
                    {
                        open = false;
                        continue;
                    }

                    var point = new Point(toX(px), toY(py));
                    if (!open) context.BeginFigure(point, false, false);
                    else context.LineTo(point, true, false);
                    open = true;
                }
            }

            geometry.Freeze();
            return geometry;
        }

        /// <summary>About five round values covering the range: steps of 1, 2 or 5 times a power of ten.</summary>
        private static List<double> NumberTicks(double min, double max)
        {
            double raw = (max - min) / 5;
            if (!(raw > 0) || double.IsInfinity(raw)) return new List<double> { min, max };
            double power = Math.Pow(10, Math.Floor(Math.Log10(raw)));
            double step = new[] { 1, 2, 5, 10 }.Select(f => f * power).First(s => s >= raw);
            var ticks = new List<double>();
            for (double t = Math.Floor(min / step) * step; t <= max + step * 0.5; t += step)
                ticks.Add(Math.Abs(t) < step * 1e-9 ? 0 : t);
            return ticks;
        }

        /// <summary>Days, weeks, months or years, whichever makes six to twelve marks.</summary>
        private static List<(double, string)> DateTicks(double min, double max)
        {
            var from = DateTime.FromOADate(min).Date;
            var to = DateTime.FromOADate(max);
            double days = max - min;
            var ticks = new List<(double, string)>();

            if (days <= 21)
            {
                int step = days <= 10 ? 1 : 2;
                for (var d = from; d <= to; d = d.AddDays(step)) ticks.Add((d.ToOADate(), d.ToString("dd/MM", Display)));
            }
            else if (days <= 120)
            {
                for (var d = from; d <= to; d = d.AddDays(7)) ticks.Add((d.ToOADate(), d.ToString("dd/MM", Display)));
            }
            else if (days <= 1100)
            {
                int step = days <= 400 ? 1 : 3;
                for (var d = new DateTime(from.Year, from.Month, 1).AddMonths(1); d <= to; d = d.AddMonths(step))
                    ticks.Add((d.ToOADate(), d.ToString("MMM yy", Display)));
            }
            else
            {
                int step = Math.Max(1, (int)Math.Ceiling(days / 365.25 / 10));
                for (var d = new DateTime(from.Year + 1, 1, 1); d <= to; d = d.AddYears(step))
                    ticks.Add((d.ToOADate(), d.Year.ToString(CultureInfo.InvariantCulture)));
            }

            return ticks;
        }

        private static string Format(double value)
        {
            double magnitude = Math.Abs(value);
            if (magnitude > 0 && magnitude < 0.001) return value.ToString("0.##E+0", Display);
            string format = magnitude >= 1000 ? "#,0" : magnitude >= 10 ? "0.#" : magnitude >= 1 ? "0.##" : "0.###";
            return value.ToString(format, Display);
        }

        private static Pen Frozen(Color colour)
        {
            var pen = new Pen(new SolidColorBrush(colour), 1);
            pen.Freeze();
            return pen;
        }

        private static FormattedText Text(string text, double size, Brush brush, double dip) =>
            new(text, Display, FlowDirection.LeftToRight, Face, size, brush, dip);
    }
}
