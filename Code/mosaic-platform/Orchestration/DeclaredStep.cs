using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

using Mosaic.Components;
using Mosaic.Kiosk;
using Mosaic.Project;
using Mosaic.Registry;
using Mosaic.Simulation;

namespace Mosaic.Orchestration
{
    /// <summary>
    /// The step a project declares: the components its .model.xml names, taken from the registry, in the order
    /// their links derive — and nothing else. A project that names no .model.xml runs the model of its species
    /// (Wheat.model.xml, beside the registry): every run is a declared step.
    ///
    /// <para><b>Refused before the first step.</b> A component the registry does not have, a name declared twice, a
    /// variable written by two components, a loop of this step's links, a version of another group's stock read without
    /// saying so, a file still written in steps: the run stops
    /// with the list, as the component page asks — a configuration that is wrong is not simulated.</para>
    ///
    /// <para><b>No phases.</b> The step is the derived order and nothing more: each component runs on the steps its own
    /// conditions hold, and the previous-step snapshot is taken before the first — the only point that does not
    /// depend on the order. Its configurations (seed) are put on the board before anything is initialised.</para>
    ///
    /// <para><b>Its own output.</b> Every step, the declared components' states and values are appended to the treatment's
    /// step file (<see cref="StepTrace"/>, <c>Steps/&lt;treatment&gt;.steps.txt</c>) beside <c>output-plan.txt</c> — one row a step,
    /// written as the step ends so a run that fails still leaves what it computed.</para>
    /// </summary>
    public sealed class DeclaredStep
    {
        private static readonly Dictionary<string, (string Stamp, DeclaredStep Step)> _cache = new();

        private DeclaredStep(string componentsFile, ComponentMap map)
        {
            ComponentsFile = componentsFile;
            Map = map;
        }

        public string ComponentsFile { get; }
        public ComponentMap Map { get; }

        /// <summary>The configurations the selection puts on the board before anything is initialised.</summary>
        public IReadOnlyList<string> SeedNames { get; private init; } = Array.Empty<string>();

        /// <summary>The model's options the selection sets, by name.</summary>
        public IReadOnlyList<KeyValuePair<string, string>> Options { get; private init; } = Array.Empty<KeyValuePair<string, string>>();

        /// <summary>The balances the model has checked at every step, each with what its components say counts in it.</summary>
        public IReadOnlyList<Mosaic.Checks.MatterBooks> Balances { get; private init; } = Array.Empty<Mosaic.Checks.MatterBooks>();

        /// <summary>How the model's phenology reaches the stages of the registry's calendars, species by species.</summary>
        public PhenologyBridge Phenology { get; private init; } = PhenologyBridge.None;

        /// <summary>What the model writes out: its outputs file, checked against its variables and the stage calendars.</summary>
        public Mosaic.Outputs.Declared.OutputsFile Outputs { get; private init; } = new();

        /// <summary>The stresses the model can lift, and the variable of its step that lifts each (<c>&lt;lifts&gt;</c>).</summary>
        public IReadOnlyList<StressLift> Lifts { get; private init; } = Array.Empty<StressLift>();

        /// <summary>
        /// The outputs files of a model, read in this order: the one beside the farthest model it starts from first, its own
        /// last. A project that wants other outputs writes its own beside its .model.xml: it ADDS to the model's, reads its
        /// <c>let</c>s and its tables, and a name given twice is refused.
        /// </summary>
        /// <summary>
        /// The platform's own outputs file (<c>registry/run.outputs.txt</c>): the table « Run », what each treatment was given.
        /// Read before a model's, when the model writes tables.
        /// </summary>
        public static string PlatformOutputsFile => Path.Combine(AppContext.BaseDirectory, "registry", "run.outputs.txt");

        public static IReadOnlyList<string> OutputsFilesOf(string componentsFile) =>
            Enumerable.Reverse(ComponentSelection.BasesOf(componentsFile)).Append(componentsFile)
                .Select(Mosaic.Outputs.Declared.OutputsFile.Beside).Where(File.Exists).ToList();

        /// <summary>The model it starts from (<c>base</c>), the version it pins of it, the version installed; its own version.</summary>
        public (string Base, string Pinned, string Installed, string Own) Versions { get; private init; }

        /// <summary>What has changed under the project: the model it pins is installed in another version; null when nothing.</summary>
        public string Drift { get; private init; }

        /// <summary>The packages its components come from, each with its version (null when it says none), by name.</summary>
        public IReadOnlyList<(string Package, string Version)> Packages { get; private init; } = Array.Empty<(string, string)>();

