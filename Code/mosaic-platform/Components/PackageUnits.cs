using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Mosaic.Registry;

namespace Mosaic.Components
{
    /// <summary>An <c>&lt;Arbitration&gt;</c> of a package's composition: what it asks, receives (with the package's default
    /// for each) and carries.</summary>
    public sealed record PackageArbitration(
        string Name, bool Repeatable, IReadOnlyList<string> Asks, IReadOnlyList<string> Receives, IReadOnlyList<string> Carries,
        IReadOnlyDictionary<string, string> Defaults);

    /// <summary>
    /// One unit of a package's composite, as MOSAIC calls it (crop2ml-scission.md, rule 8 bis).
    /// <see cref="Inputs"/>: the composite's variables it reads from outside (an InputLink); <see cref="Reads"/> and
    /// <see cref="Writes"/>: all it reads and writes, by name, the composite's variables being shared by name.
    /// </summary>
    public sealed record PackageUnit(string Name, IReadOnlySet<string> Inputs, IReadOnlySet<string> Reads, IReadOnlySet<string> Writes)
    {
        /// <summary>The repeatable arbitration it is a take of: it reads one of its received inputs itself. Null: called once.</summary>
        public PackageArbitration Repeats { get; init; }

        /// <summary>
        /// It rewrites nothing: no reserve, nothing it reads. Called again, it changes nothing of the package — a count, an
        /// offer —; the host may call it again before each round that reads what it writes (the published model counts
        /// the leaves' nitrogen again before each round, <c>Shoot.Grow</c>).
        /// </summary>
        public bool Recallable { get; init; }
    }

    /// <summary>A package as MOSAIC calls it: its units in the composite's call order, its arbitrations.</summary>
    /// <summary>A parameter as a CROP2ML unit declares it: unit, description, default, bounds, category, and the unit.</summary>
    public sealed record PackageParameter(string Unit, string Description, double? Default, double? Min, double? Max,
                                          string Category, string DeclaredBy);

    public sealed record PackageLayout(IReadOnlyList<PackageUnit> Units, IReadOnlyList<PackageArbitration> Arbitrations)
    {
        public static readonly PackageLayout None = new(Array.Empty<PackageUnit>(), Array.Empty<PackageArbitration>());

