using System;
using System.Collections.Generic;
using System.Linq;
using Mosaic.Components;
using Mosaic.Registry;

namespace Mosaic.Orchestration
{
    /// <summary>Where the value an input reads comes from.</summary>
    public enum LinkKind
    {
        /// <summary>Written earlier the same step by another active component.</summary>
        ThisStep,

        /// <summary>Declared as the previous step's value, written by another active component.</summary>
        PreviousStep,

        /// <summary>Written by the component itself and by no other: its own state, carried over.</summary>
        Own,

        /// <summary>Written by no active component: it comes from outside the step.</summary>
        Exogenous,

        /// <summary>Read once, before the first step, for the package's Init: orders nothing.</summary>
        Initial,

        /// <summary>
        /// Written by no component but by the simulation itself — its clock or its crop calendar
        /// (<see cref="Mosaic.Simulation.SimulationContract"/>): on the board before the step runs, so it orders nothing.
        /// </summary>
        Simulation,
    }

    /// <summary>
    /// One input of one component, and the components that write it. <see cref="From"/> is empty for
    /// <see cref="LinkKind.Own"/>, <see cref="LinkKind.Exogenous"/> and <see cref="LinkKind.Simulation"/>, and holds more than one component
    /// only when several write the same variable — which the first rule forbids, and which is then
    /// reported. <see cref="Activation"/> marks a flag the component runs under: read like any other
    /// input, and written first like any other. <see cref="Declared"/> is the input the link arrives
    /// at, which carries what the link does to the value.
    /// </summary>
    public sealed record ComponentLink(
        string Key, bool PreviousStep, LinkKind Kind, IReadOnlyList<Component> From, Component To, bool Activation,
        ComponentInput Declared = null)
    {
        /// <summary>What the link does to the value: an element, a conversion — or nothing.</summary>
        public LinkTransform Transform => Declared?.Link ?? LinkTransform.None;
    }

    /// <summary>One output of one component: the components that read it, and any other that writes it.</summary>
    public sealed record ComponentOutput(
        string Key, IReadOnlyList<Component> ReadBy, IReadOnlyList<Component> AlsoWrittenBy);

    /// <summary>An active component, placed in the step its links derive.</summary>
    public sealed class Component
    {
        internal Component(ComponentDeclaration declaration)
        {
            Declaration = declaration;
        }

        public ComponentDeclaration Declaration { get; }

        public string Name => Declaration.Name;
        public string PackageComponent => Declaration.PackageComponent;
        public string Method => Declaration.MethodOrDefault;

        /// <summary>The inputs that condition its call, or null when it runs every step.</summary>
        public string Activation
        {
            get
            {
                var conditions = Declaration.Inputs.Where(i => i.Condition)
                                            .Select(i => i.Until == null ? i.Key : i.Key + " until " + i.Until).ToList();
                return conditions.Count == 0 ? null : string.Join(" and ", conditions);
            }
        }

        /// <summary>Its window of the stage calendar as a person reads it (“from emergence to end of grain filling”), or null when it runs every step.</summary>
        public string Window => Declaration.Inputs.Any(i => i.Condition) ? StageWindow.TextOf(Declaration) : null;

        /// <summary>Its place in the derived order of the step.</summary>
        public int Index { get; internal set; }

        /// <summary>
        /// 0 when it reads nothing written this step, otherwise one past the highest rank among the
        /// components it reads this step's values from. Two components of the same rank do not depend on each
        /// other.
        /// </summary>
        public int Level { get; internal set; }

        /// <summary>Caught in a loop of this step's links that no the previous step's link cuts.</summary>
        public bool InCycle { get; internal set; }

        public IReadOnlyList<ComponentLink> Inputs { get; internal set; } = Array.Empty<ComponentLink>();
        public IReadOnlyList<ComponentOutput> Outputs { get; internal set; } = Array.Empty<ComponentOutput>();
        public IReadOnlyList<string> Problems { get; internal set; } = Array.Empty<string>();

        public override string ToString() => Name;
    }

