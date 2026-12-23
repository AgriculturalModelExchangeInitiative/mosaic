using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

using Mosaic.Project;

namespace Mosaic.Ui
{
    /// <summary>
    /// A site's weather, drawn: every weather file of the site, read with the columns its format declares,
    /// one point a day — hourly files are brought to the day. What the former application's « Open plot panel » showed,
    /// in the site's own form.
    ///
    /// <para><b>A reading for the eye, not the model's.</b> The columns follow the formats as
    /// <c>Mosaic.Simulation.Weather</c> declares them; a value of −999 or below is a gap. The model's own
    /// reader, its cache and its corrections are not involved: what is drawn is what the files say.</para>
    /// </summary>
    public static class WeatherChart
    {
        private sealed record Day(DateTime Date, double TMin, double TMax, double Rain, double Radiation, double Wind, double Vapour, double Length);

        public static FrameworkElement Build(object item, ItemHost host)
        {
            var site = item as SiteItem;
            var panel = new StackPanel();
            var files = site?.WeatherFiles?.Select(w => w.AbsoluteFile).Where(f => !string.IsNullOrEmpty(f)).ToList() ?? new List<string>();

            var buttons = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            foreach (var file in files)
            {
                var open = new Button
                {
                    // a TextBlock: a file's « _ » shown, not taken for an access key
                    Content = new TextBlock { Text = Path.GetFileName(file) + (File.Exists(file) ? "" : " (not found)") },
                    IsEnabled = File.Exists(file), Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(0, 0, 6, 4), ToolTip = file,
                };
                open.Click += (_, _) => host.OpenTable(file);
                buttons.Children.Add(open);
            }

            panel.Children.Add(buttons);

            // a site that does not know its annual mean or amplitude (−555, −666) can learn them from its weather, as in
            // the former application — on request: looking at a site must not change it
            if (site != null && (site.AverageAnnualTemperature == SiteWeather.UnknownMean
                                 || site.AmplitudeTemperature == SiteWeather.UnknownAmplitude))
            {
                var fill = new Button
                {
                    Content = "Compute the annual mean and amplitude from the weather", Padding = new Thickness(8, 1, 8, 1),
                    Margin = new Thickness(0, 0, 0, 4), HorizontalAlignment = HorizontalAlignment.Left,
                    ToolTip = "The site does not know them yet (−555, −666).",
                };
                fill.Click += (_, _) =>
                {
                    if (SiteWeather.FillUnknown(site, SiteWeather.Read(site)))
                    {
                        fill.IsEnabled = false;
                        fill.Content = "Annual mean and amplitude taken from the weather.";
                        host.Changed();
                    }
                };
                panel.Children.Add(fill);
            }

            var (days, problem) = Days(site);

            var summary = new TextBlock { Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
            summary.Text = problem != null ? "Unreadable: " + problem
                : days.Count == 0 ? "No day readable with the site's format."
                : $"{days.Count} days, from {days[0].Date:dd/MM/yyyy} to {days[^1].Date:dd/MM/yyyy} — format {site.Format}"
                  + (days.Any(d => double.IsNaN(d.TMin) || double.IsNaN(d.TMax)) ? " · some temperatures are missing" : "");
            panel.Children.Add(summary);
            if (days.Count == 0) return panel;

            // what would make a season wrong without a word: a day colder at its warmest than at its coldest, rain or
            // radiation below zero, a day missing or given twice
            var alerts = Alerts(days);
            if (alerts.Count > 0)
                panel.Children.Add(new TextBlock
                {
                    Text = "To check: " + string.Join(" · ", alerts), Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 6),
                });

            // ------------------------------------------------------------ the period, the totals, another site
            var from = new DatePicker { SelectedDate = days[0].Date, Width = 120, Language = System.Windows.Markup.XmlLanguage.GetLanguage(System.Globalization.CultureInfo.CurrentCulture.IetfLanguageTag) };
            var to = new DatePicker { SelectedDate = days[^1].Date, Width = 120, Margin = new Thickness(6, 0, 0, 0), Language = from.Language };
            var totals = new CheckBox { Content = "Cumulative (rain, degree-days base 0)", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
            var others = (host != null ? SiteItems() : new List<SiteItem>()).Where(s => s != site).ToList();
            var other = new ComboBox { MinWidth = 160, Margin = new Thickness(6, 0, 0, 0), ItemsSource = new[] { "—" }.Concat(others.Select(s => s.Name)).ToList(), SelectedIndex = 0 };
            var controls = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            controls.Children.Add(new TextBlock { Text = "Period from", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            controls.Children.Add(from);
            controls.Children.Add(new TextBlock { Text = "to", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) });
            controls.Children.Add(to);
            controls.Children.Add(totals);
            controls.Children.Add(new TextBlock { Text = "Compare with", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) });
            controls.Children.Add(other);
            panel.Children.Add(controls);

            bool hourly = site.Format is WeatherFileFormat.YearJdayHourlyTempRainRadWindVp or WeatherFileFormat.YearJdayTempRainRadWindVpHourly;
            var chart = new LineChart();
            var border = new Border { BorderBrush = new SolidColorBrush(Color.FromRgb(0xE3, 0xE3, 0xE8)), BorderThickness = new Thickness(1), Child = chart };
            panel.Children.Add(border);
            var otherDays = new Dictionary<string, List<Day>>();

            void Draw()
            {
                var start = from.SelectedDate ?? days[0].Date;
                var end = to.SelectedDate ?? days[^1].Date;
                var series = Series(days.Where(d => d.Date >= start && d.Date <= end).ToList(), hourly, totals.IsChecked == true, "", ChartStyle.Line);

                // another site over this one, dashed, on the same days
                if (other.SelectedIndex > 0 && others[other.SelectedIndex - 1] is { } second)
                {
                    if (!otherDays.TryGetValue(second.Name, out var theirs)) otherDays[second.Name] = theirs = Days(second).Days;
                    series.AddRange(Series(theirs.Where(d => d.Date >= start && d.Date <= end).ToList(), hourly, totals.IsChecked == true,
                                           $" · {second.Name}", ChartStyle.Dashed));
                }

                chart.Height = 120 + 110 * series.Select(s => s.Unit).Distinct().Count();
                chart.Show(series, true);
            }

            from.SelectedDateChanged += (_, _) => Draw();
            to.SelectedDateChanged += (_, _) => Draw();
            totals.Click += (_, _) => Draw();
            other.SelectionChanged += (_, _) => Draw();
            Draw();
            return panel;
        }

        /// <summary>A site's days, read from its files with its format; the reason when they do not read.</summary>
        private static (List<Day> Days, string Problem) Days(SiteItem site)
        {
            try
            {
                var files = site?.WeatherFiles?.Select(w => w.AbsoluteFile).Where(f => !string.IsNullOrEmpty(f) && File.Exists(f)).ToList() ?? new List<string>();
                return (files.SelectMany(f => Read(f, site.Format)).GroupBy(d => d.Date).Select(g => g.First()).OrderBy(d => d.Date).ToList(), null);
            }
            catch (Exception e)
            {
                return (new List<Day>(), e.Message);
            }
        }

        private static List<SiteItem> SiteItems()
        {
            try { return ProjectFile.This?.FileContainer?.SiteFile?.Items.ToList() ?? new List<SiteItem>(); }
            catch (Exception) { return new List<SiteItem>(); }
        }

        /// <summary>What does not look like a day's weather, counted.</summary>
        private static List<string> Alerts(List<Day> days)
        {
            var alerts = new List<string>();
            int inverted = days.Count(d => d.TMin > d.TMax);
            int rain = days.Count(d => d.Rain < 0);
            int radiation = days.Count(d => d.Radiation < 0);
            int missing = 0;
            for (int i = 1; i < days.Count; i++)
                if ((days[i].Date - days[i - 1].Date).TotalDays > 1) missing += (int)(days[i].Date - days[i - 1].Date).TotalDays - 1;
            if (inverted > 0) alerts.Add($"{inverted} day(s) where Tmin > Tmax");
            if (rain > 0) alerts.Add($"{rain} day(s) of negative rain");
            if (radiation > 0) alerts.Add($"{radiation} day(s) of negative radiation");
            if (missing > 0) alerts.Add($"{missing} day(s) missing in the period");
            return alerts;
        }

        /// <summary>A set of days as curves; with <paramref name="totals"/>, the rain and the degree-days summed from the first day.</summary>
        private static List<ChartSeries> Series(List<Day> days, bool hourly, bool totals, string suffix, ChartStyle style)
        {
            List<(double X, double Y)> Of(Func<Day, double> pick) => days.Select(d => (d.Date.ToOADate(), pick(d))).ToList();
            List<(double X, double Y)> Sum(Func<Day, double> pick)
            {
                double total = 0;
                return days.Select(d => { var v = pick(d); if (!double.IsNaN(v)) total += v; return (d.Date.ToOADate(), total); }).ToList();
            }

            var series = new List<ChartSeries>
            {
                new("Tmin" + suffix, "°C", Of(d => d.TMin)) { Colour = 0, Style = style },
                new("Tmax" + suffix, "°C", Of(d => d.TMax)) { Colour = 1, Style = style },
                totals ? new ChartSeries("cumulative rain" + suffix, "mm", Sum(d => d.Rain)) { Colour = 5, Style = style }
                       : new ChartSeries("rain" + suffix, "mm", Of(d => d.Rain)) { Colour = 5, Style = style },
                new((hourly ? "radiation (sum of the hours)" : "radiation") + suffix, hourly ? "radiation" : "MJ/m²", Of(d => d.Radiation)) { Colour = 3, Style = style },
            };
            if (totals)
                series.Add(new ChartSeries("degree-days base 0" + suffix, "°Cd",
                    Sum(d => double.IsNaN(d.TMin) || double.IsNaN(d.TMax) ? double.NaN : Math.Max(0, (d.TMin + d.TMax) / 2))) { Colour = 7, Style = style });
            if (days.Any(d => !double.IsNaN(d.Wind))) series.Add(new ChartSeries("wind" + suffix, "wind", Of(d => d.Wind)) { Colour = 2, Style = style });
            if (days.Any(d => !double.IsNaN(d.Vapour))) series.Add(new ChartSeries("vapour pressure" + suffix, "hPa", Of(d => d.Vapour)) { Colour = 4, Style = style });
            if (days.Any(d => !double.IsNaN(d.Length))) series.Add(new ChartSeries("day length" + suffix, "h", Of(d => d.Length)) { Colour = 6, Style = style });
            return series;
        }

        /// <summary>The first and the last day the site's weather files hold; null when no day reads.</summary>
        public static (DateTime First, DateTime Last)? Span(SiteItem site)
        {
            try
            {
                var files = site?.WeatherFiles?.Select(w => w.AbsoluteFile).Where(f => !string.IsNullOrEmpty(f) && File.Exists(f)).ToList();
                if (files == null || files.Count == 0) return null;
                DateTime? first = null, last = null;
                foreach (var day in files.SelectMany(f => Read(f, site.Format)))
                {
                    if (first == null || day.Date < first) first = day.Date;
                    if (last == null || day.Date > last) last = day.Date;
                }
                return first == null ? null : (first.Value, last.Value);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>The days of one file, in the columns its format declares.</summary>
        private static IEnumerable<Day> Read(string file, WeatherFileFormat format)
        {
            var rows = File.ReadLines(file)
                .Select(l => l.Split(new[] { ' ', '\t', ';' }, StringSplitOptions.RemoveEmptyEntries))
                .Where(c => c.Length >= 2 && !c[0].StartsWith("#") && IsNumber(c[0]))
                .Select(c => c.Select(Number).ToArray())
                .ToList();

            switch (format)
            {
                case WeatherFileFormat.YearJdayHourlyTempRainRadWindVp:
                    // year, day, the 24 hours' temperatures, then rain, radiation, wind, vapour pressure
                    foreach (var r in rows.Where(r => r.Length >= 30))
                    {
                        var temperatures = r.Skip(2).Take(24).Where(Valid).ToList();
                        yield return new Day(Date(r[0], r[1]),
                            temperatures.Count == 0 ? double.NaN : temperatures.Min(),
                            temperatures.Count == 0 ? double.NaN : temperatures.Max(),
                            Gap(r[26]), Gap(r[27]), Gap(r[28]), Gap(r[29]), double.NaN);
                    }

                    yield break;

                case WeatherFileFormat.YearJdayTempRainRadWindVpHourly:
                    // one row an hour — year, day, [hour,] temperature, rain, radiation, wind, vapour pressure
                    foreach (var day in rows.Where(r => r.Length >= 7).GroupBy(r => (r[0], r[1])))
                    {
                        int at = day.First().Length >= 8 ? 3 : 2;
                        var hours = day.ToList();
                        double Mean(int i) => Average(hours.Select(h => h[i]));
                        double Sum(int i) => hours.Select(h => h[i]).Where(Valid).DefaultIfEmpty(double.NaN).Sum();
                        var temperatures = hours.Select(h => h[at]).Where(Valid).ToList();
                        yield return new Day(Date(day.Key.Item1, day.Key.Item2),
                            temperatures.Count == 0 ? double.NaN : temperatures.Min(),
                            temperatures.Count == 0 ? double.NaN : temperatures.Max(),
                            Sum(at + 1), Sum(at + 2), Mean(at + 3), Mean(at + 4), double.NaN);
                    }

                    yield break;
            }

            bool wind = format is WeatherFileFormat.YearJdayMinMaxRainRadWindVp or WeatherFileFormat.YearJdayMinMaxRainRadWindVpDay;
            bool length = format is WeatherFileFormat.YearJdayMinMaxRainRadDay or WeatherFileFormat.YearJdayMinMaxRainRadWindVpDay;
            int lengthAt = wind ? 8 : 6;

            foreach (var r in rows.Where(r => r.Length >= 6))
                yield return new Day(Date(r[0], r[1]), Gap(r[2]), Gap(r[3]), Gap(r[4]), Gap(r[5]),
                    wind && r.Length > 7 ? Gap(r[6]) : double.NaN,
                    wind && r.Length > 7 ? Gap(r[7]) : double.NaN,
                    length && r.Length > lengthAt ? Gap(r[lengthAt]) : double.NaN);
        }

        private static DateTime Date(double year, double dayOfYear) => new DateTime((int)year, 1, 1).AddDays(dayOfYear - 1);

        private static bool IsNumber(string text) => !double.IsNaN(Number(text));

        private static double Number(string text) =>
            double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : double.NaN;

        private static bool Valid(double value) => !double.IsNaN(value) && value > -999;

        private static double Gap(double value) => Valid(value) ? value : double.NaN;

        private static double Average(IEnumerable<double> values)
        {
            var valid = values.Where(Valid).ToList();
            return valid.Count == 0 ? double.NaN : valid.Average();
        }
    }

    /// <summary>
    /// A soil's water retention, layer by layer: the water potential against the water content, and
    /// against the fraction of available water — the former application's « Plot soil moisture retention curve »,
    /// with its formulas as they are.
    ///
    /// <para><b>Reproduced, not corrected.</b> Campbell's curve divides the water content by the field
    /// capacity where the textbook divides by saturation, and both curves are floored at −1.5 MPa: this is
    /// what the former application drew, and what the model's estimates were checked against.</para>
    /// </summary>
    public static class RetentionCurves
    {
        public static FrameworkElement Build(object item, ItemHost host)
        {
            var soil = item as SoilItem;
            var panel = new StackPanel();
            if (soil == null || soil.Layers.Count == 0)
            {
                panel.Children.Add(new TextBlock { Text = "No layer.", Foreground = Brushes.DimGray });
                return panel;
            }

            var content = new LineChart { Height = 340 };
            var available = new LineChart { Height = 340 };
            var redraw = new Button { Content = "Redraw", Padding = new Thickness(10, 1, 10, 1), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 6),
                                      ToolTip = "After changing the layers or the curve" };
            redraw.Click += (_, _) => Draw(soil, content, available);
            panel.Children.Add(redraw);
            panel.Children.Add(new TextBlock { Text = $"Potential (MPa) — water content · {soil.Swrc}", Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 2) });
            panel.Children.Add(Framed(content));
            panel.Children.Add(new TextBlock { Text = "Potential (MPa) — fraction of available water", Foreground = Brushes.DimGray, Margin = new Thickness(0, 10, 0, 2) });
            panel.Children.Add(Framed(available));
            Draw(soil, content, available);
            return panel;
        }

        private static void Draw(SoilItem soil, LineChart content, LineChart available)
        {
            var curves = new List<ChartSeries>();
            var fractions = new List<ChartSeries>();
            int colour = 0;

            foreach (var layer in soil.Layers.OrderBy(l => l.Depth))
            {
                double Potential(double water) =>
                    soil.PropEachLayers
                        ? soil.Swrc == "van Genuchten"
                            ? VanGenuchten(layer.Residual, layer.Saturated, layer.Alpha, layer.N, water)
                            : Campbell(layer.AirEntry, layer.B, water, layer.SDUL / 100.0)
                        : soil.Swrc == "van Genuchten"
                            ? VanGenuchten(soil.ResidualWat, soil.SaturatedWat, soil.Alpha, soil.N, water)
                            : Campbell(soil.AirEntryWatPot, soil.B, water, layer.SDUL / 100.0);

                var label = layer.Depth.ToString("0.##", CultureInfo.InvariantCulture) + " m";
                var curve = new List<(double X, double Y)>();
                for (double w = 0; w < 1.0; w += 0.001) curve.Add((w, Potential(w)));
                curves.Add(new ChartSeries(label, "MPa", curve) { Colour = colour });
                curves.Add(new ChartSeries("", "MPa", new List<(double X, double Y)>
                {
                    (layer.SLL / 100.0, -1.5), (layer.SDUL / 100.0, -0.01), (layer.SSAT / 100.0, -0.001),
                }) { Colour = colour, Style = ChartStyle.Points });

                double wilting = layer.SLL / 100.0, capacity = layer.SDUL / 100.0;
                var fraction = new List<(double X, double Y)>();
                if (capacity > wilting)
                    for (double w = wilting; w < capacity; w += 0.001)
                        fraction.Add((1 - (capacity - w) / (capacity - wilting), Potential(w)));
                fractions.Add(new ChartSeries(label, "MPa", fraction) { Colour = colour });

                colour++;
            }

            content.Show(curves, false);
            available.Show(fractions, false);
        }

        private static double Campbell(double airEntry, double b, double water, double capacity) =>
            Math.Max(-1.5, airEntry * Math.Pow(water / capacity, b));

        private static double VanGenuchten(double residual, double saturated, double alpha, double n, double water)
        {
            if (water * 100.0 > saturated) return -0.001;
            return Math.Max(-1.5, -1E-04 * (1 / alpha) * Math.Pow(Math.Pow((water * 100.0 - residual) / (saturated - residual), -(n / (n - 1))) - 1, 1 / n));
        }

        private static FrameworkElement Framed(FrameworkElement chart) =>
            new Border { BorderBrush = new SolidColorBrush(Color.FromRgb(0xE3, 0xE3, 0xE8)), BorderThickness = new Thickness(1), Child = chart };
    }
}
