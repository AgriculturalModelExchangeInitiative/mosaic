using System;
using Mosaic.Kiosk;
using Mosaic.Project;
using K = Mosaic.Kiosk.SimulationVariables;

namespace Mosaic.Simulation
{
    /// <summary>Why a simulation ended.</summary>
    public enum EndReason
    {
        /// <summary>Not over.</summary>
        None,
        /// <summary>The crop reached maturity (<c>phenology.maturity_reached</c>), under a rule that ends there.</summary>
        Maturity,
        /// <summary>The harvest date, under a rule that ends there.</summary>
        Harvest,
        /// <summary>The guard: the most days from sowing the treatment allows. A warning — a rule should end first.</summary>
        MaximumDuration,
        /// <summary>The weather file ended before the rule did. A warning.</summary>
        WeatherEnds,
    }

    /// <summary>How a simulation ended, and the last day it ran.</summary>
    public sealed record Ending(EndReason Reason, DateTime LastDay)
    {
        /// <summary>The end was not the treatment's rule: the guard, or the weather.</summary>
        public bool IsWarning => Reason is EndReason.MaximumDuration or EndReason.WeatherEnds;

        /// <summary>One sentence, for the run's journal.</summary>
        public string Message => Reason switch
        {
            EndReason.Maturity => $"ended at maturity; last day simulated {LastDay:dd/MM/yyyy}",
            EndReason.Harvest => $"ended at the harvest date; last day simulated {LastDay:dd/MM/yyyy}",
            EndReason.MaximumDuration =>
                $"stopped at the maximum duration from sowing, on {LastDay:dd/MM/yyyy}: the end rule had not ended it",
            // the last day run is the first without weather
            EndReason.WeatherEnds =>
                $"the weather file ends on {LastDay.AddDays(-1):dd/MM/yyyy}: the end rule had not ended the simulation",
            _ => "",
        };
    }

    /// <summary>
    /// The clock of the simulation: where it starts, and when it is over. The day itself — the date, the day count —
    /// lives on the board, where the components read it (<see cref="SimulationContract"/>).
    ///
    /// <para><b>The end is the treatment's rule</b> (<see cref="ManagementItem.EndRule"/>): at maturity, on the
    /// harvest date, or the earlier of the two — PCSE's <c>crop_end_type</c> maturity / harvest / earliest. Two ends
    /// come before it, whatever the rule: the weather file running out, and the maximum duration from sowing (PCSE's
    /// <c>max_duration</c>), a guard. Maturity is a fact of the model, written by its phenology; the simulation never
    /// knows what a maturity is, as the crop's components never know when the simulation ends.</para>
    /// </summary>
    public static class SimulationClock
    {
        /// <summary>
        /// The day before the first day, and the first day when the simulation starts before sowing.
        ///
        /// <para><b>The day BEFORE.</b> The run opens on it and the first step of <see cref="SimulationCourse"/> moves
        /// on to the first day. Starting at sowing gives no first day of its own: the sowing date is it.</para>
        /// </summary>
        /// <param name="sowingDate">The crop calendar's final sowing date; the check before a run has only the nominal
        /// one, the final date being settled when the run opens its calendar.</param>
        public static (DateTime? DayBefore, DateTime? FirstDay) Start(ManagementItem management, DateTime sowingDate)
        {
            if (!management.StartBefSow)
                return (sowingDate.AddDays(-1), null);

            if (management.OptionStartSimulation == "In days")
            {
                if (management.NbDays2SowWin < 0) throw new Exception("the number of day before sowing the simulation starts must be positive!");
                var dayBefore = sowingDate.AddDays(-(management.NbDays2SowWin + 1));
                return (dayBefore, dayBefore.AddDays(1));
            }

            if (management.OptionStartSimulation == "By date")
            {
                if (management.DateStartSimulation > sowingDate) throw new Exception("the date of start simulation must be before the sowing date!");
                return (management.DateStartSimulation.AddDays(-1), management.DateStartSimulation);
            }

            // an option the form does not offer: no day before at all — the board keeps whatever date it has, as it
            // always did
            return (null, null);
        }

        /// <summary>
        /// The day just run had no weather: the empty day the weather cache gives beyond its file (minimum 999,
        /// maximum -999).
        /// </summary>
        public static bool PastTheWeather(DictionaryKiosk kiosk) =>
            kiosk.TryGet<double>(K.Weather.MinAirTemperature, out var min)
            && kiosk.TryGet<double>(K.Weather.MaxAirTemperature, out var max)
            && min == 999 && max == -999;

        /// <summary>
        /// Why the simulation is over after the day just run, or <see cref="EndReason.None"/>: past the weather file;
        /// else at the maximum duration from sowing; else by the treatment's rule.
        /// </summary>
        public static EndReason Why(DictionaryKiosk kiosk, ManagementItem management)
        {
            // past the weather file there is nothing left to simulate: the simulation ends on its first day without
            // weather (the thermal time's -99999 once ended it, by sending phenology to maturity)
            if (PastTheWeather(kiosk))
                return EndReason.WeatherEnds;

            if (management.MaxDurationDays > 0
                && kiosk.TryGet<int>(K.Time.GrowthDay, out var days) && days >= management.MaxDurationDays)
                return EndReason.MaximumDuration;

            if (management.StopAtHarvest)
            {
                var today = kiosk.TryGet<DateTime>(K.Time.CurrentDate, out var d) ? d : default;
                if (today >= management.HarvestDate) return EndReason.Harvest;
                if (!management.StopAtMaturityToo) return EndReason.None;
            }

            // latched by the phenology: true from the first day of maturity on
            return kiosk.TryGet<bool>(K.Phenology.MaturityReached, out var mature) && mature
                ? EndReason.Maturity
                : EndReason.None;
        }
    }
}
