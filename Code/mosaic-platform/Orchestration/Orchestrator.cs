using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Mosaic.Components;
using Mosaic.Kiosk;
using Mosaic.Simulation;

namespace Mosaic.Orchestration
{
    /// <summary>
    /// Runs the components that make up a step, in the order their links derive, over one kiosk. It holds no
    /// model logic and no state: it knows the order, and it can tell you what that order implies.
    ///
    /// <para><b>One orchestrator over the whole step.</b> An orchestrator can only reason about the calls it
    /// holds; given the whole step, the whole step is checkable. No phases: each call carries its own
    /// conditions.</para>
    ///
    /// <para><b>What it answers before running anything.</b> Every component declares what it reads and
    /// writes, so the orchestrator can settle two questions no amount of reading the code settles
    /// reliably: which inputs nobody produces, and which are read before their producer runs — an
    /// ordering mistake, or a missing the previous step read. Those answers
    /// are only as wide as what it holds.</para>
    /// </summary>
    public sealed class Orchestrator
    {
        /// <summary>The whole step, call by call, in the order it runs.</summary>
        public IReadOnlyList<ComponentCall> Calls { get; }

        /// <summary>The balances the model checks: the trace says which call changed what is held (tag "matter").</summary>
        public IReadOnlyList<Mosaic.Checks.MatterBooks> Balances { get; init; } = Array.Empty<Mosaic.Checks.MatterBooks>();

        private string[] _thisStep;

        /// <summary>
        /// The step just run, call by call in the order of <see cref="Calls"/>: null for a call that ran, otherwise the
        /// condition that held it back. Null before the first step.
        /// </summary>
        public IReadOnlyList<string> ThisStep => _thisStep;

        public Orchestrator(IReadOnlyList<ComponentCall> calls) => Calls = calls;

        private IEnumerable<ComponentCall> AllCalls => Calls;

        /// <summary>
        /// Every condition the step is gated on. They are read like anything else, so they have to be
        /// produced — and produced before the call they gate.
        /// </summary>
        public IReadOnlyCollection<VariableInfo> Flags =>
            AllCalls.SelectMany(s => s.Flags)
                    .Distinct()
                    .OrderBy(f => f.Key)
                    .ToList();

        /// <summary>The components taking part, in the order they run.</summary>
        public IReadOnlyList<MosaicComponent> Components =>
            AllCalls.Select(s => s.Component).Distinct().ToList();

        /// <summary>
        /// Every component's Init, in the order of the step — but a component that reads at its Init what another publishes at
        /// its own waits for it: a soil temperature reads the layer count the soil water publishes at its Init, though
        /// it runs before the soil water every step. A loop of such reads keeps the step's order.
        /// </summary>
        public void Initialize(DictionaryKiosk kiosk) => Initialize(kiosk, Components);

        /// <summary>
        /// The crop's components alone Init again — those whose every call waits for a crop in the ground
        /// (<c>crop.is_sown</c>): the first step of a crop whose sowing date was searched, so that they start from the
        /// date found and not from the first step of the search (the original model made its crop again that step, Run.cs:678-694).
        /// They have not run yet: nothing of theirs is lost. The soil, the weather and the management keep their steps.
        /// </summary>
        public void InitializeCrop(DictionaryKiosk kiosk)
        {
            var crop = AllCalls.GroupBy(c => c.Component)
                .Where(g => g.All(c => c.Conditions.Any(k => k.Flag.Key == SimulationVariables.Crop.IsSown.Key)))
                .Select(g => g.Key)
                .ToHashSet();
            Initialize(kiosk, Components.Where(crop.Contains).ToList());
        }

        private static void Initialize(DictionaryKiosk kiosk, IReadOnlyList<MosaicComponent> components)
        {
            var pending = components.ToList();
            while (pending.Count > 0)
            {
                var next = pending.FirstOrDefault(m =>
                {
                    var reads = m.InitialReads.Select(v => v.Key).ToHashSet();
                    return !pending.Any(o => o != m && o.InitialWrites.Any(w => reads.Contains(w.Key)));
                }) ?? pending[0];
                next.Initialize(kiosk);
                pending.Remove(next);
            }
        }

