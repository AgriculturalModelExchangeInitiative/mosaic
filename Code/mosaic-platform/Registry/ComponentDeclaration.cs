using System;
using System.Collections.Generic;
using System.Linq;
using Mosaic.Components;

namespace Mosaic.Registry
{
    /// <summary>
    /// One input of a component: a kiosk variable, read as this step's value or as the previous step's. A
    /// <paramref name="Condition"/> is a flag the call depends on: the component does not run on a step it
    /// is false. It stays an input like any other — linked to whoever writes it, and ordered by it.
    ///
    /// <para><paramref name="Var"/> is the branchement: the variable of the package the value is
    /// given to. An input without one links and orders, and gives the package nothing. An input with
    /// a <paramref name="Value"/> and no key is a constant of the component — the potential mode of a
    /// package, say — and links nothing.</para>
    ///
    /// <para><paramref name="Transform"/> belongs to the LINK this input is the end of: the element of
    /// a table it takes, the conversion it applies. Written here because the link is derived from the
    /// key and arrives here; shown and edited on the link.</para>
    ///
    /// <para>An <paramref name="Init"/> input is read once, before the first step, for the package's
    /// own <c>Init</c> — the starting temperature of the deep soil, say. It is linked like any other
    /// and orders nothing: every component is initialised before any step runs.</para>
    ///
    /// <para><b>A window</b> (<c>until="key"</c>): the entry is true from its key until that one, both stages
    /// reached flags as phenology publishes them -- the consumer says its window, as APSIM's PhaseLookupValue says
    /// its Start and End. On a condition the component runs inside the window; on a variable the package receives
    /// whether this step is inside it.</para>
    ///
    /// <para><b>Set by the step</b> (<c>day="true"</c>): what the species decides — read this step or the previous step, a
    /// switch of behaviour — the registry leaves to the selection, which says it under the component's name. A
    /// step that does not say it is refused; see <see cref="ComponentSelection.Settle"/>.</para>
    /// </summary>
    public sealed record ComponentInput(
        string Key, bool PreviousStep, bool Condition = false, string Var = null, string Value = null,
        LinkTransform Transform = null, bool Init = false, string Project = null,
        bool ByStep = false, string Until = null, string When = null, string HeldFrom = null, string RelinkedFrom = null,
        string Default = null, bool Defaulted = false)
    {
        /// <summary>
        /// The package's default (<c>default="0"</c>): what the input takes on a step no component writes its key — an
        /// arbitrator's grant when nothing is assigned to it. Said in the branchement; without it, an input nobody
        /// writes is refused.
        /// </summary>
        public bool HasDefault => Default != null;

        /// <summary>
        /// The key the registry links this input to, when the step holds it at a value instead (<c>&lt;in var="gAI"
        /// value="0" /&gt;</c>, or <c>project="run.X"</c>, in the .model.xml): a step that runs without the component that
        /// writes it says so, and says what it puts in its place. Null: not held.
        /// </summary>
        public bool IsHeld => HeldFrom != null;

        /// <summary>
        /// The key the registry links this input to, when the step links it to another one instead (<c>&lt;in
        /// var="minimumCanopyTemperature" key="weather.min_air_temperature" /&gt;</c> in the .model.xml): the canopy's
        /// temperature read as the air's, said in the step and in its plan. Null: as the registry links it.
        /// </summary>
        public bool IsRelinked => RelinkedFrom != null;

        /// <summary>
        /// The parameters of the component that make this input needed, separated by spaces: read only when one of them
        /// is on — true, non-zero, a list not empty —, as the treatment sets it. Null: always read. APSIM's optional
        /// link, with its condition said: a step that does not write the key is refused only for a treatment that
        /// sets the option.
        /// </summary>
        public IReadOnlyList<string> WhenParameters =>
            string.IsNullOrWhiteSpace(When) ? Array.Empty<string>() : When.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        /// <summary>
        /// Not read off the kiosk: a constant of the component, written in (<c>value</c>) or taken from the
        /// project's definition (<c>project="run.X"</c>), as a parameter would be.
        /// </summary>
        public bool IsConstant => string.IsNullOrWhiteSpace(Key) && (Value != null || Project != null);

        /// <summary>The link's transformation, never null.</summary>
        public LinkTransform Link => Transform ?? LinkTransform.None;
    }

