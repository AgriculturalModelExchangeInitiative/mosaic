using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Parquet;
using Parquet.Data;
using Parquet.Schema;

namespace Mosaic.Outputs.Declared
{
    /// <summary>A column as a file keeps it: its name, its unit, what it is in words, and what its cells hold (number, date or text).</summary>
    public sealed record FileColumn(string Name, string Unit, string Description, Type Holds);

    /// <summary>
    /// A table on disk, in Parquet: numbers kept whole and typed, each column read without the others, and its unit and
    /// description inside the file. Python, R, DuckDB and Power BI open it, a folder of them as one table. For a
    /// spreadsheet, <see cref="ToCsv"/>.
    /// </summary>
    public sealed class TableFile
    {
        public const string Extension = ".parquet";

        public TableFile(IReadOnlyList<FileColumn> columns, IReadOnlyList<object[]> rows) => (Columns, Rows) = (columns, rows);

        public IReadOnlyList<FileColumn> Columns { get; }

        /// <summary>The rows: in each cell a double, a DateTime, a string, or null when it is empty.</summary>
        public IReadOnlyList<object[]> Rows { get; }

        public void Write(string path)
        {
            var fields = Columns.Select(c => c.Holds == typeof(DateTime) ? new DateTimeDataField(c.Name, DateTimeFormat.Date, isNullable: true)
                                           : c.Holds == typeof(string) ? new DataField<string>(c.Name)
                                           : (DataField)new DataField<double?>(c.Name)).ToArray();
            using var file = File.Create(path);
            using var writer = ParquetWriter.CreateAsync(new ParquetSchema(fields), file).GetAwaiter().GetResult();
            writer.CompressionMethod = CompressionMethod.Snappy;
            writer.CustomMetadata = Columns.SelectMany(c => new[] { (Key: "unit:" + c.Name, Text: c.Unit), (Key: "description:" + c.Name, Text: c.Description) })
                                           .Where(m => m.Text.Length > 0).ToDictionary(m => m.Key, m => m.Text);
            using var group = writer.CreateRowGroup();
            for (int c = 0; c < Columns.Count; c++)
            {
                var cells = Rows.Select(r => r[c]);
                Array values = Columns[c].Holds == typeof(DateTime) ? cells.Select(v => (DateTime?)v).ToArray()
                             : Columns[c].Holds == typeof(string) ? cells.Select(v => (string)v).ToArray()
                             : cells.Select(v => (double?)v).ToArray();
                group.WriteColumnAsync(new DataColumn(fields[c], values)).GetAwaiter().GetResult();
            }
        }

        /// <summary>A file's columns only, without reading its rows.</summary>
        public static IReadOnlyList<FileColumn> ColumnsOf(string path)
        {
            using var file = File.OpenRead(path);
            using var reader = ParquetReader.CreateAsync(file).GetAwaiter().GetResult();
            var said = reader.CustomMetadata ?? new Dictionary<string, string>();
            string Said(string what, string column) => said.TryGetValue(what + ":" + column, out var text) ? text : "";
            return reader.Schema.GetDataFields().Select(f => new FileColumn(f.Name, Said("unit", f.Name), Said("description", f.Name),
                f.ClrType == typeof(DateTime) || f.ClrType == typeof(string) ? f.ClrType : typeof(double))).ToList();
        }

        public static TableFile Read(string path)
        {
            using var file = File.OpenRead(path);
            using var reader = ParquetReader.CreateAsync(file).GetAwaiter().GetResult();
            var said = reader.CustomMetadata ?? new Dictionary<string, string>();
            string Said(string what, string column) => said.TryGetValue(what + ":" + column, out var text) ? text : "";
            var fields = reader.Schema.GetDataFields();
            var columns = fields.Select(f => new FileColumn(f.Name, Said("unit", f.Name), Said("description", f.Name),
                f.ClrType == typeof(DateTime) || f.ClrType == typeof(string) ? f.ClrType : typeof(double))).ToList();

            var rows = new List<object[]>();
            for (int g = 0; g < reader.RowGroupCount; g++)
            {
                using var group = reader.OpenRowGroupReader(g);
                int first = rows.Count;
                for (long r = 0; r < group.RowCount; r++) rows.Add(new object[fields.Length]);
                for (int c = 0; c < fields.Length; c++)
                {
                    var values = group.ReadColumnAsync(fields[c]).GetAwaiter().GetResult().Data;
                    for (int r = 0; r < values.Length; r++) rows[first + r][c] = values.GetValue(r);
                }
            }
            return new TableFile(columns, rows);
        }

        /// <summary>
        /// The tables of a result folder, each in one CSV file beside its own folder, every run one after the other: what a
        /// spreadsheet opens. Returns the files written.
        /// </summary>
        public static IReadOnlyList<string> ToCsv(string directory)
        {
            var written = new List<string>();
            foreach (var folder in Directory.GetDirectories(Path.Combine(directory, OutputTables.Folder)).OrderBy(f => f, StringComparer.Ordinal))
            {
                var parts = Directory.GetFiles(folder, "*" + Extension).OrderBy(f => f, StringComparer.Ordinal).ToList();
                if (parts.Count == 0) continue;
                var path = folder + ".csv";
                using var file = new StreamWriter(path, false, new UTF8Encoding(true));
                List<string> heading = null;
                foreach (var part in parts)
                {
                    var table = Read(part);
                    var names = table.Columns.Select(c => c.Name).ToList();
                    if (heading == null) file.WriteLine(string.Join(",", (heading = names).Select(Quoted)));
                    else if (!heading.SequenceEqual(names)) throw new InvalidDataException($"{part} has not the columns of the other runs of its table");
                    foreach (var row in table.Rows) file.WriteLine(string.Join(",", row.Select(Text)));
                }
                written.Add(path);
            }
            return written;
        }

        // the values whole: rounding is for whoever reads them
        private static string Text(object cell) => cell switch
        {
            null => "",
            double number => number.ToString("R", CultureInfo.InvariantCulture),
            DateTime date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            _ => Quoted(cell.ToString() ?? ""),
        };

        private static string Quoted(string text) =>
            text.IndexOfAny(new[] { ',', '"', '\n' }) >= 0 ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
    }
}