        /// <summary>
        /// Runs the whole step, call by call, in order.
        ///
        /// <para><b>The step opens before its first component</b>: that is when the previous-step snapshot is
        /// taken, the one every the previous step read resolves against. Whatever the order, a the previous step read is
        /// the previous step's close.</para>
        /// </summary>
        public void Run(DictionaryKiosk kiosk)
        {
            kiosk.StartStep();

            _thisStep ??= new string[Calls.Count];
            for (int i = 0; i < Calls.Count; i++)
            {
                var call = Calls[i];

                // a flagged call keeps its place in the plan and simply does not fire this step -- and says why
                _thisStep[i] = call.WhyNotThisStep(kiosk);
                if (_thisStep[i] != null)
                {
                    // a call that does not take place this step moves nothing: its fluxes (its package's rates: a round's
                    // grants, a demand, a step's increment) are nothing, not the previous step's, which a reader would move again;
                    // its states — a reserve, the step's account of a source — keep their value
                    foreach (var rate in call.Component.Rates) Nothing(kiosk, rate);
                    continue;
                }

                var before = Mosaic.Checks.Trace.Enabled ? Balances.Select(b => b.Held(kiosk)).ToArray() : null;
                try
                {
                    call.Run(kiosk);
                }
                catch (Exception e)
                {
                    // Where, not just what. A component throwing "Index was out of range" from
                    // inside a generated strategy gives a stack trace full of framework frames and
                    // no indication of which of eighty calls was running. The plan knows.
                    throw new InvalidOperationException($"{call} threw {e.GetType().Name}: {e.Message}", e);
                }
                for (int b = 0; b < before?.Length; b++)
                {
                    double change = Balances[b].Held(kiosk) - before[b];
                    var matter = Balances[b].Matter;
                    if (change != 0.0)
                        Mosaic.Checks.Trace.Say("matter", 2000000, () => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{call}: {matter} {change:G9}"));
                }
            }
        }

        /// <summary>A flux that does not flow this step: 0, or a list of zeros as long as the one it holds.</summary>
        private static void Nothing(DictionaryKiosk kiosk, string key)
        {
            if (kiosk.TryGet<double>(key, out _)) kiosk.Set(key, 0.0);
            else if (kiosk.TryGet<List<double>>(key, out var list)) kiosk.Set(key, new List<double>(new double[list.Count]));
            else if (kiosk.TryGet<double[]>(key, out var array)) kiosk.Set(key, new double[array.Length]);
        }

        /// <summary>
        /// Takes on another orchestrator's state, so a probe run continues from where the real simulation stands
        /// instead of from a virgin soil. Components are paired positionally: both were built from the same step.
        /// </summary>
        public void TakeStateFrom(Orchestrator other)
        {
            var mine = Components;
            var theirs = other.Components;
            if (mine.Count != theirs.Count)
                throw new InvalidOperationException(
                    $"Cannot take state from a orchestrator of {theirs.Count} components into one of " +
                    $"{mine.Count}: the two were not built from the same step.");

            for (int i = 0; i < mine.Count; i++)
                mine[i].TakeStateFrom(theirs[i]);
        }

        /// <summary>Whether a component shares a list with the published envirotyping probes (G6b): the probes then run in turn.</summary>
        public bool SharesWithProbes => Components.Any(m => m.SharesWithProbes);

        /// <summary>A probe's copy, as the published copy of the universe made it: the states it did not copy are 0 (G6).</summary>
        public void ForgetAsPublishedProbe()
        {
            foreach (var component in Components) component.ForgetAsPublishedProbe();
        }

        /// <summary>What a probe's step left in the lists the published code shared with it (G6b); paired as <see cref="TakeStateFrom"/>.</summary>
        public void TakeFromProbe(Orchestrator probe)
        {
            var mine = Components;
            var theirs = probe.Components;
            for (int i = 0; i < mine.Count; i++)
                if (mine[i].SharesWithProbes) mine[i].TakeFromProbe(theirs[i]);
        }

        // ------------------------------------------------------------ diagnostics

        /// <summary>Every variable the orchestrator produces, at initialisation or during the step.</summary>
        public IReadOnlyCollection<VariableInfo> Produces =>
            AllCalls.SelectMany(s => s.Writes)
                    .Concat(Components.SelectMany(m => m.InitialWrites))
                    .Distinct()
                    .ToList();

        /// <summary>
        /// Variables a component both reads and writes: state it hands to itself from one step to the next,
        /// left on the kiosk rather than in a private field so another component can change it in
        /// between. Legitimate and deliberate — listed so the choice stays visible.
        /// </summary>
        public IReadOnlyCollection<VariableInfo> RoundTripState =>
            AllCalls.SelectMany(s => s.Reads.Where(r => s.Writes.Contains(r)))
                    .Distinct()
                    .OrderBy(v => v.Key)
                    .ToList();

        private IReadOnlyCollection<VariableInfo> Unproduced
        {
            get
            {
                var produced = Produces.ToHashSet();
                return AllCalls
                    .SelectMany(s => s.Reads.Concat(s.ReadsFromPreviousStep))
                    .Concat(AllCalls.SelectMany(s => s.Flags))
                    .Distinct()
                    .Where(v => !produced.Contains(v))
                    .OrderBy(v => v.Key)
                    .ToList();
            }
        }

        /// <summary>
        /// Variables that will not exist yet the first time they are read: the producer runs later that
        /// step, or the component is its own producer and reads before writing. Both work from step two, which
        /// makes this the worst kind of bug to find by running — the orchestrator looks broken when all
        /// that is missing is a starting value, which the producer should publish in its Initialize.
        /// </summary>
        public IReadOnlyCollection<VariableInfo> MissingStepZeroValues
        {
            get
            {
                var missing = new List<VariableInfo>();
                var seeded = Components.SelectMany(m => m.InitialWrites).ToHashSet();
                var produced = AllCalls.SelectMany(s => s.Writes).ToHashSet();
                var availableByNow = new HashSet<VariableInfo>(seeded);

                foreach (var step in AllCalls)
                {
                    foreach (var input in step.Reads.Concat(step.ReadsFromPreviousStep).Distinct())
                    {
                        if (availableByNow.Contains(input)) continue;
                        // nobody produces it: that is an ExternalInput, the bridge's problem
                        if (!produced.Contains(input)) continue;
                        missing.Add(input);
                    }

                    foreach (var output in step.Writes) availableByNow.Add(output);
                }
                return missing.Distinct().OrderBy(v => v.Key).ToList();
            }
        }

        /// <summary>
        /// Same-step reads whose producer runs LATER in the orchestrator. Each one is either a genuine
        /// ordering mistake, or a variable that should have been declared as read from the previous
        /// step. Both are worth knowing before the first run rather than after.
        /// </summary>
        public IReadOnlyCollection<OrderingProblem> OrderingProblems
        {
            get
            {
                var problems = new List<OrderingProblem>();
                var calls = AllCalls.ToList();

                // not from what Init publishes: every key exists by then, and a read of one its producer writes later
                // this step is still the previous step's value, by the order alone
                var producedSoFar = new HashSet<VariableInfo>();

                foreach (var call in calls)
                {
                    foreach (var input in call.Reads)
                    {
                        if (producedSoFar.Contains(input)) continue;
                        // a call reading what it writes itself is round-trip state, not a mistake
                        if (call.Writes.Contains(input)) continue;

                        var laterProducer = calls
                            .SkipWhile(s => s != call)
                            .FirstOrDefault(s => s.Writes.Contains(input));

                        // produced by nobody: that is an ExternalInput, not an ordering problem
                        if (laterProducer != null)
                            problems.Add(new OrderingProblem(input, call.Name, laterProducer.Name));
                    }

                    foreach (var output in call.Writes) producedSoFar.Add(output);
                }
                return problems;
            }
        }

        /// <summary>A readable summary of the orchestrator and what its declarations imply.</summary>
        public string Describe()
        {
            var text = new StringBuilder();

            foreach (var call in Calls)
                text.AppendLine($"    {call.Name}" +
                                (call.Conditions.Count > 0
                                    ? "  when " + string.Join(" and ", call.Conditions.Select(c => c.Until == null ? c.Flag.Key : c.Flag.Key + " until " + c.Until.Key))
                                    : "") +
                                $"  (reads {call.Reads.Count}" +
                                $", prev {call.ReadsFromPreviousStep.Count}" +
                                $", writes {call.Writes.Count})");

            var unproduced = Unproduced;
            var external = unproduced.Where(v => !SimulationContract.IsSet(v.Key)).ToList();
            text.AppendLine();
            text.AppendLine($"produces {Produces.Count} variables, " +
                            $"of which {RoundTripState.Count} are round-trip state");
            text.AppendLine($"needs {external.Count} seeded from outside the orchestrator:");
            foreach (var variable in external)
                text.AppendLine($"    {variable.Key}");

            var bySimulation = unproduced.Where(v => SimulationContract.IsSet(v.Key)).ToList();
            text.AppendLine($"reads {bySimulation.Count} the simulation sets:");
            foreach (var variable in bySimulation)
                text.AppendLine($"    {variable.Key}");

            var stepZero = MissingStepZeroValues;
            if (stepZero.Count > 0)
            {
                text.AppendLine();
                text.AppendLine($"{stepZero.Count} variable(s) read from the previous step with no initial value:");
                foreach (var variable in stepZero)
                    text.AppendLine($"    {variable.Key}");
            }

            var problems = OrderingProblems;
            if (problems.Count > 0)
            {
                text.AppendLine();
                text.AppendLine($"{problems.Count} ordering problem(s):");
                foreach (var problem in problems)
                    text.AppendLine($"    {problem}");
            }

            return text.ToString();
        }
    }

    /// <summary>
    /// A component reads a variable as if it were this step's, but its producer runs later in the step. Either
    /// the order is wrong, or the component meant to read the previous step's value and should say so.
    /// </summary>
    public sealed record OrderingProblem(VariableInfo Variable, string Consumer, string LaterProducer)
    {
        public override string ToString() => $"{Variable.Key}: read by {Consumer}, produced later by {LaterProducer}";
    }
}
