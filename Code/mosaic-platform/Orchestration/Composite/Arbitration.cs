using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Mosaic.Registry;

namespace Mosaic.Orchestration
{
    /// <summary>
    /// A step's arbitrators wired to their rounds. The rounds — their rule, their demands by priority, their sources in
    /// order, by key — are the composite's step's (<c>&lt;Allocation&gt;</c> in the .model.xml, <see cref="AssemblyStep"/>). Before the first
    /// step, each arbitrator of the step is given, on a copy of its own:
    /// <list type="bullet">
    ///   <item>an input per demand (<c>demand[i]</c>) and per source (<c>offer[j]</c>), in the order of its rounds;</item>
    ///   <item>its parameters <c>demandRound</c>, <c>roundRule</c>, <c>sourceRank</c>, from its rounds;</item>
    ///   <item>its outputs, under keys made by one rule — <see cref="Granted"/>, <see cref="Given"/>,
    ///     <see cref="Grant"/> —, which the consumers read as any other key.</item>
    /// </list>
    /// A ranked key no component of the step writes is refused.
    ///
    /// <para><b>An input no one writes, with a default</b> (<c>&lt;in key var default="0"/&gt;</c>): held at the
    /// package's default, and said before the run.</para>
    /// </summary>
    public static class Arbitration
    {
        /// <summary>What a demand was granted, from every source.</summary>
        public static string Granted(string demandKey) => demandKey + ".granted";

        /// <summary>What a source gave, to every demand.</summary>
        public static string Given(string offerKey) => offerKey + ".given";

        /// <summary>What a source has left to give this step, after the rounds so far.</summary>
        public static string Remaining(string offerKey) => offerKey + ".remaining";

        /// <summary>What a source has given this step, over the rounds so far.</summary>
        public static string GivenThisStep(string offerKey) => offerKey + ".given_today";

        /// <summary>What a source has made up beyond its offer this step, over the rounds so far: from outside the plant.</summary>
        public static string MadeUpThisStep(string offerKey) => offerKey + ".made_up_today";

        /// <summary>What a source gave to one demand.</summary>
        public static string Grant(string offerKey, string demandKey) => offerKey + ".to." + demandKey;

        /// <summary>The parameters an arbitrator is given from its rounds: never written by hand.</summary>
        public static readonly IReadOnlyList<string> Generated = new[] { "demandRound", "roundRule", "sourceRank", "sizedBy" };

        /// <summary>The step's components, each arbitrator wired to its rounds.</summary>
        public static List<ComponentDeclaration> Wire(List<ComponentDeclaration> components, List<string> refused)
        {
            var called = components.SelectMany(m => m.Called).ToList();
            var arbitrators = called.Where(m => m.IsArbitrator).ToDictionary(m => m.Name, StringComparer.Ordinal);

            // a demand or a source is read as it stands when the round runs: some component of the step must write it
            var written = called.Where(m => !m.IsArbitrator).SelectMany(m => m.Outputs).ToHashSet(StringComparer.Ordinal);
            var wired = new Dictionary<string, ComponentDeclaration>(StringComparer.Ordinal);
            foreach (var arbitrator in arbitrators.Values)
                wired[arbitrator.Name] = WireOne(arbitrator, written, refused);

            return components.Select(m => wired.TryGetValue(m.Name, out var w) && !m.IsComposite ? w : m).ToList();
        }

