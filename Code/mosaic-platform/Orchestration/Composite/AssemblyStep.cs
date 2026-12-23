using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Mosaic.Components;
using Mosaic.Registry;

namespace Mosaic.Orchestration
{
    /// <summary>
    /// The step of a composite, as the model's .model.xml writes it in the <c>&lt;composite&gt;</c>: the order of its
    /// packages' units and the allocations of its arbitrator, written in CROP2ML variables rather than in MOSAIC keys.
    /// <code>
    /// &lt;composite name="Plant growth" arbitrator="Organ.arbitrator"&gt;
    ///   &lt;host name="soilNitrogenOffer" key="root.available_nitrogen_from_soil" /&gt;
    ///   &lt;composite&gt; … &lt;Calls&gt; &lt;Call model="LeafArea" units="…" /&gt; … &lt;/Calls&gt; &lt;/composite&gt;
    /// &lt;/composite&gt;
    /// </code>
    /// A model of the step is the package whose composition goes by that name (<c>LeafArea</c>: Crop.lai), run by the
    /// component of the step that calls it; a variable <c>Model.var</c> is the key that component writes it to; a host offer is
    /// the key the composite says. What links the packages is not written: an input reads the key its component's
    /// branchement names, and that key's writer is its source. MOSAIC checks what each call reads otherwise — the previous step's,
    /// a value, an answer of an allocation — against what the step says (<see cref="Verify"/>); a read the step says and
    /// MOSAIC does not do refuses the step. The step is therefore what runs, and the non-regression proves it.
    /// </summary>
    public static class AssemblyStep
    {
        private static readonly Dictionary<string, (long Stamp, string Name)> _modelNames = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The name a package goes by in a step: its composition's (<c>Crop.lai</c> → <c>LeafArea</c>); null when it has none.</summary>
        public static string ModelOf(string packageComponent)
        {
            var file = PackageUnits.CompositionOf(packageComponent);
            if (file == null) return null;
            long stamp = File.GetLastWriteTimeUtc(file).Ticks;
            lock (_modelNames)
            {
                if (_modelNames.TryGetValue(file, out var known) && known.Stamp == stamp) return known.Name;
                var name = ((string)XDocument.Load(file).Root?.Attribute("name") ?? "").Trim();
                _modelNames[file] = (stamp, name.Length == 0 ? null : name);
                return _modelNames[file].Name;
            }
        }

        /// <summary>
        /// The step's composites, translated into entries; the arbitrator of each, in <paramref name="step"/>, given the round
        /// table of its step (a copy: the registry's stays as it is).
        /// </summary>
        public static IReadOnlyList<MosaicCompositeDeclaration> Resolve(IReadOnlyList<MosaicCompositeDeclaration> composites,
                                                                       List<ComponentDeclaration> step, List<string> refused)
        {
            var result = new List<MosaicCompositeDeclaration>();
            foreach (var composite in composites)
            {
                if (composite.Step == null)
                {
                    refused.Add($"The composite “{composite.Name}” has no step: <Calls>…</Calls>, the order of its packages' units and its allocations.");
                    continue;
                }
                var translated = Translate(composite, step, refused);
                if (translated != null) result.Add(translated);
            }
            return result;
        }

        /// <summary>The models a step may name: the package of each component of the step, by its composition's name.</summary>
        public static Dictionary<string, string> PackagesOf(IEnumerable<ComponentDeclaration> step, List<string> refused = null, string composite = null)
        {
            var packageOf = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var m in step.Where(m => !m.IsComposite))
            {
                var packageComponent = string.IsNullOrWhiteSpace(m.PackageComponent) ? m.Name : m.PackageComponent;
                var model = ModelOf(packageComponent);
                if (model == null) continue;
                if (packageOf.TryGetValue(model, out var other) && other != packageComponent)
                    refused?.Add($"The step of “{composite}” cannot tell “{model}” apart: the packages {other} and {packageComponent} both go by that name.");
                else packageOf[model] = packageComponent;
            }
            return packageOf;
        }