    /// <summary>
    /// The step as the component page defines it: active components, the links between them, and the order
    /// those links derive. Nothing is written about the order; it is computed.
    ///
    /// <para><b>The order.</b> A component comes after every component it reads a value of the day from.
    /// Components ready at the same time do not depend on each other: they run in the order of their names, only so that
    /// two runs go the same way. No value may depend on it — <see cref="ReversedTies"/> is how that is checked. The previous
    /// step's links order nothing: they are what cuts a loop.</para>
    ///
    /// <para><b>What it refuses, as the page lists it.</b> A variable written by two components; a loop
    /// of this step's links. Both are reported, neither stops the map from being drawn: a screen that
    /// went blank on the first mistake would not show where the mistake is.</para>
    /// </summary>
    public sealed class ComponentMap
    {
        private ComponentMap(
            IReadOnlyList<Component> components, IReadOnlyList<ComponentLink> links, IReadOnlyList<string> problems, string loop)
        {
            Components = components;
            Links = links;
            Problems = problems;
            Loop = loop;
            Levels = components.Count == 0 ? 0 : components.Max(m => m.Level) + 1;
        }

        /// <summary>
        /// Components ready at the same time taken in the reverse order of their names, when the environment variable
        /// MOSAIC_REVERSE_TIES is 1 (inherited by the workers of a parallel run). For the check that the order does not matter
        /// (Code/NonRegressionReport/order_check.py): the same simulation both ways must give the same values, or a component
        /// depends on another without declaring it.
        /// </summary>
        public static bool ReversedTies { get; } = Environment.GetEnvironmentVariable("MOSAIC_REVERSE_TIES") == "1";

        /// <summary>In the derived order.</summary>
        public IReadOnlyList<Component> Components { get; }

        public IReadOnlyList<ComponentLink> Links { get; }
        public IReadOnlyList<string> Problems { get; }

        /// <summary>
        /// The loop of this step's links among <see cref="Problems"/>, or null. Refused: one of its links must say it reads
        /// the previous step's value.
        /// </summary>
        public string Loop { get; }
        public int Levels { get; }

