using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;

namespace Mosaic.Project
{
    /// <summary>
    /// A site's first weather file read into a table, and the annual mean temperature and amplitude drawn
    /// from it for a site that does not know them.
    ///
    /// <para><b>Moved out of the former application's site form</b> as it was — <c>Click_LoadWEA</c>'s header,
    /// <c>Text2DataTable</c>, <c>CalculateTemperatureStatsFromTable</c>, <c>CheckTAMPTAV</c> — so that
    /// every screen fills a site the same way. What it does is kept, odd parts included: only the first
    /// weather file is read; the hourly-per-column format's header names « TH0 … TH23 » as a handful of
    /// columns, so its rows do not fit the table and nothing is drawn from it.</para>
    ///
    /// <para><b>Unknown is −555 for the mean, −666 for the amplitude</b> — what the AgMIP import writes
    /// when the experiment does not say.</para>
    /// </summary>
    public static class SiteWeather
    {
        public const double UnknownMean = -555;
        public const double UnknownAmplitude = -666;

        /// <summary>The columns of a weather format, « Name (unit) », from the format's name the site gives.</summary>
        public static List<string> Header(SiteItem site)
        {
            var name = site?.FormatStr ?? "";
            var parts = name.Split('(', ')').Select(s => s.Replace(" ", "")).Select(s => s.Replace("Vapourpresure", "Vapour presure")).ToArray();

            var header = new List<string>();
            for (int i = 0; i < parts.Length - 1; i = i + 2)
                header.Add(parts[i] + " (" + parts[i + 1] + ")");
            return header;
        }

        /// <summary>The site's first weather file, as a table with a « Date » column first; null when there is none.</summary>
        public static DataTable Read(SiteItem site)
        {
            var path = site?.WeatherFiles?.Count > 0 ? site.WeatherFiles[0]?.AbsoluteFile : null;
            return path != null && File.Exists(path) ? Table(path, Header(site)) : null;
        }

        /// <summary>
        /// A tab-separated weather file as a table: « Date » then the header's columns, the header itself as
        /// the first row, a date made from the year and the day of year, lines with « # » left out, trailing
        /// empty rows dropped. A file that does not fit the header stops where it stops being read.
        /// </summary>
        public static DataTable Table(string txtFilePath, List<string> header)
        {
            var table = new DataTable();

            try
            {
                using (var sr = new StreamReader(txtFilePath))
                {
                    var currentItems = ReadLine(sr);

                    table.Columns.Add("Date");
                    foreach (var col in header)
                        table.Columns.Add(col);

                    var headerRow = new List<object> { "Date" };
                    headerRow.AddRange(header);
                    table.Rows.Add(headerRow.ToArray());

                    int yearIdx = -1, doyIdx = -1;
                    for (int idx = 0; idx < header.Count; idx++)
                    {
                        if (header[idx].Contains("Year")) yearIdx = idx;
                        if (header[idx].Contains("DOY")) doyIdx = idx;
                    }

                    while (currentItems != null)
                    {
                        if (!currentItems[0].Contains("#"))
                        {
                            string dateStr = "";
                            if (yearIdx >= 0 && doyIdx >= 0)
                            {
                                if (int.TryParse(currentItems[yearIdx], out var year) && int.TryParse(currentItems[doyIdx], out var doy))
                                {
                                    var date = new DateTime(year, 1, 1).AddDays(doy - 1);
                                    dateStr = date.ToString("yyyy-MM-dd");
                                }
                            }

                            var rowWithDate = new List<object> { dateStr };
                            rowWithDate.AddRange(currentItems);

                            table.Rows.Add(rowWithDate.ToArray());
                        }

                        currentItems = ReadLine(sr);
                    }
                }

                for (int rowIndex = table.Rows.Count - 1; rowIndex >= 0; rowIndex--)
                {
                    var row = table.Rows[rowIndex];
                    bool isEmpty = true;
                    foreach (var item in row.ItemArray)
                    {
                        if (!string.IsNullOrWhiteSpace(item?.ToString()))
                        {
                            isEmpty = false;
                            break;
                        }
                    }

                    if (isEmpty) table.Rows.RemoveAt(rowIndex);
                    else break;
                }
            }
            catch (Exception)
            {
                // a file that does not fit the header: what was read is what there is
            }

            return table;
        }

