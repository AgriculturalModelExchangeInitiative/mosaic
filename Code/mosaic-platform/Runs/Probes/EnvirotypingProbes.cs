using System.Collections.Generic;
using System.Linq;
using Mosaic.Kiosk;
using Mosaic.Outputs.Declared;
using Mosaic.Project;
using Mosaic.Simulation;

namespace Mosaic.Runs
{
    /// <summary>
    /// The relaxed runs. Every step, up to seven copies of the simulation are stepped one step each with
    /// one or more stresses lifted, and what each copy grew is written beside what the real crop grew.
    /// The difference is the point: it is how much of the step's growth that stress cost.
    ///
    /// <para><b>This is the third thing the run does</b>, beside placing the season and stepping it.
    /// It is not a variant of the step — it is a measurement taken against it, and it has its own
    /// shape: seven combinations, each switchable, each a throwaway copy that lives for one step.</para>
    ///
    /// <para><b>The probes run BEFORE the real step and publish AFTER it</b> — an observer of the crop's steps
    /// (<see cref="ICropStepObserver"/>), which is why it is two calls rather than one. Before, it copies the
    /// simulation as the previous step left it, so a probe measures the same step the real crop is about to live; after,
    /// the answers go on the blackboard once the real step has run, into the slots the extractor reads.</para>
    ///
    /// <para><b>A probe is one step long, not one season.</b> Each copy is put back on the real state every
    /// morning and stepped once, so what it reports is a daily potential under relaxed stress — never a
    /// parallel season.</para>
    ///
    /// <para><b>Seven copies, built once and kept</b>, one per combination: building one was 65 % of a probe's
    /// cost (48 treatments, 26 Nov.). Kept, a copy is put back on the real state by
    /// <see cref="SimulationRun.ResyncFrom"/> — a fresh board, every component's Init, the state of the real one's
    /// components, its board — and nothing of the step before survives that a fresh copy would not have.</para>
    /// </summary>
    public sealed class EnvirotypingProbes : ICropStepObserver
    {
        private readonly Run _run;
        private readonly EnvirotypingItem _def;
        private readonly IReadOnlyList<Relaxed> _asked;
        // the variables that lift what each asked value lifts, by the model's <lifts>
        private readonly IReadOnlyList<HashSet<string>> _askedKeys;
        private readonly object[] _answers;
        private readonly SimulationRun[] _copies = new SimulationRun[7];

        public EnvirotypingProbes(Run run, EnvirotypingItem envirotyping)
        {
            _run = run;
            _def = envirotyping;
            var declared = Mosaic.Orchestration.DeclaredStep.ForLoadedProject();
            _asked = declared?.Outputs.Relaxed ?? System.Array.Empty<Relaxed>();
            _askedKeys = _asked.Select(r => r.Stresses.Select(s => declared.Lifts.First(l => l.Stress == s).Key).ToHashSet()).ToList();
            _answers = new object[_asked.Count];
            _wanted = Combinations.Where(c => _askedKeys.Any(k => k.SetEquals(c.Keys))).ToArray();
        }

        // the combinations the outputs ask for, in the published order
        private readonly Combination[] _wanted;

        /// <summary>Whether any probing happens at all: the treatment asks for it, and the outputs ask for a stress lifted.</summary>
        public bool Enabled => _def.DoInteractions && _wanted.Length > 0;

        /// <summary>The step the crop is about to live, measured under each relaxed combination.</summary>
        public void BeforeStep(SimulationRun step) => Probe(step);

        /// <summary>What was measured, on the board, once the real step has run.</summary>
        public void AfterStep(SimulationRun step)
        {
            // what the model's outputs ask for “with unlimited …” (Wheat.outputs.txt)
            for (int i = 0; i < _asked.Count; i++)
                if (_answers[i] != null) step.ModelKiosk.Set(_asked[i].Key, _answers[i]);
        }

