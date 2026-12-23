using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Mosaic.Components;
using Mosaic.Registry;

namespace Mosaic.Orchestration
{
    /// <summary>
    /// A composite's step edited where the .model.xml holds it (<c>&lt;composite&gt;</c>, <see cref="AssemblyStep"/>
    /// reads it): its entries moved, put in, taken out; its allocations changed; what a call reads rewired. Each edit
    /// changes the element in place, the .model.xml written with the project; null when done, else why not, the step
    /// untouched. An entry keeps the comments just above it.
    /// </summary>
    public static class CompositeStep
    {
        /// <summary>What a composite needs to be made: refused when it says why not, else null.</summary>
        public static string Refusal(IReadOnlyList<ComponentDeclaration> participants, ComponentDeclaration arbitrator)
        {
            if (participants.Count < 2) return "A composite calls two packages at least.";
            var names = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var p in participants)
            {
                if (PackageUnits.Of(p.PackageComponent).Units.Count == 0)
                    return $"“{p.Name}” calls “{p.PackageComponent}”, which is no CROP2ML package with units: a composite calls packages unit by unit.";
                var model = AssemblyStep.ModelOf(p.PackageComponent);
                if (model == null) return $"“{p.PackageComponent}” has no composition name: the step cannot name it.";
                if (names.TryGetValue(model, out var other) && other != p.PackageComponent)
                    return $"“{other}” and “{p.PackageComponent}” both go by “{model}”: the step cannot tell them apart.";
                names[model] = p.PackageComponent;
            }
            // no arbitrator: a composite that orders its calls; one is chosen with its first allocation
            if (arbitrator != null && PackageUnits.Of(arbitrator.PackageComponent).Units.All(u => u.Repeats == null))
                return $"“{arbitrator.Name}” cannot be a composite's arbitrator: its package has no repeatable arbitration (one call per allocation).";
            return null;
        }

        /// <summary>
        /// A new composite, to put in the .model.xml: one call per participant, every unit in the order of its package's
        /// composition, in the order given, and no allocation yet (the composite's view orders them, and adds them).
        /// What a participant reads once for the whole entry (<c>&lt;Given&gt;</c>): the previous step's value — of a participant's
        /// output, or of a key written outside, which the composite then gives as a host value of the same name —, or a
        /// fixed value.
        /// </summary>
        public static MosaicCompositeDeclaration Create(string name, IReadOnlyList<ComponentDeclaration> participants, ComponentDeclaration arbitrator)
        {
            var refusal = Refusal(participants, arbitrator);
            if (refusal != null) throw new InvalidOperationException(refusal);
            var models = participants.Select(p => (Component: p, Model: AssemblyStep.ModelOf(p.PackageComponent), Layout: PackageUnits.Of(p.PackageComponent))).ToList();

            var given = new XElement("Given");
            var hosts = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (component, m, _) in models)
                foreach (var input in component.Inputs.Where(i => !i.Condition && !string.IsNullOrWhiteSpace(i.Var)))
                {
                    var v = PackageUnits.CompositeVariable(input.Var);
                    if (string.IsNullOrEmpty(input.Key))
                    {
                        if (input.Value != null)
                            given.Add(new XElement("Read", new XAttribute("model", m), new XAttribute("input", v), new XAttribute("default", input.Value)));
                        continue;
                    }
                    if (!input.PreviousStep) continue;
                    var writer = models.FirstOrDefault(w => w.Component.Outputs.Contains(input.Key));
                    string output;
                    if (writer.Component != null && writer.Component.OutputVariables.TryGetValue(input.Key, out var wv))
                        output = $"{writer.Model}.{PackageUnits.CompositeVariable(wv)}";
                    else
                    {
                        output = hosts.FirstOrDefault(h => h.Value == input.Key).Key;
                        if (output == null)
                        {
                            output = v;
                            for (int n = 2; hosts.ContainsKey(output); n++) output = v + n;
                            hosts[output] = input.Key;
                        }
                    }
                    given.Add(new XElement("Read", new XAttribute("model", m), new XAttribute("input", v), new XAttribute("output", output),
                                           new XAttribute("yesterday", "true")));
                }

