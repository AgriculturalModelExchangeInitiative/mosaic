using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Mosaic.Checks;
using Mosaic.Components;
using Mosaic.Kiosk;
using Mosaic.Orchestration;

namespace Mosaic.Ui
{
    /// <summary>How much a finding of the order weighs: to fix before running, or to check.</summary>
    public enum OrderSeverity { Fix, Check }

    /// <summary>
    /// One thing the order says about a component: a short tag for the schema, what is wrong in a sentence, and the remedy
    /// in a sentence.
    /// </summary>
    public sealed record OrderFinding(OrderSeverity Severity, string Tag, string Says, string Remedy);

    /// <summary>
    /// The order read as a check of the definition, in the words the other platforms use for the same things: a loop of
    /// this step's links (Simulink's and Modelica's algebraic loop, PlantSimEngine's cyclic dependency), a variable with two
    /// writers (an over-determined system), an input with no source (an unconnected input). Red is to fix — the step
    /// cannot be ordered, or a variable has two owners —; amber is to check — the run takes it from outside the step.
    ///
    /// <para><b>Why here.</b> A component runs after every component whose value of the step it reads; of those, the last one
    /// is what holds it at its number. Followed back, those form the chain that places it.</para>
    ///
    /// <para>Computed from the <see cref="ComponentMap"/> alone, once per map: the map is rebuilt on every edit, so the
    /// check is too.</para>
    /// </summary>
    public sealed class OrderCheck
    {
        private static readonly ConditionalWeakTable<ComponentMap, OrderCheck> Known = new();

        private readonly Dictionary<Component, List<OrderFinding>> _found = new();
        private readonly Dictionary<Component, List<(Component From, IReadOnlyList<string> Keys)>> _before = new();

        /// <summary>The check of this map, computed the first time it is asked for.</summary>
        public static OrderCheck Of(ComponentMap map) => map == null ? Empty : Known.GetValue(map, m => new OrderCheck(m));

        private static readonly OrderCheck Empty = new(null);

        /// <summary>The components of each loop of this step's links, in the order the loop runs through them.</summary>
        public IReadOnlyList<IReadOnlyList<Component>> Loops { get; }

        /// <summary>The variables written by more than one component of the step.</summary>
        public IReadOnlyList<string> WrittenTwice { get; }

        /// <summary>The variables read that no component of the step writes, nor the simulation.</summary>
        public IReadOnlyList<string> NoSource { get; }

        /// <summary>The components whose window of the stage calendar goes beyond the window of a component whose value of the step they read.</summary>
        public IReadOnlyList<Component> WiderThanWriters { get; private set; } = Array.Empty<Component>();

        /// <summary>The links whose writer's package and reader's package give the value two different units.</summary>
        public IReadOnlyList<string> UnitMismatches { get; private set; } = Array.Empty<string>();

        /// <summary>
        /// The components that plug their CROP2ML package in wrong (<see cref="PackageIntegration"/>): a variable the package
        /// does not have, a the previous step neither carried nor read, a link that hands another type than the unit declares.
        /// </summary>
        public IReadOnlyList<string> Integration { get; private set; } = Array.Empty<string>();

        /// <summary>What is to fix: each loop once, each variable written twice once.</summary>
        public int ToFix => Loops.Count + WrittenTwice.Count + Integration.Count;

        /// <summary>Every variable the step's components read or write: what a sentence of the check sets as a key.</summary>
        public ISet<string> Keys { get; }

        /// <summary>The components with something found, in the order of the step.</summary>
        public IReadOnlyList<Component> Flagged { get; }