        private static MosaicCompositeDeclaration Translate(MosaicCompositeDeclaration composite, List<ComponentDeclaration> step, List<string> refused)
        {
            string c = composite.Name;
            var stepRoot = composite.Step;
            int before = refused.Count;
            var byName = step.Where(m => !m.IsComposite).GroupBy(m => m.Name).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var packageOf = PackagesOf(byName.Values, refused, c);

            ComponentDeclaration ComponentOf(string model)
            {
                if (!packageOf.TryGetValue(model, out var pkg) || pkg == null)
                {
                    refused.Add($"The step of “{c}” names the model “{model}”, the package of no component of the step.");
                    return null;
                }
                var component = byName.Values.FirstOrDefault(m => m.Name == pkg) ?? byName.Values.FirstOrDefault(m => m.PackageComponent == pkg);
                if (component == null) refused.Add($"The step of “{c}” calls “{pkg}”, which the step does not run.");
                return component;
            }
            string Key(string variable)
            {
                if (composite.Hosts.TryGetValue(variable, out var hostKey)) return hostKey;
                int dot = variable.IndexOf('.');
                if (dot < 0)
                {
                    refused.Add($"The step of “{c}” names “{variable}”, which the composite does not give (<host name=\"{variable}\" key=\"…\" />).");
                    return null;
                }
                var component = ComponentOf(variable[..dot]);
                if (component == null) return null;
                var key = KeyOrNull(variable);
                if (key == null) refused.Add($"The step of “{c}” names “{variable}”, which “{component.Name}” writes to no key.");
                return key;
            }

            string KeyOrNull(string variable)
            {
                if (composite.Hosts.TryGetValue(variable, out var hostKey)) return hostKey;
                int dot = variable.IndexOf('.');
                if (dot < 0 || !packageOf.TryGetValue(variable[..dot], out var pkg)) return null;
                // a package MOSAIC runs as one component, or as one component per unit (unit="…", each in its window): the
                // key is the one the component that writes the variable gives it
                var var = variable[(dot + 1)..];
                return byName.Values.Where(m => m.Name == pkg || m.PackageComponent == pkg)
                                    .Select(m => m.OutputVariables.FirstOrDefault(p => p.Value == var).Key)
                                    .FirstOrDefault(k => k != null);
            }

            // what the step says each call reads, in keys
            var proof = new StepReads { Composite = c };
            foreach (var a in stepRoot.Descendants("Answer"))
            {
                var k = Key((string)a.Attribute("of") ?? "");
                if (k == null) continue;
                var target = (string)a.Attribute("input") ?? "";
                if (!proof.Answers.TryGetValue(target, out var set)) proof.Answers[target] = set = new HashSet<string>(StringComparer.Ordinal);
                set.Add(k + "." + ((string)a.Attribute("answer") ?? "").Trim());
            }

            // when each package runs: the host's stages its window names, in keys
            foreach (var w in stepRoot.Element("Windows")?.Elements("Window") ?? Enumerable.Empty<XElement>())
            {
                var model = ((string)w.Attribute("model") ?? "").Trim();
                var component = ComponentOf(model);
                if (component == null) continue;
                string from = ((string)w.Attribute("from") ?? "").Trim(), until = ((string)w.Attribute("until") ?? "").Trim();
                proof.Windows.Add(new StepWindow(model, component.Name, Key(from), until.Length == 0 ? null : Key(until),
                                                w.ToString(SaveOptions.DisableFormatting)));
            }

            // a read of another output, as it stands or as it stood the step before, or of a fixed value
            StepRead Plain(XElement r)
            {
                string input = ((string)r.Attribute("input") ?? "").Trim(), text = r.ToString(SaveOptions.DisableFormatting);
                if (r.Attribute("default") != null) return new StepRead(input, "", false, ((string)r.Attribute("default")).Trim(), text);
                return new StepRead(input, Key((string)r.Attribute("output") ?? "") ?? "?", (bool?)r.Attribute("yesterday") == true, null, text);
            }
            // what the step gives a package for the whole step: read once, at its first call
            foreach (var r in stepRoot.Element("Given")?.Elements("Read") ?? Enumerable.Empty<XElement>())
            {
                var model = ((string)r.Attribute("model") ?? "").Trim();
                if (ComponentOf(model) == null) continue;
                if (!proof.Given.TryGetValue(model, out var given)) proof.Given[model] = given = new List<StepRead>();
                given.Add(Plain(r));
            }

            // what the host takes back of what it offered: what the rounds took of it over the step
            foreach (var h in stepRoot.Elements("HostReceives"))
            {
                var of = ((string)h.Attribute("of") ?? "").Trim();
                if (!composite.Hosts.TryGetValue(of, out var offerKey))
                {
                    refused.Add($"The step of “{c}” says {h.ToString(SaveOptions.DisableFormatting)}, but the composite gives no “{of}” (<host name=\"{of}\" key=\"…\" />).");
                    continue;
                }
                proof.HostReceives.Add((Arbitration.GivenThisStep(offerKey), h.ToString(SaveOptions.DisableFormatting)));
            }

            // what each package the step runs before its calls reads as it stood the step before
            foreach (var b in stepRoot.Elements("Before"))
            {
                var model = ((string)b.Attribute("model") ?? "").Trim();
                var component = ComponentOf(model);
                if (component == null) continue;
                proof.Before.Add((model, component.Name, b.Elements("Read").Where(r => (bool?)r.Attribute("yesterday") == true)
                    .Select(r => ((string)r.Attribute("input") ?? "").Trim()).ToHashSet(StringComparer.Ordinal),
                    b.ToString(SaveOptions.DisableFormatting)));
            }

            var entries = new List<MosaicEntry>();
            var rounds = new List<ArbitrationRound>();
            // the last round so far that draws on each key: the round whose answer a call reads
            var lastRound = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var e in stepRoot.Element("Calls")?.Elements() ?? Enumerable.Empty<XElement>())
            {
                if (e.Name.LocalName == "Call")
                {
                    var component = ComponentOf((string)e.Attribute("model") ?? "");
                    if (component == null) continue;
                    // what the call reads as it stood the step before, which the registry does not already read so
                    var previousStep = e.Elements("Read").Where(r => (bool?)r.Attribute("yesterday") == true)
                        .Select(r => (Input: (string)r.Attribute("input"), Key: Key((string)r.Attribute("output"))))
                        .Where(r => r.Key != null && !component.Inputs.Any(i => i.Var == r.Input && i.Key == r.Key && i.PreviousStep))
                        .Select(r => r.Key).Distinct(StringComparer.Ordinal).ToList();
                    var values = e.Elements("Read").Where(r => r.Attribute("default") != null)
                                  .GroupBy(r => ((string)r.Attribute("input") ?? "").Trim(), StringComparer.Ordinal)
                                  .ToDictionary(g => g.Key, g => ((string)g.First().Attribute("default")).Trim(), StringComparer.Ordinal);
                    var said = e.Elements("Read").Where(r => r.Attribute("default") == null && r.Attribute("output") != null)
                                .Select(r => (Input: ((string)r.Attribute("input") ?? "").Trim(), Key: Key((string)r.Attribute("output")),
                                              PreviousStep: (bool?)r.Attribute("yesterday") == true))
                                .Where(r => r.Key != null)
                                .GroupBy(r => r.Input, StringComparer.Ordinal)
                                .ToDictionary(g => g.Key, g => (g.First().Key, g.First().PreviousStep), StringComparer.Ordinal);
                    entries.Add(new MosaicEntry(component.Name, ((string)e.Attribute("units") ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries),
                                             null, previousStep) { Values = values, Reads = said });
                    var reads = new List<StepRead>();
                    foreach (var r in e.Elements("Read"))
                    {
                        string input = ((string)r.Attribute("input") ?? "").Trim(), text = r.ToString(SaveOptions.DisableFormatting);
                        if (r.Attribute("default") != null || r.Attribute("output") != null) { reads.Add(Plain(r)); continue; }
                        if (r.Attribute("answer") != null)
                        {
                            var k = Key((string)r.Attribute("of") ?? "");
                            if (k == null) continue;
                            var round = ((string)r.Attribute("allocation") ?? "").Trim();
                            if (!lastRound.TryGetValue(k, out var last))
                                refused.Add($"The step of “{c}” says {text}, before any allocation draws on “{(string)r.Attribute("of")}”.");
                            else if (round.Length > 0 && round != last)
                                refused.Add($"The step of “{c}” says {text}; the call reads the answer of the allocation “{last}”, the last one before it that draws on “{(string)r.Attribute("of")}”.");
                            reads.Add(new StepRead(input, k + "." + ((string)r.Attribute("answer")).Trim(), false, null, text));
                        }
                    }
                    var model = ((string)e.Attribute("model") ?? "").Trim();
                    foreach (var unit in ((string)e.Attribute("units") ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
                        proof.Calls.Add(new StepCall(model, component.Name, unit, reads));
                }
                else if (e.Name.LocalName == "Allocation")
                {
                    string name = ((string)e.Attribute("name") ?? "").Trim();
                    var demands = e.Elements("Demand").Select(d => Key((string)d.Attribute("output"))).ToList();
                    var sources = e.Elements("Source").Select(s => Key((string)s.Attribute("output"))).ToList();
                    var lagged = e.Elements("Source").Where(s => (bool?)s.Attribute("yesterday") == true)
                                  .Select(s => Key((string)s.Attribute("output"))).Where(k => k != null).ToList();
                    foreach (var k in demands.Concat(sources).Where(k => k != null)) lastRound[k] = name;
                    var sizedBy = (string)e.Attribute("sizedBy");
                    // beyond= names a key of the board as it is, not an output of the step
                    var beyond = e.Elements("Source").Where(s => !string.IsNullOrWhiteSpace((string)s.Attribute("beyond")))
                                  .Select(s => (Key((string)s.Attribute("output")), ((string)s.Attribute("beyond")).Trim()))
                                  .Where(p => p.Item1 != null).ToDictionary(p => p.Item1, p => p.Item2, StringComparer.Ordinal);
                    rounds.Add(new ArbitrationRound(name, ((string)e.Attribute("rule") ?? "").Trim(), demands, sources)
                    {
                        SizedBy = string.IsNullOrWhiteSpace(sizedBy) ? null : Key(sizedBy.Trim()),
                        Beyond = beyond,
                    });
                    entries.Add(new MosaicEntry(null, Array.Empty<string>(), name, lagged));
                }
            }
            if (refused.Count > before) return null;

            // no arbitrator: a composite that only orders its calls (MosaicComposite refuses one that allocates)
            if (string.IsNullOrWhiteSpace(composite.Arbitrator)) return composite with { Entries = entries, Reads = proof };
            // the arbitrator decides the package's rounds, not the registry's
            int at = step.FindIndex(m => !m.IsComposite && m.Name == composite.Arbitrator);
            if (at < 0)
            {
                refused.Add($"The composite “{c}” names the arbitrator “{composite.Arbitrator}”, which the step does not run.");
                return null;
            }
            var arbitrator = step[at].Copy();
            arbitrator.Rounds = rounds;
            step[at] = arbitrator;
            return composite with { Entries = entries, Reads = proof };
        }

        /// <summary>What a call of the step reads otherwise than through the key its branchement names.</summary>
        public sealed class StepRead
        {
            public StepRead(string input, string key, bool previousStep, string value, string text)
            {
                Input = input; Key = key; PreviousStep = previousStep; Value = value; Text = text;
            }
            public string Input { get; }
            /// <summary>The key it reads; empty for a value (<c>default</c>).</summary>
            public string Key { get; }
            public bool PreviousStep { get; }
            public string Value { get; }
            /// <summary>As the step writes it.</summary>
            public string Text { get; }
            public bool Used { get; set; }

            public bool Says(ComponentInput i) =>
                Value != null ? string.IsNullOrEmpty(i.Key) && i.Value == Value : i.Key == Key && i.PreviousStep == PreviousStep;
        }

        /// <summary>When a package runs (<c>&lt;Window&gt;</c>): from the step the stage <see cref="From"/> is reached, up to the
        /// step before <see cref="Until"/> is (none: to the end), in keys.</summary>
        public sealed record StepWindow(string Model, string Component, string From, string Until, string Text);

        /// <summary>One unit the step calls: its package's component, and the reads of its call.</summary>
        public sealed record StepCall(string Model, string Component, string Unit, IReadOnlyList<StepRead> Reads);

        /// <summary>The step of a composite, in keys: its calls, and what they read otherwise than through the key their
        /// branchement names (a <c>&lt;Read&gt;</c> holds for the call that carries it, and no other).</summary>
        public sealed class StepReads
        {
            public string Composite { get; set; }
            public List<StepCall> Calls { get; } = new();
            /// <summary>The packages the step runs before its calls (<c>&lt;Before&gt;</c>): the inputs each reads as they
            /// stood the step before.</summary>
            public List<(string Model, string Component, HashSet<string> PreviousStep, string Text)> Before { get; } = new();
            /// <summary>What the host takes back (<c>&lt;HostReceives&gt;</c>): the key of what the rounds took of its offer
            /// over the step.</summary>
            public List<(string Key, string Text)> HostReceives { get; } = new();
            /// <summary>What the step gives each package for the whole step (<c>&lt;Given&gt;</c>): the value of the step
            /// before, or a fixed value, read once.</summary>
            public Dictionary<string, List<StepRead>> Given { get; } = new(StringComparer.Ordinal);
            /// <summary><c>Model.input</c> → the answers of the rounds it receives (<c>&lt;Answers&gt;</c>).</summary>
            public Dictionary<string, HashSet<string>> Answers { get; } = new(StringComparer.Ordinal);
            /// <summary>When each package runs (<c>&lt;Windows&gt;</c>).</summary>
            public List<StepWindow> Windows { get; } = new();
        }

        /// <summary>
        /// The step is what runs: each input MOSAIC resolved for a call of a composite's step is read as the step says —
        /// through the key its branchement names, as it stands; by a <c>&lt;Read&gt;</c> of its call (an answer: of the round it names, the last
        /// one before the call that draws on it); or as the answer of a round (<c>&lt;Answers&gt;</c>). Each
        /// <c>&lt;Read&gt;</c> is read; a package run before the calls (<c>&lt;Before&gt;</c>) reads as they stood the step
        /// before exactly the inputs the step says; and each package runs in the window the step gives it
        /// (<c>&lt;Windows&gt;</c>). Refused otherwise.
        /// </summary>
        public static void Verify(IReadOnlyList<MosaicCompositeDeclaration> composites, List<ComponentDeclaration> step, List<string> refused)
        {
            foreach (var composite in composites.Where(c => c.Reads != null))
            {
                var proof = composite.Reads;
                var block = step.FirstOrDefault(m => m.IsComposite && m.Name == composite.Name);
                if (block == null) continue;   // refused when it was expanded
                var called = new HashSet<string>(proof.Calls.Select(x => x.Component), StringComparer.Ordinal);
                var nodes = block.Units.Where(n => n.PartOf != null && called.Contains(n.PartOf)).ToList();
                string who = $"The step of “{proof.Composite}”";
                if (nodes.Count != proof.Calls.Count
                    || nodes.Zip(proof.Calls).Any(x => x.First.PartOf != x.Second.Component || x.First.CallsUnit != x.Second.Unit))
                {
                    refused.Add($"{who} calls {proof.Calls.Count} units; MOSAIC runs {nodes.Count} for it, not in the same order.");
                    continue;
                }
                foreach (var (node, call) in nodes.Zip(proof.Calls))
                {
                    string target(string v) => call.Model + "." + v;
                    foreach (var i in node.Inputs)
                    {
                        if (i.Condition || string.IsNullOrWhiteSpace(i.Var)) continue;              // a window
                        if (string.IsNullOrEmpty(i.Key) && string.IsNullOrEmpty(i.Value)) continue;  // a parameter the host sets
                        var v = PackageUnits.CompositeVariable(i.Var);
                        bool once = i.PreviousStep || string.IsNullOrEmpty(i.Key);
                        // what the package's branchement reads once a step (the previous step's, a value) the step gives in <Given>;
                        // what one call reads otherwise, on that call
                        var onCall = call.Reads.Where(r => r.Input == v).ToList();
                        bool wholeStep = once && onCall.Count == 0;
                        var said = wholeStep ? (proof.Given.GetValueOrDefault(call.Model) ?? new List<StepRead>()).Where(r => r.Input == v).ToList()
                                            : onCall;
                        string reads = string.IsNullOrEmpty(i.Key) ? $"the value {i.Value}" : $"“{i.Key}”" + (i.PreviousStep ? " as it stood the step before" : "");
                        if (said.Count > 0)
                        {
                            var match = said.Where(r => r.Says(i)).ToList();
                            if (match.Count > 0) { match.ForEach(r => r.Used = true); continue; }
                            refused.Add($"{who}: “{node.Name}” reads {v} from {reads}; the step says {string.Join(" ", said.Select(r => r.Text))}.");
                            continue;
                        }
                        if (once)
                        {
                            refused.Add(wholeStep
                                ? $"{who}: “{call.Component}” reads {v} from {reads} for the whole step, which the step does not say (<Given><Read model=\"{call.Model}\" input=\"{v}\" … /></Given>)."
                                : $"{who}: “{node.Name}” reads {v} from {reads}, which the step does not say on its call (<Read input=\"{v}\" … />).");
                            continue;
                        }
                        // an answer of an allocation, as the step says it (<Answers>); otherwise the key its branchement
                        // names, whose writer is its source: nothing else to say
                        bool answer = proof.Answers.Values.Any(a => a.Contains(i.Key));
                        if (proof.Answers.TryGetValue(target(v), out var answers) ? !answers.Contains(i.Key) : answer)
                            refused.Add(answers != null
                                ? $"{who}: “{node.Name}” reads {v} from {reads}; the step says it reads {string.Join(", ", answers)}."
                                : $"{who}: “{node.Name}” reads {v} from {reads}, an answer the step does not say (<Answer of=\"…\" answer=\"…\" input=\"{target(v)}\" />).");
                    }
                }
                foreach (var r in proof.Calls.SelectMany(x => x.Reads).Concat(proof.Given.Values.SelectMany(x => x)).Where(r => !r.Used).Distinct())
                    refused.Add($"{who} says {r.Text}, which MOSAIC does not read.");

                // what the host takes back of its offer: a component of the step reads it
                foreach (var (key, text) in proof.HostReceives)
                    if (!step.Any(m => !m.IsComposite && m.Inputs.Any(i => i.Key == key)))
                        refused.Add($"{who} says {text}; no component of the step reads “{key}”: the host does not take it back.");

                // what a package run before the calls reads as it stood the step before
                foreach (var b in proof.Before)
                {
                    var component = step.FirstOrDefault(m => !m.IsComposite && m.Name == b.Component);
                    if (component == null) continue;
                    var lagged = component.Inputs.Where(i => i.PreviousStep && !string.IsNullOrWhiteSpace(i.Var))
                                       .Select(i => PackageUnits.CompositeVariable(i.Var)).ToHashSet(StringComparer.Ordinal);
                    if (!lagged.SetEquals(b.PreviousStep))
                        refused.Add($"{who} says {b.Text}; “{b.Component}” reads as they stood the step before "
                                    + (lagged.Count == 0 ? "nothing" : string.Join(", ", lagged.OrderBy(x => x, StringComparer.Ordinal))) + ".");
                }

                // each package runs in the window the step gives it: its branchement's stage condition, from and until
                foreach (var w in proof.Windows)
                {
                    var inputs = block.Units.FirstOrDefault(n => n.PartOf == w.Component)?.Inputs
                                 ?? step.FirstOrDefault(m => !m.IsComposite && m.Name == w.Component)?.Inputs;
                    if (inputs == null || w.From == null) continue;   // not run, or refused when it was expanded
                    var stages = inputs.Where(i => i.Condition).ToList();
                    bool runs = stages.Any(i => i.Key == w.From && i.Until == w.Until)
                                && stages.Where(i => i.Until != null).All(i => i.Key == w.From && i.Until == w.Until);
                    if (!runs)
                        refused.Add($"{who} says {w.Text}; “{w.Component}” runs "
                                    + (stages.Count == 0 ? "every step" : string.Join(" and ", stages.Select(i => i.Until == null ? $"once “{i.Key}”" : $"from “{i.Key}” until “{i.Until}”")))
                                    + ".");
                }
            }
        }
    }
}
