using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

using Mosaic.Checks;
using Mosaic.Project;
using Mosaic.Registry;

namespace Mosaic.Orchestration
{
    /// <summary>
    /// The components a project runs: a .model.xml file, named by the project like its other files, listing
    /// components of the registry by name. That list IS the project's model — no structure, no
    /// configuration besides it.
    ///
    /// <para><b>Found through the project.</b> The document names it (<c>model</c>). When it
    /// names none, the project has no model and runs nothing: <see cref="StartFrom"/> gives it one. The file then goes
    /// beside the project under the project's name, and the project's document names it once saved.</para>
    ///
    /// <para><b>A list, and nothing else.</b> The order of the step is derived from the links; a component runs
    /// only on the steps its own conditions hold. A file of the older form, its components in <c>&lt;step&gt;</c> or
    /// <c>&lt;phase&gt;</c> elements, is read as the list of its components and marked <see cref="WrittenInSteps"/>:
    /// the flags of its steps would be lost, so a run refuses it rather than run it otherwise.</para>
    ///
    /// <para><b>Or what differs from a model of the registry.</b> <c>&lt;model base="Wheat"&gt;</c> starts from that
    /// model (its .model.xml beside the registry) and says only what changes: a component added, a component of the base switched
    /// off (<c>&lt;component name="X" off="true" /&gt;</c>), a setting said otherwise — the others are the base's. The model is
    /// written once, in the registry; a project, or a modeler, writes its differences (11 Dec. 2026). Saved, such a file
    /// is written again as differences.</para>
    /// </summary>
    public sealed class ComponentSelection
    {
        public const string Extension = ".model.xml";

        /// <summary>A model's name from its file's: <c>Wheat.model.xml</c> → <c>Wheat</c>.</summary>
        public static string NameOf(string file)
        {
            var name = Path.GetFileName(file ?? "");
            return name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) ? name[..^Extension.Length] : name;
        }

        private readonly List<string> _active = new();
        private List<string> _seeds = new();

        private ComponentSelection(string location, bool named)
        {
            Location = location;
            NamedByProject = named;
        }

        /// <summary>Where it is written to, and read from once it exists.</summary>
        public string Location { get; }

        /// <summary>Whether it is a model: it starts from one, or lists components of its own.</summary>
        public bool HasModel => Base != null || _active.Count > 0;

        /// <summary>False until the project names the file.</summary>
        public bool NamedByProject { get; private set; }

        /// <summary>The model of the registry it starts from (<c>base="Wheat"</c>); null for a full list.</summary>
        public string Base { get; private set; }

        /// <summary>Its own version, as a model (<c>&lt;model version="1.0"&gt;</c>); null when it says none.</summary>
        public string Version { get; private set; }

        /// <summary>
        /// The version of its base it was written for (<c>baseVersion="1.0"</c>), pinned when it starts from the model; null
        /// for a file that pins none.
        /// </summary>
        public string BaseVersion { get; private set; }

        /// <summary>The version of its base as installed now; null without a base or when the base says none.</summary>
        public string BaseVersionInstalled => _base?.Version;

        /// <summary>What has changed under it: the base's version is not the one it pins; null when nothing has.</summary>
        public string Drift =>
            Base != null && BaseVersion != null && BaseVersion != BaseVersionInstalled
                ? $"written for the model {Base} {BaseVersion}, which is now {BaseVersionInstalled ?? "without a version"}: its results may differ."
                : null;

        // the base as it reads, never changed: what Save writes the differences against
        private ComponentSelection _base;

        private readonly List<string> _files = new();

        /// <summary>Every file read to make it: its base's (and theirs), then its own.</summary>
        public IReadOnlyList<string> Files => _files;

        private readonly List<string> _problems = new();

        /// <summary>What it says that its base makes meaningless — a component switched off that the base does not run.</summary>
        public IReadOnlyList<string> Problems => _problems;

        /// <summary>The components it runs, each once, in the order the file names them.</summary>
        public IReadOnlyList<string> Active => _active;

        /// <summary>The configurations put on the board before anything is initialised (seed).</summary>
        public IReadOnlyList<string> Seeds => _seeds;

        private readonly List<MosaicCompositeDeclaration> _composites = new();

        /// <summary>
        /// The MOSAIC composites the step names (<c>&lt;composite name arbitrator&gt;&lt;call component units/&gt;&lt;round name/&gt;…&lt;/composite&gt;</c>):
        /// an arbitrator and the entries of its participants, run in the order written (<see cref="MosaicComposite"/>). Their components are of the step
        /// without being listed again.
        /// </summary>
        public IReadOnlyList<MosaicCompositeDeclaration> Composites => _composites;

        /// <summary>The components the step runs: those it lists, and those its composites name.</summary>
        public IReadOnlyCollection<string> Running =>
            _active.Concat(_composites.SelectMany(c => new[] { c.Arbitrator }.Concat(c.Participants)))
                   .Where(n => !string.IsNullOrWhiteSpace(n)).ToHashSet(StringComparer.Ordinal);

