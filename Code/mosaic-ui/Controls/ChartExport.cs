using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Mosaic.Ui
{
    /// <summary>
    /// Figures and tables out of MOSAIC, for a paper or a slide: an image (copied, PNG at 300 dpi, SVG), the
    /// series behind a chart as CSV, a grid as text Excel pastes. The CSV is the one the machine's Excel reads, as the
    /// model's outputs are written: the list separator, the decimal mark and the short date of Windows' regional
    /// settings (« ; », « 1,5 », « 03/05/2024 » on a French machine; « , », « 1.5 », « 5/3/2024 » on an American one).
    /// </summary>
    public static class ChartExport
    {
        private static CultureInfo Local => CultureInfo.CurrentCulture;

        /// <summary>The list separator the machine's Excel reads a CSV with.</summary>
        public static string Separator => Local.TextInfo.ListSeparator;

        // ------------------------------------------------------------------ images

        /// <summary>The element as a bitmap at <paramref name="dpi"/>, on white: a chart, or a whole board.</summary>
        public static BitmapSource Render(FrameworkElement element, double dpi = 300)
        {
            double width = Math.Max(1, element.ActualWidth), height = Math.Max(1, element.ActualHeight);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
                dc.DrawRectangle(new VisualBrush(element) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top },
                                 null, new Rect(0, 0, width, height));
            }

            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width * dpi / 96), (int)Math.Ceiling(height * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }

        public static void SavePng(FrameworkElement element, string path, double dpi = 300)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(Render(element, dpi)));
            using var file = File.Create(path);
            encoder.Save(file);
        }

        /// <summary>The image in the clipboard, at twice the screen's resolution: sharp in a slide, not heavy.</summary>
        public static void CopyImage(FrameworkElement element) => Clipboard.SetImage(Render(element, 192));

        // ------------------------------------------------------------------ SVG, from what was drawn

        /// <summary>
        /// What a visual drew, as SVG: its paths, its texts, its clips and transforms, read off the drawing WPF keeps —
        /// the chart is not drawn twice, so the SVG is the chart on screen.
        /// </summary>
        public static string Svg(Visual visual, Size size)
        {
            var svg = new StringBuilder();
            svg.AppendLine(Invariant($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{size.Width:0.##}\" height=\"{size.Height:0.##}\" viewBox=\"0 0 {size.Width:0.##} {size.Height:0.##}\">"));
            var defs = new StringBuilder();
            var body = new StringBuilder();
            int clips = 0;
            var drawing = VisualTreeHelper.GetDrawing(visual);
            if (drawing != null) Emit(drawing, body, defs, ref clips);
            if (defs.Length > 0) svg.Append("<defs>").Append(defs).AppendLine("</defs>");
            svg.Append(body);
            svg.AppendLine("</svg>");
            return svg.ToString();
        }

        private static void Emit(Drawing drawing, StringBuilder body, StringBuilder defs, ref int clips)
        {
            switch (drawing)
            {
                case DrawingGroup group:
                {
                    var attributes = new StringBuilder();
                    if (group.Transform is { } transform && !transform.Value.IsIdentity)
                    {
                        var m = transform.Value;
                        attributes.Append(Invariant($" transform=\"matrix({m.M11:0.####} {m.M12:0.####} {m.M21:0.####} {m.M22:0.####} {m.OffsetX:0.##} {m.OffsetY:0.##})\""));
                    }
                    if (group.ClipGeometry is { } clip)
                    {
                        clips++;
                        defs.Append($"<clipPath id=\"c{clips}\"><path d=\"{PathData(clip)}\"/></clipPath>");
                        attributes.Append($" clip-path=\"url(#c{clips})\"");
                    }
                    if (group.Opacity < 1) attributes.Append(Invariant($" opacity=\"{group.Opacity:0.###}\""));

                    body.Append("<g").Append(attributes).AppendLine(">");
                    foreach (var child in group.Children) Emit(child, body, defs, ref clips);
                    body.AppendLine("</g>");
                    break;
                }

                case GeometryDrawing shape:
                {
                    var fill = Paint(shape.Brush);
                    var stroke = shape.Pen == null ? null : Paint(shape.Pen.Brush);
                    body.Append($"<path d=\"{PathData(shape.Geometry)}\"");
                    body.Append(fill == null ? " fill=\"none\"" : $" fill=\"{fill.Value.Colour}\"" + Opacity("fill-opacity", fill.Value.Alpha));
                    if (stroke != null)
                    {
                        body.Append(Invariant($" stroke=\"{stroke.Value.Colour}\" stroke-width=\"{shape.Pen.Thickness:0.##}\""));
                        body.Append(Opacity("stroke-opacity", stroke.Value.Alpha));
                        if (shape.Pen.DashStyle is { Dashes.Count: > 0 } dash)
                            body.Append(" stroke-dasharray=\"" + string.Join(" ", dash.Dashes.Select(d => (d * shape.Pen.Thickness).ToString("0.##", CultureInfo.InvariantCulture))) + "\"");
                    }
                    body.AppendLine("/>");
                    break;
                }

                case GlyphRunDrawing text:
                {
                    var run = text.GlyphRun;
                    var characters = run.Characters == null ? "" : new string(run.Characters.ToArray());
                    if (characters.Trim().Length == 0) break;
                    var family = run.GlyphTypeface.FamilyNames.TryGetValue(CultureInfo.GetCultureInfo("en-US"), out var name) ? name : "Segoe UI";
                    var paint = Paint(text.ForegroundBrush);
                    body.Append(Invariant($"<text x=\"{run.BaselineOrigin.X:0.##}\" y=\"{run.BaselineOrigin.Y:0.##}\" font-family=\"{Escape(family)}, sans-serif\" font-size=\"{run.FontRenderingEmSize:0.##}\""));
                    if (paint != null) body.Append($" fill=\"{paint.Value.Colour}\"" + Opacity("fill-opacity", paint.Value.Alpha));
                    body.Append('>').Append(Escape(characters)).AppendLine("</text>");
                    break;
                }
            }
        }

        private static string PathData(Geometry geometry)
        {
            var data = PathGeometry.CreateFromGeometry(geometry).ToString(CultureInfo.InvariantCulture);
            // WPF's mini-language starts with the fill rule, which SVG does not have there
            if (data.StartsWith("F0", StringComparison.Ordinal) || data.StartsWith("F1", StringComparison.Ordinal)) data = data.Substring(2);
            return data;
        }

        private static (string Colour, double Alpha)? Paint(Brush brush) =>
            brush is SolidColorBrush solid
                ? ($"#{solid.Color.R:X2}{solid.Color.G:X2}{solid.Color.B:X2}", solid.Color.A / 255.0 * solid.Opacity)
                : null;

        private static string Opacity(string attribute, double alpha) =>
            alpha < 0.999 ? Invariant($" {attribute}=\"{alpha:0.###}\"") : "";

        private static string Escape(string text) =>
            text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

        private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

        // ------------------------------------------------------------------ the series and the grids, as text

        /// <summary>
        /// The series of a chart side by side: the abscissa (a date when the chart is dated), then one column per series,
        /// a blank where a series has no value at that abscissa.
        /// </summary>
        public static string Csv(IReadOnlyList<ChartSeries> series, bool xIsDate, string separator = null)
        {
            separator ??= Separator;
            var named = series.Where(s => s.Points.Count > 0).ToList();
            var columns = named.Select((s, i) => (Head: s.Label.Length > 0 ? s.Label + (s.Unit.Length > 0 ? $" ({s.Unit})" : "") : $"series {i + 1}",
                                                  Values: s.Points.GroupBy(p => Math.Round(p.X, 6)).ToDictionary(g => g.Key, g => g.First().Y)))
                               .ToList();
            var xs = columns.SelectMany(c => c.Values.Keys).Distinct().OrderBy(x => x).ToList();

            var text = new StringBuilder();
            text.AppendLine(string.Join(separator, new[] { xIsDate ? "date" : "x" }.Concat(columns.Select(c => Cell(c.Head, separator)))));
            foreach (var x in xs)
            {
                var first = xIsDate ? DateTime.FromOADate(x).ToString(x % 1 == 0 ? "d" : "g", Local) : Number(x);
                text.AppendLine(string.Join(separator, new[] { first }.Concat(columns.Select(c => c.Values.TryGetValue(x, out var y) ? Number(y) : ""))));
            }

            return text.ToString();
        }

        /// <summary>A grid as its columns show it — headers, then the rows — <paramref name="separator"/> between cells.</summary>
        public static string Grid(DataGrid grid, string separator)
        {
            var columns = grid.Columns.Where(c => c.Visibility == Visibility.Visible)
                .Select(c => (Head: HeaderText(c.Header), Path: (c as DataGridBoundColumn)?.Binding is Binding b ? b.Path?.Path : null))
                .Where(c => c.Path != null)
                .ToList();

            var text = new StringBuilder();
            text.AppendLine(string.Join(separator, columns.Select(c => Cell(c.Head, separator))));
            foreach (var item in (grid.ItemsSource as IEnumerable)?.Cast<object>() ?? Enumerable.Empty<object>())
                text.AppendLine(string.Join(separator, columns.Select(c => Cell(Read(item, c.Path), separator))));
            return text.ToString();
        }

        private static string HeaderText(object header) => header switch
        {
            string s => s,
            TextBlock t => t.Text,
            Panel p => string.Join(" ", p.Children.OfType<TextBlock>().Select(t => t.Text).Where(t => t.Trim().Length > 0)),
            _ => header?.ToString() ?? "",
        };

        /// <summary>A bound value: a property, or an indexer « [3] » on a row of cells.</summary>
        private static string Read(object item, string path)
        {
            if (path.StartsWith("[") && item is IList list && int.TryParse(path.Trim('[', ']'), out var index))
                return index < list.Count ? list[index]?.ToString() ?? "" : "";
            var value = item?.GetType().GetProperty(path)?.GetValue(item);
            return value switch
            {
                null => "",
                double d => Number(d),
                // a number the grid shows as invariant text (« 102.8 », « 1.7E-04 ») is written as the machine's Excel reads one;
                // a date or a name does not parse, and stays as it is
                string s when s.Any(char.IsDigit) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) => Number(n),
                _ => value.ToString(),
            };
        }

        private static string Number(double value) =>
            double.IsNaN(value) ? "" : value.ToString("R", Local);

        private static string Cell(string text, string separator) =>
            text.Contains(separator) || text.IndexOfAny(new[] { '"', '\n' }) >= 0 ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;

        /// <summary>Text for Excel to open: UTF-8 with its mark, so that the accents stay.</summary>
        public static void SaveText(string path, string text) =>
            File.WriteAllText(path, text, new UTF8Encoding(true));
    }
}