    /// <summary>Where a parameter's value comes from. There is no fourth source.</summary>
    public enum ParameterSource
    {
        /// <summary>The project's parameter files, varietal and non-varietal, by name.</summary>
        File,

        /// <summary>The project's definitions — management, site, soil, envirotyping — by a path.</summary>
        Project,

        /// <summary>A value of the component itself: what makes it the component it is.</summary>
        Constant,
    }

    /// <summary>
    /// What a BioMA package expects its host to do each morning: the previous step's state, in the second
    /// domain object of a type, is this step's state as the step before left it. <see cref="Var"/> is the
    /// variable carried from the first to the second before anything is fed; <see cref="Copy"/> hands
    /// the second its own copy instead of the same object — a list the package appends to there.
    /// Only what the package reads from the previous step is carried; the rest of its the previous step persists.
    /// </summary>
    public sealed record ComponentCarry(string Var, bool Copy = false);

    /// <summary>
    /// <c>&lt;probes list="X" entry="Y"/&gt;</c>: a list of the component's state the published code SHARED with its
    /// envirotyping probes (its copy of the state kept the same list object), each probe's step adding its own entry
    /// <see cref="Entry"/> to the crop's list. Both are paths into the component's state, as the state is between two steps
    /// (the entry: the one the next step appends). Declared to replay the published runs at the bit (G6b).
    /// </summary>
    public sealed record ComponentProbeShare(string List, string Entry);

    /// <summary>
    /// <c>&lt;probes reset="X"/&gt;</c>: a state of the component the published copy of the universe did NOT copy into its
    /// envirotyping probes -- the probe opened its step on 0 there (a list: as many 0). A path into the component's state, as
    /// the state is between two steps. Declared to replay the published runs at the bit (G6).
    /// </summary>
    public sealed record ComponentProbeReset(string Var);

    /// <summary>
    /// A round of an arbitrator: its rule (priority, proRata), its demands in their order of priority and its sources
    /// in the order they are drawn on, by key. The arbitrator's own data — the scientific hypothesis —, written on it.
    /// </summary>
    public sealed record ArbitrationRound(string Name, string Rule, IReadOnlyList<string> Demands, IReadOnlyList<string> Sources)
    {
        /// <summary>Under the rule <c>sized</c>: the source, by key, its demands are sized on before the sources pay them.</summary>
        public string SizedBy { get; init; }

        /// <summary>
        /// <c>&lt;Source output="X" beyond="key"/&gt;</c>: by source, the key of the share of a demand's shortfall the source
        /// makes up beyond its offer, from outside the plant (the arbitrator's input <c>beyond</c>). A source not named
        /// makes up nothing.
        /// </summary>
        public IReadOnlyDictionary<string, string> Beyond { get; init; } = new Dictionary<string, string>();
    }

    /// <summary>
    /// A composition, as CROP2ML's ModelComposition: one component of the step — a tertiary component of the plan —
    /// made of the registry's components it lists, called one after the other in that order. Its inputs are what its
    /// units read that none before them wrote; its outputs, all they write. Declared in the registry:
    /// <code>&lt;composite name="Meteo" group="Meteorology"&gt;&lt;unit name="Weather" /&gt;…&lt;/composite&gt;</code>
    /// </summary>
    public sealed record CompositeDeclaration(string Name, string Category, IReadOnlyList<string> Units)
    {
        public string RegistryFile { get; init; }

        /// <summary>
        /// The CROP2ML package it is written as (Code/PackageWriter), when it is: the step calls the registry's component of
        /// that name, the package's composite, rather than the units one after the other. Null for a composition the
        /// executor runs itself.
        /// </summary>
        public string Package { get; init; }

