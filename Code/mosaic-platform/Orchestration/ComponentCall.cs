using System.Collections.Generic;
using System.Linq;
using Mosaic.Components;
using Mosaic.Kiosk;
using Mosaic.Simulation;

namespace Mosaic.Orchestration
{
    /// <summary>A component's call in the step, under its conditions when it has some.</summary>
    public sealed class ComponentCall
    {
        /// <summary>A flag the call waits on, or a window: from the flag true until the other one is.</summary>
        public sealed record Condition(VariableInfo Flag, VariableInfo Until = null)
        {
            public bool Holds(DictionaryKiosk kiosk) => kiosk.Get<bool>(Flag) && (Until == null || !kiosk.Get<bool>(Until));

            /// <summary>Why it does not hold this step — waiting for its flag, or past its window's end —; null when it holds.</summary>
            public string Why(DictionaryKiosk kiosk) =>
                !kiosk.Get<bool>(Flag) ? "waits for " + Flag.Key
                : Until != null && kiosk.Get<bool>(Until) ? "past " + Until.Key
                : null;
        }

        public ComponentCall(MosaicComponent component, IReadOnlyList<Condition> conditions = null)
        {
            Component = component;
            Conditions = conditions ?? System.Array.Empty<Condition>();
            Flags = Conditions.SelectMany(c => c.Until == null ? new[] { c.Flag } : new[] { c.Flag, c.Until }).Distinct().ToList();
            Name = $"{component.ComponentId} ({nameof(MosaicComponent.Estimate)})";
            Reads = Flags.Count == 0 ? component.Reads : component.Reads.Concat(Flags).Distinct().ToList();
        }

        public MosaicComponent Component { get; }

        /// <summary>The call's conditions, every one of which must hold; none when it runs every step.</summary>
        public IReadOnlyList<Condition> Conditions { get; }

        /// <summary>The flags its conditions read.</summary>
        public IReadOnlyList<VariableInfo> Flags { get; }

        /// <summary>The first condition that holds the call back this step, said; null when it runs.</summary>
        public string WhyNotThisStep(DictionaryKiosk kiosk)
        {
            foreach (var condition in Conditions)
                if (condition.Why(kiosk) is { } why) return why;
            return null;
        }

        public string Name { get; }

        /// <summary>The component's reads, and its condition's.</summary>
        public IReadOnlyCollection<VariableInfo> Reads { get; }

        public IReadOnlyCollection<VariableInfo> ReadsFromPreviousStep => Component.ReadsFromPreviousStep;

        public IReadOnlyCollection<VariableInfo> Writes => Component.Writes;

        public void Run(DictionaryKiosk kiosk)
        {
            long since = Mosaic.Runs.StepCost.Now;
            Component.Estimate(kiosk);
            Mosaic.Runs.StepCost.Add("component " + Name, since);
        }

        public override string ToString() => Name;
    }
}