        private static ComponentDeclaration WireOne(ComponentDeclaration arbitrator, HashSet<string> written, List<string> refused)
        {
            var name = arbitrator.Name;
            foreach (var p in arbitrator.Parameters.Where(p => Generated.Contains(p.Name)))
                refused.Add($"“{name}” sets {p.Name}, which its allocations give it: remove the parameter.");
            foreach (var duplicate in arbitrator.Rounds.GroupBy(r => r.Name).Where(g => g.Count() > 1))
                refused.Add($"“{name}” has two allocations “{duplicate.Key}”.");

            var demands = new List<string>();
            var demandRound = new List<int>();
            var sources = new List<string>();
            for (int r = 0; r < arbitrator.Rounds.Count; r++)
            {
                var round = arbitrator.Rounds[r];
                if (round.Rule != "priority" && round.Rule != "proRata" && round.Rule != "sized")
                    refused.Add($"“{name}”, allocation “{round.Name}”: the rule is priority, proRata or sized, not “{round.Rule}”.");
                if ((round.Rule == "sized") != (round.SizedBy != null))
                    refused.Add($"“{name}”, allocation “{round.Name}”: " + (round.Rule == "sized"
                        ? "the rule sized says the source its demands are sized on (sizedBy)."
                        : "sizedBy belongs to the rule sized."));
                else if (round.SizedBy != null && !round.Sources.Contains(round.SizedBy))
                    refused.Add($"“{name}”, allocation “{round.Name}”, is sized on {round.SizedBy}, which is not one of its sources.");

                foreach (var key in round.Demands)
                {
                    if (!written.Contains(key))
                        refused.Add($"“{name}”, allocation “{round.Name}”, ranks the demand {key}, which no component of the step writes.");
                    if (demands.Contains(key))
                        refused.Add($"“{name}” ranks the demand {key} twice: a demand is in one round.");
                    demands.Add(key);
                    demandRound.Add(r);
                }
                foreach (var key in round.Sources)
                {
                    if (!written.Contains(key))
                        refused.Add($"“{name}”, allocation “{round.Name}”, draws on the source {key}, which no component of the step writes.");
                    if (round.Sources.Count(s => s == key) > 1)
                        refused.Add($"“{name}”, allocation “{round.Name}”, draws on {key} twice.");
                    if (!sources.Contains(key)) sources.Add(key);
                }
            }

            var wired = arbitrator.Copy();
            for (int i = 0; i < demands.Count; i++)
            {
                wired.Inputs.Add(new ComponentInput(demands[i], false, Var: $"demand[{i}]"));
                Publish(wired, Arbitration.Granted(demands[i]), $"granted[{i}]", refused);
                for (int j = 0; j < sources.Count; j++)
                    Publish(wired, Arbitration.Grant(sources[j], demands[i]), $"grant[{i * sources.Count + j}]", refused);
            }
            for (int j = 0; j < sources.Count; j++)
            {
                wired.Inputs.Add(new ComponentInput(sources[j], false, Var: $"offer[{j}]"));
                // the round the offer is read at: the first that draws on the source (a MOSAIC composite says it
                // round by round, from what the owners publish for each)
                int read = arbitrator.Rounds.FindIndex(r => r.Sources.Contains(sources[j]));
                wired.Inputs.Add(new ComponentInput("", false, Var: $"offerRound[{j}]", Value: read.ToString(CultureInfo.InvariantCulture)));
                Publish(wired, Arbitration.Given(sources[j]), $"given[{j}]", refused);
                Publish(wired, Arbitration.Remaining(sources[j]), $"remaining[{j}]", refused);
                Publish(wired, Arbitration.GivenThisStep(sources[j]), $"given[{j}]", refused);
            }

            // the share each source makes up beyond its offer: one key per source, whatever the round
            var beyond = new string[sources.Count];
            foreach (var round in arbitrator.Rounds)
                foreach (var (source, key) in round.Beyond)
                {
                    int j = sources.IndexOf(source);
                    if (beyond[j] != null && beyond[j] != key)
                        refused.Add($"“{name}”, allocation “{round.Name}”: {source} makes up beyond its offer by {key}, another allocation by {beyond[j]}.");
                    beyond[j] = key;
                }
            if (beyond.Any(k => k != null))
                for (int j = 0; j < sources.Count; j++)
                {
                    wired.Inputs.Add(beyond[j] != null
                        ? new ComponentInput(beyond[j], false, Var: $"beyond[{j}]")
                        : new ComponentInput("", false, Var: $"beyond[{j}]", Value: "0"));
                    // what the source has made up beyond its offer this step: only a source that may
                    if (beyond[j] != null)
                        Publish(wired, Arbitration.MadeUpThisStep(sources[j]), $"madeUpToday[{j}]", refused);
                }

            var ranks = new List<int>();
            foreach (var round in arbitrator.Rounds)
                foreach (var source in sources)
                    ranks.Add(round.Sources.ToList().IndexOf(source));
            wired.Parameters.Add(Constant("demandRound", demandRound.Select(r => r.ToString(CultureInfo.InvariantCulture))));
            wired.Parameters.Add(Constant("roundRule", arbitrator.Rounds.Select(r => r.Rule)));
            wired.Parameters.Add(Constant("sourceRank", ranks.Select(r => r.ToString(CultureInfo.InvariantCulture))));
            if (arbitrator.Rounds.Any(r => r.SizedBy != null))
                wired.Parameters.Add(Constant("sizedBy", arbitrator.Rounds.Select(r =>
                    (r.SizedBy == null ? -1 : sources.IndexOf(r.SizedBy)).ToString(CultureInfo.InvariantCulture))));
            return wired;
        }

