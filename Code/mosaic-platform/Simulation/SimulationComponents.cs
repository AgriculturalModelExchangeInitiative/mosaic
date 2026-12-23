using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Mosaic.Registry;

namespace Mosaic.Simulation
{
    /// <summary>
    /// The simulation's components in the step: the step's weather read from the site's file (<c>Course/weather.components.xml</c>),
    /// and the treatment's fertilisation and irrigation (<c>Management/management.components.xml</c>). No .model.xml names them:
    /// <b>one is in the step when a component of the step, or the simulation itself, takes in what it brings</b>
    /// (<see cref="For"/>) — a step whose soil receives no water has nothing to irrigate. The step orders them by their
    /// links like any component (<see cref="DeclaredStep.Resolve"/>): they read what the environment has computed of this step,
    /// the potential transpiration among it, so they cannot run before the step.
    ///
    /// <para><b>A decision of the treatment, a flux on the board.</b> What they put there — the step's nitrogen, its
    /// water — the soil takes in, the one owner of its stocks. The rules are the management item's: dates, stages,
    /// thresholds. As the end rule is: maturity is a fact of the model, ending at it a decision of the treatment.</para>
    ///
    /// <para><b>Carried in the model, not in a file beside it.</b> The registry of the components is the model's and an
    /// application edits it; the simulation's components are not its to edit.</para>
    /// </summary>
    public static class SimulationComponents
    {
        /// <summary>The declarations, in the order the simulation takes them: the weather before the management.</summary>
        private static readonly string[] Resources =
        {
            "Mosaic.Simulation.Weather.weather.components.xml",
            "Mosaic.Simulation.Management.management.components.xml",
        };

        private static readonly Lazy<string[]> Texts = new(() => Resources.Select(resource =>
        {
            using var stream = typeof(SimulationComponents).Assembly.GetManifestResourceStream(resource)
                               ?? throw new InvalidOperationException($"The model carries no {resource}.");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }).ToArray());

        private static readonly Lazy<HashSet<string>> Named = new(() =>
            Declarations().Select(m => m.Name).ToHashSet(StringComparer.Ordinal));

        /// <summary>
        /// Each a fresh copy: a step settles its components, and these must come to every step as declared.
        /// In the order they are declared: the weather, then the fertilisation, its water carried by the irrigation of the step.
        /// </summary>
        public static List<ComponentDeclaration> Declarations() =>
            Texts.Value.SelectMany(text => ComponentRegistry.Of(XDocument.Parse(text)).Components).ToList();

        /// <summary>
        /// The ones a step of these components has: those a component takes in what they bring, or another of them does
        /// — the irrigation carries the water each fertilisation comes with. What such a component reads and nothing of the
        /// step writes, nor the simulation sets, is refused here, before the run: the soil that takes its water in is
        /// there, what decides the water is not.
        /// </summary>
        public static List<ComponentDeclaration> For(IEnumerable<ComponentDeclaration> components, List<string> refused)
        {
            var called = components.SelectMany(m => m.Called).ToList();
            var all = Declarations();
            var chosen = new List<ComponentDeclaration>();
            // what the simulation itself reads to decide (the clock ends on a step without weather)
            var simulation = SimulationContract.Reads.Select(r => r.Variable.Key);
            bool more = true;
            while (more)
            {
                var read = called.Concat(chosen).SelectMany(Reads).Concat(simulation).ToHashSet(StringComparer.Ordinal);
                var taken = all.Where(s => !chosen.Contains(s) && s.Outputs.Any(read.Contains)).ToList();
                chosen.AddRange(taken);
                more = taken.Count > 0;
            }

            // in the order they are declared, whichever was taken in first
            chosen = all.Where(chosen.Contains).ToList();
            var written = called.Concat(chosen).SelectMany(m => m.Outputs).ToHashSet(StringComparer.Ordinal);
            foreach (var own in chosen)
            {
                var missing = AlwaysReads(own).Distinct().Where(k => !written.Contains(k) && !SimulationContract.IsSet(k)).ToList();
                if (missing.Count == 0) continue;
                var takers = called.Concat(chosen).Where(m => m != own && Reads(m).Any(own.Outputs.Contains)).Select(m => m.Name);
                refused.Add($"The simulation's component “{own.Name}”, whose fluxes {string.Join(", ", takers)} takes in, reads what no "
                            + $"component of the step writes: {string.Join(", ", missing)}.");
            }
            return chosen;
        }

        /// <summary>The keys a component reads, the end of its windows with them.</summary>
        private static IEnumerable<string> Reads(ComponentDeclaration component) =>
            component.Inputs.Where(i => !i.IsConstant).SelectMany(i => new[] { i.Key, i.Until }).Where(k => !string.IsNullOrWhiteSpace(k));

        /// <summary>
        /// What a component always reads: its conditional inputs (<c>when</c>) only when the treatment sets their option, which
        /// the run checks before its first step (<see cref="DeclaredStep.Build"/>).
        /// </summary>
        private static IEnumerable<string> AlwaysReads(ComponentDeclaration component) =>
            component.Inputs.Where(i => !i.IsConstant && i.WhenParameters.Count == 0)
                  .SelectMany(i => new[] { i.Key, i.Until }).Where(k => !string.IsNullOrWhiteSpace(k));

        /// <summary>Their names.</summary>
        public static IReadOnlyCollection<string> Names => Named.Value;

        /// <summary>Whether a component is one of the simulation's.</summary>
        public static bool Contains(string name) => name != null && Named.Value.Contains(name);

        /// <summary>
        /// What an older .model.xml named among its components and is no longer its to name: these, and the one irrigation
        /// component there was before it was cut in two (scheduled, automatic).
        /// </summary>
        public static bool Retired(string name) => Contains(name) || name == "Irrigation";
    }
}
