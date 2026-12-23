using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Mosaic.Components;
using Mosaic.Registry;

namespace Mosaic.Orchestration
{
    /// <summary>One entry of a MOSAIC composite: units of a participant called in this order, or a round of its arbitrator.</summary>
    /// <param name="PreviousStep">The keys this entry reads as the step opened with them — the previous step's — though a later entry of
    /// the composite rewrites them this step: said where it happens (<c>yesterday="…"</c>), never decided by the loader.</param>
    public sealed record MosaicEntry(string Component, IReadOnlyList<string> Units, string Round, IReadOnlyList<string> PreviousStep = null)
    {
        public bool IsRound => Round != null;

        /// <summary>The keys it reads as the previous step's, said.</summary>
        public IReadOnlyList<string> ReadsPreviousStep => PreviousStep ?? Array.Empty<string>();

        /// <summary>What the entry gives its units as a value, by input (<c>&lt;Read input="…" default="0" /&gt;</c>): the
        /// step says it, the kiosk is not read.</summary>
        public IReadOnlyDictionary<string, string> Values { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>The key the entry reads for an input, by input (<c>&lt;Read input="…" output="…" /&gt;</c>), and whether
        /// as it stood the step before: the step says it, the engine does not pick among the input's keys.</summary>
        public IReadOnlyDictionary<string, (string Key, bool PreviousStep)> Reads { get; init; }
            = new Dictionary<string, (string Key, bool PreviousStep)>(StringComparer.Ordinal);
    }

    /// <summary>
    /// A MOSAIC composite as the model's .model.xml writes it: an arbitrator, and the step of the packages around it, entry by
    /// entry, in its <c>&lt;Calls&gt;</c> (<see cref="AssemblyStep"/> translates it into the entries below).
    /// <code>
    /// &lt;composite name="Plant growth" arbitrator="Organ.arbitrator"&gt;
    ///   &lt;host name="soilNitrogenOffer" key="root.available_nitrogen_from_soil" /&gt;
    ///   &lt;Calls&gt;
    ///     &lt;Call model="ThermalTime" units="…" /&gt;
    ///     &lt;Allocation name="…" rule="…"&gt;…&lt;/Allocation&gt;
    ///     …
    /// &lt;/composite&gt;
    /// </code>
    /// </summary>
    public sealed record MosaicCompositeDeclaration(string Name, string Arbitrator, IReadOnlyList<MosaicEntry> Entries)
    {
        /// <summary>
        /// Its step as the .model.xml writes it (<c>&lt;Calls&gt;</c> and what stands beside it): the order of its packages' units and its allocations, in
        /// the variables of the packages' compositions (<see cref="AssemblyStep"/>). Edited in place by the model's view;
        /// null when it has none.
        /// </summary>
        public System.Xml.Linq.XElement Step { get; init; }