        private OrderCheck(ComponentMap map)
        {
            var components = map?.Components ?? Array.Empty<Component>();
            foreach (var m in components) _found[m] = new List<OrderFinding>();

            // what each component waits for this step: the writers of what it reads of the step, and the component whose instance it calls
            foreach (var m in components)
                _before[m] = m.Inputs.Where(l => l.Kind == LinkKind.ThisStep)
                    .SelectMany(l => l.From.Where(f => f != m).Select(f => (From: f, l.Key)))
                    .GroupBy(x => x.From)
                    .Select(g => (g.Key, (IReadOnlyList<string>)g.Select(x => x.Key).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToList()))
                    .ToList();
            var caseOf = new Dictionary<string, Component>(StringComparer.Ordinal);
            foreach (var m in components)
                foreach (var d in m.Declaration.Called)
                    caseOf.TryAdd(d.Name, m);
            foreach (var m in components)
                foreach (var d in m.Declaration.Called.Where(d => !string.IsNullOrWhiteSpace(d.Instance)))
                    if (caseOf.TryGetValue(d.Instance.Trim(), out var lender) && lender != m && _before[m].All(b => b.From != lender))
                        _before[m].Add((lender, Array.Empty<string>()));

            // the loops: among what the order could not place, the strongly connected parts; the rest only waits for one
            var unplaced = components.Where(m => m.InCycle).ToList();
            var loops = Strong(unplaced).Where(c => c.Count > 1).ToList();
            Loops = loops;
            var inLoop = loops.SelectMany(c => c).ToHashSet();
            // a diagnostic, not a remedy: each link of the loop, what it carries and of which kind; how to break it is the model's choice
            foreach (var loop in loops)
            {
                var links = loop.Select((reader, i) => (From: loop[(i + loop.Count - 1) % loop.Count], To: reader))
                    .Where(p => _before[p.To].Any(b => b.From == p.From))
                    .Select(p => $"{p.To.Name} ← {Carried(p.From, p.To)} · {p.From.Name}");
                var says = $"Loop of {loop.Count}: none can run first.\n" + string.Join("\n", links);
                foreach (var m in loop)
                    _found[m].Add(new OrderFinding(OrderSeverity.Fix, "loop", says, null));
            }
            foreach (var m in unplaced.Where(m => !inLoop.Contains(m)))
            {
                var waits = _before[m].Where(b => b.From.InCycle).Select(b => b.From.Name).Distinct().ToList();
                _found[m].Add(new OrderFinding(OrderSeverity.Fix, "after a loop",
                    $"Waits for {string.Join(", ", waits)}, caught in a loop.", null));
            }

            // a variable has one owner
            var twice = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var m in components)
                foreach (var output in m.Outputs.Where(o => o.AlsoWrittenBy.Count > 0))
                {
                    twice.Add(output.Key);
                    _found[m].Add(new OrderFinding(OrderSeverity.Fix, "2 writers",
                        $"“{output.Key}” also computed by {string.Join(", ", output.AlsoWrittenBy.Select(x => x.Name))}.",
                        "One owner per variable: untick one, or let it send an offer or a demand to the other."));
                }
            WrittenTwice = twice.ToList();

            // read from nowhere in the step
            var none = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var m in components)
            {
                var keys = m.Inputs.Where(l => l.Kind == LinkKind.Exogenous).Select(l => l.Key).Distinct()
                            .OrderBy(k => k, StringComparer.Ordinal).ToList();
                if (keys.Count == 0) continue;
                none.UnionWith(keys);
                _found[m].Add(new OrderFinding(OrderSeverity.Check, "no source",
                    (keys.Count == 1 ? $"“{keys[0]}” computed by no process: read from the project." : $"{keys.Count} inputs computed by no process: read from the project.")
                    + (keys.Count == 1 ? "" : "\n" + string.Join("\n", keys.Select(k => "· " + k))),
                    "Tick the process that computes it, or pick its source. Soil, site, management: fine as is."));
            }
            NoSource = none.ToList();