        /// <summary>
        /// The step's component it is: its units as the step sets them, its links to the rest of the step. What a unit reads
        /// the same day from a unit after it is refused — the units run in the order written.
        /// </summary>
        public ComponentDeclaration Node(IReadOnlyList<ComponentDeclaration> units, List<string> problems)
        {
            var node = new ComponentDeclaration { Name = Name, PackageComponent = "", Category = Category, RegistryFile = RegistryFile, Units = units.ToList() };
            var written = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < units.Count; i++)
            {
                var unit = units[i];
                foreach (var input in unit.Inputs)
                {
                    bool thisStep = !string.IsNullOrWhiteSpace(input.Key) && !input.PreviousStep && !input.Init && !input.Condition;
                    if (thisStep && written.Contains(input.Key)) continue;     // a link inside the composition
                    if (thisStep && units.Skip(i + 1).Any(u => u.Outputs.Contains(input.Key)))
                        problems.Add($"“{Name}”: “{unit.Name}” reads “{input.Key}” of the step, which “"
                                     + units.Skip(i + 1).First(u => u.Outputs.Contains(input.Key)).Name + "” writes after it.");
                    if (!node.Inputs.Contains(input)) node.Inputs.Add(input);
                }
                foreach (var key in unit.Outputs)
                {
                    written.Add(key);
                    if (!node.Outputs.Contains(key)) node.Outputs.Add(key);
                }
            }
            return node;
        }
    }

    /// <summary>
    /// One parameter of the package, and where its value comes from. <see cref="Reference"/> is the
    /// name in the files (null when it is the parameter's own name), the path in the project's
    /// definitions, or the constant value, as <see cref="Source"/> says.
    ///
    /// <para>What is only known once a run has started — the sowing date the window resolves, say — is
    /// not a parameter: it reaches a component through the kiosk, as an input.</para>
    ///
    /// <para>The source is the parameter's link, and <see cref="Transform"/> what that link does to
    /// the value on its way in: a unit conversion, the file's degrees into the package's radians —
    /// SSP puts the same transformation on its parameter mappings.</para>
    /// </summary>
    public sealed record ComponentParameter(
        string Name, ParameterSource Source, string Reference = null, LinkTransform Transform = null,
        bool Optional = false, bool ByStep = false)
    {
        /// <summary>The name to look up in the parameter files.</summary>
        public string FileName => string.IsNullOrWhiteSpace(Reference) ? Name : Reference;

        /// <summary>
        /// Its unit and its description as the package's sheet says them (<c>&lt;param name unit description/&gt;</c>): for a
        /// package without CROP2ML units, which would say them otherwise.
        /// </summary>
        public string Unit { get; init; } = "";
        public string Description { get; init; } = "";

        /// <summary>Its value was given by the model (its .model.xml sets it, <c>day</c> in the branchement), not by its package.</summary>
        public bool SetByModel { get; init; }

        /// <summary>The link's transformation, never null.</summary>
        public LinkTransform Link => Transform ?? LinkTransform.None;
    }

    /// <summary>
    /// A component as it is declared: the package it calls, the method called on it once a step, and the
    /// kiosk variables it reads and writes. When it runs is not a separate field: an input marked as a
    /// condition says it.
    ///
    /// <para><b>No adapter.</b> A component names its package and the method to call, and that method
    /// is <see cref="DefaultMethod"/> unless the declaration says otherwise. What plugs the package
    /// into the kiosk is the component's own business, not a second thing to declare.</para>
    ///
    /// <para><b>Inputs and outputs are kiosk keys</b>, which is all the order of the step needs. The
    /// variable of the package each one feeds or is read from is the branchement: on the input
    /// itself, and in <see cref="OutputVariables"/> for the outputs. A component whose package runs
    /// through its adapter has none; one the executor calls has one for each.</para>
    /// </summary>
    public sealed class ComponentDeclaration
    {
        public const string DefaultMethod = "Estimate";

        /// <summary>The method of a CROP2ML package's composite that calls it whole.</summary>
        public const string CalculateModel = "CalculateModel";

        public string Name { get; set; } = "";
        public string PackageComponent { get; set; } = "";
        public string Method { get; set; } = DefaultMethod;

        /// <summary>
        /// The unit of the package it calls, by its class name (<c>unit="StemOffer"</c>), rather than the package's
        /// composite: a package cut where an arbitrator stands between its units. Null: the composite.
        /// </summary>
        public string Unit { get; set; }

        /// <summary>
        /// The unit a node of a MOSAIC composite calls inside its package's composite (<c>_&lt;unit&gt;.CalculateModel</c>),
        /// on the composite's instance and domain objects (<see cref="MosaicComposite"/>): the package is called unit by
        /// unit, the takes between them. Null: the method of the package itself.
        /// </summary>
        public string CallsUnit { get; set; }

        /// <summary>
        /// An arbitrator's rounds, in their order — those of its composite's package step (<see cref="AssemblyStep"/>), never
        /// written in a registry —: empty for any other component.
        /// </summary>
        public List<ArbitrationRound> Rounds { get; set; } = new();

        public bool IsArbitrator => Rounds.Count > 0;

        /// <summary>
        /// Its time step, as CROP2ML's ModelUnit declares one: null for a day, the clock's; <see cref="Hour"/> for a
        /// component called once a step that works on the step's 24 values — it reads or writes hourly profiles. It orders
        /// nothing: what a component by the step reads of one by the hour is made one value on the link
        /// (<see cref="LinkTransform.Aggregate"/>).
        /// </summary>
        public string Step { get; set; }

        /// <summary>
        /// For a node of a composite: the entry of its package's step it comes from — the index of its <c>&lt;Call&gt;</c> or
        /// <c>&lt;Round&gt;</c> in <c>&lt;Calls&gt;</c> —; null for any other component, and for the arbitrator's own units.
        /// </summary>
        public int? EntryIndex { get; set; }

        public const string Hour = "hour";

        public bool ByTheHour => Step == Hour;

        /// <summary>
        /// The category of its package in the registry of the packages (<see cref="PackageCategories"/>), or the simulation's for
        /// its own steps. It orders nothing; empty when it has none.
        /// </summary>
        public string Category { get; set; } = "";

        /// <summary>The component of the crop its package implements, as the registry of the packages says it; empty when it says none.</summary>
        public string Implements { get; set; } = "";

        /// <summary>
        /// The file it is declared in and written back to: its package's <c>&lt;Package&gt;.component.xml</c>, or the modeller's
        /// library; empty for a component that has none yet (<see cref="ComponentRegistry.GiveHomes"/>).
        /// </summary>
        public string RegistryFile { get; set; }

        /// <summary>
        /// The package of <c>packages/</c> that declares it, in its <c>&lt;Package&gt;.component.xml</c> — the one source of its
        /// branchement —; null for a component the registry declares itself (a BioMA package, a host step).
        /// </summary>
        public string Package { get; set; }

        /// <summary>Its package's version: its <c>metadata.xml</c>'s, else its branchement's; null when neither says one.</summary>
        public string PackageVersion { get; set; }

        public List<ComponentInput> Inputs { get; set; } = new();
        public List<string> Outputs { get; set; } = new();

        /// <summary>Kiosk key of an output → the variable of the package it is read from.</summary>
        public Dictionary<string, string> OutputVariables { get; set; } = new();

        /// <summary>
        /// Kiosk key of an output → its unit and description, as the package's sheet says them
        /// (<c>&lt;out key var unit description/&gt;</c>) for a package whose CROP2ML files do not.
        /// </summary>
        public Dictionary<string, (string Unit, string Description)> OutputDefinitions { get; set; } = new();

        /// <summary>Kiosk key of an output → what it is in the balance of a matter (<c>&lt;out … reserve="nitrogen" /&gt;</c>).</summary>
        public Dictionary<string, Mosaic.Checks.MatterEntry> Matters { get; set; } = new();

        public List<ComponentParameter> Parameters { get; set; } = new();

        /// <summary>The choices it leaves to whoever runs it (<c>&lt;option&gt;</c>): see <see cref="OptionDeclaration"/>.</summary>
        public List<OptionDeclaration> Options { get; set; } = new();

        /// <summary>What its <c>&lt;option&gt;</c> elements say wrong: refused when a model takes it.</summary>
        public List<string> OptionProblems { get; set; } = new();

        /// <summary>The previous step's state, carried each morning: see <see cref="ComponentCarry"/>.</summary>
        public List<ComponentCarry> Carries { get; set; } = new();

        /// <summary>The lists the published code shared with its envirotyping probes: see <see cref="ComponentProbeShare"/>.</summary>
        public List<ComponentProbeShare> ProbeShares { get; set; } = new();

        /// <summary>The states the published copy left at 0 in its envirotyping probes: see <see cref="ComponentProbeReset"/>.</summary>
        public List<ComponentProbeReset> ProbeResets { get; set; } = new();

        /// <summary>
        /// The node whose package it calls — the same instance — rather than one of its own; null for its own. Set by a
        /// MOSAIC composite only (<see cref="MosaicComposite"/>): a participant's later units call the instance of its
        /// first, which alone is initialised; never written in a registry.
        /// </summary>
        public string Instance { get; set; }

        /// <summary>
        /// The MOSAIC composite (<see cref="MosaicComposite"/>) this node was made by — a segment of a participant, a take,
        /// a round of the arbitrator —; null for a component of the step as it is declared. Inside a composite no default plays.
        /// </summary>
        public string Composite { get; set; }

        /// <summary>The component of the step this node is a part of (a segment, a take, a round): its name; null for a whole component.</summary>
        public string PartOf { get; set; }

        public string MethodOrDefault =>
            string.IsNullOrWhiteSpace(Method) ? DefaultMethod : Method.Trim();

        /// <summary>A copy of its own: the step sets it without touching the registry's.</summary>
        public ComponentDeclaration Copy() => new()
        {
            Name = Name, PackageComponent = PackageComponent, Method = Method, Unit = Unit, CallsUnit = CallsUnit, Category = Category, Implements = Implements, RegistryFile = RegistryFile, Package = Package, PackageVersion = PackageVersion, Instance = Instance, Step = Step,
            Inputs = new List<ComponentInput>(Inputs), Outputs = new List<string>(Outputs),
            OutputVariables = new Dictionary<string, string>(OutputVariables),
            OutputDefinitions = new Dictionary<string, (string, string)>(OutputDefinitions),
            Matters = new Dictionary<string, Mosaic.Checks.MatterEntry>(Matters),
            Parameters = new List<ComponentParameter>(Parameters), Carries = new List<ComponentCarry>(Carries), ProbeShares = new List<ComponentProbeShare>(ProbeShares), ProbeResets = new List<ComponentProbeReset>(ProbeResets),
            Options = new List<OptionDeclaration>(Options), OptionProblems = new List<string>(OptionProblems),
            Units = new List<ComponentDeclaration>(Units),
            Rounds = new List<ArbitrationRound>(Rounds),
            Composite = Composite, PartOf = PartOf, EntryIndex = EntryIndex,
        };

        /// <summary>
        /// A composition's units, in their order (<see cref="CompositeDeclaration"/>): the components it calls one after
        /// the other, as the step's one component. Empty for a component that calls its package itself.
        /// </summary>
        public List<ComponentDeclaration> Units { get; set; } = new();

        public bool IsComposite => Units.Count > 0;

        /// <summary>What the step calls for it: its units, or itself.</summary>
        public IEnumerable<ComponentDeclaration> Called => IsComposite ? Units : new[] { this };
    }
}