        /// <summary>The options its packages declare, with what they accept (<see cref="OptionDeclaration"/>).</summary>
        public ModelOptions Declared { get; private init; } = ModelOptions.None;

        /// <summary>
        /// The value of each option in a run: the .model.xml's (the project's over the model's), else the package's default.
        /// A value a package does not accept is refused.
        /// </summary>
        public IReadOnlyDictionary<string, object> Configure() =>
            Declared.Values(name => Options.FirstOrDefault(o => o.Key == name).Value);

        /// <summary>
        /// Where each option's value comes from, as <see cref="Configure"/> takes it: the model (its .model.xml or the
        /// project's), or the package's default.
        /// </summary>
        public IReadOnlyDictionary<string, string> OptionOrigins() =>
            Declared.Declared.Keys.ToDictionary(name => name, name =>
                Options.Any(o => o.Key == name && o.Value != null) ? "the model (.model.xml)"
                : $"the default of {string.Join(", ", Declared.DeclaredBy(name))}", StringComparer.Ordinal);

        /// <summary>
        /// The .model.xml the treatment in progress names, set by the run mode before it runs; null for the
        /// project's own. What the « Model Configuration » column of a run used to choose.
        /// </summary>
        public static string RunComponents { get; set; }

        /// <summary>The step of a model of the library, by its name: its components, and the tables its outputs file declares.</summary>
        public static DeclaredStep ForModel(string name) => Load(ModelFile(name), $"The model {name} is not found.");

        /// <summary>
        /// The step the loaded project declares, or null when it names no .model.xml. Read once and kept
        /// while neither file changes: the envirotyping probes rebuild the step thousands of times.
        /// </summary>
        public static DeclaredStep ForLoadedProject()
        {
            var componentsFile = ProjectModelFile(RunComponents);
            return componentsFile == null ? null : Load(componentsFile, $"The project's model is not found: {componentsFile}.");
        }

        /// <summary>
        /// The .model.xml of the loaded project — or the one a run names instead (<paramref name="named"/>) —, whether it is there or
        /// not; null when neither names one.
        /// </summary>
        public static string ProjectModelFile(string named = null)
        {
            static string Said(string name) => string.IsNullOrWhiteSpace(name) || name.Trim() == "?" ? null : name.Trim();
            var project = ProjectFile.This;
            var file = Said(named) ?? Said(project?.FileContainer?.ModelFileName);
            return file == null ? null : Path.IsPathRooted(file) ? file : project?.GetAbsoluteFileName(file);
        }

        /// <summary>Why a project that names no model does not run: there is no model by default.</summary>
        public const string NoModel = "This project names no model: choose one in MOSAIC, or name its .model.xml in the experiment document (model).";

        /// <summary>The models a project can start from, by name: those beside the registry and those of the modeller's library.</summary>
        public static IReadOnlyList<string> Models() =>
            new[] { ShippedFolder, ModelLibrary.Folder }
                .Where(Directory.Exists)
                .SelectMany(folder => Directory.GetFiles(folder, "*" + ComponentSelection.Extension))
                .Select(ComponentSelection.NameOf)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();

        /// <summary>
        /// A model of the registry by its name — <c>Wheat</c>, or its file name —: its .model.xml beside the registry. What a
        /// .model.xml that starts from a model (<c>base="…"</c>) reads first.
        /// </summary>
        public static string ModelFile(string name, string readFrom = null) => ModelLibrary.Resolve(ShippedModelFile(name), readFrom);

        /// <summary>The model of that name shipped with the registry, whatever the modeller's library holds.</summary>
        public static string ShippedModelFile(string name)
        {
            name = (name ?? "").Trim();
            if (!name.EndsWith(ComponentSelection.Extension, StringComparison.OrdinalIgnoreCase)) name += ComponentSelection.Extension;
            return Path.Combine(ShippedFolder, name);
        }

        /// <summary>
        /// The folder of the models (<see cref="ModelsFolderName"/>): the one the host names — MOSAIC, for the
        /// processes a run starts to read what it shows —; else, run from the repository, the sources', so that an edit is read
        /// without a rebuild; else the one beside the executable.
        /// </summary>
        public static string ShippedFolder
        {
            get => !string.IsNullOrWhiteSpace(_shippedFolder) ? _shippedFolder : SourceFolder.Value ?? Path.Combine(AppContext.BaseDirectory, ModelsFolderName);
            set => _shippedFolder = value;
        }

        /// <summary>The folder of the models, beside <c>packages</c>: at the root of the repository, or beside the executable.</summary>
        public const string ModelsFolderName = "models";

        private static string _shippedFolder;