            // a window wider than its writers': the steps it runs and they do not, it reads a value not written that step
            var stages = StageWindow.Stages(components.SelectMany(m => m.Inputs.Select(l => l.Key))
                .Concat(components.SelectMany(m => m.Declaration.Inputs.Where(i => i.Condition).Select(i => i.Until)))
                .Where(k => k != null));
            (int Start, int End) Span(Component m)
            {
                var w = StageWindow.Of(m.Declaration.Inputs.Where(i => i.Condition).ToList());
                return (w == null ? 0 : 1 + stages.IndexOf(w.Value.From),
                        w?.Until == null ? int.MaxValue : 1 + stages.IndexOf(w.Value.Until));
            }
            var wider = new List<Component>();
            foreach (var m in components)
            {
                var span = Span(m);
                var outside = m.Inputs.Where(l => l.Kind == LinkKind.ThisStep && !l.Activation)
                    .SelectMany(l => l.From.Where(f => f != m).Select(f => (Writer: f, l.Key)))
                    .Where(x => { var s = Span(x.Writer); return span.Start < s.Start || span.End > s.End; })
                    .GroupBy(x => x.Writer).ToList();
                if (outside.Count == 0) continue;
                wider.Add(m);
                foreach (var g in outside)
                {
                    // what it gets on the steps its writer does not run: a state keeps its last value, a flux is nothing
                    var keys = g.Select(x => x.Key).Distinct().OrderBy(k => k, StringComparer.Ordinal)
                                .Select(k => KindOf(g.Key, k) == "flux" ? $"{k} = 0" : $"{k} held").ToList();
                    _found[m].Add(new OrderFinding(OrderSeverity.Check, "window",
                        $"Runs {m.Window ?? "every step"}, {g.Key.Name} only {g.Key.Window ?? "every step"}. Beyond, it reads:\n"
                        + string.Join("\n", keys.Select(k => "· " + k)), null));
                }
            }
            WiderThanWriters = wider;

            // a unit the writer's package gives and the reader's expects otherwise: the link carries the number, not the unit
            var mismatches = new List<string>();
            foreach (var m in components)
                foreach (var link in m.Inputs.Where(l => !l.Activation && l.Declared != null && l.Transform.IsNone && l.From.Count == 1
                                                         && l.Kind is LinkKind.ThisStep or LinkKind.PreviousStep or LinkKind.Initial))
                {
                    var expected = KioskDefinitions.ExpectedUnit(m.Declaration, link.Declared);
                    var given = KioskDefinitions.GivenUnit(link.From[0].Declaration, link.Key);
                    if (expected.Length == 0 || given.Length == 0 || KioskDefinitions.SameUnit(expected, given)) continue;
                    mismatches.Add($"{link.From[0].Name} → {m.Name}: {link.Key}");
                    _found[m].Add(new OrderFinding(OrderSeverity.Check, "unit",
                        $"“{link.Declared.Var}” expected in {expected}, {link.From[0].Name} gives {given}.",
                        "Fix the unit in the wrong package, or convert on the link."));
                }
            UnitMismatches = mismatches;

            // how each component plugs its package in, against the package: what would stop the first call, or never be said
            var integration = new List<string>();
            foreach (var m in components)
            {
                foreach (var finding in PackageIntegration.Check(m.Declaration))
                {
                    integration.Add($"{m.Name}: {finding.Tag}");
                    _found[m].Add(new OrderFinding(OrderSeverity.Fix, finding.Tag, finding.Says, finding.Remedy));
                }
                foreach (var link in m.Inputs.Where(l => !l.Activation && l.Declared != null && l.From.Count == 1
                                                         && l.Kind is LinkKind.ThisStep or LinkKind.PreviousStep or LinkKind.Initial))
                {
                    var writer = link.From[0].Declaration;
                    var given = writer.OutputVariables.TryGetValue(link.Key, out var var) ? PackageIntegration.TypeOf(writer, var) : "";
                    var expected = PackageIntegration.TypeOf(m.Declaration, link.Declared.Var);
                    if (PackageIntegration.Joins(given, expected)) continue;
                    integration.Add($"{link.From[0].Name} → {m.Name}: {link.Key} ({given} into {expected})");
                    _found[m].Add(new OrderFinding(OrderSeverity.Fix, "type",
                        $"“{link.Declared.Var}” expects a {expected}, {link.From[0].Name} gives a {given}: the run would stop.",
                        "Read one item of the list (item on the link), or fix the type in the package."));
                }
            }
            Integration = integration;

