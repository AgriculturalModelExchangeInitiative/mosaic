using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Mosaic.Outputs.Declared
{
    /// <summary>
    /// Fills the tables a model declares (<see cref="OutputsFile"/>) from a finished run, one file per table and per run:
    /// <c>Tables/&lt;table&gt;/&lt;run&gt;.parquet</c>. The run, the date and the layer or the hour of a row are always there.
    /// </summary>
    public static class OutputTables
    {
        public const string Folder = "Tables";

        public static void Write(OutputsFile outputs, OutputRun run, string directory)
        {
            foreach (var table in outputs.Tables)
            {
                var folder = Path.Combine(directory, Folder, table.Name);
                Directory.CreateDirectory(folder);
                new TableFile(Columns(table).ToList(), Rows(table, run).ToList()).Write(Path.Combine(folder, run.Name + TableFile.Extension));
            }
        }

        private static IEnumerable<FileColumn> Columns(OutputTable table)
        {
            yield return new FileColumn("run", "", "The run", typeof(string));
            if (table.EveryStep) yield return new FileColumn("date", "", "The step", typeof(DateTime));
            if (table.LayerThickness != null)
            {
                yield return new FileColumn("layer_top_cm", "cm", "Top of the soil layer", typeof(double));
                yield return new FileColumn("layer_bottom_cm", "cm", "Bottom of the soil layer", typeof(double));
            }
            if (table.By != null) yield return new FileColumn(table.By.Replace(' ', '_'), "", "", typeof(double));
            foreach (var column in table.Columns)
                yield return new FileColumn(column.Name, column.Value.Unit.ToString(), column.Description, column.Value.Holds);
        }

        private static IEnumerable<object[]> Rows(OutputTable table, OutputRun run)
        {
            var bands = table.LayerThickness is { } thick ? SoilBands.OfThickness(thick, run.SoilLayers) : new List<ReportingBand> { null };
            // step zero is the state the run starts from: no step has run
            int first = !table.EveryStep ? run.Steps - 1 : table.From == null ? 1 : run.StepOf(table.From) ?? run.Steps;
            for (int step = Math.Max(first, 0); step < run.Steps; step++)
                foreach (var band in bands)
                {
                    var start = new List<object> { run.Name };
                    if (table.EveryStep) start.Add(run.On(step));
                    if (band != null)
                    {
                        start.Add(Math.Round(band.Top * 100, 6));
                        start.Add(Math.Round(band.Bottom * 100, 6));
                    }
                    var values = table.Columns.Select(c => Value(table, c, run, new OutputPlace(step, band))).ToList();
                    if (table.By == null)
                    {
                        yield return start.Concat(values.Select((v, c) => Cell(table, table.Columns[c], v))).ToArray();
                        continue;
                    }
                    // the first hour of the day is hour 0, the first leaf is leaf 1
                    int counted = table.By == "hour" ? 0 : 1;
                    int items = values.Max(v => (v as double[])?.Length ?? 0);
                    for (int i = 0; i < items; i++)
                        yield return start.Append((double)(i + counted))
                            .Concat(values.Select((v, c) => v is double[] list ? i < list.Length && double.IsFinite(list[i]) ? list[i] : null
                                                                               : Cell(table, table.Columns[c], v))).ToArray();
                }
        }

        private static object Value(OutputTable table, OutputTableColumn column, OutputRun run, OutputPlace at)
        {
            try
            {
                return column.Value.Value(run, at);
            }
            catch (OutputException wrong)
            {
                throw Wrong(table, column, wrong.Message);
            }
        }

        private static object Cell(OutputTable table, OutputTableColumn column, object value)
        {
            if (value is double[]) throw Wrong(table, column, $"“{column.Value}” is a list: write “sum of” or “mean of” before it");
            if (value != null && value.GetType() != column.Value.Holds) throw Wrong(table, column, $"“{column.Value}” is not a number but {value}");
            return value;
        }

        private static OutputException Wrong(OutputTable table, OutputTableColumn column, string why) =>
            new($"Table “{table.Name}”, column “{column.Name}”: {why}.");
    }
}