        private readonly List<BalanceCheck> _checks = new();

        /// <summary>The matters whose balance the model has checked at every step (<c>&lt;check balance="nitrogen" unit="g/m2" /&gt;</c>).</summary>
        public IReadOnlyList<BalanceCheck> Checks => _checks;

        private readonly List<KeyValuePair<string, string>> _options = new();

        /// <summary>
        /// The model's options, by name, as the selection sets them (<c>&lt;option name="UseTAir" value="true" /&gt;</c>):
        /// said with the components they concern.
        /// </summary>
        public IReadOnlyList<KeyValuePair<string, string>> Options => _options;

        /// <summary>An option set, or removed when its value is empty.</summary>
        public void SetOption(string name, string value)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return;
            int at = _options.FindIndex(o => o.Key == name);
            if (string.IsNullOrWhiteSpace(value))
            {
                if (at >= 0) _options.RemoveAt(at);
                return;
            }
            var option = new KeyValuePair<string, string>(name, value.Trim());
            if (at >= 0) _options[at] = option;
            else _options.Add(option);
        }

        // <species name> elements, one a species: the values of the model's parameters
        private readonly List<XElement> _parameters = new();

        /// <summary>The values the model's parameters start from, species by species (<c>&lt;parameters&gt;</c>); its base's under its own.</summary>
        public ModelParameters Parameters => new(_parameters);

        // <calendar species name> elements: how the model's phenology reaches the stages of a calendar, species by species
        private readonly List<XElement> _calendars = new();

        /// <summary>How the model's phenology reaches the stages of the registry's calendars (<see cref="PhenologyBridge"/>); its base's under its own.</summary>
        public PhenologyBridge Phenology => PhenologyBridge.Read(_calendars);

        /// <summary>The model's <c>&lt;calendar&gt;</c> elements as said, its base's under its own: the stages and moments it adds to a calendar (<see cref="StageCalendarRegistry"/>).</summary>
        public IReadOnlyList<XElement> CalendarElements => _calendars;

        // <grows species> elements: the species the model grows, and how — its parameter files, its calendar, its irrigation window
        private readonly List<XElement> _grows = new();

        /// <summary>The species the model grows (<c>&lt;grows species&gt;</c>), its base's under its own: read by <see cref="Mosaic.Registry.SpeciesRegistry"/>.</summary>
        public IReadOnlyList<XElement> Grows => _grows;

        private readonly List<StressLift> _lifts = new();

        /// <summary>
        /// The stresses the model can lift, and the switch of the step that lifts each (<c>&lt;lifts stress="water"
        /// key="stress.is_unlimited_water" /&gt;</c>), its base's under its own: what a line of outputs may ask
        /// “with unlimited …”. The platform runs the step again with the switch on; the model says which switches it has.
        /// </summary>
        public IReadOnlyList<StressLift> Lifts => _lifts;

        private static string GrowsKey(XElement grows) => ((string)grows.Attribute("species") ?? "").Trim().ToLowerInvariant();

        private static (string, string) CalendarKey(XElement calendar) =>
            (((string)calendar.Attribute("species") ?? "").Trim().ToLowerInvariant(), ((string)calendar.Attribute("name") ?? "").Trim().ToLowerInvariant());

        private readonly Dictionary<string, List<XElement>> _settings = new(StringComparer.Ordinal);

        /// <summary>
        /// What the step says of a component the registry leaves to it (<c>day="true"</c>): under the component's name, the
        /// <c>&lt;param&gt;</c> and <c>&lt;in&gt;</c> of this step — the species' switch, a read of the previous step or of this step.
        /// <code>&lt;component name="Irradiance"&gt;&lt;param name="useSunShade" value="0" /&gt;&lt;/component&gt;</code>
        /// </summary>
        public IReadOnlyDictionary<string, List<XElement>> Settings => _settings;

        // a composition's units, set by the step under the composition: <component name="Meteo"><unit name="Meteorology">…
        private readonly Dictionary<string, Dictionary<string, List<XElement>>> _unitSettings = new(StringComparer.Ordinal);

        /// <summary>
        /// The components of the step as it runs them: each one the registry leaves settings to, a copy with this step's.
        /// A setting is matched by its parameter's name, or its entry's var (its key when it has no var). What the
        /// registry leaves to the step and the step does not say, and what the step says of an entry the registry does
        /// not leave to it, are refused.
        /// </summary>
        public List<ComponentDeclaration> Settle(IEnumerable<ComponentDeclaration> components, List<string> problems, string composite = null)
        {
            var settled = new List<ComponentDeclaration>();
            foreach (var component in components)
            {
                List<XElement> said = null;
                if (composite == null) _settings.TryGetValue(component.Name, out said);
                else if (_unitSettings.TryGetValue(composite, out var units)) units.TryGetValue(component.Name, out said);
                said ??= new List<XElement>();
                if (said.Count == 0 && component.Inputs.All(i => !i.ByStep) && component.Parameters.All(p => !p.ByStep))
                {
                    settled.Add(component);
                    continue;
                }

                var copy = component.Copy();
                var used = new HashSet<XElement>();
                for (int i = 0; i < copy.Parameters.Count; i++)
                {
                    var p = copy.Parameters[i];
                    if (!p.ByStep) continue;
                    var setting = said.FirstOrDefault(e => e.Name.LocalName == "param" && (string)e.Attribute("name") == p.Name);
                    if (setting == null) { problems.Add($"“{component.Name}”: the step does not set the parameter “{p.Name}”."); continue; }
                    copy.Parameters[i] = ComponentRegistry.ReadParameter(setting) with { ByStep = false, SetByModel = true };
                    used.Add(setting);
                }
                for (int i = 0; i < copy.Inputs.Count; i++)
                {
                    var input = copy.Inputs[i];
                    if (!input.ByStep) continue;
                    var setting = said.FirstOrDefault(e => e.Name.LocalName == "in" && SameEntry(e, input));
                    if (setting == null) { problems.Add($"“{component.Name}”: the step does not set the input “{input.Var ?? input.Key}”."); continue; }
                    copy.Inputs[i] = ComponentRegistry.ReadInput(setting) with { ByStep = false };
                    used.Add(setting);
                }
                // an input the registry links to a key, which the step says otherwise: held at a value or at a definition
                // of the project (the step runs without its writer), or linked to another key; said in the plan
                for (int i = 0; i < copy.Inputs.Count; i++)
                {
                    var input = copy.Inputs[i];
                    if (input.ByStep || input.Condition || string.IsNullOrWhiteSpace(input.Key) || string.IsNullOrWhiteSpace(input.Var)) continue;
                    var setting = said.FirstOrDefault(e => !used.Contains(e) && e.Name.LocalName == "in"
                                                           && (string)e.Attribute("var") == input.Var);
                    if (setting == null) continue;
                    var key = (string)setting.Attribute("key");
                    if (setting.Attribute("value") != null || setting.Attribute("project") != null)
                        copy.Inputs[i] = input with { Key = "", PreviousStep = false, Value = (string)setting.Attribute("value"),
                                                      Project = (string)setting.Attribute("project"), Transform = null,
                                                      Init = false, Until = null, When = null, HeldFrom = input.Key };
                    else if (!string.IsNullOrWhiteSpace(key))
                        copy.Inputs[i] = input with { Key = key.Trim(), PreviousStep = (bool?)setting.Attribute("yesterday") ?? false,
                                                      RelinkedFrom = input.Key,
                                                      // what it takes while no component of the step writes that key
                                                      Default = (string)setting.Attribute("default") ?? input.Default };
                    else continue;
                    used.Add(setting);
                }
                foreach (var stray in said.Where(e => !used.Contains(e) && !Retired.Contains((string)e.Attribute("var") ?? "")))
                    problems.Add($"“{component.Name}”: the step sets “{(string)stray.Attribute("name") ?? (string)stray.Attribute("var") ?? (string)stray.Attribute("key")}”, "
                                 + "which the registry does not leave to it (day=\"true\"), nor links to a key the step could hold or link otherwise.");
                settled.Add(copy);
            }
            return settled;
        }

        /// <summary>
        /// Entries the registry no longer has, which older .model.xml files still set: ignored rather than refused, so that
        /// those steps still run. Meteorology_calculateHourly was set per species and read by no computation.
        /// </summary>
        private static readonly HashSet<string> Retired = new(StringComparer.Ordinal) { "Meteorology_calculateHourly" };

        private static bool SameEntry(XElement setting, ComponentInput input)
        {
            var var = (string)setting.Attribute("var");
            return !string.IsNullOrWhiteSpace(input.Var)
                ? var == input.Var
                : string.IsNullOrWhiteSpace(var) && (string)setting.Attribute("key") == input.Key;
        }

        /// <summary>Written in the older form, in steps: its components are listed, its steps' flags are not kept.</summary>
        public bool WrittenInSteps { get; private set; }

        /// <summary>A .model.xml read as it is — the one a run names rather than the project's.</summary>
        public static ComponentSelection At(string location)
        {
            var selection = new ComponentSelection(Path.GetFullPath(location), true);
            selection.Read();
            return selection;
        }

        /// <summary>The model of the project at that path, which names it so (<c>model</c> of its document; empty or “?” for none).</summary>
        public static ComponentSelection ForProject(string projectPath, string named)
        {
            named = named?.Trim();
            if (named is "" or "?") named = null;
            // naming none, it has no model: empty, until one is chosen
            if (named == null) return new ComponentSelection(FreeLocation(projectPath), false);

            var selection = new ComponentSelection(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(projectPath) ?? "", named)), true);
            selection.Read();
            return selection;
        }

        /// <summary>Where the model of a project that names none will be written: under its name — a file already there, which it does not name, is not written over.</summary>
        private static string FreeLocation(string projectPath)
        {
            var stem = Path.Combine(Path.GetDirectoryName(projectPath) ?? "", Mosaic.Project.ExperimentDocument.Stem(projectPath));
            var location = stem + Extension;
            for (int i = 2; File.Exists(location); i++) location = $"{stem}-{i}{Extension}";
            return location;
        }

        /// <summary>The project starts from the model of that name and changes nothing of it yet. Only a project without a model.</summary>
        public void StartFrom(string model)
        {
            if (HasModel) throw new InvalidOperationException($"The project already has a model: {Location}.");
            var file = DeclaredStep.ModelFile(model, Location);
            if (!File.Exists(file)) throw new FileNotFoundException($"Model “{model}” not found: {file}.");
            Base = model;
            _base = At(file);
            BaseVersion = _base.Version;
            Take(_base);
        }

        /// <summary>The .model.xml of a project that starts from the model of that name and changes nothing of it.</summary>
        public static XDocument StartingFrom(string model)
        {
            var selection = new ComponentSelection("", true);
            selection.StartFrom(model);
            return selection.Document();
        }

        private void Read() => Read(new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        private void Read(HashSet<string> seen)
        {
            if (!File.Exists(Location)) return;
            if (!seen.Add(Path.GetFullPath(Location)))
                throw new InvalidOperationException($"{Location} is, through its bases, its own base.");
            var root = XDocument.Load(Location).Root;
            if (root == null) return;
            if (root.Name.LocalName != "model" || root.Elements("module").Any())
                throw new InvalidDataException($"{Location} is no model: its root is <{root.Name.LocalName}>, where <model> and its <component> elements are expected.");

            var baseName = ((string)root.Attribute("base"))?.Trim();
            Base = string.IsNullOrEmpty(baseName) ? null : baseName;
            Version = ((string)root.Attribute("version"))?.Trim() is { Length: > 0 } version ? version : null;
            BaseVersion = ((string)root.Attribute("baseVersion"))?.Trim() is { Length: > 0 } pinned ? pinned : null;
            if (Base != null)
            {
                var file = DeclaredStep.ModelFile(Base, Location);
                if (!File.Exists(file))
                    throw new FileNotFoundException($"{Location} starts from the model “{Base}”, not found beside the registry: {file}.");
                _base = new ComponentSelection(file, true);
                _base.Read(seen);
                Take(_base);
            }
            _files.Add(Path.GetFullPath(Location));

            foreach (var seed in root.Elements("seed"))
            {
                var name = ((string)seed.Attribute("name"))?.Trim();
                if (string.IsNullOrEmpty(name)) continue;
                if (Off(seed)) _seeds.Remove(name);
                else if (!_seeds.Contains(name)) _seeds.Add(name);
            }
            foreach (var option in root.Elements("option"))
                SetOption((string)option.Attribute("name"), (string)option.Attribute("value"));

            var steps = root.Elements().Where(e => e.Name.LocalName is "step" or "phase").ToList();
            WrittenInSteps = WrittenInSteps || steps.Count > 0;
            if (steps.Count > 0) _active.AddRange(steps.SelectMany(Names).Distinct(StringComparer.Ordinal));
            foreach (var component in root.Elements("component"))
            {
                var name = ((string)component.Attribute("name"))?.Trim();
                if (string.IsNullOrEmpty(name)) continue;
                if (!Off(component))
                {
                    if (!_active.Contains(name)) _active.Add(name);
                    continue;
                }
                if (!_active.Contains(name))
                    _problems.Add(Base == null
                        ? $"“{name}” is switched off, in a file that starts from no model (base=\"…\")."
                        : $"“{name}” is switched off, but the model {Base} does not run it.");
                Remove(name);
            }
            foreach (var composite in root.Elements("composite").Where(Off))
            {
                var name = ((string)composite.Attribute("name") ?? "").Trim();
                if (_composites.RemoveAll(c => c.Name == name) == 0)
                    _problems.Add($"The composite “{name}” is switched off, but {(Base == null ? "the file starts from no model" : $"the model {Base} does not run it")}.");
            }
            foreach (var composite in root.Elements("composite").Where(c => !Off(c)))
            {
                var name = ((string)composite.Attribute("name") ?? "").Trim();
                if (composite.Attribute("day") != null)
                    _problems.Add($"The composite “{name}” names the package of its step (day=\"{(string)composite.Attribute("day")}\"): its step is now written in it (<Calls>…</Calls>).");
                if (composite.Element("Day") != null)
                    _problems.Add($"The composite “{name}” writes its step in a <Day>: take that tag off, what it holds goes straight into the <composite>.");
                int at = _composites.FindIndex(c => c.Name == name);
                if (at >= 0) _composites.RemoveAt(at);
                _composites.Insert(at >= 0 ? at : _composites.Count, new MosaicCompositeDeclaration(
                    ((string)composite.Attribute("name") ?? "").Trim(),
                    ((string)composite.Attribute("arbitrator") ?? "").Trim(), new List<MosaicEntry>())
                {
                    Step = StepOf(composite),
                    Hosts = composite.Elements("host").Where(h => !string.IsNullOrWhiteSpace((string)h.Attribute("name")))
                                     .GroupBy(h => ((string)h.Attribute("name")).Trim())
                                     .ToDictionary(g => g.Key, g => ((string)g.First().Attribute("key") ?? "").Trim(), StringComparer.Ordinal),
                    Publishes = composite.Elements("publishes").Select(p => ((string)p.Attribute("key") ?? "").Trim())
                                         .Where(k => k.Length > 0).Distinct(StringComparer.Ordinal).ToList(),
                    Matters = composite.Elements("publishes").Select(p => (Key: ((string)p.Attribute("key") ?? "").Trim(), Matter: MatterEntry.Read(p)))
                                       .Where(p => p.Matter != null).ToDictionary(p => p.Key, p => p.Matter, StringComparer.Ordinal),
                });
            }
            foreach (var check in root.Elements("check"))
            {
                var matter = ((string)check.Attribute("balance") ?? "").Trim();
                if (matter.Length == 0) { _problems.Add("A <check> names no matter (balance=\"…\")."); continue; }
                _checks.RemoveAll(c => c.Matter == matter);
                if (!Off(check)) _checks.Add(new BalanceCheck(matter, ((string)check.Attribute("unit") ?? "").Trim()));
            }
            // a stress the model can lift: over the base's for that stress
            foreach (var lifts in root.Elements("lifts"))
            {
                var stress = ((string)lifts.Attribute("stress") ?? "").Trim();
                if (stress.Length == 0) { _problems.Add("A <lifts> names no stress (stress=\"…\")."); continue; }
                _lifts.RemoveAll(l => l.Stress == stress);
                if (Off(lifts)) continue;
                var key = ((string)lifts.Attribute("key") ?? "").Trim();
                if (key.Length == 0) _problems.Add($"<lifts stress=\"{stress}\"> names no switch (key=\"…\"): the variable of the step that lifts it.");
                else _lifts.Add(new StressLift(stress, key, (bool?)lifts.Attribute("added") == true, ((string)lifts.Attribute("definition") ?? "").Trim()));
            }
            // a species grown: the whole of it, over the base's for that species
            foreach (var grows in root.Elements("grows"))
            {
                if (GrowsKey(grows).Length == 0) { _problems.Add("A <grows> names no species (species=\"…\")."); continue; }
                _grows.RemoveAll(g => GrowsKey(g) == GrowsKey(grows));
                if (!Off(grows)) _grows.Add(new XElement(grows));
            }
            // a bridge to a calendar: the whole of it, over the base's for that species and that calendar
            foreach (var calendar in root.Elements("calendar"))
            {
                _calendars.RemoveAll(c => CalendarKey(c) == CalendarKey(calendar));
                if (!Off(calendar)) _calendars.Add(new XElement(calendar));
            }
            foreach (var species in root.Elements("parameters").Elements("species"))
            {
                int at = _parameters.FindIndex(s => ModelParameters.Name(s) == ModelParameters.Name(species));
                if (at < 0) _parameters.Add(new XElement(species));
                else _parameters[at] = SpeciesElement(species, Over(_parameters[at].Elements().ToList(), species.Elements().ToList()));
            }
            // what it says of a component: over the base's, entry by entry — what it does not say stays the base's
            foreach (var component in root.Elements("component").Where(m => !Off(m)))
            {
                var name = ((string)component.Attribute("name"))?.Trim();
                if (string.IsNullOrEmpty(name)) continue;
                var said = component.Elements().Where(e => e.Name.LocalName is "param" or "in").Select(e => new XElement(e)).ToList();
                if (said.Count > 0) _settings[name] = Over(_settings.TryGetValue(name, out var before) ? before : null, said);
                foreach (var unit in component.Elements("unit"))
                {
                    var unitName = (string)unit.Attribute("name");
                    var unitSaid = unit.Elements().Where(e => e.Name.LocalName is "param" or "in").Select(e => new XElement(e)).ToList();
                    if (string.IsNullOrEmpty(unitName) || unitSaid.Count == 0) continue;
                    if (!_unitSettings.TryGetValue(name, out var units)) _unitSettings[name] = units = new(StringComparer.Ordinal);
                    units[unitName] = Over(units.TryGetValue(unitName, out var unitBefore) ? unitBefore : null, unitSaid);
                }
            }
        }

        /// <summary>
        /// A composite's step: what it holds besides its hosts and what it publishes, each with the comments above it. Null
        /// when it calls nothing.
        /// </summary>
        private static XElement StepOf(XElement composite)
        {
            if (composite.Element("Calls") == null) return null;
            var step = new XElement("composite");
            var above = new List<XNode>();
            foreach (var node in composite.Nodes())
            {
                above.Add(node);
                if (node is not XElement element) continue;
                if (element.Name.LocalName is not ("host" or "publishes")) step.Add(above);
                above.Clear();
            }
            step.Add(above);
            return step;
        }

        private static XElement SpeciesElement(XElement species, IEnumerable<XElement> parameters) =>
            new("species", new XAttribute("name", ModelParameters.Name(species)), parameters.Select(p => new XElement(p)));

        private static bool Off(XElement e) => (bool?)e.Attribute("off") ?? false;

        /// <summary>A setting's identity: a parameter by its name, an entry by its var — its key when it has none.</summary>
        private static string Identity(XElement setting) =>
            setting.Name.LocalName + ":" + ((string)setting.Attribute("name") ?? (string)setting.Attribute("var") ?? (string)setting.Attribute("key") ?? "");

        /// <summary>The settings <paramref name="said"/> over <paramref name="before"/>: each said replaces the one of the same identity.</summary>
        private static List<XElement> Over(List<XElement> before, List<XElement> said)
        {
            var merged = (before ?? new List<XElement>()).Select(e => new XElement(e)).ToList();
            foreach (var setting in said)
            {
                int at = merged.FindIndex(e => Identity(e) == Identity(setting));
                if (at >= 0) merged[at] = setting;
                else merged.Add(setting);
            }
            return merged;
        }

        /// <summary>Its base, taken whole as where it starts from — copies, so that the base stays as it reads.</summary>
        private void Take(ComponentSelection from)
        {
            _files.AddRange(from._files);
            _seeds = from._seeds.ToList();
            foreach (var option in from._options) _options.Add(option);
            _active.AddRange(from._active);
            // a composite's step is edited in place: each its own copy
            _composites.AddRange(from._composites.Select(c => c with { Step = c.Step == null ? null : new XElement(c.Step) }));
            _checks.AddRange(from._checks);
            _parameters.AddRange(from._parameters.Select(s => new XElement(s)));
            _calendars.AddRange(from._calendars.Select(c => new XElement(c)));
            _grows.AddRange(from._grows.Select(g => new XElement(g)));
            _lifts.AddRange(from._lifts);
            foreach (var (name, said) in from._settings) _settings[name] = said.Select(e => new XElement(e)).ToList();
            foreach (var (name, units) in from._unitSettings)
                _unitSettings[name] = units.ToDictionary(u => u.Key, u => u.Value.Select(e => new XElement(e)).ToList(), StringComparer.Ordinal);
            _problems.AddRange(from._problems);
            WrittenInSteps = from.WrittenInSteps;
        }

        /// <summary>
        /// The files of the models a .model.xml starts from, nearest first — only its root's <c>base</c> read, each: what a cache
        /// of its step must watch besides the file itself. A missing or unreadable one ends the chain (reading it says why).
        /// </summary>
        public static List<string> BasesOf(string location)
        {
            var bases = new List<string>();
            for (var file = location; bases.Count < 16;)
            {
                string name = null;
                try
                {
                    using var reader = System.Xml.XmlReader.Create(file);
                    if (reader.MoveToContent() == System.Xml.XmlNodeType.Element) name = reader.GetAttribute("base")?.Trim();
                }
                catch (Exception) { break; }
                if (string.IsNullOrEmpty(name)) break;
                file = DeclaredStep.ModelFile(name, file);
                bases.Add(file);
            }
            return bases;
        }

        private static List<string> Names(XElement parent) =>
            parent.Elements("component")
                  .Select(m => (string)m.Attribute("name"))
                  .Where(n => !string.IsNullOrEmpty(n))
                  .ToList();

        /// <summary>The components to run.</summary>
        public void Set(IEnumerable<string> names)
        {
            var distinct = names.Distinct(StringComparer.Ordinal).ToList();
            _active.Clear();
            _active.AddRange(distinct);
        }

        /// <summary>A component was renamed in the registry: the project follows.</summary>
        /// <summary>A composite added to the step, after the others; refused when one of its name is already there.</summary>
        public string AddComposite(MosaicCompositeDeclaration composite)
        {
            if (_composites.Any(c => c.Name == composite.Name)) return $"The step already has a composite “{composite.Name}”.";
            _composites.Add(composite);
            return null;
        }

        /// <summary>The arbitrator a composite names, chosen with its first allocation.</summary>
        public bool SetArbitrator(string composite, string arbitrator)
        {
            int at = _composites.FindIndex(c => c.Name == composite);
            if (at < 0) return false;
            _composites[at] = _composites[at] with { Arbitrator = arbitrator ?? "" };
            return true;
        }

        /// <summary>A composite taken out of the step, its package left as it is.</summary>
        public bool RemoveComposite(string name) => _composites.RemoveAll(c => c.Name == name) > 0;

        public void Rename(string from, string to)
        {
            for (int i = 0; i < _active.Count; i++)
                if (_active[i] == from) _active[i] = to;
            if (_settings.Remove(from, out var said)) _settings[to] = said;
            if (_unitSettings.Remove(from, out var units)) _unitSettings[to] = units;
        }

        /// <summary>A component left the registry: the project can no longer run it.</summary>
        public void Remove(string component)
        {
            _active.RemoveAll(n => n == component);
            _settings.Remove(component);
            _unitSettings.Remove(component);
        }

        /// <summary>A component as the step lists it, with what it says of it.</summary>
        private XElement ComponentElement(string name) =>
            new("component", new XAttribute("name", name),
                _settings.TryGetValue(name, out var said) ? said.Select(e => new XElement(e)) : null,
                _unitSettings.TryGetValue(name, out var units)
                    ? units.Select(u => new XElement("unit", new XAttribute("name", u.Key), u.Value.Select(e => new XElement(e))))
                    : null);

        private static XElement LiftElement(StressLift lift) =>
            new("lifts", new XAttribute("stress", lift.Stress), new XAttribute("key", lift.Key),
                lift.Added ? new XAttribute("added", "true") : null,
                lift.Definition.Length == 0 ? null : new XAttribute("definition", lift.Definition));

        private static XElement CheckElement(BalanceCheck check) =>
            new("check", new XAttribute("balance", check.Matter), check.Unit.Length == 0 ? null : new XAttribute("unit", check.Unit));

        private static XElement CompositeElement(MosaicCompositeDeclaration composite) =>
            new("composite", new XAttribute("name", composite.Name),
                string.IsNullOrWhiteSpace(composite.Arbitrator) ? null : new XAttribute("arbitrator", composite.Arbitrator),
                composite.Hosts.Select(h => new XElement("host", new XAttribute("name", h.Key), new XAttribute("key", h.Value))),
                composite.Publishes.Select(k => new XElement("publishes", new XAttribute("key", k),
                    composite.Matters.TryGetValue(k, out var matter) ? matter.Attributes() : null)),
                composite.Step?.Nodes());

        /// <summary>What <see cref="Save"/> would write, as text: whether there is anything to write at all.</summary>
        public string Fingerprint() => Document().ToString();

        private XDocument Document() => new(Root());

        /// <summary>What the file says: the whole list, or — starting from a model — only what differs from it.</summary>
        private XElement Root() =>
            _base == null
                ? new XElement("model",
                    Version == null ? null : new XAttribute("version", Version),
                    new XComment(
                        " The components this project runs, by the name their package gives them. "
                        + "The order of the step is not written: it is derived. "),
                    _seeds.Select(s => new XElement("seed", new XAttribute("name", s))),
                    _options.Select(o => new XElement("option", new XAttribute("name", o.Key), new XAttribute("value", o.Value))),
                    _active.Select(ComponentElement),
                    _composites.Select(CompositeElement),
                    _checks.Select(CheckElement),
                    _grows.Select(g => new XElement(g)),
                    _lifts.Select(LiftElement),
                    _calendars.Select(c => new XElement(c)),
                    _parameters.Count == 0 ? null : new XElement("parameters", _parameters.Select(s => new XElement(s))))
                : new XElement("model", new XAttribute("base", Base),
                    (BaseVersion ?? _base.Version) is { } pinned ? new XAttribute("baseVersion", pinned) : null,
                    Version == null ? null : new XAttribute("version", Version),
                    new XComment(ModelLibrary.Holds(Location)
                        ? $" A model of your library: what it changes of the shipped model {Base} (its .model.xml), "
                          + "which it overrides; the rest is the shipped model's. off=\"true\" switches off a component of it. "
                        : $" What this project changes of the model {Base} (its .model.xml): "
                          + "the rest is the model's. off=\"true\" switches off a component of the model. "),
                    Differences());

        private IEnumerable<XElement> Differences()
        {
            XElement Switched(string element, string name) => new(element, new XAttribute("name", name), new XAttribute("off", "true"));

            foreach (var seed in _seeds.Where(s => !_base._seeds.Contains(s))) yield return new XElement("seed", new XAttribute("name", seed));
            foreach (var seed in _base._seeds.Where(s => !_seeds.Contains(s))) yield return Switched("seed", seed);

            foreach (var option in _options.Where(o => !_base._options.Contains(o)))
                yield return new XElement("option", new XAttribute("name", option.Key), new XAttribute("value", option.Value));
            foreach (var option in _base._options.Where(o => _options.All(mine => mine.Key != o.Key)))
                yield return new XElement("option", new XAttribute("name", option.Key), new XAttribute("value", ""));

            foreach (var name in _active)
            {
                if (!_base._active.Contains(name)) { yield return ComponentElement(name); continue; }
                var changed = Changed(_settings.TryGetValue(name, out var said) ? said : null,
                                      _base._settings.TryGetValue(name, out var baseSaid) ? baseSaid : null).ToList();
                var units = (_unitSettings.TryGetValue(name, out var mine) ? mine : new())
                    .Select(u => new XElement("unit", new XAttribute("name", u.Key),
                        Changed(u.Value, _base._unitSettings.TryGetValue(name, out var theirs) && theirs.TryGetValue(u.Key, out var b) ? b : null)))
                    .Where(u => u.HasElements).ToList();
                if (changed.Count > 0 || units.Count > 0)
                    yield return new XElement("component", new XAttribute("name", name), changed, units);
            }
            foreach (var name in _base._active.Where(n => !_active.Contains(n))) yield return Switched("component", name);

            foreach (var composite in _composites.Where(c => !_base._composites.Any(b => XNode.DeepEquals(CompositeElement(b), CompositeElement(c)))))
                yield return CompositeElement(composite);
            foreach (var composite in _base._composites.Where(b => _composites.All(c => c.Name != b.Name))) yield return Switched("composite", composite.Name);

            foreach (var check in _checks.Where(c => !_base._checks.Contains(c))) yield return CheckElement(check);
            foreach (var check in _base._checks.Where(b => _checks.All(c => c.Matter != b.Matter)))
                yield return new XElement("check", new XAttribute("balance", check.Matter), new XAttribute("off", "true"));

            foreach (var grows in _grows.Where(g => !_base._grows.Any(b => XNode.DeepEquals(b, g))))
                yield return new XElement(grows);
            foreach (var grows in _base._grows.Where(b => _grows.All(g => GrowsKey(g) != GrowsKey(b))))
                yield return new XElement("grows", new XAttribute("species", (string)grows.Attribute("species") ?? ""), new XAttribute("off", "true"));

            foreach (var lift in _lifts.Where(l => !_base._lifts.Contains(l))) yield return LiftElement(lift);
            foreach (var lift in _base._lifts.Where(b => _lifts.All(l => l.Stress != b.Stress)))
                yield return new XElement("lifts", new XAttribute("stress", lift.Stress), new XAttribute("off", "true"));

            foreach (var calendar in _calendars.Where(c => !_base._calendars.Any(b => XNode.DeepEquals(b, c))))
                yield return new XElement(calendar);
            foreach (var calendar in _base._calendars.Where(b => _calendars.All(c => CalendarKey(c) != CalendarKey(b))))
                yield return new XElement("calendar", new XAttribute("species", (string)calendar.Attribute("species") ?? ""),
                                          new XAttribute("name", (string)calendar.Attribute("name") ?? ""), new XAttribute("off", "true"));

            var values = _parameters.Select(s => SpeciesElement(s, Changed(s.Elements("parameter").ToList(),
                _base._parameters.FirstOrDefault(b => ModelParameters.Name(b) == ModelParameters.Name(s))?.Elements("parameter").ToList())))
                .Where(s => s.HasElements).ToList();
            if (values.Count > 0) yield return new XElement("parameters", values);
        }

        /// <summary>The settings of <paramref name="said"/> that the base does not say alike.</summary>
        private static IEnumerable<XElement> Changed(List<XElement> said, List<XElement> baseSaid) =>
            (said ?? new List<XElement>())
            .Where(e => !(baseSaid ?? new List<XElement>()).Any(b => Identity(b) == Identity(e) && XNode.DeepEquals(b, e)))
            .Select(e => new XElement(e));

        /// <summary>
        /// The model as this project now runs it, made the model <paramref name="name"/> of the modeller's library
        /// (<see cref="ModelLibrary"/>): written as what differs from the shipped model of that name when there is one — so
        /// that it follows it —, whole otherwise. The project then starts from it and changes nothing of it. The file written.
        /// </summary>
        public string SaveAsModel(string name, string version = null)
        {
            name = (name ?? "").Trim();
            if (name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)) name = name[..^Extension.Length];
            if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new ArgumentException($"“{name}” is no model name.");
            var file = ModelLibrary.FileOf(name + Extension)
                       ?? throw new InvalidOperationException("No library is set: the modeller's models are written into it.");

            var shipped = DeclaredStep.ShippedModelFile(name);
            var model = new ComponentSelection(file, true);
            if (File.Exists(shipped))
            {
                model.Base = name;
                model._base = At(shipped);
                model.BaseVersion = model._base.Version;
            }
            model.Take(this);
            model.Version = string.IsNullOrWhiteSpace(version) ? null : version.Trim();
            Directory.CreateDirectory(Path.GetDirectoryName(file) ?? ".");
            SafeFile.Save(new XDocument(model.Root()), file);

            Base = name;
            _base = At(file);
            BaseVersion = _base.Version;
            return file;
        }

        /// <summary>Writes the .model.xml, and only it: a project that did not name it yet is the caller's to say and to save.</summary>
        public void Save()
        {
            var root = Root();
            WrittenInSteps = false;

            // a comment added by hand before a component, an element of another tool: kept
            var document = new XDocument(root);
            XmlCarry.Carry(root, XmlCarry.Previous(Location)?.Root, "component", e => (string)e.Attribute("name"),
                           new HashSet<string>(StringComparer.Ordinal) { "name", "off" }, new HashSet<string>(StringComparer.Ordinal) { "param", "in", "unit" },
                           new HashSet<string>(StringComparer.Ordinal) { "seed", "option", "step", "phase", "composite", "parameters" });
            SafeFile.Save(document, Location);

            NamedByProject = true;
        }

    }

    /// <summary>
    /// A stress the model can lift (<c>water</c>), and the switch of its step that lifts it: a variable some component reads.
    /// A stress of the registry (<c>registry/stresses.txt</c>) is said by its name alone; one only the model has is
    /// <paramref name="Added"/>, with its <paramref name="Definition"/>.
    /// </summary>
    public sealed record StressLift(string Stress, string Key, bool Added = false, string Definition = "");
}