        /// <summary>The models folder of the repository whose sources hold <paramref name="codeFolder"/> (its <c>Code</c> folder).</summary>
        public static string ModelsFolderOf(string codeFolder) =>
            Path.Combine(Path.GetDirectoryName(Path.GetFullPath(codeFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? codeFolder,
                         ModelsFolderName);

        private static readonly Lazy<string> SourceFolder = new(() =>
        {
            for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
                if (File.Exists(Path.Combine(folder.FullName, "Code", "mosaic-platform", "Mosaic.Platform.csproj")))
                {
                    var candidate = Path.Combine(folder.FullName, ModelsFolderName);
                    return Directory.Exists(candidate) ? candidate : null;
                }
            return null;
        });

        private static DeclaredStep Load(string componentsFile, string missing)
        {
            var outputsFiles = OutputsFilesOf(componentsFile);
            var stamp = $"{WrittenAt(componentsFile)}|{string.Join("|", outputsFiles.Select(f => f + WrittenAt(f)))}|{string.Join("|", ComponentSelection.BasesOf(componentsFile).Select(WrittenAt))}|{ShippedFolder}|"
                        + ModelLibrary.ComponentsFile + (ModelLibrary.ComponentsFile == null ? "" : WrittenAt(ModelLibrary.ComponentsFile))
                        + "|" + string.Join("|", ComponentRegistry.PackageFiles().Select(f => Path.GetFileName(f) + WrittenAt(f)));
            if (_cache.TryGetValue(componentsFile, out var cached) && cached.Stamp == stamp) return cached.Step;

            if (!File.Exists(componentsFile))
                throw new FileNotFoundException(missing);

            var selection = ComponentSelection.At(componentsFile);
            var catalogue = ComponentRegistry.Load();

            var refused = new List<string>();
            refused.AddRange(catalogue.Duplicates.Select(n => $"The component “{n}” is declared by two packages."));
            refused.AddRange(catalogue.Conditioned.Where(selection.Running.Contains).Select(n =>
                $"The component “{n}” says when it runs by an activation condition (<in … condition=\"true\">): say it as a window of "
                + "the stage calendar, <window from=\"emergence\" until=\"end_grain_filling\" /> — or nothing, to run every step."));
            var active = Resolve(selection, catalogue, refused);
            var map = ComponentMap.Of(active);
            refused.AddRange(map.Problems);
            refused.AddRange(SharedInstances(map));
            refused.AddRange(NoSource(map, catalogue));

            var balances = Mosaic.Checks.MatterBooks.Of(selection.Checks, catalogue.Components.Where(c => selection.Running.Contains(c.Name)),
                selection.Composites.SelectMany(c => c.Matters.Select(m => (c.Name, m.Key, m.Value))), refused);

            // a stress the model says it lifts: the switch it names is read by a component of the step, or it lifts nothing
            refused.AddRange(selection.Lifts.Where(l => map.Links.All(link => link.Key != l.Key)).Select(l =>
                $"<lifts stress=\"{l.Stress}\"> names the switch {l.Key}, which no component of the step reads: the stress would not be lifted."));
            refused.AddRange(StressRegistry.Refusals(selection.Lifts));

            var outputs = new Mosaic.Outputs.Declared.OutputsFile();
            if (outputsFiles.Count > 0)
            {
                var variables = Mosaic.Kiosk.KioskDefinitions.WrittenBy(active);
                outputs = Mosaic.Outputs.Declared.OutputsFile.Read(
                    new[] { PlatformOutputsFile }.Where(File.Exists).Concat(outputsFiles).ToList(),
                    key => variables.TryGetValue(key, out var known) ? known.Unit : null, StageCalendarRegistry.ForModelFile(componentsFile).HasMoment, refused,
                    stresses: selection.Lifts.Select(l => l.Stress).ToList());
            }

            var phenology = selection.Phenology;
            refused.AddRange(phenology.Checked(StageCalendarRegistry.ForModelFile(componentsFile)));

            refused.AddRange(selection.Problems);
            if (selection.WrittenInSteps)
                refused.Add("The file is written in steps, which no longer exist: the order is derived from the links, and each "
                            + "component carries its own conditions. Keep only the list of components.");
            var declared = ModelOptions.Of(active, refused);
            refused.AddRange(selection.Options.Select(o => declared.Refusal(o.Key, o.Value)).Where(why => why != null));
            refused.AddRange(selection.Seeds.Where(s => !Seeds.Contains(s))
                .Select(s => $"The configuration “{s}” is known to no one ({string.Join(", ", Seeds)})."));

            if (refused.Count > 0)
                throw new InvalidOperationException(
                    $"The step {componentsFile} declares is refused before simulating:\n  " + string.Join("\n  ", refused));

            var step = new DeclaredStep(componentsFile, map) { SeedNames = selection.Seeds.ToList(), Options = selection.Options.ToList(), Balances = balances, Outputs = outputs, Phenology = phenology, Declared = declared, Lifts = selection.Lifts.ToList(),
                Versions = (selection.Base, selection.BaseVersion, selection.BaseVersionInstalled, selection.Version),
                Drift = selection.Drift,
                Packages = active.Concat(active.SelectMany(c => c.Units)).Where(c => !string.IsNullOrEmpty(c.Package))
                    .GroupBy(c => c.Package, StringComparer.OrdinalIgnoreCase).Select(g => (g.Key, g.First().PackageVersion))
                    .OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).ToList(),
            };
            _cache[componentsFile] = (stamp, step);
            return step;
        }

        /// <summary>
        /// The step's components as a selection names them, from the registry: each as the step sets it; a MOSAIC composite as
        /// the entries of its package's step. What the registry does not have is refused. With them,
        /// the simulation's components whose fluxes this step takes in (<see cref="Management.ManagementComponents"/>): the
        /// treatment's fertilisation and irrigation, which no step names — an older .model.xml that still does adds nothing.
        /// </summary>
        public static List<ComponentDeclaration> Resolve(ComponentSelection selection, ComponentRegistry catalogue, List<string> refused)
        {
            var components = catalogue.Components.GroupBy(m => m.Name).ToDictionary(g => g.Key, g => g.First());
            // the components it lists, and those its MOSAIC composites name
            var running = selection.Running;
            refused.AddRange(running.Where(n => !components.ContainsKey(n) && !SimulationComponents.Retired(n))
                .Select(n => $"The component “{n}” is not installed: no package of {PackageLibrary.Root() ?? PackageLibrary.FolderName} declares it."));
            refused.AddRange(catalogue.Components.Where(m => SimulationComponents.Contains(m.Name))
                .Select(m => $"The registry declares “{m.Name}”, which is the simulation's step: remove it from the registry."));

            // each component as this step sets it: the species' switches, its reads of the previous step or of this step
            var active = selection.Settle(catalogue.Components.Where(m => running.Contains(m.Name)), refused);
            // the composites, their step (<Calls>) translated: its entries, and its round table for their arbitrator
            var mosaic = AssemblyStep.Resolve(selection.Composites, active, refused);
            // the arbitrators, wired to what the step's components assign to them
            active = Arbitration.Wire(active, refused);
            // the MOSAIC composites: their entries in the order written, one component of the step each
            var declared = active.ToList();
            active = MosaicComposite.Expand(active, mosaic, refused);
            // what a composite keeps to itself is read by none of the step's components outside it
            MosaicComposite.Boundary(mosaic, declared, active, refused);
            // a composite's step is what runs: each call reads as its step says
            AssemblyStep.Verify(mosaic, active, refused);
            // alone, an arbitrator decides its first round only: the rounds after it need a composite to call them
            foreach (var alone in active.Where(m => m.Composite == null && m.Rounds.Count > 1))
                refused.Add($"“{alone.Name}” has {alone.Rounds.Count} allocations: alone, it decides the first only. Call its allocations in a composite (<composite arbitrator=\"{alone.Name}\">).");
            // the simulation's steps: nothing orders them but their links, as the others
            active.InsertRange(0, SimulationComponents.For(active, refused));
            // what no component of the step writes and the branchement gives a default: held at it, and said
            return Arbitration.Defaults(active, refused);
        }

        /// <summary>
        /// The orchestrator: the components in their derived order, each calling its package through the executor
        /// under its conditions — a composition, its units one after the other. Every component holds its own state: a
        /// state two components shared had two writers — but a component that names another's instance (the leaf area's two
        /// passes), which calls the other's package on the other's domain objects.
        /// </summary>
        public Orchestrator Build(RunConfiguration link)
        {
            var built = new Dictionary<string, MosaicComponent>(StringComparer.Ordinal);
            var calls = new List<ComponentCall>();
            foreach (var d in Map.Components.SelectMany(m => m.Declaration.Called))
            {
                MosaicComponent partner = null;
                if (!string.IsNullOrWhiteSpace(d.Instance) && !built.TryGetValue(d.Instance, out partner))
                    throw new InvalidOperationException(
                        $"The component “{d.Name}” calls the instance of “{d.Instance}”, which does not run before it in the step.");
                var component = new MosaicComponent(d, link, partner);
                built[d.Name] = component;
                calls.Add(new ComponentCall(component, Conditions(d)));
            }

            // what an option of the treatment makes a component read, and no component of the step writes: refused here,
            // before the first step, whichever host runs it -- the step itself could not know, the option is the treatment's
            var written = Map.Components.SelectMany(m => m.Declaration.Called).SelectMany(d => d.Outputs).ToHashSet(StringComparer.Ordinal);
            var missing = built.Values.SelectMany(m => m.NeededByCondition.Select(n => (Component: m.ComponentId, n.Key, n.When)))
                .Where(n => !written.Contains(n.Key) && !SimulationContract.IsSet(n.Key)).ToList();
            if (missing.Count > 0)
                throw new InvalidOperationException(
                    "The treatment sets an option that reads what no component of the step writes:\n  "
                    + string.Join("\n  ", missing.Select(n => $"{n.Component} reads {n.Key}, because {n.When} is set")));
            return new Orchestrator(calls) { Balances = Balances };
        }

        /// <summary>
        /// A component calling another's instance: the other runs before it in the step, on the same package, and
        /// lends its instance to it alone — one state, two passes, never three.
        /// </summary>
        /// <summary>
        /// What a component reads that nothing gives it: no component of the step writes the key, the simulation does not set it,
        /// the step does not hold it at a value. Read, it would stop the run on the step it is first read, so it is refused
        /// before step 1 (Simulink's unconnected input). An input with a condition (<c>when</c>) is left to the
        /// treatment's validation, which knows whether the option is on.
        /// </summary>
        public static IEnumerable<string> NoSource(ComponentMap map, ComponentRegistry catalogue) =>
            map.Links.Where(l => l.Kind == LinkKind.Exogenous && string.IsNullOrWhiteSpace(l.Declared?.When))
               .GroupBy(l => l.Key, StringComparer.Ordinal)
               .OrderBy(g => g.Key, StringComparer.Ordinal)
               .Select(g =>
               {
                   var readers = string.Join(", ", g.Select(l => $"“{l.To.Name}”").Distinct());
                   var writers = catalogue.Components.Where(m => m.Outputs.Contains(g.Key)).Select(m => $"“{m.Name}”").Distinct().ToList();
                   return $"{readers} read{(g.Select(l => l.To).Distinct().Count() == 1 ? "s" : "")} {g.Key}, which no component of the step writes: "
                          + (writers.Count > 0 ? $"add {string.Join(" or ", writers)}, which write{(writers.Count == 1 ? "s" : "")} it, "
                                               : "no component of the registry writes it; ")
                          + "or hold the input at a value in the .model.xml.";
               });

        private static IEnumerable<string> SharedInstances(ComponentMap map)
        {
            var called = map.Components.SelectMany(m => m.Declaration.Called).ToList();
            var lent = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < called.Count; i++)
            {
                var d = called[i];
                // a composite's nodes share their component's instance as many times as it has segments and takes
                if (string.IsNullOrWhiteSpace(d.Instance) || d.Composite != null) continue;
                var partner = called.Take(i).FirstOrDefault(p => p.Name == d.Instance);
                if (partner == null)
                    yield return $"“{d.Name}” calls the instance of “{d.Instance}”, which does not run before it in the step.";
                else if (partner.PackageComponent != d.PackageComponent)
                    yield return $"“{d.Name}” calls the instance of “{d.Instance}”, which calls another package ({partner.PackageComponent}).";
                else if (!string.IsNullOrWhiteSpace(partner.Instance))
                    yield return $"“{d.Name}” calls the instance of “{d.Instance}”, which already calls another one.";
                else if (!lent.Add(d.Instance))
                    yield return $"“{d.Instance}” lends its instance twice: only one more pass.";
            }
        }

