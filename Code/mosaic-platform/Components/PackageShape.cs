using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Mosaic.Registry;

namespace Mosaic.Components
{
    /// <summary>One variable a package reads or writes, as its generated source declares it.</summary>
    public sealed record ShapeVariable(string Name, bool PreviousStep, string Category, string Unit, string Description);

    /// <summary>One parameter a package needs, as its generated source declares it.</summary>
    public sealed record ShapeParameter(string Name, string Category, string Unit, string Description, string Range = "")
    {
        /// <summary>“min … max”, with the default after it when there is one; empty when neither bound is given.</summary>
        public static string Bounds(string min, string max, string fallback) =>
            string.IsNullOrWhiteSpace(min) && string.IsNullOrWhiteSpace(max) ? ""
            : $"{min} … {max}" + (string.IsNullOrWhiteSpace(fallback) ? "" : $"  (default {fallback})");
    }

    /// <summary>
    /// What a package says it reads, writes and needs, for one of its daily entry points — read off
    /// its generated SOURCE, because the compiled assembly does not carry the direction.
    ///
    /// <para><b>Why the source.</b> The compiled package keeps each variable's name, unit, bounds and
    /// category, but not whether it goes in or out — and the category does not tell it either: the
    /// one CROP2ML generator files most inputs AND outputs under the state, the thermal time taking
    /// 8 of its inputs and all 11 of its outputs there. The direction is written in two places only,
    /// both generated and therefore stable in form:</para>
    /// <list type="bullet">
    /// <item><b>CROP2ML</b> — every unit opens on a comment header listing its inputs (variables and
    /// parameters) and its outputs; reading <c>s1.x</c> is reading the previous step's x; the composite calls
    /// its units in order, one method per pass (the wheat LAI has two: <c>CalculateModel</c> and
    /// <c>UpdateLeafArea</c>).</item>
    /// <item><b>BioMA</b> — every strategy fills <c>_inputs0_0</c>, <c>_outputs0_0</c> and
    /// <c>_parameters0_0</c> in its constructor. The composite's own lists are empty and its calls are
    /// custom code, so the strategies are taken together: what one writes is not an input of the
    /// whole. The previous step's reads are not distinguished there.</item>
    /// </list>
    ///
    /// <para><b>A bridge, not the answer.</b> The clean source is the generator itself writing this
    /// down as metadata; until it does, this reads what it already writes as comments and code.</para>
    /// </summary>
    public sealed class PackageShape
    {
        public string PackageComponent { get; private init; }

        /// <summary>"CROP2ML" or "BioMA", whichever form the source has.</summary>
        public string Family { get; private init; }

        /// <summary>The composite's name without "Component": the domain new keys are made under.</summary>
        public string Domain { get; private init; }

        /// <summary>The daily entry point read.</summary>
        public string Method { get; private init; }

        /// <summary>Every daily entry point the composite has — one per pass.</summary>
        public IReadOnlyList<string> Methods { get; private init; } = Array.Empty<string>();

        public IReadOnlyList<ShapeVariable> Inputs { get; private init; } = Array.Empty<ShapeVariable>();

        /// <summary>
        /// What its Init takes before the first step: the arguments of the composite's <c>Init</c> (a sowing date) and
        /// the exogenous its units' <c>Init</c> read. Read once; a variable also read each step has a row of each.
        /// </summary>
        public IReadOnlyList<ShapeVariable> InitInputs { get; private init; } = Array.Empty<ShapeVariable>();
        public IReadOnlyList<ShapeVariable> Outputs { get; private init; } = Array.Empty<ShapeVariable>();
        public IReadOnlyList<ShapeParameter> Parameters { get; private init; } = Array.Empty<ShapeParameter>();

        /// <summary>The variables of its own state class: read from the previous step (<c>s1.x</c>), they are carried, not linked.</summary>
        public IReadOnlyCollection<string> States { get; private init; } = Array.Empty<string>();

        /// <summary>
        /// The C# type of each variable its classes hold (<c>List&lt;double&gt;</c>, <c>DateTime</c>), else the CROP2ML
        /// datatype its header says (<c>DOUBLELIST</c>): what a value given to it must be.
        /// </summary>
        public IReadOnlyDictionary<string, string> Types { get; private init; } = new Dictionary<string, string>();

        /// <summary>Why nothing could be read; null when something was.</summary>
        public string Problem { get; private init; }

        /// <summary>
        /// A package of the host — its project says <c>&lt;ComponentKind&gt;host&lt;/ComponentKind&gt;</c> —: written in
        /// the platform and handed what it reads by the host, no CROP2ML package; what it reads and publishes is its component's.
        /// </summary>
        public bool IsHost { get; private init; }

