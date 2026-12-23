using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Mosaic.Kiosk;
using K = Mosaic.Kiosk.SimulationVariables;

namespace Mosaic.Orchestration
{
    /// <summary>
    /// The stage calendar of the simulation: the crop's stages as the simulation names them — the calendar it chose, its
    /// species' when it chose none (<see cref="StageCalendarRegistry"/>) — and the date each was reached.
    ///
    /// <para><b>It knows no phenology component.</b> At the end of each step it reads what the step's phenology published
    /// of the stages it has reached, in its own words (<c>phenology.calendar_stages</c>, <c>phenology.calendar_dates</c>),
    /// and puts on the board the calendar's stages reached, by their names (<see cref="K.Stages.Dates"/>). A step whose
    /// phenology publishes nothing reaches no stage. The management reads it from the step before, as it read the
    /// phenology's own list.</para>
    /// </summary>
    public sealed class StageCalendar
    {
        /// <summary>What a phenology publishes of the stages it has reached: its words, and the date of each.</summary>
        public const string PhenologyStages = "phenology.calendar_stages", PhenologyDates = "phenology.calendar_dates";

        private readonly StageCalendarRegistry.Calendar _calendar;

        private StageCalendar(StageCalendarRegistry.Calendar calendar) => _calendar = calendar;

        /// <summary>
        /// The calendar the simulation chose (<see cref="StageCalendarRegistry.RunCalendar"/>), else its species', with the
        /// running model's word on each stage (<see cref="DeclaredStep.Phenology"/>).
        /// </summary>
        public static StageCalendar Open(string species)
        {
            var calendar = StageCalendarRegistry.Model.For(StageCalendarRegistry.RunCalendar, species);
            var model = DeclaredStep.Running ?? DeclaredStep.ForLoadedProject();
            return new(model == null ? calendar : model.Phenology.Bind(calendar, species));
        }

        /// <summary>Its name and no stage reached, before the first step.</summary>
        public void PutStepZero(DictionaryKiosk kiosk)
        {
            kiosk.Set(K.Stages.Calendar, _calendar?.Name ?? "");
            kiosk.Set(K.Stages.Dates, new Dictionary<string, DateTime>(StringComparer.Ordinal));
        }

        /// <summary>The step just run: the calendar's stages the phenology has reached, a new dictionary each step.</summary>
        public void EndStep(DictionaryKiosk kiosk)
        {
            if (_calendar == null) return;
            if (!kiosk.TryGet<IEnumerable>(PhenologyStages, out var words) || words == null) return;
            if (!kiosk.TryGet<IEnumerable>(PhenologyDates, out var dates) || dates == null) return;
            kiosk.Set(K.Stages.Dates, _calendar.Dates(words.Cast<object>().Select(w => w as string).ToList(),
                                                      dates.Cast<object>().Select(d => (DateTime)d).ToList()));
        }
    }
}