        /// <summary>The selection's configurations, put on the board before any adapter is initialised.</summary>
        public void Seed(DictionaryKiosk kiosk, RunConfiguration link)
        {
            foreach (var seed in SeedNames)
                switch (seed)
                {
                    // retired: the soil components read the profile from the project (run.SoilProfile); an older step that
                    // still names it runs as it did
                    case "SoilProfile":
                        break;

                    default:
                        throw new InvalidOperationException(
                            $"The step sets the configuration “{seed}”, which nothing knows how to set: known, "
                            + string.Join(", ", Seeds) + ".");
                }
        }

        /// <summary>The head of the plan: where the step comes from, and its order.</summary>
        public string Describe()
        {
            var text = new StringBuilder();
            text.AppendLine("Component selection: " + ComponentsFile);
            text.AppendLine("  components taken from the packages in " + PackageLibrary.Root());
            if (ComponentMap.ReversedTies) text.AppendLine("  components ready at the same time in REVERSE order (MOSAIC_REVERSE_TIES): a check of the order");

            if (SeedNames.Count > 0) text.AppendLine("  configurations set: " + string.Join(", ", SeedNames));
            if (Options.Count > 0) text.AppendLine("  options: " + string.Join(", ", Options.Select(o => $"{o.Key} = {o.Value}")));
            foreach (var b in Balances)
                text.AppendLine($"  balance of {b.Matter} checked: reserves {string.Join(", ", b.Reserves.Select(l => l.Key))}; "
                                + $"gains {string.Join(", ", b.Gains.Select(l => l.Key))}; losses {string.Join(", ", b.Losses.Select(l => l.Key))}");
            text.AppendLine($"  {Map.Components.Count} components, in the order their inputs of the step derive ({Map.Levels} ranks):");

            foreach (var component in Map.Components)
                text.AppendLine(
                    $"    {component.Index + 1,2}. rank {component.Level}  {component.Name}  ({component.PackageComponent}"
                    + (component.Method == ComponentDeclaration.DefaultMethod ? "" : ", " + component.Method) + ")"
                    + (component.Activation == null ? "" : "  only if " + component.Activation));

            // said only when one is not: the ordinary step has them all
            var idle = SimulationComponents.Names.Where(n => Map.Components.All(m => m.Name != n)).ToList();
            if (idle.Count > 0)
                text.AppendLine($"  not in this step, no component takes in what they bring: {string.Join(", ", idle)}");

            var outside = Map.Links.Where(l => l.Kind == LinkKind.Exogenous).Select(l => l.Key)
                             .Distinct().OrderBy(k => k, StringComparer.Ordinal).ToList();
            text.AppendLine($"  {outside.Count} input(s) no component writes, expected from the host: {string.Join(", ", outside)}");

            foreach (var arbitrator in Map.Components.SelectMany(m => m.Declaration.Called).Where(d => d.IsArbitrator))
            {
                text.AppendLine($"  arbitrator {arbitrator.Name}: "
                                + string.Join("; ", arbitrator.Rounds.Select(r => $"allocation “{r.Name}” ({r.Rule}), demands {string.Join(" > ", r.Demands)}"
                                                                                  + (r.Sources.Count == 0 ? "" : $", sources {string.Join(" > ", r.Sources)}"))));
                text.AppendLine($"    keys its allocations make: {string.Join(", ", arbitrator.Outputs)}");
            }
            var defaulted = Map.Components.SelectMany(m => m.Declaration.Called.SelectMany(d => d.Inputs.Where(i => i.Defaulted)
                                             .Select(i => $"{i.HeldFrom} = {i.Value} ({d.Name}, {i.Var})"))).ToList();
            if (defaulted.Count > 0)
                text.AppendLine($"  {defaulted.Count} input(s) at their package's default, no component writing them: {string.Join(", ", defaulted)}");
            var held = Map.Components.SelectMany(m => m.Declaration.Called.SelectMany(d => d.Inputs.Where(i => i.IsHeld && !i.Defaulted)
                                         .Select(i => $"{i.HeldFrom} = {(i.Project ?? (i.Value.Length == 0 ? "empty" : i.Value))} ({d.Name}, {i.Var})"))).ToList();
            if (held.Count > 0)
                text.AppendLine($"  {held.Count} input(s) the step holds at a value, no component writing them: {string.Join(", ", held)}");
            var relinked = Map.Components.SelectMany(m => m.Declaration.Called.SelectMany(d => d.Inputs.Where(i => i.IsRelinked)
                                             .Select(i => $"{i.RelinkedFrom} -> {i.Key}{(i.PreviousStep ? " (previous step)" : "")} ({d.Name}, {i.Var})"))).ToList();
            if (relinked.Count > 0)
                text.AppendLine($"  {relinked.Count} input(s) the step links to another key than the registry: {string.Join(", ", relinked)}");

            var bySimulation = Map.Links.Where(l => l.Kind == LinkKind.Simulation).Select(l => l.Key)
                                  .Distinct().OrderBy(k => k, StringComparer.Ordinal).ToList();
            text.AppendLine($"  {bySimulation.Count} input(s) the simulation sets (its clock, its crop calendar, its stage calendar): {string.Join(", ", bySimulation)}");

            var transforming = Map.Links.Where(l => !l.Transform.IsNone).ToList();
            text.AppendLine($"  {transforming.Count} link(s) that transform the value:");
            foreach (var link in transforming)
                text.AppendLine($"    {link.Key} → {link.To.Name}.{link.Declared?.Var}: {link.Transform.Describe()}");
            text.AppendLine();
            return text.ToString();
        }