        private static void Publish(ComponentDeclaration arbitrator, string key, string variable, List<string> refused)
        {
            if (arbitrator.Outputs.Contains(key))
            {
                refused.Add($"“{arbitrator.Name}” already writes {key}, the key its allocations make.");
                return;
            }
            arbitrator.Outputs.Add(key);
            arbitrator.OutputVariables[key] = variable;
        }

        private static ComponentParameter Constant(string name, IEnumerable<string> items) =>
            new(name, ParameterSource.Constant, string.Join(" ", items));

        /// <summary>
        /// Each input that has a default and that no component of the step writes, nor the simulation: held at that default,
        /// said as such (<see cref="ComponentInput.Defaulted"/>). An input inside a composition is refused: a composition is
        /// called whole, its units are not cut.
        /// </summary>
        public static List<ComponentDeclaration> Defaults(List<ComponentDeclaration> components, List<string> refused)
        {
            var written = components.SelectMany(m => m.Called).SelectMany(m => m.Outputs).ToHashSet(StringComparer.Ordinal);
            bool Unwritten(ComponentInput i) => i.HasDefault && !i.IsConstant && !string.IsNullOrWhiteSpace(i.Key)
                                             && !written.Contains(i.Key) && !Mosaic.Simulation.SimulationContract.IsSet(i.Key);

            var result = new List<ComponentDeclaration>(components.Count);
            foreach (var component in components)
            {
                if (component.IsComposite)
                {
                    refused.AddRange(component.Units.SelectMany(u => u.Inputs.Where(Unwritten).Select(i =>
                        $"“{u.Name}”, in the composition “{component.Name}”, has a default for {i.Key}: a composition is called whole.")));
                    result.Add(component);
                    continue;
                }
                // inside a MOSAIC composite every reception is answered: no default plays
                if (component.Composite != null)
                {
                    refused.AddRange(component.Inputs.Where(Unwritten).Select(i =>
                        $"“{component.Name}”, in the composite “{component.Composite}”, reads {i.Key}, which nothing writes: "
                        + "no default plays in a composite."));
                    result.Add(component);
                    continue;
                }
                if (!component.Inputs.Any(Unwritten))
                {
                    result.Add(component);
                    continue;
                }
                var copy = component.Copy();
                copy.Inputs = component.Inputs.Select(i => Unwritten(i)
                    ? i with { Key = "", PreviousStep = false, Value = i.Default, Project = null, Transform = null, Init = i.Init,
                               Until = null, When = null, HeldFrom = i.Key, Defaulted = true }
                    : i).ToList();
                result.Add(copy);
            }
            return result;
        }
    }
}