        /// <summary>
        /// The CROP2ML category of each variable its units output (<c>variablecategory</c>: state, rate, auxiliary), by
        /// name: the composite's variables are shared by name.
        /// </summary>
        public IReadOnlyDictionary<string, string> Categories { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>
        /// What its units say of each variable they output, by name: its unit and its description — the definition of the
        /// kiosk key a component publishes it under.
        /// </summary>
        public IReadOnlyDictionary<string, (string Unit, string Description)> Definitions { get; init; } =
            new Dictionary<string, (string, string)>(StringComparer.Ordinal);

        /// <summary>The unit its units expect of each variable they read (not the parameters), by name.</summary>
        public IReadOnlyDictionary<string, string> InputUnits { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>
        /// Each parameter of its units (<c>inputtype="parameter"</c>), by name, as the first unit that declares it says it: what
        /// the package defines of a parameter (<see cref="ParameterDefinitions"/>).
        /// </summary>
        public IReadOnlyDictionary<string, PackageParameter> Parameters { get; init; } = new Dictionary<string, PackageParameter>(StringComparer.Ordinal);

        /// <summary>
        /// The datatype (DOUBLE, BOOLEAN, DOUBLELIST…) of each variable its units declare, input or output, by name: what a
        /// link hands it must be of that type (<see cref="PackageIntegration"/>).
        /// </summary>
        public IReadOnlyDictionary<string, string> Datatypes { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>
        /// The yesterdays (<c>X_t1</c>) a unit's algorithm reads, by unit: each is carried by the host or read from the
        /// board, or it is its default every morning. An <c>X_t1</c> only declared, never read, is not one.
        /// </summary>
        /// <summary>What the composite takes in (its InputLinks' sources, parameters included) and gives out (its OutputLinks' targets), in their order.</summary>
        public IReadOnlyList<string> CompositeInputs { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> CompositeOutputs { get; init; } = Array.Empty<string>();

        public IReadOnlyDictionary<string, IReadOnlyList<string>> PreviousSteps { get; init; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

        /// <summary>
        /// The states the host carries each morning, as the package says them: every <c>X_t1</c> its composite takes in
        /// whose <c>X</c> it gives out itself — the previous step's value of its own state —, in the composite's order; copied
        /// (<see cref="ComponentCarry.Copy"/>) when a list, which its units change in place. Never written in a registry.
        /// </summary>
        public IReadOnlyList<ComponentCarry> CarriedFromPreviousStep
        {
            get
            {
                var own = new HashSet<string>(CompositeOutputs, StringComparer.Ordinal);
                foreach (var unit in Units) own.UnionWith(unit.Writes);
                bool IsList(string v) => Datatypes.TryGetValue(v, out var t) && (t.Contains("LIST") || t.Contains("ARRAY"));
                return CompositeInputs
                    .Where(n => n.EndsWith("_t1", StringComparison.Ordinal) && !Parameters.ContainsKey(n) && own.Contains(n[..^3]))
                    .Select(n => new ComponentCarry(n[..^3], IsList(n[..^3]) || (!Datatypes.ContainsKey(n[..^3]) && IsList(n))))
                    .ToList();
            }
        }

        /// <summary>Cut at an arbitration: its component is called unit by unit in a composite.</summary>
        public bool IsCut => Arbitrations.Count > 0;

        /// <summary>The component's reserves: what any of its repeatable arbitrations carries from take to take.</summary>
        public IReadOnlySet<string> Carried =>
            Arbitrations.Where(a => a.Repeatable).SelectMany(a => a.Carries).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// The units of a package, read from its composition (<c>packages/&lt;package&gt;/crop2ml/composition.*.xml</c>) and
    /// its units' XML, in the order its composite's C# calls them (<c>_&lt;unit&gt;.CalculateModel(</c>, as
    /// <c>crop2ml_check.py</c> reads it). The definition comes from the CROP2ML XML (the component defines its parameters, 26 nov.
    /// 2026): nothing of it is written in the registry.
    /// </summary>
    public static class PackageUnits
    {
        private static readonly Dictionary<string, (string Stamp, PackageLayout Layout)> _cache = new(StringComparer.Ordinal);

        /// <summary>The package's composition file, or null when the package has none (a BioMA package, a host step).</summary>
        public static string CompositionOf(string packageComponent)
        {
            var root = PackageLibrary.Root();
            if (root == null || string.IsNullOrWhiteSpace(packageComponent)) return null;
            var folder = Path.Combine(root, packageComponent.Trim(), "crop2ml");
            if (!Directory.Exists(folder)) return null;
            var files = Directory.GetFiles(folder, "composition.*.xml");
            return files.Length == 1 ? files[0] : null;
        }

        /// <summary>The package, unit by unit; <see cref="PackageLayout.None"/> when it has no composition.</summary>
        public static PackageLayout Of(string packageComponent)
        {
            var file = CompositionOf(packageComponent);
            if (file == null) return PackageLayout.None;
            var folder = Path.GetDirectoryName(file);
            var cs = Path.Combine(Path.GetDirectoryName(folder), "src", "cs");
            var stamp = string.Join("|", new[] { file }.Concat(Directory.GetFiles(folder, "unit.*.xml"))
                                                       .Concat(Directory.Exists(cs) ? Directory.GetFiles(cs, "*Component.cs", SearchOption.AllDirectories) : Array.Empty<string>())
                                                       .Select(f => File.GetLastWriteTimeUtc(f).Ticks));
            lock (_cache)
            {
                if (_cache.TryGetValue(file, out var cached) && cached.Stamp == stamp) return cached.Layout;
                var root = XDocument.Load(file).Root;
                var units = new Dictionary<string, (List<string> Ins, List<string> Outs)>(StringComparer.Ordinal);
                var categories = new Dictionary<string, string>(StringComparer.Ordinal);
                var definitions = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
                var inputUnits = new Dictionary<string, string>(StringComparer.Ordinal);
                var parameters = new Dictionary<string, PackageParameter>(StringComparer.Ordinal);
                var datatypes = new Dictionary<string, string>(StringComparer.Ordinal);
                var previousSteps = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
                foreach (var m in root.Descendants("Model"))
                {
                    var name = (string)m.Attribute("name");
                    var path = Path.Combine(folder, (string)m.Attribute("filename") ?? $"unit.{name}.xml");
                    if (string.IsNullOrEmpty(name) || !File.Exists(path)) continue;
                    var unit = XDocument.Load(path).Root;
                    units[name] = (unit.Element("Inputs")?.Elements("Input").Where(i => (string)i.Attribute("inputtype") != "parameter")
                                       .Select(i => (string)i.Attribute("name")).ToList() ?? new List<string>(),
                                   unit.Element("Outputs")?.Elements("Output").Select(o => (string)o.Attribute("name")).ToList() ?? new List<string>());
                    foreach (var o in unit.Element("Outputs")?.Elements("Output") ?? Enumerable.Empty<XElement>())
                        if ((string)o.Attribute("name") is { Length: > 0 } output && (string)o.Attribute("variablecategory") is { Length: > 0 } category)
                            categories.TryAdd(output, category);
                    foreach (var o in unit.Element("Outputs")?.Elements("Output") ?? Enumerable.Empty<XElement>())
                        if ((string)o.Attribute("name") is { Length: > 0 } output)
                            definitions.TryAdd(output, (((string)o.Attribute("unit") ?? "").Trim(), ((string)o.Attribute("description") ?? "").Trim()));
                    foreach (var i in unit.Element("Inputs")?.Elements("Input") ?? Enumerable.Empty<XElement>())
                        if ((string)i.Attribute("inputtype") != "parameter" && (string)i.Attribute("name") is { Length: > 0 } input
                            && ((string)i.Attribute("unit") ?? "").Trim() is { Length: > 0 } inputUnit)
                            inputUnits.TryAdd(input, inputUnit);
                    foreach (var i in unit.Element("Inputs")?.Elements("Input") ?? Enumerable.Empty<XElement>())
                        if ((string)i.Attribute("inputtype") == "parameter" && (string)i.Attribute("name") is { Length: > 0 } parameter)
                            parameters.TryAdd(parameter, new PackageParameter(((string)i.Attribute("unit") ?? "").Trim(),
                                ((string)i.Attribute("description") ?? "").Trim(), Number(i, "default"), Number(i, "min"), Number(i, "max"),
                                ((string)i.Attribute("parametercategory") ?? "").Trim(), name));
                    foreach (var v in (unit.Element("Inputs")?.Elements("Input") ?? Enumerable.Empty<XElement>())
                                      .Concat(unit.Element("Outputs")?.Elements("Output") ?? Enumerable.Empty<XElement>()))
                        if ((string)v.Attribute("name") is { Length: > 0 } variable && (string)v.Attribute("datatype") is { Length: > 0 } datatype)
                            datatypes.TryAdd(variable, datatype.Trim().ToUpperInvariant());
                    // the yesterdays its algorithm reads
                    var algorithm = unit.Elements("Algorithm").Select(a => (string)a.Attribute("filename")).FirstOrDefault(f => !string.IsNullOrEmpty(f));
                    var code = algorithm != null && File.Exists(Path.Combine(folder, algorithm)) ? File.ReadAllText(Path.Combine(folder, algorithm)) : null;
                    previousSteps[name] = (unit.Element("Inputs")?.Elements("Input") ?? Enumerable.Empty<XElement>())
                        .Select(i => (string)i.Attribute("name")).Where(n => n != null && n.EndsWith("_t1", StringComparison.Ordinal))
                        .Where(n => code == null || System.Text.RegularExpressions.Regex.IsMatch(code, @"\b" + System.Text.RegularExpressions.Regex.Escape(n) + @"\b"))
                        .ToList();
                }
                // the composite's own names: what its links take in and give out, of the type of the unit's variable
                foreach (var l in root.Descendants("InputLink"))
                    if ((string)l.Attribute("source") is { Length: > 0 } source && datatypes.TryGetValue(AfterDot((string)l.Attribute("target")), out var type))
                        datatypes.TryAdd(source, type);
                foreach (var l in root.Descendants("OutputLink"))
                    if ((string)l.Attribute("target") is { Length: > 0 } target && datatypes.TryGetValue(AfterDot((string)l.Attribute("source")), out var type))
                        datatypes.TryAdd(target, type);
                var layout = Read(root, units, CallOrder(cs, units.Keys)) with
                {
                    Categories = categories, Definitions = definitions, InputUnits = inputUnits, Parameters = parameters,
                    Datatypes = datatypes, PreviousSteps = previousSteps,
                    CompositeInputs = root.Descendants("InputLink").Select(l => (string)l.Attribute("source")).Where(s => !string.IsNullOrEmpty(s))
                                          .Distinct(StringComparer.Ordinal).ToList(),
                    CompositeOutputs = root.Descendants("OutputLink").Select(l => (string)l.Attribute("target")).Where(s => !string.IsNullOrEmpty(s))
                                           .Distinct(StringComparer.Ordinal).ToList(),
                };
                _cache[file] = (stamp, layout);
                return layout;
            }
        }

        public static bool IsCut(string packageComponent) => Of(packageComponent).IsCut;

        private static string AfterDot(string path) { var p = path ?? ""; int dot = p.IndexOf('.'); return dot < 0 ? p : p.Substring(dot + 1); }

        private static double? Number(XElement input, string attribute) =>
            double.TryParse((string)input.Attribute(attribute), System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : null;

        /// <summary>The units in the order the composite's C# calls them, or empty when no *Component.cs calls them all.</summary>
        private static List<string> CallOrder(string cs, IEnumerable<string> names)
        {
            if (!Directory.Exists(cs)) return new List<string>();
            var lower = names.ToDictionary(n => n.ToLowerInvariant(), n => n, StringComparer.Ordinal);
            foreach (var f in Directory.GetFiles(cs, "*Component.cs", SearchOption.AllDirectories))
            {
                var seen = new List<string>();
                foreach (Match m in Regex.Matches(File.ReadAllText(f), @"\b_(\w+)\s*\.\s*CalculateModel\s*\("))
                    if (lower.TryGetValue(m.Groups[1].Value.ToLowerInvariant(), out var n) && !seen.Contains(n)) seen.Add(n);
                if (seen.Count == lower.Count) return seen;
            }
            return new List<string>();
        }

        internal static PackageLayout Read(XElement root, IReadOnlyDictionary<string, (List<string> Ins, List<string> Outs)> declared,
                                           IReadOnlyList<string> callOrder)
        {
            if (root == null) return PackageLayout.None;
            static string UnitOf(string path) => (path ?? "").Split('.')[0];
            static string VarOf(string path) { var p = path ?? ""; int dot = p.IndexOf('.'); return dot < 0 ? p : p.Substring(dot + 1); }

            var models = root.Descendants("Model").Select(m => (string)m.Attribute("name")).Where(n => !string.IsNullOrEmpty(n)).ToList();
            var order = callOrder.Count == models.Count ? callOrder.ToList() : models;

            var arbitrations = root.Descendants("Arbitration").Select(e => new PackageArbitration(
                (string)e.Attribute("name"),
                string.Equals((string)e.Attribute("repeatable"), "true", StringComparison.OrdinalIgnoreCase),
                e.Elements("Asks").Select(a => (string)a.Attribute("output")).ToList(),
                e.Elements("Receives").Select(a => (string)a.Attribute("input")).ToList(),
                e.Elements("Carries").Select(a => (string)a.Attribute("variable")).ToList(),
                e.Elements("Receives").Where(a => a.Attribute("default") != null)
                 .ToDictionary(a => (string)a.Attribute("input"), a => (string)a.Attribute("default"), StringComparer.Ordinal))).ToList();
            var carried = arbitrations.Where(a => a.Repeatable).SelectMany(a => a.Carries).ToHashSet(StringComparer.Ordinal);

            var inputs = models.ToDictionary(m => m, _ => new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
            var reads = models.ToDictionary(m => m, _ => new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
            var writes = models.ToDictionary(m => m, _ => new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
            // unit -> the units it is linked from on a value that is no reserve
            foreach (var m in models.Where(declared.ContainsKey))
            {
                reads[m].UnionWith(declared[m].Ins);
                writes[m].UnionWith(declared[m].Outs);
            }
            foreach (var l in root.Descendants("InputLink"))
            {
                var target = (string)l.Attribute("target");
                if (!inputs.TryGetValue(UnitOf(target), out var set)) continue;
                set.Add(VarOf(target));
                reads[UnitOf(target)].Add(VarOf(target));
            }
            foreach (var l in root.Descendants("InternalLink"))
            {
                string source = (string)l.Attribute("source"), target = (string)l.Attribute("target");
                if (!reads.ContainsKey(UnitOf(target)) || !writes.ContainsKey(UnitOf(source))) continue;
                reads[UnitOf(target)].Add(VarOf(target));
                writes[UnitOf(source)].Add(VarOf(source));
            }
            foreach (var l in root.Descendants("OutputLink"))
            {
                var source = (string)l.Attribute("source");
                if (writes.TryGetValue(UnitOf(source), out var set)) set.Add(VarOf(source));
            }

            PackageArbitration ReadBy(string unit, bool repeatable) =>
                arbitrations.FirstOrDefault(a => a.Repeatable == repeatable && a.Receives.Any(inputs[unit].Contains));
            var repeated = models.Where(m => ReadBy(m, true) != null).ToHashSet(StringComparer.Ordinal);
            return new PackageLayout(order.Select(m => new PackageUnit(m, inputs[m], reads[m], writes[m])
            {
                Repeats = repeated.Contains(m) ? ReadBy(m, true) : null,
                Recallable = !repeated.Contains(m) && !writes[m].Overlaps(carried) && !writes[m].Overlaps(reads[m]),
            }).ToList(), arbitrations);
        }

        /// <summary>
        /// The composite's variable a branchement's <c>var</c> names: <c>s1.X</c> is the previous step's X (<c>X_t1</c>), an
        /// element (<c>X[2]</c>) is X, a domain object's prefix is dropped.
        /// </summary>
        public static string CompositeVariable(string var)
        {
            var v = (var ?? "").Trim();
            int bracket = v.IndexOf('[');
            if (bracket >= 0) v = v.Substring(0, bracket);
            if (v.StartsWith("s1.", StringComparison.Ordinal)) return v.Substring(3) + "_t1";
            foreach (var prefix in new[] { "s.", "r.", "a.", "ex." })
                if (v.StartsWith(prefix, StringComparison.Ordinal)) return v.Substring(prefix.Length);
            return v;
        }
    }
}
