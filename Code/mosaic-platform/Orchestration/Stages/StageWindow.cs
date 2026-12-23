using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Mosaic.Registry;
using Mosaic.Kiosk;

namespace Mosaic.Orchestration
{
    /// <summary>
    /// When a component runs: a window of the stage calendar, said once for the component —
    /// <c>&lt;window from="emergence" until="end_grain_filling" /&gt;</c> — instead of activation conditions on its
    /// inputs. No window: every step of the simulation (the weather, the soil).
    ///
    /// <para><b>The stages</b> are the calendar's, by their name: <c>emergence</c> is reached when phenology says so
    /// (<c>phenology.emergence_reached</c>), and so on. <c>sowing</c> is the crop in the ground
    /// (<c>crop.is_sown</c>, the simulation's): a component with a window is a component of the crop, which starts again at
    /// sowing (<see cref="Orchestrator.InitializeCrop"/>).</para>
    ///
    /// <para><b>To the engine</b> the window is what the conditions were: the crop in the ground, and the stage
    /// window — read into the same entries (<see cref="ComponentInput.Condition"/>, <see cref="ComponentInput.Until"/>), so
    /// that the order, the crop's restart and the checks of a CROP2ML step are unchanged. CROP2ML has no activation:
    /// the window is the host's, as the <c>&lt;Window&gt;</c> of a MOSAIC step is (11 Dec. 2026).</para>
    /// </summary>
    public static class StageWindow
    {
        /// <summary>The crop in the ground: the start of every window.</summary>
        public const string Sowing = "sowing";

        private static readonly Regex Reached = new(@"^phenology\.(.+)_reached$", RegexOptions.CultureInvariant);

        /// <summary>The flag of a stage: <c>emergence</c> → <c>phenology.emergence_reached</c>; <c>sowing</c> → <c>crop.is_sown</c>.</summary>
        public static string KeyOf(string stage)
        {
            stage = (stage ?? "").Trim();
            return stage == Sowing ? SimulationVariables.Crop.IsSown.Key : $"phenology.{stage}_reached";
        }

        /// <summary>The stage a flag says reached; null for a flag that is no stage.</summary>
        public static string StageOf(string key)
        {
            if (key == SimulationVariables.Crop.IsSown.Key) return Sowing;
            var match = Reached.Match(key ?? "");
            return match.Success ? match.Groups[1].Value : null;
        }

        /// <summary>The conditions a window says, as the engine reads them; none without a window.</summary>
        public static IEnumerable<ComponentInput> Read(XElement window) =>
            Conditions((string)window?.Attribute("from"), (string)window?.Attribute("until"));

        /// <summary>The conditions of the window from <paramref name="from"/> until <paramref name="until"/>; none when it has no start.</summary>
        public static IEnumerable<ComponentInput> Conditions(string from, string until)
        {
            from = from?.Trim();
            if (string.IsNullOrEmpty(from)) yield break;
            until = until?.Trim();
            var end = string.IsNullOrEmpty(until) ? null : KeyOf(until);

            if (from == Sowing)
            {
                yield return new ComponentInput(KeyOf(Sowing), false, Condition: true, Until: end);
                yield break;
            }
            yield return new ComponentInput(KeyOf(Sowing), false, Condition: true);
            yield return new ComponentInput(KeyOf(from), false, Condition: true, Until: end);
        }

        /// <summary>
        /// The window a component's conditions say, to write; <paramref name="unwritten"/>: the conditions no window says —
        /// left as they are (<c>&lt;in condition="true"&gt;</c>), for the checks to refuse.
        /// </summary>
        public static XElement Write(IEnumerable<ComponentInput> inputs, out HashSet<ComponentInput> unwritten)
        {
            var conditions = inputs.Where(i => i.Condition).ToList();
            unwritten = new HashSet<ComponentInput>();
            var window = Of(conditions);
            if (window == null)
            {
                foreach (var c in conditions) unwritten.Add(c);
                return null;
            }
            return new XElement("window", new XAttribute("from", window.Value.From),
                                window.Value.Until == null ? null : new XAttribute("until", window.Value.Until));
        }

        /// <summary>The window of a component's conditions — null when they are none, or not a window of the calendar.</summary>
        public static (string From, string Until)? Of(IReadOnlyCollection<ComponentInput> conditions)
        {
            if (conditions.Count == 0) return null;
            if (conditions.Any(c => c.PreviousStep || StageOf(c.Key) == null || (c.Until != null && StageOf(c.Until) == null))) return null;

            var sown = conditions.Where(c => c.Key == KeyOf(Sowing)).ToList();
            var stages = conditions.Where(c => c.Key != KeyOf(Sowing)).ToList();
            if (stages.Count > 1 || sown.Count > 1) return null;
            if (stages.Count == 0)
                return (Sowing, sown[0].Until == null ? null : StageOf(sown[0].Until));
            if (sown.Count == 0 || sown[0].Until != null) return null;   // a stage window outside the crop's: not one of the calendar's
            return (StageOf(stages[0].Key), stages[0].Until == null ? null : StageOf(stages[0].Until));
        }

        /// <summary>A window as a person reads it: “from emergence to end of grain filling”; “every step” without one.</summary>
        public static string Text((string From, string Until)? window) =>
            window == null ? "every step"
            : window.Value.Until == null ? $"from {Words(window.Value.From)}"
            : $"from {Words(window.Value.From)} to {Words(window.Value.Until)}";

        /// <summary>A stage as a person reads it: <c>end_grain_filling</c> → “end of grain filling”.</summary>
        public static string Words(string stage) =>
            stage == Sowing ? "sowing"
            : stage.StartsWith("end_", StringComparison.Ordinal) ? "end of " + stage.Substring(4).Replace('_', ' ')
            : stage.Replace('_', ' ');

        /// <summary>The window of a component, as a person reads it.</summary>
        public static string TextOf(ComponentDeclaration component) =>
            Text(Of(component.Inputs.Where(i => i.Condition).ToList()));

        /// <summary>
        /// The stages a window can start or end at, in the calendar's order: sowing, then those whose flag
        /// (<c>phenology.X_reached</c>) is among <paramref name="keys"/> — in the order of <see cref="Known"/>, the others after.
        /// </summary>
        public static List<string> Stages(IEnumerable<string> keys)
        {
            var found = keys.Select(StageOf).Where(s => s != null && s != Sowing).Distinct().ToList();
            return new[] { Sowing }.Concat(Known.Where(found.Contains)).Concat(found.Where(s => !Known.Contains(s)).OrderBy(s => s)).ToList();
        }

        /// <summary>The stages of the calendar in their order, as phenology publishes them.</summary>
        public static readonly IReadOnlyList<string> Known = new[]
        {
            "emergence", "anthesis", "end_cell_division", "end_grain_filling", "maturity",
        };
    }
}