        /// <param name="sourceRoot">The folder holding one folder per project — the repository's Code. Its
        /// sibling <c>packages</c> is searched too.</param>
        /// <param name="packageComponent">The package's assembly name, as the Components screen lists it.</param>
        /// <param name="method">The entry point wanted; another one is taken when the composite has no such method.</param>
        public static PackageShape Read(string sourceRoot, string packageComponent, string method)
        {
            var folder = FolderOf(sourceRoot, packageComponent);
            if (folder == null)
                return Failed(packageComponent, $"No source for “{packageComponent}” under {sourceRoot} nor under packages: a host package, or project absent.");

            var own = SourcesIn(folder);

            if (Directory.GetFiles(folder, "*.csproj").Any(p => Regex.IsMatch(File.ReadAllText(p), @"<ComponentKind>\s*host\s*</ComponentKind>")))
            {
                var entries = own.SelectMany(f => Regex.Matches(f.Text, @"public\s+void\s+(\w+)\s*\(").Select(m => m.Groups[1].Value))
                                 .Where(n => n != "Init").Distinct().ToList();
                return new PackageShape
                {
                    PackageComponent = packageComponent, Family = "host", IsHost = true, Domain = packageComponent,
                    Method = method ?? entries.FirstOrDefault() ?? ComponentDeclaration.DefaultMethod, Methods = entries,
                };
            }

            // a composite may call units another project holds — the soil temperature wrappers compose the
            // generated units in Code/ — so units are also looked for in the projects it references
            var all = own.Concat(ReferencedFolders(folder).SelectMany(SourcesIn)).ToList();

            if (all.Any(f => Header.IsMatch(f.Text))) return Crop2ml(packageComponent, own, all, method);
            if (own.Any(f => f.Text.Contains("_inputs0_0.Add("))) return Bioma(packageComponent, own);

            return Failed(packageComponent, $"“{packageComponent}” has neither CROP2ML headers nor BioMA strategies.");
        }

        /// <summary>
        /// Every parameter declared in the package's sources and in those of the projects it references, by
        /// name: a CROP2ML header's parameters, a BioMA strategy's VarInfo. For a package that wraps another —
        /// the first model's wrappers hand their parameters to a generated composite or strategy — this is where the unit,
        /// the bounds and the description are, its own source having none. The first declaration of a name wins.
        /// </summary>
        public static IReadOnlyList<ShapeParameter> ParametersAround(string sourceRoot, string packageComponent)
        {
            var folder = FolderOf(sourceRoot, packageComponent);
            if (folder == null) return Array.Empty<ShapeParameter>();

            var found = new Dictionary<string, ShapeParameter>(StringComparer.OrdinalIgnoreCase);
            foreach (var (_, text) in SourcesIn(folder).Concat(ReferencedFolders(folder).SelectMany(SourcesIn)))
            {
                if (Header.IsMatch(text))
                    foreach (var entry in ParseUnit(text).Inputs.Where(e => e["inputtype"] == "parameter"))
                        found.TryAdd(entry.Name, new ShapeParameter(entry.Name, entry["parametercategory"], entry["unit"],
                            entry["description"], ShapeParameter.Bounds(entry["min"], entry["max"], entry["default"])));

                // a VarInfo: its name, then its fields, up to the next one's name
                var names = Regex.Matches(text, @"\b(v\d+)\.Name\s*=\s*""(\w+)""");
                for (int i = 0; i < names.Count; i++)
                {
                    int end = i + 1 < names.Count ? names[i + 1].Index : Math.Min(text.Length, names[i].Index + 2000);
                    var block = text.Substring(names[i].Index, end - names[i].Index);
                    var v = Regex.Escape(names[i].Groups[1].Value);
                    string Field(string field, string pattern) => Regex.Match(block, v + @"\." + field + @"\s*=\s*" + pattern).Groups[1].Value;
                    found.TryAdd(names[i].Groups[2].Value, new ShapeParameter(names[i].Groups[2].Value, "",
                        Field("Units", @"""([^""]*)"""), Field("Description", @"""([^""]*)"""),
                        ShapeParameter.Bounds(Field("MinValue", @"([-+0-9.eE]+)"), Field("MaxValue", @"([-+0-9.eE]+)"),
                                              Field("DefaultValue", @"([-+0-9.eE]+)"))));
                }
            }

            return found.Values.ToList();
        }