        /// <summary>What the host gives the step, by the name the step uses: the key it reads it on.</summary>
        public IReadOnlyDictionary<string, string> Hosts { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>
        /// What it gives out besides its packages' outputs (<c>&lt;publishes key="…"/&gt;</c>): an answer of its arbitrator's
        /// rounds that a component outside reads. Everything else it writes and no package of it declares is its own
        /// (<see cref="MosaicComposite.Boundary"/>).
        /// </summary>
        public IReadOnlyList<string> Publishes { get; init; } = Array.Empty<string>();

        /// <summary>What it says of a key it publishes in the balance of a matter (<c>&lt;publishes key="…" gain="nitrogen" /&gt;</c>).</summary>
        public IReadOnlyDictionary<string, Mosaic.Checks.MatterEntry> Matters { get; init; } = new Dictionary<string, Mosaic.Checks.MatterEntry>(StringComparer.Ordinal);

        /// <summary>What the step says each call reads, in keys: checked against what MOSAIC resolves
        /// (<see cref="AssemblyStep.Verify"/>).</summary>
        public AssemblyStep.StepReads Reads { get; init; }

        /// <summary>The components it calls, in the order of their first entry.</summary>
        public IReadOnlyList<string> Participants =>
            Entries.Where(s => !s.IsRound).Select(s => s.Component).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The host side of the scission (composite-hote.md): a composite calls the units of several packages and the rounds
    /// of their arbitrator <b>in the order it writes</b>, as the published model writes its step (<c>Shoot.Grow</c>).
    ///
    /// <para><b>The order is the truth.</b> The composite is one component of the step, its entries called one after the other
    /// (<see cref="CompositeDeclaration.Node"/>). Each entry reads the kiosk as it stands when it runs and writes what it
    /// computes: a value read at two moments is two readings of one key, never two keys. Its inputs and outputs are a
    /// diagnosis of that order, not its source: an entry that reads a key the composite writes only later reads the previous step's
    /// value, as the kiosk holds it when the entry runs.</para>
    ///
    /// <para><b>A unit</b> is called on its package's composite (<see cref="ComponentDeclaration.CallsUnit"/>), all on one
    /// instance: the participant's first entry owns it (Init, the previous step, parameters, the steps' carries), the others call
    /// it. A package's reserves (<c>&lt;Carries&gt;</c>) live in the instance and are never read off the kiosk.</para>
    ///
    /// <para><b>What an arbitration receives</b>, when it is an answer of a round — what the arbitrator decides, what a take
    /// writes that is no reserve (what the leaves gave, the area they lost for it) —, is what has been written since the
    /// round before the entry; at an entry with no answer, the package's neutral default (0, an empty list): the call is then
    /// as no call (rule 8 bis, crop2ml-scission.md). A default that names a variable is no answer: refused. When it is a
    /// reserve or a state of another participant (the leaves' nitrogen, the layers' area), it is read as it stands.</para>
    ///
    /// <para><b>A round</b> of the arbitrator reads its demands as they stand, and each source's offer the first time a
    /// round draws on it and again whenever it was written since the round before (a reserve after a take, a count
    /// called again); otherwise the arbitrator goes on from what it left. It writes its demands' answers
    /// (<c>.granted</c>, <c>.to.</c>) and, for each of its sources, what it gave at this round (<c>.given</c>), what it has
    /// given this step (<c>.given_today</c>) and what it has left (<c>.remaining</c>). A demand or a source that no participant
    /// assigns but a component of the step writes outside the composite (the soil's offer, the old grain's demand) is read
    /// as it stands.</para>
    ///
    /// <para><b>Refused before the first step:</b> an unknown component, unit or round; the rounds out of the table's order,
    /// missing or twice; a unit never called; a unit called twice that rewrites what it reads or a reserve, without being
    /// a take; an input read from several keys none of which is written yet; an answer twice since a round; a component that assigns to the
    /// arbitrator outside the composite; a read of a key that a later entry rewrites, before any entry has written it, unless the
    /// entry says it reads the previous step's (<c>yesterday="…"</c>), and a <c>the previous step</c> said of a key the entry reads this step.</para>
    /// </summary>
    public static class MosaicComposite
    {
        /// <summary>
        /// What a composite keeps to itself, read from outside: refused. A composite publishes what its packages declare
        /// as their outputs (their compositions' OutputLinks, the component's &lt;out&gt;) and what it says it publishes; the
        /// rest it writes — its arbitrator's answers (.granted, .given, .given_today, .remaining…), a version between two
        /// of its entries — is local. A group of the plan only files components: the boundary is the composite's.
        /// </summary>
        /// <param name="declared">The step's components as declared, before the composites were expanded: the packages' outputs.</param>
        /// <param name="step">The step's components once expanded.</param>
        public static void Boundary(IReadOnlyList<MosaicCompositeDeclaration> composites, IReadOnlyList<ComponentDeclaration> declared,
                                    IReadOnlyList<ComponentDeclaration> step, List<string> refused)
        {
            if (composites == null || composites.Count == 0) return;
            var entries = step.SelectMany(m => m.IsComposite && m.Units.Count > 0 ? m.Units : new List<ComponentDeclaration> { m }).ToList();
            foreach (var composite in composites)
            {
                var inside = entries.Where(m => m.Composite == composite.Name).ToList();
                if (inside.Count == 0) continue;
                var published = new HashSet<string>(composite.Publishes, StringComparer.Ordinal);
                foreach (var participant in declared.Where(m => composite.Participants.Contains(m.Name)))
                    published.UnionWith(participant.Outputs.Where(k => !string.IsNullOrWhiteSpace(k)));
                var local = inside.SelectMany(m => m.Outputs).Where(k => !string.IsNullOrWhiteSpace(k) && !published.Contains(k))
                                  .ToHashSet(StringComparer.Ordinal);
                foreach (var reader in entries.Where(m => m.Composite != composite.Name))
                    foreach (var key in reader.Inputs.Where(i => !i.IsConstant)
                                              .SelectMany(i => new[] { i.Key, i.Until }).Where(k => k != null && local.Contains(k)).Distinct())
                        refused.Add($"“{reader.Name}” reads “{key}”, which the composite “{composite.Name}” keeps to itself: "
                                    + $"publish it on the composite (<publishes key=\"{key}\" />) or read one of its outputs.");
            }
        }

        public static List<ComponentDeclaration> Expand(List<ComponentDeclaration> components,
                                                     IReadOnlyList<MosaicCompositeDeclaration> composites,
                                                     List<string> refused)
        {
            if (composites == null || composites.Count == 0) return components;
            var result = new List<ComponentDeclaration>(components);
            var taken = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (var composite in composites)
            {
                var members = new[] { composite.Arbitrator }.Where(a => !string.IsNullOrWhiteSpace(a)).Concat(composite.Participants).ToList();
                bool ok = true;
                foreach (var name in members)
                {
                    if (taken.TryGetValue(name, out var other))
                    {
                        refused.Add($"“{name}” is in the composites “{other}” and “{composite.Name}”: a component is in one composite.");
                        ok = false;
                    }
                    else taken[name] = composite.Name;
                }
                if (!ok) continue;

                var node = ExpandOne(composite, result, refused);
                if (node == null) continue;
                int at = result.FindIndex(m => members.Contains(m.Name));
                result.RemoveAll(m => members.Contains(m.Name));
                result.Insert(Math.Max(0, Math.Min(at, result.Count)), node);
            }
            return result;
        }

        private static bool IsDemand(ComponentInput i) => i.Var?.StartsWith("demand[", StringComparison.Ordinal) == true;
        private static bool IsOffer(ComponentInput i) => i.Var?.StartsWith("offer[", StringComparison.Ordinal) == true;
        private static bool IsOfferRound(ComponentInput i) => i.Var?.StartsWith("offerRound[", StringComparison.Ordinal) == true;
        private static string Index(string var) => var.Substring(var.IndexOf('[') + 1).TrimEnd(']');

        /// <summary>A participant as the composite calls it: its package's units, its first entry, its outputs' variables.</summary>
        private sealed class Participant
        {
            public ComponentDeclaration Component;
            public PackageLayout Layout;
            public Dictionary<string, string> VarOf = new(StringComparer.Ordinal);   // output key -> composite variable
            public ComponentDeclaration Owner;
            public Dictionary<string, int> Calls = new(StringComparer.Ordinal);
        }

        private static ComponentDeclaration ExpandOne(MosaicCompositeDeclaration composite, List<ComponentDeclaration> step, List<string> refused)
        {
            string c = composite.Name;
            int before = refused.Count;
            var byName = step.Where(m => !m.IsComposite).GroupBy(m => m.Name).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

            // its arbitrator: only a composite that allocates needs one; one that only orders its calls may name none
            bool allocates = composite.Entries.Any(s => s.IsRound);
            ComponentDeclaration arbitrator = null;
            if (!string.IsNullOrWhiteSpace(composite.Arbitrator) && !byName.TryGetValue(composite.Arbitrator, out arbitrator))
            {
                refused.Add($"The composite “{c}” names the arbitrator “{composite.Arbitrator}”, which the step does not run.");
                return null;
            }
            if (allocates && arbitrator == null)
            {
                refused.Add($"The composite “{c}” allocates (“{composite.Entries.First(s => s.IsRound).Round}”) but names no arbitrator: "
                            + "choose the package that decides its allocations.");
                return null;
            }
            if (allocates && !arbitrator.IsArbitrator)
            {
                refused.Add($"The composite “{c}” names the arbitrator “{arbitrator.Name}”, which has no allocations.");
                return null;
            }
            var rounds = arbitrator?.Rounds ?? new List<ArbitrationRound>();
            int RoundOf(string round) => rounds.FindIndex(r => r.Name == round);

            // the rounds: each of the table once, in its order
            var written = composite.Entries.Where(s => s.IsRound).Select(s => s.Round).ToList();
            foreach (var r in written.Where(r => RoundOf(r) < 0).Distinct())
                refused.Add($"The composite “{c}” calls the allocation “{r}”, which “{arbitrator.Name}” does not have "
                            + $"({string.Join(", ", rounds.Select(x => x.Name))}).");
            if (!written.Where(r => RoundOf(r) >= 0).SequenceEqual(rounds.Select(r => r.Name)))
                refused.Add($"The composite “{c}” calls the allocations {string.Join(", ", written.Select(r => $"“{r}”"))}: "
                            + $"“{arbitrator.Name}” decides {string.Join(", ", rounds.Select(r => $"“{r.Name}”"))}, each once, in this order.");

            // the participants, each read unit by unit
            var participants = new Dictionary<string, Participant>(StringComparer.Ordinal);
            foreach (var name in composite.Participants)
            {
                if (!byName.TryGetValue(name, out var component))
                {
                    refused.Add($"The composite “{c}” calls “{name}”, which the step does not run"
                                + (step.Any(m => m.IsComposite && m.Name == name) ? " as one component (a composition of the registry)." : "."));
                    continue;
                }
                var layout = PackageUnits.Of(component.PackageComponent);
                if (layout.Units.Count == 0)
                {
                    refused.Add($"The composite “{c}” calls “{name}”, whose package “{component.PackageComponent}” is no CROP2ML package with units.");
                    continue;
                }
                var p = new Participant { Component = component, Layout = layout };
                foreach (var key in component.Outputs)
                    p.VarOf[key] = PackageUnits.CompositeVariable(component.OutputVariables.TryGetValue(key, out var v) ? v : "");
                participants[name] = p;
            }
            if (refused.Count > before) return null;

            var arbitration = allocates ? PackageUnits.Of(arbitrator.PackageComponent) : null;
            var decide = arbitration?.Units.Where(u => u.Repeats != null).ToList() ?? new List<PackageUnit>();
            if (allocates && decide.Count == 0)
            {
                refused.Add($"“{arbitrator.Name}” is the arbitrator of the composite “{c}”: its package must be cut at a repeatable "
                            + "arbitration, one call per allocation.");
                return null;
            }
            int firstDecide = decide.Count == 0 ? 0 : arbitration.Units.ToList().IndexOf(decide[0]);
            var common = (arbitrator?.Inputs ?? new List<ComponentInput>()).Where(i => !IsDemand(i) && !IsOffer(i) && !IsOfferRound(i)).ToList();
            ComponentDeclaration arbitratorOwner = null;
            ComponentDeclaration ArbitratorNode(PackageUnit unit, string name)
            {
                var node = Node(c, arbitrator, unit, name);
                node.Inputs = common.Where(i => i.Condition || arbitratorOwner == null).ToList();
                if (arbitratorOwner == null) arbitratorOwner = node;
                else Lend(node, arbitratorOwner);
                return node;
            }

            // the entries, in the order written: what each has written so far, and since the last round
            var entries = new List<ComponentDeclaration>();
            var writtenSoFar = new Dictionary<string, int>(StringComparer.Ordinal);   // key -> the last entry that wrote it
            var sinceRound = new HashSet<string>(StringComparer.Ordinal);
            var laterWrites = LaterWrites(composite, participants, arbitrator);
            // the answers of a round: what the arbitrator writes, and what an entry computes from an answer — a take (what the
            // leaves gave, the area they lost for it), the area lost at dawn —, a reserve aside; the rest — a reserve, a
            // state — is read as it stands. A state (its CROP2ML variablecategory) stops the chain: the layers' state, which
            // the leaves' clock computes from their specific nitrogen after the stem's refill, is no answer of the refill
            var perRound = new HashSet<string>(allocates ? arbitrator.Outputs : Enumerable.Empty<string>(), StringComparer.Ordinal);
            bool IsState(Participant p, string var) => p.Layout.Categories.TryGetValue(var, out var category) && category == "state";
            for (bool grew = true; grew;)
            {
                grew = false;
                foreach (var p in participants.Values)
                    foreach (var u in p.Layout.Units)
                    {
                        bool fromAnswer = u.Repeats != null
                                          || p.Component.Inputs.Any(i => !i.PreviousStep && !string.IsNullOrWhiteSpace(i.Key) && perRound.Contains(i.Key)
                                                                      && !string.IsNullOrWhiteSpace(i.Var)
                                                                      && u.Inputs.Contains(PackageUnits.CompositeVariable(i.Var)));
                        if (!fromAnswer) continue;
                        foreach (var k in p.Component.Outputs.Where(k => u.Writes.Contains(p.VarOf[k]) && !p.Layout.Carried.Contains(p.VarOf[k])
                                                                       && !IsState(p, p.VarOf[k])))
                            grew = perRound.Add(k) || grew;
                    }
            }
            int roundsDone = 0;
            var firstRead = new HashSet<string>(StringComparer.Ordinal);

            // the entry of the package's step each node comes from (its <Call> or <Allocation>); none for the arbitrator's own
            int current = -1;
            void Add(ComponentDeclaration node)
            {
                if (current >= 0) node.EntryIndex = current;
                entries.Add(node);
                foreach (var key in node.Outputs) { writtenSoFar[key] = entries.Count; sinceRound.Add(key); }
            }

            for (int s = 0; s < composite.Entries.Count; s++)
            {
                var entry = composite.Entries[s];
                current = s;
                if (entry.IsRound)
                {
                    int r = RoundOf(entry.Round);
                    if (r < 0) continue;
                    var round = rounds[r];
                    current = -1;
                    if (roundsDone == 0)
                        foreach (var u in arbitration.Units.Take(firstDecide).Where(u => u.Repeats == null))
                            Add(ArbitratorNode(u, $"{arbitrator.Name} · {u.Name}"));
                    current = s;
                    var calls = decide.Select(u => ArbitratorNode(u, decide.Count == 1 ? $"{arbitrator.Name} · {round.Name}"
                                                                                       : $"{arbitrator.Name} · {u.Name} · {round.Name}")).ToList();
                    var reads = calls[0];
                    var writes = calls[^1];
                    reads.Inputs.Add(new ComponentInput("", false, Var: "round", Value: r.ToString(CultureInfo.InvariantCulture)));
                    reads.Inputs.AddRange(arbitrator.Inputs.Where(i => IsDemand(i) && round.Demands.Contains(i.Key)));
                    var saidPreviousStep = new HashSet<string>(entry.ReadsPreviousStep, StringComparer.Ordinal);
                    var usedPreviousStep = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var offer in arbitrator.Inputs.Where(IsOffer))
                    {
                        // an offer read the first time a round draws on it, and again when it was written since the round before
                        bool read = round.Sources.Contains(offer.Key) && (firstRead.Add(offer.Key) || sinceRound.Contains(offer.Key));
                        // an offer no entry has written yet, that a later entry rewrites: the reserve as the step opened
                        // with it, the previous step's (the senescence pool at the stem's refill), as an entry reads a state
                        // with it, the previous step's (the senescence pool at the stem's refill), as an entry reads a state — said by the
                        // round (yesterday="…"), refused otherwise: an entry moved in the list would silently read another step
                        bool lagged = read && !writtenSoFar.ContainsKey(offer.Key) && laterWrites[s].Contains(offer.Key);
                        if (lagged && !saidPreviousStep.Contains(offer.Key))
                            refused.Add(Lag($"the allocation “{round.Name}”", offer.Key, c));
                        if (lagged) usedPreviousStep.Add(offer.Key);
                        if (read) reads.Inputs.Add(lagged ? offer with { PreviousStep = true } : offer);
                        reads.Inputs.Add(new ComponentInput("", false, Var: $"offerRound[{Index(offer.Var)}]",
                                                         Value: (read ? r : -1).ToString(CultureInfo.InvariantCulture)));
                    }
                    foreach (var key in arbitrator.Outputs)
                    {
                        if (round.Demands.Any(d => key == Arbitration.Granted(d) || key.EndsWith(".to." + d, StringComparison.Ordinal)))
                            Publish(writes, key, arbitrator.OutputVariables[key]);
                        else if (key.EndsWith(".given", StringComparison.Ordinal) && round.Sources.Contains(key[..^".given".Length]))
                            // what this source gave at this round
                            Publish(writes, key, arbitrator.OutputVariables[key].Replace("given[", "givenInRound["));
                        else if (key.EndsWith(".given_today", StringComparison.Ordinal) && round.Sources.Contains(key[..^".given_today".Length]))
                            // what this source has given this step, this round included
                            Publish(writes, key, arbitrator.OutputVariables[key]);
                        else if (key.EndsWith(".remaining", StringComparison.Ordinal) && round.Sources.Contains(key[..^".remaining".Length]))
                            // what this source has left after this round
                            Publish(writes, key, arbitrator.OutputVariables[key]);
                        else if (key.EndsWith(".made_up_today", StringComparison.Ordinal) && round.Sources.Contains(key[..^".made_up_today".Length]))
                            // what this source has made up beyond its offer this step, this round included
                            Publish(writes, key, arbitrator.OutputVariables[key]);
                    }
                    foreach (var key in saidPreviousStep.Except(usedPreviousStep))
                        refused.Add(Stray($"the allocation “{round.Name}”", key, c));
                    sinceRound.Clear();
                    foreach (var n in calls) Add(n);
                    current = -1;
                    if (++roundsDone == rounds.Count)
                        foreach (var u in arbitration.Units.Skip(firstDecide).Where(u => u.Repeats == null))
                            Add(ArbitratorNode(u, $"{arbitrator.Name} · {u.Name}"));
                    continue;
                }

                if (!participants.TryGetValue(entry.Component, out var p)) continue;
                var callPreviousStep = new HashSet<string>(entry.ReadsPreviousStep, StringComparer.Ordinal);
                var callUsed = new HashSet<string>(StringComparer.Ordinal);
                foreach (var unitName in entry.Units)
                {
                    var unit = p.Layout.Units.FirstOrDefault(u => u.Name == unitName);
                    if (unit == null)
                    {
                        refused.Add($"The composite “{c}” calls the unit “{unitName}” of “{p.Component.Name}”, which its package "
                                    + $"({p.Component.PackageComponent}) does not have.");
                        continue;
                    }
                    p.Calls[unit.Name] = p.Calls.TryGetValue(unit.Name, out var n) ? n + 1 : 1;
                    var node = UnitNode(c, p, unit, p.Calls[unit.Name], entry, perRound, writtenSoFar, laterWrites[s],
                                        callPreviousStep, callUsed, refused);
                    Add(node);
                }
                foreach (var key in callPreviousStep.Except(callUsed))
                    refused.Add(Stray($"the call of {entry.Component} ({string.Join(" ", entry.Units)})", key, c));
            }

            foreach (var p in participants.Values)
            {
                foreach (var u in p.Layout.Units.Where(u => !p.Calls.ContainsKey(u.Name)))
                    refused.Add($"The composite “{c}” never calls the unit “{u.Name}” of “{p.Component.Name}”.");
                foreach (var u in p.Layout.Units.Where(u => u.Repeats == null && !u.Recallable && p.Calls.TryGetValue(u.Name, out var n) && n > 1))
                    refused.Add($"The composite “{c}” calls “{u.Name}” of “{p.Component.Name}” {p.Calls[u.Name]} times: it rewrites what it reads "
                                + "or a reserve, and takes nothing an arbitration answers.");
            }
            if (refused.Count > before) return null;

            // one component of the step: its entries one after the other, its inputs what they read that none before wrote
            var block = new CompositeDeclaration(c, "", entries.Select(x => x.Name).ToList()).Node(entries, refused);
            return refused.Count > before ? null : block;
        }

        /// <summary>For each entry, what the entries after it write: an entry that reads one of these keys reads the previous step's value.</summary>
        private static List<HashSet<string>> LaterWrites(MosaicCompositeDeclaration composite, Dictionary<string, Participant> participants,
                                                         ComponentDeclaration arbitrator)
        {
            var later = new List<HashSet<string>>();
            var after = new HashSet<string>(StringComparer.Ordinal);
            for (int s = composite.Entries.Count - 1; s >= 0; s--)
            {
                later.Insert(0, new HashSet<string>(after, StringComparer.Ordinal));
                var entry = composite.Entries[s];
                if (entry.IsRound) after.UnionWith(arbitrator.Outputs);
                else if (participants.TryGetValue(entry.Component, out var p))
                    foreach (var unit in p.Layout.Units.Where(u => entry.Units.Contains(u.Name)))
                        after.UnionWith(p.Component.Outputs.Where(k => unit.Writes.Contains(p.VarOf[k])));
            }
            return later;
        }

        /// <summary>
        /// One call of a participant's unit: what it reads, as the kiosk has it at this entry; what it writes, published at
        /// this entry. The participant's first entry owns the instance.
        /// </summary>
        private static ComponentDeclaration UnitNode(string composite, Participant p, PackageUnit unit, int call,
                                                  MosaicEntry entry, HashSet<string> perRound,
                                                  Dictionary<string, int> writtenSoFar, HashSet<string> later,
                                                  HashSet<string> saidPreviousStep, HashSet<string> usedPreviousStep,
                                                  List<string> refused)
        {
            var component = p.Component;
            var values = entry.Values;
            var node = Node(composite, component, unit, call == 1 ? $"{component.Name} · {unit.Name}" : $"{component.Name} · {unit.Name} · {call}");
            bool owner = p.Owner == null;
            if (owner) p.Owner = node;
            else Lend(node, p.Owner);

            node.Inputs = component.Inputs.Where(i => i.Condition).ToList();
            // what the step gives once — the previous step, the Init's, a value — to the owner, whatever unit reads it
            if (owner)
                node.Inputs.AddRange(component.Inputs.Where(i => !i.Condition && (i.PreviousStep || i.Init || string.IsNullOrWhiteSpace(i.Key))));

            var carried = p.Layout.Carried;
            var receives = p.Layout.Arbitrations.SelectMany(a => a.Receives.Select(v => (Var: v, Arbitration: a)))
                                                .GroupBy(x => x.Var).ToDictionary(g => g.Key, g => g.First().Arbitration, StringComparer.Ordinal);
            var entries = component.Inputs.Where(i => !i.Condition && !i.Init && !i.PreviousStep && !string.IsNullOrWhiteSpace(i.Key)
                                                   && !string.IsNullOrWhiteSpace(i.Var))
                                       .GroupBy(i => PackageUnits.CompositeVariable(i.Var))
                                       // a reserve lives in the instance from entry to entry and from step to step: never read again
                                       .Where(g => unit.Inputs.Contains(g.Key) && !carried.Contains(g.Key));
            foreach (var v in entries)
            {
                // a value the step gives this call: no key read
                if (values.TryGetValue(v.Key, out var value))
                {
                    node.Inputs.Add(new ComponentInput("", false, Var: v.First().Var, Value: value));
                    continue;
                }
                // the key the step says this call reads: as it stands, or as it stood the step before
                if (entry.Reads.TryGetValue(v.Key, out var said))
                {
                    var input = (v.FirstOrDefault(i => i.Key == said.Key) ?? v.First() with { Key = said.Key }) with { PreviousStep = said.PreviousStep };
                    if (said.PreviousStep) usedPreviousStep.Add(said.Key);
                    else if (!writtenSoFar.ContainsKey(said.Key) && later.Contains(said.Key))
                        refused.Add(Lag($"“{node.Name}”", said.Key, composite));
                    node.Inputs.Add(input);
                    continue;
                }
                receives.TryGetValue(v.Key, out var arbitration);
                var answersOfRound = v.Where(i => perRound.Contains(i.Key)).ToList();
                if (arbitration == null || answersOfRound.Count == 0)
                {
                    // a state, a reserve of another, or what a round answered read outside a reception (what the leaves
                    // gave at the stem's refill, read by the area they lose at dawn): as it stands, the last of its keys written
                    var read = AsItStands(v.ToList(), writtenSoFar, later);
                    if (read is { PreviousStep: true } && !component.Inputs.Any(i => i.PreviousStep && i.Key == read.Key && i.Var == read.Var))
                    {
                        if (!saidPreviousStep.Contains(read.Key)) refused.Add(Lag($"“{node.Name}”", read.Key, composite));
                        usedPreviousStep.Add(read.Key);
                    }
                    if (read == null)
                        refused.Add($"“{node.Name}”, in the composite “{composite}”: {v.Key} is read from "
                                    + $"{string.Join(" and ", v.Select(i => i.Key))}, which nothing before it writes: which one it reads is not said.");
                    else node.Inputs.Add(read);
                    continue;
                }
                if (answersOfRound.Count < v.Count())
                    refused.Add($"“{component.Name}”: {v.Key} is read from {string.Join(" and ", v.Select(i => i.Key))}: "
                                + "answers of an allocation and states at once.");
                // an answer of a round, as the kiosk holds it: the last written this step. What the call must not read
                // again (an answer of an earlier round), the step gives it as a value
                var answers = answersOfRound.Where(i => writtenSoFar.ContainsKey(i.Key))
                                            .OrderByDescending(i => writtenSoFar[i.Key]).ToList();
                if (answers.Count > 0) { node.Inputs.Add(answers[0]); continue; }
                Unanswered(node, composite, arbitration, v.Key, v.First().Var, refused);
            }
            // a reception the branchement wires to nothing: its neutral default, or refused (no silent value)
            foreach (var reception in receives.Where(x => unit.Inputs.Contains(x.Key) && !carried.Contains(x.Key) && !values.ContainsKey(x.Key)
                                                         && !component.Inputs.Any(i => !string.IsNullOrWhiteSpace(i.Var)
                                                                                    && PackageUnits.CompositeVariable(i.Var) == x.Key)))
                Unanswered(node, composite, reception.Value, reception.Key, reception.Key, refused);

            // what it writes, published at this entry: the kiosk holds it as it stands
            foreach (var key in component.Outputs)
            {
                var var = component.OutputVariables.TryGetValue(key, out var x) ? x : "";
                bool previousSteps = var.Trim().StartsWith("s1.", StringComparison.Ordinal);
                if (previousSteps ? owner : unit.Writes.Contains(p.VarOf[key])) Publish(node, key, var);
            }
            return node;
        }

        /// <summary>
        /// What an entry reads of a value that is no answer of a round, as the kiosk holds it when the entry runs: the last of
        /// its keys written in the composite; none yet, the key the rest of the step writes; or, when the composite rewrites
        /// it later, the value the step opened with — the previous step's: the kiosk has not changed it yet. Null: several keys,
        /// none written yet.
        /// </summary>
        private static ComponentInput AsItStands(List<ComponentInput> keys, Dictionary<string, int> writtenSoFar, HashSet<string> later)
        {
            var written = keys.Where(i => writtenSoFar.ContainsKey(i.Key)).OrderByDescending(i => writtenSoFar[i.Key]).ToList();
            if (written.Count > 0) return written[0];
            if (keys.Count > 1) return null;
            return later.Contains(keys[0].Key) ? keys[0] with { PreviousStep = true } : keys[0];
        }

        private static string Lag(string who, string key, string composite) =>
            $"{who}, in the composite “{composite}”, reads “{key}” before any entry has written it, and a later entry rewrites it: "
            + "it would read the previous step's. Say so on the entry (yesterday=\"" + key + "\"), or move the entry after the one that writes it.";

        private static string Stray(string who, string key, string composite) =>
            $"{who}, in the composite “{composite}”, says it reads “{key}” as the previous step's (yesterday=\"…\"), but it reads it this step "
            + "(or not at all).";

        /// <summary>A reception no entry has answered since the round before: the package's neutral default, as a value.</summary>
        private static void Unanswered(ComponentDeclaration node, string composite, PackageArbitration arbitration, string variable,
                                       string var, List<string> refused)
        {
            var neutral = Neutral(arbitration.Defaults.TryGetValue(variable, out var d) ? d : null);
            if (neutral != null) node.Inputs.Add(new ComponentInput("", false, Var: var, Value: neutral));
            else
                refused.Add($"“{node.Name}”, in the composite “{composite}”: {variable} is answered by no entry before it, "
                            + $"and its package gives it no neutral default (0, []) in {arbitration.Name}: wire it.");
        }

        /// <summary>A package's default as the value of an entry, when it is neutral — a number, an empty list —; null otherwise
        /// (a default that names a variable is no answer an entry can do without).</summary>
        private static string Neutral(string text)
        {
            var t = (text ?? "").Trim();
            if (t == "[]") return "";
            return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out _) ? t : null;
        }

        private static ComponentDeclaration Node(string composite, ComponentDeclaration component, PackageUnit unit, string name)
        {
            var node = component.Copy();
            node.Name = name;
            node.PartOf = component.Name;
            node.Composite = composite;
            node.Method = ComponentDeclaration.CalculateModel;
            node.CallsUnit = unit.Name;
            node.Inputs = new List<ComponentInput>();
            node.Outputs = new List<string>();
            node.OutputVariables = new Dictionary<string, string>();
            return node;
        }

        /// <summary>An entry on another's instance: the owner holds the parameters and the steps' carries.</summary>
        private static void Lend(ComponentDeclaration node, ComponentDeclaration owner)
        {
            node.Instance = owner.Name;
            node.Parameters = new List<ComponentParameter>();
            node.Carries = new List<ComponentCarry>();
        }

        private static void Publish(ComponentDeclaration node, string key, string variable)
        {
            if (node.Outputs.Contains(key)) return;
            node.Outputs.Add(key);
            node.OutputVariables[key] = variable;
        }
    }
}
