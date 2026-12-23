using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Mosaic.Outputs.Declared
{
    /// <summary>A column: its name, what fills it, and what it is in words.</summary>
    public sealed record OutputTableColumn(string Name, OutputExpression Value, string Description);

    /// <summary>
    /// A table: one row per step (<paramref name="EveryStep"/>, from the moment <paramref name="From"/> when it names one) or one
    /// per run. By soil layer, one row per layer, <paramref name="LayerThickness"/> saying how thick, in metres. By anything else
    /// (<paramref name="By"/>: “hour”, “leaf layer”), one row per value of the lists its columns read, the first with the first.
    /// </summary>
    public sealed record OutputTable(string Name, bool EveryStep, string From, double? LayerThickness, string By, IReadOnlyList<OutputTableColumn> Columns)
    {
        /// <summary>The norm of output the table implements (<c>implements "AgMIP"</c>); null for a table of the model's own.</summary>
        public string Norm { get; init; }
    }

    /// <summary>
    /// What a model writes out, said in a text file beside its .model.xml, a column a line:
    /// <code>
    /// let grain_dm = (grain.structural_carbon + grain.starch) * grain.number  in g/m2
    /// table "Run summary", once
    ///   RAINCG = sum of weather.rainfall from Anthesis to Maturity  in mm   "Rainfall from anthesis to maturity"
    /// </code>
    /// The outputs are configuration, as the components are: which variables to take from the kiosk, what to make of
    /// them, in which tables. Everything the file names is checked when it is read — the variable, the moment, the
    /// unit — so that a run is refused before it starts.
    ///
    /// <para>After its own tables, the model says how it fills the norms of output it implements (<see cref="Mosaic.Registry.FormatRegistry"/>):
    /// <code>
    /// implements "AgMIP"
    /// table "AgMIP summary", once
    ///   Yield  = grain_dm at Maturity
    ///   Runoff absent "the model has no runoff"
    /// </code>
    /// Every column of the norm is filled or said absent, never filled with something else; a column that dates a moment
    /// fills itself; a value is given in the model's unit and written in the norm's. The columns come in the norm's order,
    /// with its definitions.</para>
    /// </summary>
    public sealed class OutputsFile
    {
        public const string Extension = ".outputs.txt";

        public IReadOnlyList<OutputTable> Tables { get; private init; } = Array.Empty<OutputTable>();

        /// <summary>What the tables ask for “with unlimited …”: the envirotyping works each out, step by step.</summary>
        public IReadOnlyList<Relaxed> Relaxed { get; private init; } = Array.Empty<Relaxed>();

        /// <summary>The outputs file of a model: its .model.xml's name, beside it.</summary>
        public static string Beside(string modelFile) => 
            Path.Combine(Path.GetDirectoryName(modelFile) ?? "", Mosaic.Orchestration.ComponentSelection.NameOf(modelFile)) + Extension;

        /// <summary>One outputs file alone.</summary>
        public static OutputsFile Read(string path, Func<string, string> unitOf, Func<string, bool> isMoment, List<string> problems,
                                       Func<string, Mosaic.Registry.FormatRegistry.Norm> normOf = null, IReadOnlyList<string> stresses = null) =>
            Read(new[] { path }, unitOf, isMoment, problems, normOf, stresses);

        /// <param name="paths">The files, each adding to those before it: the model's first, the project's last. A later file reads
        /// the <c>let</c>s and tables of those before it; a name given twice is refused.</param>
        /// <param name="unitOf">The unit of a variable of the model; null when the model has no such variable.</param>
        /// <param name="isMoment">Whether a stage calendar has that moment.</param>
        /// <param name="problems">Every line that is wrong, and why.</param>
        /// <param name="normOf">The norm of output of that name, null when there is none; the norms shipped with the platform when not given.</param>
        /// <param name="stresses">The stresses the model can lift (<c>&lt;lifts&gt;</c>): a line asking for another is refused.</param>
        public static OutputsFile Read(IReadOnlyList<string> paths, Func<string, string> unitOf, Func<string, bool> isMoment, List<string> problems,
                                       Func<string, Mosaic.Registry.FormatRegistry.Norm> normOf = null, IReadOnlyList<string> stresses = null)
        {
            var names = new Dictionary<string, OutputExpression>(StringComparer.Ordinal);
            var words = new OutputWords(names, unitOf, isMoment, stresses);
            var tables = new List<OutputTable>();
            List<OutputTableColumn> columns = null;
            Implementation implementing = null;
            string path = null;
            int number = 0;
            void Close()
            {
                if (implementing == null) return;
                foreach (var made in implementing.Tables(problems, Path.GetFileName(path)))
                    if (tables.Any(t => string.Equals(t.Name, made.Name, StringComparison.OrdinalIgnoreCase)))
                        problems.Add($"{Path.GetFileName(path)}, line {implementing.Line}: two tables are named “{made.Name}”.");
                    else tables.Add(made);
                implementing = null;
            }
            foreach (var file in paths)
            {
                (path, number, columns) = (file, 0, null);
                foreach (var written in File.ReadLines(path))
                {
                    number++;
                    try
                    {
                        var (line, description) = Split(written);
                        if (line.Length == 0) continue;

                        if (Regex.Match(line, "^implements\\b\\s*(.*)$") is { Success: true } implements)
                        {
                            Close();
                            var named = Regex.Match(implements.Groups[1].Value, "^\"(?<name>[^\"]+)\"$");
                            if (!named.Success) throw new OutputException("write “implements \"AgMIP\"”: the name of a norm of output");
                            var norm = (normOf ?? (name => Mosaic.Registry.FormatRegistry.Shipped.Of(name)))(named.Groups["name"].Value)
                                       ?? throw new OutputException($"no norm of output is named “{named.Groups["name"].Value}”");
                            implementing = new Implementation(norm, number);
                            columns = null;
                            continue;
                        }

                        if (Regex.Match(line, @"^window\s+(?<name>[A-Za-z_]\w*)\s*=\s*(?<value>.+)$") is { Success: true } window)
                        {
                            words.DefineWindow(window.Groups["name"].Value, window.Groups["value"].Value);
                            continue;
                        }

                        if (implementing != null && !Regex.IsMatch(line, @"^let\s"))
                        {
                            implementing.Read(line, description, words, isMoment);
                            continue;
                        }

                        if (Regex.Match(line, @"^table\b\s*(.*)$") is { Success: true } table)
                        {
                            columns = new List<OutputTableColumn>();
                            var opened = Table(table.Groups[1].Value, isMoment) with { Columns = columns };
                            if (tables.Any(t => string.Equals(t.Name, opened.Name, StringComparison.OrdinalIgnoreCase)))
                                throw new OutputException($"two tables are named “{opened.Name}”");
                            tables.Add(opened);
                            continue;
                        }

                        var said = Regex.Match(line, @"^(?<let>let\s+)?(?<name>[A-Za-z_]\w*)\s*=\s*(?<value>.+?)(\s+in\s+(?<unit>.+))?$");
                        if (!said.Success) throw new OutputException("write “NAME = …”, “let name = …” or “table \"…\", every step”");
                        var name = said.Groups["name"].Value;
                        var value = words.Read(said.Groups["value"].Value);
                        if (said.Groups["unit"].Success) value = new Converted(value, said.Groups["unit"].Value.Trim());

                        if (said.Groups["let"].Success)
                        {
                            if (!names.TryAdd(name, new Named(name, value))) throw new OutputException($"“{name}” is said twice");
                            continue;
                        }
                        if (columns == null) throw new OutputException($"“{name}” is in no table: write “table \"…\", every step” above it");
                        if (columns.Any(c => c.Name == name)) throw new OutputException($"the table has two columns “{name}”");
                        if (tables.Count > 0 && !tables[^1].EveryStep && !value.Timeless)
                            throw new OutputException($"the table has one row for the run: say when, “{value} at …”, or between which moments, “from … to …”");
                        columns.Add(new OutputTableColumn(name, value, description));
                    }
                    catch (OutputException wrong)
                    {
                        problems.Add($"{Path.GetFileName(path)}, line {number}: {wrong.Message}.");
                    }
                }
                Close();
            }
            return new OutputsFile { Tables = tables, Relaxed = words.Relaxed };
        }

        // the comment left out, the words in quotes at the end taken apart
        private static (string Line, string Description) Split(string written)
        {
            var kept = Regex.Match(written, "^(?:[^#\"]|\"[^\"]*\")*").Value;
            if (kept.Length < written.Length && written[kept.Length] == '"') throw new OutputException("a quote is opened and never closed");
            kept = kept.Trim();
            if (Regex.IsMatch(kept, @"^(table|implements)\b")) return (kept, "");
            var quoted = Regex.Match(kept, "\\s*\"([^\"]*)\"$");
            return quoted.Success ? (kept[..quoted.Index], quoted.Groups[1].Value.Trim()) : (kept, "");
        }

        /// <summary>An <c>implements "…"</c> block: the columns of the norm's tables, as the model fills them.</summary>
        private sealed class Implementation
        {
            private readonly Mosaic.Registry.FormatRegistry.Norm _norm;
            private readonly Dictionary<string, (OutputTable Table, Dictionary<string, OutputExpression> Given)> _tables = new(StringComparer.Ordinal);
            private (OutputTable Table, Dictionary<string, OutputExpression> Given, Mosaic.Registry.FormatRegistry.Table Of)? _open;

            public Implementation(Mosaic.Registry.FormatRegistry.Norm norm, int line) => (_norm, Line) = (norm, line);

            public int Line { get; }

            public void Read(string line, string description, OutputWords words, Func<string, bool> isMoment)
            {
                if (Regex.Match(line, @"^table\b\s*(.*)$") is { Success: true } table)
                {
                    var opened = Table(table.Groups[1].Value, isMoment);
                    var of = _norm.Tables.FirstOrDefault(t => t.Name == opened.Name)
                             ?? throw new OutputException($"“{opened.Name}” is not a table of {_norm.Name} ({string.Join(", ", _norm.Tables.Select(t => t.Name))}): "
                                                          + "write the model's own tables before “implements”");
                    if (of.EveryStep != opened.EveryStep)
                        throw new OutputException($"{_norm.Name} has “{of.Name}” {(of.EveryStep ? "every step" : "once")}");
                    if (opened.LayerThickness != null || opened.By != null) throw new OutputException($"{_norm.Name} has one row for each {(of.EveryStep ? "step" : "run")}");
                    if (_tables.ContainsKey(of.Name)) throw new OutputException($"“{of.Name}” is given twice");
                    var given = new Dictionary<string, OutputExpression>(StringComparer.Ordinal);
                    _tables[of.Name] = (opened with { Norm = _norm.Name }, given);
                    _open = (opened, given, of);
                    return;
                }
                if (_open is not { } open) throw new OutputException($"say which table of {_norm.Name} first: “table \"{_norm.Tables[0].Name}\", {(_norm.Tables[0].EveryStep ? "every step" : "once")}”");

                var said = Regex.Match(line, @"^(?<code>[A-Za-z_][\w.#-]*)\s*(?:=\s*(?<value>.*?)|(?<absent>absent))$");
                if (!said.Success) throw new OutputException($"write “Code = …” or “Code absent \"why\"” for a column of “{open.Of.Name}”");
                var code = said.Groups["code"].Value;
                var column = open.Of.Columns.FirstOrDefault(c => c.Code == code)
                             ?? throw new OutputException($"“{code}” is not a column of “{open.Of.Name}”");
                if (open.Given.ContainsKey(code)) throw new OutputException($"“{code}” is given twice");
                open.Given[code] = null; // given, even when refused below: the refusal says what is wrong
                if (column.Kind == Mosaic.Registry.FormatRegistry.ColumnKind.DateOf)
                    throw new OutputException($"“{code}” is the date of {column.Moment}: it fills itself from the stage calendar");

                if (said.Groups["absent"].Success)
                {
                    if (description.Length == 0) throw new OutputException($"say why the model cannot give “{code}”: {code} absent \"why\"");
                    open.Given[code] = new Absent(HoldsOf(column), description, UnitOf(column));
                    return;
                }
                var text = said.Groups["value"].Value.Trim();
                var value = text.Length == 0 && description.Length > 0 ? new TextValue(description) : words.Read(text);
                open.Given[code] = Fitted(value, column);
                if (!open.Of.EveryStep && !value.Timeless)
                    throw new OutputException($"the table has one row for the run: say when, “{value} at …”, or between which moments, “from … to …”");
            }

            // the value as the norm's column holds it: of its kind, in its unit
            private static OutputExpression Fitted(OutputExpression value, Mosaic.Registry.FormatRegistry.Column column)
            {
                var holds = HoldsOf(column);
                if (value.Holds != holds)
                    throw new OutputException($"“{column.Code}” is {Kind(holds)}, and “{value}” {Kind(value.Holds)}");
                return column.Kind switch
                {
                    Mosaic.Registry.FormatRegistry.ColumnKind.Measured => new Converted(value, column.Unit),
                    Mosaic.Registry.FormatRegistry.ColumnKind.Number when !value.Unit.IsNone => new Converted(value, ""),
                    _ => value,
                };
            }

            private static string Kind(Type holds) => holds == typeof(string) ? "a text" : holds == typeof(DateTime) ? "a date" : "a number";

            private static Type HoldsOf(Mosaic.Registry.FormatRegistry.Column column) => column.Kind switch
            {
                Mosaic.Registry.FormatRegistry.ColumnKind.Text => typeof(string),
                Mosaic.Registry.FormatRegistry.ColumnKind.Date or Mosaic.Registry.FormatRegistry.ColumnKind.DateOf => typeof(DateTime),
                _ => typeof(double),
            };

            private static Mosaic.Kiosk.MeasureUnit UnitOf(Mosaic.Registry.FormatRegistry.Column column) =>
                column.Kind == Mosaic.Registry.FormatRegistry.ColumnKind.Measured && Mosaic.Kiosk.MeasureUnit.TryParse(column.Unit, out var unit) ? unit : Mosaic.Kiosk.MeasureUnit.None;

            /// <summary>The tables, the norm's columns in its order; what is missing said in <paramref name="problems"/>.</summary>
            public IEnumerable<OutputTable> Tables(List<string> problems, string file)
            {
                foreach (var of in _norm.Tables)
                {
                    if (!_tables.TryGetValue(of.Name, out var made))
                    {
                        problems.Add($"{file}, line {Line}: {_norm.Name} has the table “{of.Name}”, and it is not given.");
                        continue;
                    }
                    var columns = new List<OutputTableColumn>();
                    foreach (var column in of.Columns)
                    {
                        if (made.Given.TryGetValue(column.Code, out var value)) { if (value != null) columns.Add(new OutputTableColumn(column.Code, value, column.Definition)); }
                        else if (column.Kind == Mosaic.Registry.FormatRegistry.ColumnKind.DateOf) columns.Add(new OutputTableColumn(column.Code, new DateOfMoment(column.Moment), column.Definition));
                        else problems.Add($"{file}, line {Line}: “{of.Name}”, column “{column.Code}” ({column.Definition}) is neither given nor said absent.");
                    }
                    yield return made.Table with { Columns = columns };
                }
            }
        }

        private static OutputTable Table(string said, Func<string, bool> isMoment)
        {
            var read = Regex.Match(said, "^\"(?<name>[^\"]+)\"\\s*,\\s*(?:(?<once>once)|every step(?:\\s+from\\s+(?<from>\\w+))?)"
                                         + @"(?:(?<layers>\s*,\s*by soil layer(?:\s+of\s+(?<thick>\d+(?:\.\d+)?)\s*(?<unit>cm|m))?)|\s*,\s*by\s+(?<by>[a-z]+(?: [a-z]+)*))?$");
            if (!read.Success)
                throw new OutputException("write “table \"Name\", every step” or “table \"Name\", once”, then “, by soil layer of 10 cm”, “, by hour” or “, by leaf layer” for one row each");
            var name = read.Groups["name"].Value.Trim();
            if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw new OutputException($"“{name}” cannot name a file");
            var from = read.Groups["from"].Success ? read.Groups["from"].Value : null;
            if (from != null && !isMoment(from)) throw new OutputException(OutputWords.NoMoment(from));

            double? thickness = null;
            if (read.Groups["thick"].Success)
            {
                thickness = double.Parse(read.Groups["thick"].Value, CultureInfo.InvariantCulture) / (read.Groups["unit"].Value == "cm" ? 100.0 : 1.0);
                if (thickness <= 0) throw new OutputException("the soil layer has no thickness");
            }
            else if (read.Groups["layers"].Success) thickness = Mosaic.Simulation.SoilLayering.Thickness;
            return new OutputTable(name, !read.Groups["once"].Success, from, thickness, read.Groups["by"].Success ? read.Groups["by"].Value : null, Array.Empty<OutputTableColumn>());
        }
    }
}