        private static List<(string Path, string Text)> SourcesIn(string folder) =>
            Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                            && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)
                            && !Path.GetFileName(f).Contains("Copier"))
                .Select(f => (Path: f, Text: File.ReadAllText(f)))
                .ToList();

        /// <summary>The folders of the projects the package's project references, one level down.</summary>
        private static IEnumerable<string> ReferencedFolders(string folder)
        {
            foreach (var project in Directory.GetFiles(folder, "*.csproj"))
                foreach (Match reference in Regex.Matches(File.ReadAllText(project), @"<ProjectReference\s+Include=""([^""]+)"""))
                {
                    var relative = reference.Groups[1].Value.Replace('\\', Path.DirectorySeparatorChar);
                    var referenced = Path.GetDirectoryName(Path.GetFullPath(Path.Combine(folder, relative)));
                    if (referenced != null && Directory.Exists(referenced)) yield return referenced;
                }
        }

        // ------------------------------------------------------------------ CROP2ML

        // “//- inputs:” as one generator writes it, “// - inputs:” as other CROP2ML packages do
        private static readonly Regex Header = new(@"^\s*//\s*-\s*inputs:", RegexOptions.Multiline);
        // (s, s1, r, a, ex), or (s, r, a, ex) for a package without the previous step's state (the nutrient transfer)
        private static readonly Regex Daily = new(@"public\s+void\s+(\w+)\s*\(\s*\w+\s+s\s*,\s*\w+\s+(?:s1|r)\b");
        // a unit, or one of a list of units the composite serves in turn (_draws[slot])
        private static readonly Regex Call = new(@"_(\w+)(?:\[[^\]]*\])?\.CalculateModel\s*\(");
        private static readonly Regex Class = new(@"public\s+class\s+(\w+)");

        private sealed record Entry(string Name, Dictionary<string, string> Attributes)
        {
            public string this[string key] => Attributes.TryGetValue(key, out var v) ? v : "";
        }

        private sealed record Unit(List<Entry> Inputs, List<Entry> Outputs, HashSet<string> ReadsPreviousStep);

        private static PackageShape Crop2ml(
            string packageComponent, List<(string Path, string Text)> own, List<(string Path, string Text)> files, string method)
        {
            var units = new Dictionary<string, Unit>(StringComparer.Ordinal);
            foreach (var (_, text) in files.Where(f => Header.IsMatch(f.Text)))
            {
                var name = Class.Match(text);
                if (name.Success) units.TryAdd(name.Groups[1].Value, ParseUnit(text));
            }

            // the package's own composite, not that of a project it references
            // a package may hold one composite per moment (the grain filling's Estimate and Ask): the one with that method
            var composite = own.Where(f => Daily.Matches(f.Text).Any(m => m.Groups[1].Value != "Init") && Call.IsMatch(f.Text))
                               .OrderByDescending(f => Daily.Matches(f.Text).Any(m => m.Groups[1].Value == method))
                               .FirstOrDefault();
            if (composite.Text == null)
                return Failed(packageComponent, "CROP2ML headers found, but no composite that calls its units.");

            var methods = Daily.Matches(composite.Text).Select(m => m.Groups[1].Value)
                               .Where(n => n != "Init").Distinct().ToList();
            var chosen = methods.Contains(method) ? method
                       : methods.Contains("CalculateModel") ? "CalculateModel"
                       : methods[0];

            var inputs = new List<ShapeVariable>();
            var outputs = new List<ShapeVariable>();
            var parameters = new List<ShapeParameter>();
            var produced = new HashSet<string>(StringComparer.Ordinal);
            var missing = new List<string>();

            // what a header says of a name, wherever it says it: a unit written by hand has none of its own
            var said = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            foreach (var unit in units.Values)
                foreach (var entry in unit.Inputs.Concat(unit.Outputs).Where(e => e.Attributes.Count > 0))
                    said.TryAdd(entry.Name, entry);
            string Said(string name, string attribute) => said.TryGetValue(name, out var e) ? e[attribute] : "";

            var called = CallsOf(composite.Text, chosen).ToList();
            var code = new Dictionary<string, UnitCode>(StringComparer.Ordinal);
            foreach (var unitName in called)
            {
                var file = files.FirstOrDefault(f => Regex.IsMatch(f.Text, @"public\s+class\s+" + Regex.Escape(unitName) + @"\b"));
                if (file.Text == null) continue;
                var body = UnitCode.Of(file.Text, unitName);
                // a header written by hand that its code contradicts (a name it reads under another, an input it never
                // reads): its code says what it reads and writes, the header only describes the names
                if (units.TryGetValue(unitName, out var header) && !Contradicts(header, file.Text, unitName, body.Properties)) continue;
                units.Remove(unitName);
                code.TryAdd(unitName, body);
            }
            void Input(string variable, bool previousStep, string category, string unit, string description)
            {
                if (variable.EndsWith("_t1", StringComparison.Ordinal) && variable.Length > 3)
                {
                    variable = variable.Substring(0, variable.Length - 3);
                    previousStep = true;
                }
                if (!previousStep && produced.Contains(variable)) return;
                if (inputs.Any(i => i.Name == variable && i.PreviousStep == previousStep)) return;
                inputs.Add(new ShapeVariable(variable, previousStep, category, unit, description));
            }

            void Parameter(string name, Entry entry)
            {
                if (parameters.Any(p => p.Name == name)) return;
                entry ??= said.TryGetValue(name, out var e) ? e : null;
                parameters.Add(entry == null
                    ? new ShapeParameter(name, "", "", "")
                    : new ShapeParameter(name, entry["parametercategory"], entry["unit"], entry["description"],
                        ShapeParameter.Bounds(entry["min"], entry["max"], entry["default"])));
            }

            // a package written by hand — a unit with no header —: what its composite itself reads and works out (an
            // exogenous made of two it reads) is read off its code too; a generated composite only calls its units
            var compositeClass = Class.Match(composite.Text).Groups[1].Value;
            // — and so is a composite that works out an exogenous (ex.x = ex.a - ex.b), even when every unit has a header
            // that holds; not one that only copies (ex.x = ex.y), the way a generated composite renames along a link
            var compositeCode = UnitCode.Of(composite.Text, compositeClass, chosen);
            bool worksOut = Regex.Matches(Regex.Replace(composite.Text, @"//[^\n]*", ""), @"\bex\.\w+\s*=(?!=)\s*([^;]+);")
                                 .Any(m => !Regex.IsMatch(m.Groups[1].Value, @"^\s*(?:ex|s1|s|a)\.\w+\s*$"));
            if (called.Any(n => !units.ContainsKey(n)) || worksOut && compositeCode.Computed.Count > 0)
            {
                foreach (var (variable, previousStep) in compositeCode.Computed.Count == 0 ? new() : compositeCode.Reads)
                    Input(variable, previousStep, Said(variable, "variablecategory"), Said(variable, "unit"), Said(variable, "description"));
                produced.UnionWith(compositeCode.Computed);
                produced.UnionWith(compositeCode.Writes);
            }

            foreach (var unitName in called)
            {
                units.TryGetValue(unitName, out var unit);
                code.TryGetValue(unitName, out var body);
                if (unit == null && body == null)
                {
                    missing.Add(unitName);
                    continue;
                }

                // a unit written by hand, with no header: its code says what it reads, writes and needs
                bool coded = unit == null && body != null;
                var properties = PropertiesOf(files, unitName);
                // the items of an exogenous list its code reads one by one (ex.x[0], ex.x[6]), never whole: a row each
                var items = new List<(string Name, string Owner)>();
                if (unit != null && !coded)
                {
                    var unitFile = files.FirstOrDefault(f => Regex.IsMatch(f.Text, @"public\s+class\s+" + Regex.Escape(unitName) + @"\b"));
                    if (unitFile.Text != null) items = UnitCode.Of(unitFile.Text, unitName).ReadsOf;
                }
                foreach (var entry in unit?.Inputs ?? new List<Entry>())
                {
                    // a header that forgets to say “parameter”: the unit's property says it
                    if (entry["inputtype"] == "parameter" || entry["inputtype"].Length == 0 && properties.Contains(entry.Name))
                    {
                        Parameter(entry.Name, entry);
                        continue;
                    }
                    var read = items.Where(r => r.Owner == "ex" && r.Name.StartsWith(entry.Name + "[", StringComparison.Ordinal)).ToList();
                    if (read.Count > 0 && !items.Any(r => r.Owner == "ex" && r.Name == entry.Name))
                    {
                        foreach (var item in read)
                            Input(item.Name, false, entry["variablecategory"], entry["unit"], entry["description"]);
                        continue;
                    }
                    // CROP2ML says "the previous step's x" two ways: reading s1.x, or naming the input x_t1
                    Input(entry.Name, unit.ReadsPreviousStep.Contains(entry.Name), entry["variablecategory"], entry["unit"], entry["description"]);
                }
                // the previous step's reads its header forgets (s1.x in its code): a header written by hand says the inputs it thought of
                if (unit != null && !coded)
                {
                    var file = files.FirstOrDefault(f => Regex.IsMatch(f.Text, @"public\s+class\s+" + Regex.Escape(unitName) + @"\b"));
                    if (file.Text != null)
                        foreach (var (variable, _) in UnitCode.Of(file.Text, unitName).Reads.Where(r => r.PreviousStep))
                            Input(variable, true, Said(variable, "variablecategory"), Said(variable, "unit"), Said(variable, "description"));
                }

                if (coded)
                {
                    foreach (var property in body.Properties) Parameter(property, null);
                    foreach (var (variable, previousStep) in body.Reads)
                        Input(variable, previousStep, Said(variable, "variablecategory"), Said(variable, "unit"), Said(variable, "description"));
                }

                foreach (var entry in unit?.Outputs ?? new List<Entry>())
                {
                    produced.Add(entry.Name);
                    if (outputs.All(o => o.Name != entry.Name))
                        outputs.Add(new ShapeVariable(entry.Name, false, entry["variablecategory"], entry["unit"], entry["description"]));
                }
                foreach (var variable in coded ? body.Writes : Enumerable.Empty<string>())
                {
                    produced.Add(variable);
                    if (outputs.All(o => o.Name != variable))
                        outputs.Add(new ShapeVariable(variable, false, Said(variable, "variablecategory"), Said(variable, "unit"), Said(variable, "description")));
                }
            }

            var initInputs = new List<ShapeVariable>();
            var initTypes = new Dictionary<string, string>(StringComparer.Ordinal);
            // an exogenous its composite works out each step (a difference of two it reads): not the host's to give
            var computedByComposite = UnitCode.Of(composite.Text, compositeClass, chosen).Computed;
            void InitInput(string variable)
            {
                if (initInputs.Any(i => i.Name == variable)) return;
                initInputs.Add(new ShapeVariable(variable, false, Said(variable, "variablecategory"), Said(variable, "unit"), Said(variable, "description")));
            }
            // the composite's Init(…): what it takes besides its state, auxiliary and exogenous
            var init = Regex.Match(composite.Text, @"public\s+void\s+Init\s*\(([^)]*)\)");
            if (init.Success)
                foreach (var argument in init.Groups[1].Value.Split(','))
                {
                    var parts = Regex.Match(argument.Trim(), @"^([\w<>\[\],\s]+?)\s+(\w+)$");
                    if (!parts.Success) continue;
                    var type = parts.Groups[1].Value.Trim();
                    if (Regex.IsMatch(type, @"(State|Auxiliary|Exogenous|Rate)$")) continue;
                    InitInput(parts.Groups[2].Value);
                    initTypes.TryAdd(parts.Groups[2].Value, type);
                }
            // the exogenous its units' Init read
            foreach (var unitName in CallsOf(composite.Text, "Init", @"_(\w+)(?:\[[^\]]*\])?\.Init\s*\(").Distinct())
            {
                var file = files.FirstOrDefault(f => Regex.IsMatch(f.Text, @"public\s+class\s+" + Regex.Escape(unitName) + @"\b"));
                if (file.Text == null) continue;
                foreach (var (variable, owner) in UnitCode.Of(file.Text, unitName, "Init").ReadsOf)
                    if (owner == "ex" && !computedByComposite.Contains(variable)) InitInput(variable);
            }

            return new PackageShape
            {
                PackageComponent = packageComponent,
                Family = "CROP2ML",
                InitInputs = initInputs,
                Types = TypesIn(own, said, initTypes),
                Domain = Strip(compositeClass, "Component"),
                Method = chosen,
                Methods = methods,
                Inputs = inputs,
                Outputs = outputs,
                Parameters = parameters,
                States = StatesIn(own),
                Problem = missing.Count == 0 ? null : "Units called but without header: " + string.Join(", ", missing),
            };
        }

        /// <summary>The units a composite method calls, in order, skipping commented-out calls.</summary>
        private static IEnumerable<string> CallsOf(string composite, string method, string call = null)
        {
            var calls = call == null ? Call : new Regex(call);
            var at = Regex.Matches(composite, @"public\s+void\s+(\w+)\s*\(").FirstOrDefault(m => m.Groups[1].Value == method);
            if (at == null) yield break;
            var start = at.Index;
            var next = Regex.Match(composite.Substring(start + 1), @"public\s+\w+\s+\w+\s*\(");
            var body = next.Success ? composite.Substring(start, next.Index + 1) : composite.Substring(start);

            foreach (var line in body.Split('\n'))
            {
                if (line.TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
                foreach (Match found in calls.Matches(line))
                {
                    var field = found.Groups[1].Value;
                    // the field's declared type is the unit; the field is named after it
                    // List<DrawFromSlot> _draws: the unit is the list's item
                    var declared = Regex.Match(composite, @"(\w+)>?\s+_" + Regex.Escape(field) + @"\s*=\s*new\b");
                    yield return declared.Success ? declared.Groups[1].Value : field;
                }
            }
        }

        private static Unit ParseUnit(string text)
        {
            var inputs = new List<Entry>();
            var outputs = new List<Entry>();
            List<Entry> section = null;
            Entry current = null;
            bool started = false;

            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                if (Regex.IsMatch(line, @"^//\s*-\s*inputs:")) { section = inputs; started = true; current = null; continue; }
                if (Regex.IsMatch(line, @"^//\s*-\s*outputs:")) { section = outputs; started = true; current = null; continue; }
                if (!started) continue;
                if (line.Length > 0 && !line.StartsWith("//", StringComparison.Ordinal)) break;

                var name = Regex.Match(line, @"^//\s*\*\s*name:\s*(\w+)");
                if (name.Success && section != null)
                {
                    current = new Entry(name.Groups[1].Value, new Dictionary<string, string>(StringComparer.Ordinal));
                    section.Add(current);
                    continue;
                }

                var attribute = Regex.Match(line, @"^//\s*\*\*\s*(\w+)\s*:\s*(.*)$");
                if (attribute.Success && current != null)
                    current.Attributes[attribute.Groups[1].Value] = attribute.Groups[2].Value.Trim();
            }

            // the previous step's reads: s1.x read, not assigned, in the daily calculation
            var daily = text.IndexOf("CalculateModel(", StringComparison.Ordinal);
            var previousStep = new HashSet<string>(StringComparer.Ordinal);
            if (daily >= 0)
                foreach (Match read in Regex.Matches(text.Substring(daily), @"\bs1\.(\w+)\b(?!\s*(\[[^\]]*\])?\s*=(?!=))"))
                    previousStep.Add(read.Groups[1].Value);

            return new Unit(inputs, outputs, previousStep);
        }

        // ------------------------------------------------------------------ BioMA

        private static PackageShape Bioma(string packageComponent, List<(string Path, string Text)> files)
        {
            var read = new List<(string Name, string Category)>();
            var written = new List<(string Name, string Category)>();
            var parameters = new List<ShapeParameter>();

            foreach (var (_, text) in files.Where(f => f.Text.Contains("_inputs0_0") || f.Text.Contains("_parameters0_0")))
            {
                var names = Regex.Matches(text, @"(pd\d+)\.PropertyName\s*=\s*""(\w+)""")
                    .GroupBy(m => m.Groups[1].Value).ToDictionary(g => g.Key, g => g.Last().Groups[2].Value);
                var owners = Regex.Matches(text, @"(pd\d+)\.DomainClassType\s*=\s*typeof\(([\w.]+)\)")
                    .GroupBy(m => m.Groups[1].Value).ToDictionary(g => g.Key, g => Category(g.Last().Groups[2].Value));

                foreach (Match add in Regex.Matches(text, @"_(inputs|outputs)0_0\.Add\((pd\d+)\)"))
                {
                    var pd = add.Groups[2].Value;
                    if (!names.TryGetValue(pd, out var name)) continue;
                    var entry = (name, owners.TryGetValue(pd, out var c) ? c : "");
                    (add.Groups[1].Value == "inputs" ? read : written).Add(entry);
                }

                var declared = Regex.Matches(text, @"(v\d+)\.Name\s*=\s*""(\w+)""")
                    .GroupBy(m => m.Groups[1].Value).ToDictionary(g => g.Key, g => g.Last().Groups[2].Value);
                foreach (Match add in Regex.Matches(text, @"_parameters0_0\.Add\((v\d+)\)"))
                {
                    if (!declared.TryGetValue(add.Groups[1].Value, out var name)) continue;
                    if (parameters.Any(p => p.Name == name)) continue;
                    var unit = Regex.Match(text, Regex.Escape(add.Groups[1].Value) + @"\.Units\s*=\s*""([^""]*)""");
                    var description = Regex.Match(text, Regex.Escape(add.Groups[1].Value) + @"\.Description\s*=\s*""([^""]*)""");
                    string Number(string field) =>
                        Regex.Match(text, Regex.Escape(add.Groups[1].Value) + @"\." + field + @"\s*=\s*([-+0-9.eE]+)").Groups[1].Value;
                    parameters.Add(new ShapeParameter(name, "", unit.Groups[1].Value, description.Groups[1].Value,
                        ShapeParameter.Bounds(Number("MinValue"), Number("MaxValue"), Number("DefaultValue"))));
                }
            }

            var producedNames = written.Select(w => w.Name).ToHashSet(StringComparer.Ordinal);
            var composite = files.FirstOrDefault(f => f.Text.Contains("GetAllPossibleAssociatedStrategies"));
            var domain = composite.Text == null ? packageComponent : Class.Match(composite.Text).Groups[1].Value;

            return new PackageShape
            {
                PackageComponent = packageComponent,
                Family = "BioMA",
                Domain = domain,
                Method = ComponentDeclaration.DefaultMethod,
                Methods = new[] { ComponentDeclaration.DefaultMethod },
                Inputs = read.Where(r => !producedNames.Contains(r.Name))
                             .GroupBy(r => r.Name, StringComparer.Ordinal)
                             .Select(g => new ShapeVariable(g.Key, false, g.First().Category, "", ""))
                             .ToList(),
                Outputs = written.GroupBy(w => w.Name, StringComparer.Ordinal)
                                 .Select(g => new ShapeVariable(g.Key, false, g.First().Category, "", ""))
                                 .ToList(),
                Parameters = parameters,
            };
        }

        private static string Category(string domainClass)
        {
            foreach (var category in new[] { "State", "Rate", "Auxiliary", "Exogenous" })
                if (domainClass.EndsWith(category, StringComparison.Ordinal)) return category.ToLowerInvariant();
            return "";
        }

        // ------------------------------------------------------------------ shared

        /// <summary>The folder of the project that builds the package — under Code or Components —; null when none.</summary>
        public static string SourceFolder(string sourceRoot, string packageComponent) => FolderOf(sourceRoot, packageComponent);

        /// <summary>
        /// The folder whose project builds the assembly of that name: under the root, or under the
        /// <c>packages</c> folder beside it.
        /// </summary>
        private static string FolderOf(string sourceRoot, string packageComponent)
        {
            if (string.IsNullOrEmpty(sourceRoot) || !Directory.Exists(sourceRoot)) return null;

            var parent = Path.GetDirectoryName(Path.GetFullPath(sourceRoot).TrimEnd(Path.DirectorySeparatorChar));
            var componentsFolder = parent == null ? null : Path.Combine(parent, PackageLibrary.FolderName);
            var roots = componentsFolder != null && Directory.Exists(componentsFolder)
                ? new[] { sourceRoot, componentsFolder }
                : new[] { sourceRoot };

            foreach (var folder in roots.SelectMany(root => Directory.GetDirectories(root)))
                foreach (var project in Directory.GetFiles(folder, "*.csproj"))
                {
                    var declared = Regex.Match(File.ReadAllText(project), @"<AssemblyName>\s*([^<]+?)\s*</AssemblyName>");
                    var assembly = declared.Success ? declared.Groups[1].Value : Path.GetFileNameWithoutExtension(project);
                    if (string.Equals(assembly, packageComponent, StringComparison.OrdinalIgnoreCase)) return folder;
                }

            return null;
        }

        /// <summary>
        /// A unit as its code says it, header or not: its parameters (its public properties) and, in its daily calculation,
        /// what it reads of this step's exogenous, state and auxiliary, of the previous step's state (<c>s1.x</c>), and what it writes.
        /// </summary>
        private sealed class UnitCode
        {
            public HashSet<string> Properties { get; } = new(StringComparer.Ordinal);
            public List<(string Name, bool PreviousStep)> Reads { get; } = new();
            public HashSet<string> Writes { get; } = new(StringComparer.Ordinal);
            public HashSet<string> Computed { get; } = new(StringComparer.Ordinal);

            /// <summary>Every read, with what it is read from (ex, s, s1, a): an Init reads the exogenous it needs.</summary>
            public List<(string Name, string Owner)> ReadsOf { get; } = new();

            public static UnitCode Of(string text, string unitName, string method = "CalculateModel")
            {
                var unit = new UnitCode();
                var at = Regex.Match(text, @"public\s+class\s+" + Regex.Escape(unitName) + @"\b");
                var body = at.Success ? text.Substring(at.Index) : text;
                foreach (Match property in Regex.Matches(body, @"public\s+(?:[\w<>\[\],]+)\s+(\w+)\s*\{\s*get"))
                    unit.Properties.Add(property.Groups[1].Value);

                var daily = Regex.Match(body, @"void\s+" + Regex.Escape(method) + @"\s*\(") is { Success: true } m ? m.Index : -1;
                if (daily < 0) return unit;
                var calculation = body.Substring(daily);
                var next = Regex.Match(calculation.Substring(1), @"public\s+\w+\s+\w+\s*\(");
                if (next.Success) calculation = calculation.Substring(0, next.Index + 1);
                // comments out: a commented read is no read
                calculation = Regex.Replace(calculation, @"//[^\n]*", "");
                // its arguments named otherwise (sState, aAux): said back as s, s1, a, ex, r, by their type
                var signature = Regex.Match(calculation, @"\(([^)]*)\)");
                int states = 0;
                foreach (var argument in signature.Groups[1].Value.Split(','))
                {
                    var parts = Regex.Match(argument.Trim(), @"^(\w+)\s+(\w+)$");
                    if (!parts.Success) continue;
                    var (type, given) = (parts.Groups[1].Value, parts.Groups[2].Value);
                    var role = type.EndsWith("State", StringComparison.Ordinal) ? (states++ == 0 ? "s" : "s1")
                             : type.EndsWith("Auxiliary", StringComparison.Ordinal) ? "a"
                             : type.EndsWith("Exogenous", StringComparison.Ordinal) ? "ex"
                             : type.EndsWith("Rate", StringComparison.Ordinal) ? "r" : null;
                    if (role != null && role != given)
                        calculation = Regex.Replace(calculation, @"\b" + Regex.Escape(given) + @"\.", role + ".");
                }

                var written = new HashSet<string>(StringComparer.Ordinal);
                foreach (Match use in Regex.Matches(calculation, @"\b(ex|s1|s|a)\.(\w+)\b(?:\[\s*(\d+)\s*\])?(\s*(?:\[[^\]]*\])?\s*(?:=(?!=)|\.(?:Add|Insert|Clear|RemoveAt)\b))?"))
                {
                    var (owner, name, assigned) = (use.Groups[1].Value, use.Groups[2].Value, use.Groups[4].Success);
                    // one item of an exogenous list (cumulTT_Sowing[6]): linked on its own, the list's other items unread
                    if (!assigned && owner == "ex" && use.Groups[3].Success) name += "[" + use.Groups[3].Value + "]";
                    if (!assigned && !unit.ReadsOf.Contains((name, owner))) unit.ReadsOf.Add((name, owner));
                    if (assigned && owner is "s" or "a")
                    {
                        unit.Writes.Add(name);
                        written.Add(name);
                        continue;
                    }
                    if (assigned && owner == "ex")
                    {
                        // the composite working out an exogenous for its units (a difference of two it reads)
                        unit.Computed.Add(name);
                        written.Add(name);
                        continue;
                    }
                    if (assigned) continue;
                    bool previousStep = owner == "s1";
                    if (!previousStep && written.Contains(name)) continue;
                    if (!unit.Reads.Contains((name, previousStep))) unit.Reads.Add((name, previousStep));
                }
                return unit;
            }
        }

        /// <summary>
        /// A header its code contradicts: a variable it says the unit reads that the code never reads, or one it says the
        /// unit writes that the code never writes — names written by hand, out of step with the C#.
        /// </summary>
        private static bool Contradicts(Unit header, string text, string unitName, HashSet<string> properties)
        {
            var at = Regex.Match(text, @"public\s+class\s+" + Regex.Escape(unitName) + @"\b");
            var body = at.Success ? text.Substring(at.Index) : text;
            var daily = Regex.Match(body, @"void\s+CalculateModel\s*\(");
            if (!daily.Success) return false;
            var calculation = body.Substring(daily.Index);
            var next = Regex.Match(calculation.Substring(1), @"public\s+\w+\s+\w+\s*\(");
            if (next.Success) calculation = calculation.Substring(0, next.Index + 1);
            calculation = Regex.Replace(calculation, @"//[^\n]*", "");
            // a field the code reaches, of whatever object (ex., s., s1., r., a.)
            bool Reached(string name) => Regex.IsMatch(calculation, @"\.\s*" + Regex.Escape(name) + @"\b");
            foreach (var entry in header.Inputs)
            {
                if (entry["inputtype"] == "parameter" || properties.Contains(entry.Name)) continue;
                if (!Reached(entry.Name) && !(entry.Name.EndsWith("_t1", StringComparison.Ordinal) && Reached(entry.Name[..^3]))) return true;
            }
            return header.Outputs.Any(o => !Reached(o.Name));
        }

        /// <summary>The public properties of a unit's class: its parameters.</summary>
        private static HashSet<string> PropertiesOf(List<(string Path, string Text)> files, string unitName)
        {
            var file = files.FirstOrDefault(f => Regex.IsMatch(f.Text, @"public\s+class\s+" + Regex.Escape(unitName) + @"\b"));
            return file.Text == null ? new HashSet<string>(StringComparer.Ordinal) : UnitCode.Of(file.Text, unitName).Properties;
        }

        /// <summary>The properties of the package's state classes (<c>…State</c>).</summary>
        private static HashSet<string> StatesIn(List<(string Path, string Text)> own)
        {
            var states = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (_, text) in own)
                foreach (Match state in Regex.Matches(text, @"public\s+class\s+\w*State\b"))
                {
                    var body = text.Substring(state.Index);
                    var next = Regex.Match(body.Substring(1), @"public\s+class\s+\w+");
                    if (next.Success) body = body.Substring(0, next.Index + 1);
                    foreach (Match property in Regex.Matches(body, @"public\s+(?:[\w<>\[\],]+)\s+(\w+)\s*\{\s*get"))
                        states.Add(property.Groups[1].Value);
                }
            return states;
        }

        /// <summary>The type of each property of its classes, and the datatype its headers say of the others.</summary>
        private static Dictionary<string, string> TypesIn(List<(string Path, string Text)> own, Dictionary<string, Entry> said,
                                                          Dictionary<string, string> initTypes)
        {
            var types = new Dictionary<string, string>(initTypes, StringComparer.Ordinal);
            foreach (var (_, text) in own)
                foreach (Match property in Regex.Matches(text, @"public\s+([\w<>\[\],]+(?:\s*<[^>]*>)?)\s+(\w+)\s*\{\s*get"))
                    types.TryAdd(property.Groups[2].Value, property.Groups[1].Value);
            foreach (var (name, entry) in said)
                if (entry["datatype"].Length > 0) types.TryAdd(name, entry["datatype"]);
            return types;
        }

        private static string Strip(string name, string suffix) =>
            name.EndsWith(suffix, StringComparison.Ordinal) && name.Length > suffix.Length
                ? name.Substring(0, name.Length - suffix.Length)
                : name;

        private static PackageShape Failed(string packageComponent, string why) =>
            new() { PackageComponent = packageComponent, Problem = why };
    }
}