            Flagged = components.Where(m => _found[m].Count > 0).OrderBy(m => m.Index).ToList();
            Keys = components.SelectMany(m => m.Inputs.Select(l => l.Key).Concat(m.Outputs.Select(o => o.Key)))
                          .ToHashSet(StringComparer.Ordinal);
        }

        /// <summary>What was found about a component, the things to fix first.</summary>
        public IReadOnlyList<OrderFinding> For(Component component) =>
            component != null && _found.TryGetValue(component, out var found)
                ? found.OrderBy(f => f.Severity).ToList()
                : Array.Empty<OrderFinding>();

        /// <summary>The weight of the worst finding about a component; null when nothing was found.</summary>
        public OrderSeverity? StateOf(Component component) =>
            component != null && _found.TryGetValue(component, out var found) && found.Count > 0 ? found.Min(f => f.Severity) : null;

        /// <summary>The summary line: valid or how many to fix, and what to check.</summary>
        public string Summary =>
            (ToFix == 0 ? "Order OK" : $"{ToFix} to fix")
            + (NoSource.Count == 0 ? "" : $" · {NoSource.Count} no source")
            + (WiderThanWriters.Count == 0 ? "" : $" · {WiderThanWriters.Count} stage gap{(WiderThanWriters.Count > 1 ? "s" : "")}")
            + (UnitMismatches.Count == 0 ? "" : $" · {UnitMismatches.Count} unit{(UnitMismatches.Count > 1 ? "s" : "")}");

        /// <summary>The summary's details, for its tooltip.</summary>
        public string SummaryDetail
        {
            get
            {
                var lines = new List<string>();
                if (Loops.Count > 0) lines.Add($"{Loops.Count} loop{(Loops.Count > 1 ? "s" : "")}: processes waiting on each other");
                if (WrittenTwice.Count > 0) lines.Add($"{WrittenTwice.Count} variable{(WrittenTwice.Count > 1 ? "s" : "")} computed twice");
                if (NoSource.Count > 0) lines.Add($"{NoSource.Count} no source: inputs read from the project");
                if (WiderThanWriters.Count > 0)
                    lines.Add($"{WiderThanWriters.Count} stage gap{(WiderThanWriters.Count > 1 ? "s" : "")}: runs on stages where what it reads is not computed");
                if (Integration.Count > 0)
                    lines.Add($"{Integration.Count} package wiring error{(Integration.Count > 1 ? "s" : "")}:\n"
                              + string.Join("\n", Integration.Select(x => "· " + x)));
                if (UnitMismatches.Count > 0)
                    lines.Add($"{UnitMismatches.Count} unit mismatch{(UnitMismatches.Count > 1 ? "es" : "")}:\n"
                              + string.Join("\n", UnitMismatches.Select(x => "· " + x)));
                if (lines.Count == 0) lines.Add("Each process has its place, each variable one owner, each input a source.");
                if (Flagged.Count > 0) lines.Add("Click: next one concerned");
                return string.Join("\n", lines);
            }
        }

        /// <summary>
        /// The component that holds this one at its number — the last of those whose value of the step it reads — and what it
        /// reads from it; null when it waits for none, or is in a loop.
        /// </summary>
        public (Component From, IReadOnlyList<string> Keys)? HeldBy(Component component)
        {
            if (component == null || component.InCycle || !_before.TryGetValue(component, out var before) || before.Count == 0) return null;
            var last = before.OrderByDescending(b => b.From.Index).First();
            return last;
        }

        /// <summary>The chain that places a component: the component that holds it, the one that holds that one, and so on, first first.</summary>
        public IReadOnlyList<Component> Chain(Component component)
        {
            var chain = new List<Component>();
            var seen = new HashSet<Component>();
            for (var at = component; at != null && seen.Add(at); at = HeldBy(at)?.From)
                chain.Add(at);
            chain.Reverse();
            return chain;
        }

        /// <summary>Why a component is at its number, in a sentence.</summary>
        public string WhyHere(Component component)
        {
            if (component == null) return "";
            if (component.InCycle) return "No place: caught in a loop.";
            var held = HeldBy(component);
            if (held == null)
                return $"Needs nothing computed earlier in the step: #{component.Index + 1} by the registry's order.";
            var (from, keys) = held.Value;
            return keys.Count == 0
                ? $"After {from.Name} (#{from.Index + 1}), whose instance it reuses."
                : $"After {from.Name} (#{from.Index + 1}), which computes " + string.Join(", ", keys) + ".";
        }

        /// <summary>Tarjan's strongly connected parts over this step's links, each in the order a walk of the loop meets them.</summary>
        private List<List<Component>> Strong(List<Component> among)
        {
            var inside = among.ToHashSet();
            var index = new Dictionary<Component, int>();
            var low = new Dictionary<Component, int>();
            var stack = new Stack<Component>();
            var onStack = new HashSet<Component>();
            var parts = new List<List<Component>>();
            int next = 0;

            IEnumerable<Component> Next(Component m) => _before[m].Select(b => b.From).Where(inside.Contains);

            void Visit(Component m)
            {
                index[m] = low[m] = next++;
                stack.Push(m);
                onStack.Add(m);
                foreach (var w in Next(m))
                {
                    if (!index.ContainsKey(w))
                    {
                        Visit(w);
                        low[m] = Math.Min(low[m], low[w]);
                    }
                    else if (onStack.Contains(w)) low[m] = Math.Min(low[m], index[w]);
                }
                if (low[m] != index[m]) return;
                var part = new List<Component>();
                Component x;
                do
                {
                    x = stack.Pop();
                    onStack.Remove(x);
                    part.Add(x);
                } while (x != m);
                parts.Add(Walk(part));
            }

            foreach (var m in among.OrderBy(m => m.Index))
                if (!index.ContainsKey(m)) Visit(m);
            return parts;
        }

        /// <summary>The keys a component reads of the step from another, each with its kind (“state”, “flux”), as a person reads them.</summary>
        private string Carried(Component from, Component to)
        {
            var keys = _before[to].Where(b => b.From == from).SelectMany(b => b.Keys).ToList();
            return keys.Count == 0 ? "its instance" : string.Join(", ", keys.Select(k => KindOf(from, k) is { } kind ? $"{k} ({kind})" : k));
        }

        /// <summary>
        /// What a key is, as its writer's CROP2ML package declares it: “flux” for a rate (nothing on a step it does not run,
        /// read a step late it lags), “state” otherwise; null when the writer declares no category (BioMA, a host step).
        /// The engine reads the same declaration (<c>MosaicComponent.Rates</c>).
        /// </summary>
        public static string KindOf(Component writer, string key)
        {
            // a composite publishes what its calls write: the last call that writes the key says what it is
            foreach (var declaration in writer.Declaration.Called.Reverse())
            {
                if (string.IsNullOrWhiteSpace(declaration.PackageComponent) || !declaration.OutputVariables.TryGetValue(key, out var variable)) continue;
                if (variable.Trim().StartsWith("s1.", StringComparison.Ordinal)) return "state";
                return PackageUnits.Of(declaration.PackageComponent).Categories.TryGetValue(PackageUnits.CompositeVariable(variable), out var category)
                    ? category == "rate" ? "flux" : "state"
                    : null;
            }
            return null;
        }

        /// <summary>A loop's components in the order of a walk along its links, writer before reader, from its first in the step.</summary>
        private List<Component> Walk(List<Component> part)
        {
            var set = part.ToHashSet();
            var start = part.OrderBy(m => m.Index).First();
            var walk = new List<Component> { start };
            var seen = new HashSet<Component> { start };
            var at = start;
            while (true)
            {
                // a reader of what this one writes, inside the loop, not yet met
                var reader = part.Where(r => !seen.Contains(r) && _before[r].Any(b => b.From == at)).OrderBy(r => r.Index).FirstOrDefault();
                if (reader == null) break;
                walk.Add(reader);
                seen.Add(reader);
                at = reader;
            }
            // what the walk missed, in the order of the step
            walk.AddRange(part.Where(m => !seen.Contains(m)).OrderBy(m => m.Index));
            return walk;
        }
    }
}
