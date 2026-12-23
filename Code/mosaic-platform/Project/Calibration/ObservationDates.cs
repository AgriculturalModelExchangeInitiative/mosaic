using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Mosaic.Project
{
    /// <summary>
    /// The days after sowing of the observed stages, worked out from their dates in a summary observation file
    /// (.summary.obs.txt): the former application's “Compute Date”.
    ///
    /// <para><b>Moved out of the former application's observation form</b> (<c>computeDateButton_Click</c>), the layout unchanged:
    /// after three heading lines, the sowing date sits in column 3, then each stage's date is followed by its days
    /// after sowing (emergence ZC10, anthesis ZC65, maturity ZC92, heading ZC55, end of grain filling ZC91, flag leaf
    /// ligule ZC39). A stage not observed reads -999, and so do its days. The form changed the table it had loaded;
    /// here the file can be rewritten too, every other cell left as it was.</para>
    /// </summary>
    public static class ObservationDates
    {
        /// <summary>The heading lines before the first treatment, comments not counted.</summary>
        public const int HeadingLines = 3;

        /// <summary>The column of the sowing date.</summary>
        public const int SowingColumn = 3;

        /// <summary>The columns of the stages' dates; each one's days after sowing are in the next column.</summary>
        public static readonly IReadOnlyList<int> DateColumns = new[] { 5, 7, 9, 11, 13, 15 };

        private const string Missing = "-999";

        // the dates as the observations' reader takes them, then as the form did (the machine's culture)
        private static readonly string[] Formats = { "yyyy-MM-dd", "dd/MM/yyyy" };

        /// <summary>A line the observation files skip: #…, last…, comment….</summary>
        public static bool IsComment(string firstCell) =>
            Regex.IsMatch(firstCell, "^#") || Regex.IsMatch(firstCell, "^[lL][aA][sS][tT]")
            || Regex.IsMatch(firstCell, "^[cC][oO][mM][mM][eE][nN][tT]");

        /// <summary>
        /// The days after sowing of each stage of a summary table as the former application loaded it (one row per line, comments
        /// left out, the headings in its first rows).
        /// </summary>
        public static void ComputeDaysAfterSowing(DataTable summary)
        {
            for (int i = HeadingLines; i < summary.Rows.Count; i++)
            {
                var row = summary.Rows[i];
                DateTime sowing = ParseDate(Convert.ToString(row[SowingColumn]));
                foreach (int column in DateColumns)
                {
                    string stage = Convert.ToString(row[column]);
                    row[column + 1] = stage != Missing ? (ParseDate(stage) - sowing).Days : -999;
                }
            }
        }

        /// <summary>
        /// The summary file at <paramref name="path"/> rewritten with its days after sowing worked out again, its
        /// comments, headings and every other cell untouched. Returns the number of treatments.
        /// </summary>
        /// <exception cref="FormatException">A date that cannot be read; the message names its line.</exception>
        public static int ComputeDaysAfterSowing(string path)
        {
            var raw = File.ReadAllBytes(path);
            var encoding = DetectEncoding(raw);
            string text = encoding.GetString(raw);
            if (text.Length > 0 && text[0] == '﻿') text = text.Substring(1);
            string newline = text.Contains("\r\n") ? "\r\n" : "\n";
            var lines = text.Split(new[] { newline }, StringSplitOptions.None);

            int headings = 0, treatments = 0;
            for (int l = 0; l < lines.Length; l++)
            {
                var cells = lines[l].Split('\t');
                if (lines[l].Length == 0 || IsComment(cells[0])) continue;
                if (headings < HeadingLines) { headings++; continue; }
                if (cells.Length <= SowingColumn) continue;

                DateTime sowing = ParseDate(cells[SowingColumn], l + 1);
                foreach (int column in DateColumns.Where(c => c + 1 < cells.Length))
                    cells[column + 1] = cells[column] != Missing
                        ? (ParseDate(cells[column], l + 1) - sowing).Days.ToString(CultureInfo.InvariantCulture)
                        : Missing;
                lines[l] = string.Join("\t", cells);
                treatments++;
            }

            using (var writer = new StreamWriter(path, false, encoding))
                writer.Write(string.Join(newline, lines));
            return treatments;
        }

        private static DateTime ParseDate(string text, int line = 0)
        {
            text = text?.Trim() ?? "";
            if (DateTime.TryParseExact(text, Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                return date;
            if (DateTime.TryParse(text, out date))
                return date;
            throw new FormatException(line > 0 ? $"Line {line}: “{text}” is not a date." : $"“{text}” is not a date.");
        }

        // the file's own encoding, kept on writing: UTF-8 (with its mark if it had one), or the machine's code page
        private static Encoding DetectEncoding(byte[] raw)
        {
            if (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) return new UTF8Encoding(true);
            try
            {
                new UTF8Encoding(false, true).GetString(raw);
                return new UTF8Encoding(false);
            }
            catch (DecoderFallbackException)
            {
                return Encoding.Latin1;
            }
        }
    }
}