            var step = new XElement("composite",
                given.HasElements ? given : null,
                new XElement("Calls",
                    models.Select(x => new XElement("Call", new XAttribute("model", x.Model),
                                                    new XAttribute("units", string.Join(" ", x.Layout.Units.Select(u => u.Name)))))));
            return new MosaicCompositeDeclaration(name, arbitrator?.Name ?? "", Array.Empty<MosaicEntry>()) { Step = step, Hosts = hosts };
        }

        // ------------------------------------------------------------------ the entries

        private static XElement CallsOf(XElement step) => step?.Element("Calls");

        private static List<XElement> Entries(XElement calls) =>
            calls.Elements().Where(e => e.Name.LocalName is "Call" or "Allocation").ToList();

        /// <summary>An entry and the comments just above it.</summary>
        private static List<XNode> Chunk(XElement entry)
        {
            var nodes = new List<XNode> { entry };
            for (var n = entry.PreviousNode; n is XComment || n is XText { Value: var t } && string.IsNullOrWhiteSpace(t); n = n.PreviousNode)
                nodes.Insert(0, n);
            while (nodes.Count > 1 && nodes[0] is XText) nodes.RemoveAt(0);
            return nodes;
        }

        /// <summary>Nodes put where the <paramref name="at"/>-th entry stands (with its comments), or last.</summary>
        private static void PutAt(XElement calls, List<XElement> entries, int at, IEnumerable<XNode> nodes)
        {
            if (at < entries.Count) Chunk(entries[at])[0].AddBeforeSelf(nodes);
            else calls.Add(nodes);
        }

        /// <summary>The <paramref name="from"/>-th entry of the step put at <paramref name="to"/>, with the comments just above it.</summary>
        public static string MoveEntry(XElement step, int from, int to)
        {
            var calls = CallsOf(step);
            if (calls == null) return "The step has no <Calls>.";
            var entries = Entries(calls);
            if (from < 0 || from >= entries.Count || to < 0 || to >= entries.Count) return "No such entry in the step.";
            if (from == to) return null;
            var chunk = Chunk(entries[from]);
            chunk.ForEach(n => n.Remove());
            entries.RemoveAt(from);
            PutAt(calls, entries, to, chunk);
            return null;
        }

        /// <summary>An entry — a <c>&lt;Call model units/&gt;</c> or an <c>&lt;Allocation&gt;</c> — put before the <paramref name="at"/>-th (last when there are no more).</summary>
        public static string InsertEntry(XElement step, int at, XElement entry)
        {
            var calls = CallsOf(step);
            if (calls == null) return "The step has no <Calls>.";
            var entries = Entries(calls);
            if (at < 0 || at > entries.Count) return "No such place in the step.";
            PutAt(calls, entries, at, new XNode[] { new XElement(entry) });
            return null;
        }

        /// <summary>The <paramref name="index"/>-th entry of the step taken out, with the comments just above it.</summary>
        public static string RemoveEntry(XElement step, int index)
        {
            var calls = CallsOf(step);
            if (calls == null) return "The step has no <Calls>.";
            var entries = Entries(calls);
            if (index < 0 || index >= entries.Count) return "No such entry in the step.";
            Chunk(entries[index]).ForEach(n => n.Remove());
            return null;
        }

        /// <summary>
        /// An allocation of the step — its <paramref name="index"/>-th entry — changed: <paramref name="change"/> edits a
        /// copy of it (a demand or a source added or taken out), the copy put in its place.
        /// </summary>
        public static string ChangeRound(XElement step, int index, Action<XElement> change)
        {
            var calls = CallsOf(step);
            if (calls == null) return "The step has no <Calls>.";
            var entries = Entries(calls);
            if (index < 0 || index >= entries.Count || entries[index].Name.LocalName != "Allocation") return "No such allocation in the step.";
            var round = new XElement(entries[index]);
            change(round);
            entries[index].ReplaceWith(round);
            return null;
        }

        // ------------------------------------------------------------------ what a call reads

        /// <summary>
        /// Where an input of a composite's step reads from, as its step says it: a model's output (<c>Model.var</c>) or a
        /// value the host gives (its name, no dot), as it stands or as it stood at the previous step; or the answer of an
        /// allocation (<see cref="Of"/> the offer or demand it answers, <see cref="Answer"/> the word: granted, given…).
        /// All null: from outside the composite.
        /// </summary>
        public sealed record StepSource(string Output, string Of, string Answer, bool PreviousStep)
        {
            public bool IsAnswer => Answer != null;
            public bool Outside => Output == null && Answer == null;

            public override string ToString() =>
                IsAnswer ? $"the answer “{Answer}” of {Of}" : Outside ? "outside the composite" : Output + (PreviousStep ? " at the previous step" : "");
        }

        /// <summary>
        /// An input of the step wired anew: what the step says it reads from <paramref name="old"/> taken out, what says it
        /// reads from <paramref name="now"/> put in — an answer in <c>&lt;Answers&gt;</c>, a read at the previous step in
        /// <c>&lt;Given&gt;</c>. A read as it stands needs nothing: the input's branchement names the key, its writer is the
        /// source. Null when done, else why not, the step untouched.
        /// </summary>
        public static string Rewire(XElement step, string model, string variable, StepSource old, StepSource now)
        {
            if (step == null) return "The composite has no step.";
            if (now.IsAnswer && now.PreviousStep) return "An answer is read at the entry the allocation gives it: put the call after the allocation.";
            string target = model + "." + variable;
            static string A(XElement e, string name) => ((string)e.Attribute(name) ?? "").Trim();
            var calls = CallsOf(step)?.Elements("Call").Where(c => A(c, "model") == model).SelectMany(c => c.Elements("Read")).ToList()
                        ?? new List<XElement>();

            // what says it reads from where it read
            if (old != null && old.IsAnswer)
            {
                step.Element("Answers")?.Elements("Answer").Where(a => A(a, "input") == target && A(a, "of") == old.Of && A(a, "answer") == old.Answer).ToList().ForEach(e => e.Remove());
                calls.Where(r => A(r, "input") == variable && A(r, "of") == old.Of && A(r, "answer") == old.Answer).ToList().ForEach(e => e.Remove());
            }
            else if (old != null && !old.Outside)
            {
                step.Element("Given")?.Elements("Read").Where(r => A(r, "model") == model && A(r, "input") == variable && A(r, "output") == old.Output).ToList().ForEach(e => e.Remove());
                calls.Where(r => A(r, "input") == variable && A(r, "output") == old.Output).ToList().ForEach(e => e.Remove());
            }

            // what says it reads from where it now reads
            if (now.IsAnswer)
            {
                var answers = Section(step, "Answers");
                if (!answers.Elements("Answer").Any(a => A(a, "input") == target && A(a, "of") == now.Of && A(a, "answer") == now.Answer))
                    answers.Add(new XElement("Answer", new XAttribute("of", now.Of), new XAttribute("answer", now.Answer), new XAttribute("input", target)));
            }
            if (now.PreviousStep)
            {
                var given = Section(step, "Given");
                if (!given.Elements("Read").Any(r => A(r, "model") == model && A(r, "input") == variable && A(r, "output") == now.Output))
                    given.Add(new XElement("Read", new XAttribute("model", model), new XAttribute("input", variable), new XAttribute("output", now.Output),
                                           new XAttribute("yesterday", "true")));
            }
            return null;
        }

        /// <summary>A section of the step (<c>&lt;Given&gt;</c>, <c>&lt;Answers&gt;</c>), made just before its calls when it has none.</summary>
        private static XElement Section(XElement step, string name)
        {
            var section = step.Element(name);
            if (section != null) return section;
            section = new XElement(name);
            var calls = CallsOf(step);
            if (calls != null) calls.AddBeforeSelf(section);
            else step.Add(section);
            return section;
        }
    }
}