        // ------------------------------------------------------------------ the output

        private static string _table;
        private static string _exactTable;
        private static IReadOnlyList<string> _columns;

        /// <summary>
        /// The treatment in progress, set by the run mode beside <see cref="RunComponents"/>: names its exact table.
        /// </summary>
        public static string RunLabel { get; set; }

        /// <summary>
        /// Whether each treatment also gets its table with every number to the last bit, in
        /// <c>output-modules-exact/&lt;treatment&gt;.csv</c>: to compare two steps, never to read. Off unless the
        /// environment variable <c>MOSAIC_EXACT_TABLE</c> is set.
        /// </summary>
        private static bool Exact => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MOSAIC_EXACT_TABLE"));

        /// <summary>
        /// The step the run in progress built its orchestrator from: the .model.xml the project names, or the model's step
        /// for its species when it names none. What the table records -- a project naming no .model.xml used to get none.
        /// </summary>
        public static DeclaredStep Running { get; set; }

        /// <summary>
        /// Whether each treatment also gets its own table, <c>output-modules/&lt;treatment&gt;.csv</c>: set by the
        /// multiple runs, whose treatments would otherwise each overwrite <c>output-modules.csv</c>, the last one left.
        /// </summary>
        public static bool TablePerTreatment { get; set; }