        public static ComponentMap Of(IEnumerable<ComponentDeclaration> active)
        {
            var components = active.Select(d => new Component(d)).ToList();
            var problems = new List<string>();

            foreach (var twice in components.GroupBy(m => m.Name, StringComparer.Ordinal).Where(g => g.Count() > 1))
                problems.Add($"Two active components are called “{twice.Key}”.");

            var writers = new Dictionary<string, List<Component>>(StringComparer.Ordinal);
            foreach (var m in components)
                foreach (var key in m.Declaration.Outputs.Where(k => !string.IsNullOrWhiteSpace(k)).Distinct())
                {
                    if (!writers.TryGetValue(key, out var list)) writers[key] = list = new List<Component>();
                    list.Add(m);
                }

            foreach (var (key, list) in writers.Where(w => w.Value.Count > 1).OrderBy(w => w.Key, StringComparer.Ordinal))
                problems.Add($"“{key}” is written by {string.Join(", ", list.Select(m => m.Name))}: "
                             + "a variable has only one owner.");

            var links = new List<ComponentLink>();
            var before = components.ToDictionary(m => m, _ => new HashSet<Component>());

            foreach (var m in components)
            {
                // a window's end (until=) is read like its start: a link of its own
                var wanted = m.Declaration.Inputs
                    .SelectMany(i => i.Until == null ? new[] { i } : new[] { i, i with { Key = i.Until, Until = null } })
                    .Where(i => !string.IsNullOrWhiteSpace(i.Key))
                    // the read for Init and the read of the step are two links: only the second orders the step
                    .GroupBy(i => (i.Key, i.PreviousStep, Activation: i.Condition, i.Init))
                    .Select(g => (g.Key.Key, g.Key.PreviousStep, g.Key.Activation, Declared: g.First()));

                var inputs = new List<ComponentLink>();
                foreach (var (key, previousStep, activation, declared) in wanted)
                {
                    var all = writers.TryGetValue(key, out var w) ? w : new List<Component>();
                    var others = all.Where(x => x != m).ToList();
                    bool own = all.Contains(m);

                    var kind = others.Count > 0
                                   ? (declared.Init ? LinkKind.Initial : previousStep ? LinkKind.PreviousStep : LinkKind.ThisStep)
                             : own ? LinkKind.Own
                             : Mosaic.Simulation.SimulationContract.IsSet(key) ? LinkKind.Simulation
                             : LinkKind.Exogenous;

                    inputs.Add(new ComponentLink(key, previousStep, kind, others, m, activation, declared));
                    if (kind == LinkKind.ThisStep) before[m].UnionWith(others);
                }

                m.Inputs = inputs
                    .OrderByDescending(l => l.Activation)
                    .ThenBy(l => l.Kind)
                    .ThenBy(l => l.Key, StringComparer.Ordinal)
                    .ToList();
                links.AddRange(m.Inputs);
            }

            // a component that calls another's instance (ComponentDeclaration.Instance) runs after it: the second pass of one
            // state, though it may read nothing the first wrote this step
            var caseOf = new Dictionary<string, Component>(StringComparer.Ordinal);
            foreach (var m in components)
                foreach (var d in m.Declaration.Called)
                    caseOf.TryAdd(d.Name, m);
            foreach (var m in components)
                foreach (var d in m.Declaration.Called.Where(d => !string.IsNullOrWhiteSpace(d.Instance)))
                    if (caseOf.TryGetValue(d.Instance.Trim(), out var lender) && lender != m)
                        before[m].Add(lender);

            var ordered = Order(components, before);
            var cycle = components.Where(m => !ordered.Contains(m)).ToList();
            string loop = null;
            if (cycle.Count > 0)
                problems.Add(loop = "Loop of links of the step that no link from the previous step breaks: "
                                    + string.Join(", ", cycle.Select(m => m.Name)) + ".");

            foreach (var m in ordered)
                m.Level = before[m].Select(p => p.Level + 1).DefaultIfEmpty(0).Max();

            // a loop has no rank of its own: it is drawn after everything, and marked
            int last = ordered.Count == 0 ? 0 : ordered.Max(m => m.Level) + 1;
            foreach (var m in cycle)
            {
                m.InCycle = true;
                m.Level = last;
            }

            var step = ordered.Concat(cycle).ToList();
            for (int i = 0; i < step.Count; i++) step[i].Index = i;

            foreach (var m in components)
            {
                m.Outputs = m.Declaration.Outputs
                    .Where(k => !string.IsNullOrWhiteSpace(k))
                    .Distinct()
                    .Select(key => new ComponentOutput(
                        key,
                        links.Where(l => l.Key == key && l.From.Contains(m)).Select(l => l.To).Distinct().ToList(),
                        writers[key].Where(x => x != m).ToList()))
                    .OrderBy(o => o.Key, StringComparer.Ordinal)
                    .ToList();

                var own = new List<string>();
                if (m.InCycle) own.Add("Caught in a loop of links of the step.");
                own.AddRange(m.Outputs.Where(o => o.AlsoWrittenBy.Count > 0).Select(o =>
                    $"Writes “{o.Key}”, which {string.Join(", ", o.AlsoWrittenBy.Select(x => x.Name))} writes too."));
                m.Problems = own;
            }

            return new ComponentMap(step, links, problems, loop);
        }

        /// <summary>
        /// Kahn's algorithm: repeatedly take, among the components whose predecessors are all placed, the
        /// first by name. What is never ready is in a loop.
        /// </summary>
        private static List<Component> Order(List<Component> components, Dictionary<Component, HashSet<Component>> before)
        {
            var placed = new List<Component>();
            var done = new HashSet<Component>();

            var byName = components.OrderBy(m => m.Name, StringComparer.Ordinal).ToList();
            if (ReversedTies) byName.Reverse();

            while (true)
            {
                var next = byName.FirstOrDefault(m => !done.Contains(m) && before[m].All(done.Contains));
                if (next == null) return placed;

                placed.Add(next);
                done.Add(next);
            }
        }
    }
}