        private static string[] ReadLine(StreamReader sr)
        {
            var txtLine = sr.ReadLine();
            return txtLine?.Split(new[] { '\t' });
        }

        /// <summary>
        /// The site's unknown mean and amplitude, filled from its weather — the one left unknown, or both.
        /// A site that knows both is left as it is. True when something was written.
        /// </summary>
        public static bool FillUnknown(SiteItem site, DataTable table)
        {
            if (site == null) return false;

            bool unknownAmplitude = site.AmplitudeTemperature == UnknownAmplitude;
            bool unknownMean = site.AverageAnnualTemperature == UnknownMean;
            if (!unknownAmplitude && !unknownMean) return false;

            var (mean, range) = TemperatureStats(table, site.MinSowingDate.Date);
            if (unknownAmplitude) site.AmplitudeTemperature = range;
            if (unknownMean) site.AverageAnnualTemperature = mean;
            return true;
        }

        /// <summary>
        /// The mean temperature and its range over 365 days from the sowing date — or from the first date
        /// after it, or over what there is: daily Tmin/Tmax, 24 hourly columns, or one hourly column.
        /// </summary>
        public static (double mean, double range) TemperatureStats(DataTable table, DateTime sowingDate)
        {
            if (table == null || table.Columns.Count == 0) return (double.NaN, double.NaN);

            var culture = System.Globalization.CultureInfo.InvariantCulture;

            if (!table.Columns.Contains("Date")) return (double.NaN, double.NaN);

            bool TryParseDate(object o, out DateTime d)
            {
                d = default;
                if (o == null) return false;
                var s = o.ToString();
                if (string.IsNullOrWhiteSpace(s)) return false;
                if (DateTime.TryParseExact(s, "yyyy-MM-dd", culture, System.Globalization.DateTimeStyles.None, out d)) return true;
                return DateTime.TryParse(s, culture, System.Globalization.DateTimeStyles.AssumeLocal, out d);
            }

            bool TryParseDouble(object o, out double v)
            {
                v = double.NaN;
                if (o == null) return false;
                return double.TryParse(o.ToString(), System.Globalization.NumberStyles.Any, culture, out v);
            }

            var rows = new List<(DateTime date, DataRow row)>();
            foreach (DataRow r in table.Rows)
            {
                if (!TryParseDate(r["Date"], out var dt)) continue;
                rows.Add((dt.Date, r));
            }

            if (rows.Count == 0) return (double.NaN, double.NaN);

            var dateSet = new SortedSet<DateTime>(rows.Select(x => x.date));
            DateTime firstAvailable = dateSet.Min;
            DateTime lastAvailable = dateSet.Max;

            DateTime startDate = rows.Select(r => r.date).Where(d => d >= sowingDate.Date).DefaultIfEmpty(firstAvailable).First();

            bool Has365ConsecutiveDays(DateTime start)
            {
                for (int i = 0; i < 365; i++)
                {
                    if (!dateSet.Contains(start.AddDays(i))) return false;
                }

                return true;
            }

            int colTmin = -1, colTmax = -1;
            for (int i = 0; i < table.Columns.Count; i++)
            {
                var n = table.Columns[i].ColumnName.Replace(" ", "").ToLowerInvariant();
                if (colTmin == -1 && n.Contains("tmin")) colTmin = i;
                if (colTmax == -1 && n.Contains("tmax")) colTmax = i;
            }

            var thCols = new List<int>();
            for (int i = 0; i < table.Columns.Count; i++)
            {
                var n = table.Columns[i].ColumnName.Replace(" ", "").ToLowerInvariant();
                if (n.StartsWith("th") && n.Length > 2 && char.IsDigit(n[2])) thCols.Add(i);
            }

            int colSingleT = -1;
            for (int i = 0; i < table.Columns.Count; i++)
            {
                var n = table.Columns[i].ColumnName.ToLowerInvariant();
                if (n.Contains("t (") || n.Equals("t (°c)")) { colSingleT = i; break; }
                if (n == "t") { colSingleT = i; break; }
            }

            DateTime endDate;
            if (Has365ConsecutiveDays(startDate))
                endDate = startDate.AddDays(364);
            else
                endDate = dateSet.Where(d => d >= startDate).DefaultIfEmpty(lastAvailable).Max();

            var rowsInWindow = rows.Where(x => x.date >= startDate && x.date <= endDate).ToList();
            if (rowsInWindow.Count == 0) return (double.NaN, double.NaN);

            // daily Tmin/Tmax
            if (colTmin != -1 && colTmax != -1)
            {
                var perDate = rowsInWindow
                    .GroupBy(x => x.date)
                    .Select(g =>
                    {
                        var tmins = g.Select(r => { TryParseDouble(r.row[colTmin], out var v); return v; }).Where(d => !double.IsNaN(d)).ToList();
                        var tmaxs = g.Select(r => { TryParseDouble(r.row[colTmax], out var v); return v; }).Where(d => !double.IsNaN(d)).ToList();
                        double meanDay = double.NaN;
                        if (tmins.Count > 0 && tmaxs.Count > 0)
                            meanDay = tmins.Average() + tmaxs.Average() == 0 ? 0 : (tmins.Average() + tmaxs.Average()) / 2.0;
                        return new { date = g.Key, Tmin = tmins.Count > 0 ? tmins.Average() : double.NaN, Tmax = tmaxs.Count > 0 ? tmaxs.Average() : double.NaN, meanDay };
                    })
                    .Where(x => !double.IsNaN(x.meanDay))
                    .ToList();

                if (perDate.Count == 0) return (double.NaN, double.NaN);

                double meanOfMeans = perDate.Average(x => x.meanDay);
                double maxTmax = perDate.Where(x => !double.IsNaN(x.Tmax)).Max(x => x.Tmax);
                double minTmin = perDate.Where(x => !double.IsNaN(x.Tmin)).Min(x => x.Tmin);
                return (meanOfMeans, maxTmax - minTmin);
            }

            // 24 hourly columns, one row a day
            if (thCols.Count > 0)
            {
                var perDate = rowsInWindow
                    .GroupBy(x => x.date)
                    .Select(g =>
                    {
                        var values = new List<double>();
                        foreach (var r in g)
                            foreach (var ci in thCols)
                                if (TryParseDouble(r.row[ci], out var v)) values.Add(v);
                        if (values.Count == 0) return (date: g.Key, mean: double.NaN, min: double.NaN, max: double.NaN);
                        return (date: g.Key, mean: values.Average(), min: values.Min(), max: values.Max());
                    })
                    .Where(x => !double.IsNaN(x.mean))
                    .ToList();

                if (perDate.Count == 0) return (double.NaN, double.NaN);
                return (perDate.Average(x => x.mean), perDate.Max(x => x.max) - perDate.Min(x => x.min));
            }

            // one hourly column, many rows a day
            if (colSingleT != -1)
            {
                var tValuesByDate = rowsInWindow
                    .Select(r =>
                    {
                        if (TryParseDouble(r.row[colSingleT], out var v)) return (date: r.date, has: true, value: v);
                        return (date: r.date, has: false, value: double.NaN);
                    })
                    .Where(x => x.has)
                    .GroupBy(x => x.date)
                    .ToDictionary(g => g.Key, g => g.Select(x => x.value).ToList());

                if (tValuesByDate.Count == 0) return (double.NaN, double.NaN);

                var allValues = tValuesByDate.Values.SelectMany(v => v).ToList();
                if (allValues.Count == 0) return (double.NaN, double.NaN);
                return (allValues.Average(), allValues.Max() - allValues.Min());
            }

            return (double.NaN, double.NaN);
        }
    }
}