        private static string _treatmentTable;

        /// <summary>
        /// The tables, open for the whole run: reopened every step, twice, they cost as much as the step itself (16 s of
        /// a 48 s maize run). Shared for reading, so that a table can be looked at while the run writes it.
        /// </summary>
        private static StreamWriter _tableWriter, _treatmentWriter, _exactWriter;

        /// <summary>A run starts: its first step opens a new table.</summary>
        public static void NewRun()
        {
            EndRun();
            _table = null;
            _exactTable = null;
            _treatmentTable = null;
            _columns = null;
        }

        /// <summary>A run ends, or stops on an error: its tables are written out and closed.</summary>
        public static void EndRun()
        {
            foreach (var writer in new[] { _tableWriter, _treatmentWriter, _exactWriter })
            {
                try { writer?.Dispose(); }
                catch (Exception) { }
            }
            _tableWriter = _treatmentWriter = _exactWriter = null;
        }

        /// <summary>
        /// A table written from its first line, kept open, readable by others meanwhile. Null when it cannot be opened —
        /// another program holding output-modules.csv must not cost the treatment its own table: why is written beside.
        /// </summary>
        internal static StreamWriter Open(string path, string header)
        {
            try
            {
                var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false), 1 << 16);
                writer.Write(header);
                return writer;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                try
                {
                    File.AppendAllText(Path.Combine(Mosaic.Outputs.OutputTree.PlanDirectory ?? Path.GetDirectoryName(path), "output-modules-error.txt"),
                        path + Environment.NewLine + e + Environment.NewLine + Environment.NewLine);
                }
                catch (Exception) { }
                return null;
            }
        }

        internal static string FileNameOf(string label) =>
            string.Concat(label.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

        /// <summary>
        /// The step just run, as one row of the exact table (<c>MOSAIC_EXACT_TABLE</c>): every output of the declared
        /// components, in the step's order, to the last bit. Does nothing otherwise.
        /// </summary>
        public static void Record(DictionaryKiosk kiosk)
        {
            var directory = Mosaic.Outputs.OutputTree.PlanDirectory;
            if (string.IsNullOrEmpty(directory) || !Exact) return;

            DeclaredStep step;
            try { step = Running ?? ForLoadedProject(); }
            catch (Exception) { return; }
            if (step == null) return;

            try
            {
                if (_table == null)
                {
                    _columns = step.Map.Components.SelectMany(m => m.Declaration.Outputs).Distinct().ToList();
                    // the components' values, step by step, are the step file's now (StepTrace, Steps/<treatment>.steps.txt), beside
                    // which component ran; output-modules.csv and its folder are no longer written. Only the exact table
                    // stays, for whoever compares two runs to the last bit.
                    _table = "";
                    var header = "date;" + string.Join(";", _columns) + Environment.NewLine;
                    if (Exact)
                    {
                        var label = string.IsNullOrWhiteSpace(RunLabel) ? "run" : RunLabel.Trim();
                        _exactTable = Path.Combine(directory, "output-modules-exact",
                            string.Concat(label.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + ".csv");
                        Directory.CreateDirectory(Path.GetDirectoryName(_exactTable));
                        _exactWriter = Open(_exactTable, header);
                    }
                }

                var date = kiosk.TryGet<DateTime>(SimulationVariables.Time.CurrentDate, out var thisStep)
                    ? thisStep.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    : "";
                var values = _columns.Select(k => kiosk.TryGet<object>(k, out var value) ? value : null).ToList();

                var row = Row(date, values, "G10");
                _tableWriter?.Write(row);
                _treatmentWriter?.Write(row);
                if (_exactWriter != null) _exactWriter.Write(Row(date, values, "R"));
            }
            catch (Exception e)
            {
                // the table must not be what takes a run down; it says why it stopped instead
                try { File.WriteAllText(Path.Combine(directory, "output-modules-error.txt"), e.ToString()); }
                catch (Exception) { }
            }
        }

        [ThreadStatic] private static StringBuilder _row;

        /// <summary>A step as a line of the table, built in one buffer: some 5 000 numbers a step on maize.</summary>
        private static StringBuilder Row(string date, List<object> values, string digits)
        {
            var row = _row ??= new StringBuilder(1 << 16);
            row.Clear().Append(date);
            foreach (var value in values)
            {
                row.Append(';');
                Cell(row, value, digits);
            }
            return row.Append(Environment.NewLine);
        }

        /// <summary>
        /// One value as a cell. A list is its items joined by <c>|</c>; a dictionary of numbers is its
        /// <c>key:value</c> pairs; a dictionary of dictionaries — light by hour and by layer — is the sum
        /// of everything in it, prefixed by Σ, which is what can be read in a table.
        /// </summary>
        internal static void Cell(StringBuilder cell, object value, string digits)
        {
            switch (value)
            {
                case null:
                    return;
                case double x:
                    Number(cell, x, digits);
                    return;
                case DateTime x:
                    cell.Append(x.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                    return;
                case string x:
                    cell.Append(x);
                    return;
                case Tuple<double, double> x:
                    Number(cell, x.Item1, digits);
                    cell.Append('/');
                    Number(cell, x.Item2, digits);
                    return;
                case double[] numbers:
                    for (int i = 0; i < numbers.Length; i++)
                    {
                        if (i > 0) cell.Append('|');
                        Number(cell, numbers[i], digits);
                    }
                    return;
                case System.Collections.IDictionary d when d.Values.Cast<object>().Any(v => v is System.Collections.IDictionary):
                    cell.Append('Σ');
                    Number(cell, Total(d), digits);
                    return;
                case System.Collections.IDictionary d:
                {
                    bool first = true;
                    foreach (var key in d.Keys)
                    {
                        if (!first) cell.Append('|');
                        first = false;
                        Cell(cell, key, digits);
                        cell.Append(':');
                        Cell(cell, d[key], digits);
                    }
                    return;
                }
                case System.Collections.IEnumerable items:
                {
                    bool first = true;
                    foreach (var item in items)
                    {
                        if (!first) cell.Append('|');
                        first = false;
                        Cell(cell, item, digits);
                    }
                    return;
                }
                case IFormattable x:
                    cell.Append(x.ToString(null, CultureInfo.InvariantCulture));
                    return;
                default:
                    cell.Append(value.ToString());
                    return;
            }
        }

        /// <summary>A number as <see cref="double.ToString(string, IFormatProvider)"/> writes it, without the string.</summary>
        private static void Number(StringBuilder cell, double x, string digits)
        {
            Span<char> text = stackalloc char[40];
            if (x.TryFormat(text, out int written, digits, CultureInfo.InvariantCulture)) cell.Append(text[..written]);
            else cell.Append(x.ToString(digits, CultureInfo.InvariantCulture));
        }

        private static double Total(object value) => value switch
        {
            double x => x,
            System.Collections.IDictionary d => d.Values.Cast<object>().Sum(v => Total(v)),
            System.Collections.IEnumerable items when value is not string => items.Cast<object>().Sum(v => Total(v)),
            _ => 0,
        };

        private static VariableInfo Variable(string key) => KnownVariables.Of(key);

        /// <summary>A component's conditions, every one of which must hold for it to run: a flag, or a window (until).</summary>
        private static IReadOnlyList<ComponentCall.Condition> Conditions(ComponentDeclaration component) =>
            component.Inputs.Where(i => i.Condition && !string.IsNullOrWhiteSpace(i.Key))
                  .Select(i => (i.Key, i.Until)).Distinct()
                  .Select(c => new ComponentCall.Condition(Variable(c.Key),
                                                        string.IsNullOrWhiteSpace(c.Until) ? null : Variable(c.Until)))
                  .ToList();

        /// <summary>The configurations a selection may put on the board before anything is initialised.</summary>
        private static readonly IReadOnlyCollection<string> Seeds = new[] { "SoilProfile" };

        private static string WrittenAt(string path) =>
            File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks.ToString(CultureInfo.InvariantCulture) : "absent";
    }
}
