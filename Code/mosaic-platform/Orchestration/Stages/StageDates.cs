using System;
using System.Collections.Generic;
using Mosaic.Kiosk;
using Mosaic.Registry;
using K = Mosaic.Kiosk.SimulationVariables;

namespace Mosaic.Orchestration
{
    /// <summary>
    /// When the crop reached a moment of its life (<c>Anthesis</c>), read off a step's board.
    ///
    /// <para><b>A moment is a word of the stage calendars</b> (<c>&lt;stage name="ZC_65_Anthesis" moment="Anthesis" /&gt;</c>): what
    /// two calendars have in common, whatever each calls its stage. An output asks for the date of anthesis; the
    /// simulation's calendar says which of its stages that is, and <see cref="K.Stages.Dates"/> when it was reached. The
    /// list of the moments is the calendars', not the code's.</para>
    /// </summary>
    public static class StageDates
    {
        /// <summary>The two moments the simulation itself knows: it sows the crop, and its end rule waits for maturity.</summary>
        public const string Sowing = "Sowing", Maturity = "Maturity";

        private static readonly HashSet<string> Unknown = new(StringComparer.Ordinal);

        /// <summary>The species that ran on that step; the registry's first when the step does not say.</summary>
        public static string SpeciesOn(DictionaryKiosk step) =>
            step != null && step.TryGet<string>(K.Crop.Species, out var species) && !string.IsNullOrEmpty(species)
                ? species
                : SpeciesRegistry.Model.First?.Name;

        /// <summary>The stage calendar of that step; its species' when the step does not say.</summary>
        public static StageCalendarRegistry.Calendar CalendarOn(DictionaryKiosk step)
        {
            var registry = StageCalendarRegistry.Model;
            return step != null && step.TryGet<string>(K.Stages.Calendar, out var name) && !string.IsNullOrEmpty(name)
                ? registry.Of(name)
                : registry.For(null, SpeciesOn(step));
        }

        /// <summary>
        /// The date the crop reached that moment, as that step knows it; null when it has not, or when the calendar has no
        /// such moment — maize has no heading. A moment no calendar has is a word mistyped: said, once.
        /// </summary>
        public static DateTime? Of(DictionaryKiosk step, string moment)
        {
            var stage = CalendarOn(step)?.At(moment);
            if (stage == null && !StageCalendarRegistry.Model.HasMoment(moment))
                lock (Unknown)
                    if (Unknown.Add(moment ?? ""))
                        Console.WriteLine($"No stage calendar has the moment “{moment}”: what the outputs ask for at that moment is left out.");
            return stage != null && step != null
                   && step.TryGet<IReadOnlyDictionary<string, DateTime>>(K.Stages.Dates, out var reached)
                   && reached != null && reached.TryGetValue(stage.Name, out var date)
                ? date
                : null;
        }

        /// <summary>The word of that moment's stage in the output files, in that step's calendar; null when it has none.</summary>
        public static string WordOf(DictionaryKiosk step, string moment) => CalendarOn(step)?.At(moment)?.Report;
    }
}