        /// <summary>
        /// Steps one relaxed copy per combination the outputs ask for (“with unlimited water and nitrogen”).
        ///
        /// <para><b>The seven side by side.</b> Each copy only READS the real simulation — its state, its board — and
        /// the real one does not move while they run: they are measured before its step. Nothing else is shared but the
        /// weather, which is read, and the process's counters, which are safe across threads. So the copies run in
        /// parallel and each gives the bits it gives alone, in any order. The first step builds them, one after the
        /// other: building reads the package library and collects the missing parameters, the process's own.
        /// <c>MOSAIC_PROBES_SERIAL=1</c> runs them one after the other, to compare.</para>
        /// </summary>
        private void Probe(SimulationRun simulation)
        {
            var wanted = _wanted;

            // the first step: built in turn
            var built = new HashSet<int>();
            foreach (var c in wanted)
                if (_copies[c.Index] == null)
                {
                    _copies[c.Index] = Copy(simulation);
                    built.Add(c.Index);
                }

            void One(Combination c) => RunUnlimited(c, simulation, resync: !built.Contains(c.Index));
            // A list the published code shared with its probes (G6b): each probe's step leaves its entry in the crop's
            // list, which the next probe opens on -- in turn, in the published order
            if (simulation.SharesWithProbes)
                foreach (var c in wanted)
                {
                    One(c);
                    simulation.TakeFromProbe(_copies[c.Index]);
                }
            else if (Serial) foreach (var c in wanted) One(c);
            else System.Threading.Tasks.Parallel.ForEach(wanted, One);
        }

        private static readonly bool Serial = System.Environment.GetEnvironmentVariable("MOSAIC_PROBES_SERIAL") == "1";

        /// <summary>One relaxed combination: its slot and the stresses it lifts, in the published order (see <see cref="Probe"/>).</summary>
        private sealed record Combination(int Index, bool Water, bool Nitrogen, bool Temperature)
        {
            /// <summary>The variables this combination switches on.</summary>
            public HashSet<string> Keys { get; } = new[]
            {
                Water ? SimulationVariables.Stress.IsUnlimitedWater.Key : null,
                Nitrogen ? SimulationVariables.Stress.IsUnlimitedNitrogen.Key : null,
                Temperature ? SimulationVariables.Stress.IsUnlimitedTemperature.Key : null,
            }.Where(k => k != null).ToHashSet();
        }

        private static readonly Combination[] Combinations =
        {
            new(0, true, false, false),
            new(1, false, true, false),
            new(2, false, false, true),
            new(3, true, true, false),
            new(4, true, false, true),
            new(5, false, true, true),
            new(6, true, true, true),
        };

        /// <summary>A copy of the simulation as it stands: built, initialised, put on its state.</summary>
        private SimulationRun Copy(SimulationRun simulation) => new SimulationRun(_run, simulation, true);   // times its own parts

        private void RunUnlimited(Combination combination, SimulationRun simulation, bool resync)
        {
            bool isUnlimitedWater = combination.Water, isUnlimitedNitrogen = combination.Nitrogen,
                 isUnlimitedTemperature = combination.Temperature;

            // THE COPY OF THIS COMBINATION, KEPT FROM YESTERDAY -- built the first step only. Reusing one failed in
            // September, in the adapters' time: ComponentStateCopy.Of ends with `return fallback` -- whatever it does not
            // recognise as state, the TARGET keeps -- and an adapter kept the previous probe's leftovers there (the
            // envirotyping columns, 48 differing rows -> 192). Every component calls a package now, its state the domain
            // objects of its call, which the copy takes whole; the judge is the envirotyping columns at the bit.
            ProbeCost.CountProbe();
            var relaxed = _copies[combination.Index];
            if (resync) relaxed.ResyncFrom(simulation);   // times its own parts
            relaxed.ForgetAsPublishedProbe();             // what the published copy did not copy (G6)

            relaxed.IsUnlimitedWater = isUnlimitedWater;
            relaxed.IsUnlimitedNitrogen = isUnlimitedNitrogen;
            relaxed.IsUnlimitedTemperature = isUnlimitedTemperature;
            relaxed.RootsMayBeGrown = true;

            var stepped = ProbeCost.Now;
            relaxed.RunStep();
            ProbeCost.Add(ProbeCost.Part.Step, stepped);

            var ran = new OutputRun("", new[] { relaxed.ModelKiosk });
            for (int i = 0; i < _asked.Count; i++)
                if (_askedKeys[i].SetEquals(combination.Keys))
                    _answers[i] = _asked[i].Of.Value(ran, new OutputPlace(0));
        }
    }
}
