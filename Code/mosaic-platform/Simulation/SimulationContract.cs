using System;
using System.Collections.Generic;
using System.Linq;
using Mosaic.Kiosk;
using Mosaic.Orchestration;
using K = Mosaic.Kiosk.SimulationVariables;

namespace Mosaic.Simulation
{
    /// <summary>
    /// The simulation as a brick of the model, declared: what it puts on the board and when, what it reads off it to
    /// decide, and what a treatment sets of it. The run (<see cref="SimulationCourse"/>) and the screen read this one
    /// declaration, so the screen cannot describe a simulation the run does not do.
    ///
    /// <para><b>Three parts, as crop models have them.</b> The <see cref="Clock"/> — the first step, the current one, the
    /// step, the end (FSE's driver, APSIM's Clock, PCSE's engine). The <see cref="CropCalendar"/> — whether a crop is
    /// there: the sowing, fixed or searched in a window, and what changes with it (PCSE's crop calendar, DSSAT's
    /// planting and harvest controls). The <see cref="Weather"/> — the step as the site's file gives it (APSIM's Weather,
    /// PCSE's weather data providers, DSSAT's .WTH). The <see cref="Management"/> — what the treatment brings, fertiliser and water,
    /// by its rules (APSIM's Manager scripts, PCSE's AgroManager, DSSAT's management operations). None computes the
    /// model: the management puts the step's doses on the board, which the soil takes in; the order of the step is
    /// the orchestrator's, the steps' place in it their links'.</para>
    ///
    /// <para><b>No starting value for the components.</b> There were four, put before any Init for want of a producer
    /// publishing its own (the day of the year, the hourly canopy and soil temperatures, the deep layer temperature):
    /// two were read by no component, the other two are published by their component's Init. Each value a component reads is its
    /// producer's, from its Init on.</para>
    /// </summary>
    public static class SimulationContract
    {
        public const string Clock = "Clock", CropCalendar = "Crop calendar", StageCalendar = "Stage calendar", Weather = "Weather", Management = "Management";

        /// <summary>One sentence: what the simulation is.</summary>
        public const string Definition =
            "The simulation makes the model exist in time: it decides when the step runs, whether a crop is there, and what "
            + "the treatment brings to it — never what the step computes, nor in which order.";

        /// <summary>A variable the simulation puts on the board: by which part, by what rule, and its step-zero value.</summary>
        public sealed class Setting
        {
            internal Setting(VariableInfo variable, string part, string rule, string stepZeroValue, Action<DictionaryKiosk> putStepZero)
            {
                Variable = variable;
                Part = part;
                Rule = rule;
                StepZeroValue = stepZeroValue;
                PutStepZero = putStepZero;
            }

            public VariableInfo Variable { get; }
            public string Part { get; }
            public string Rule { get; }

            /// <summary>The value it holds before the first step, as text; null when it has none of its own.</summary>
            public string StepZeroValue { get; }

            /// <summary>Puts the step-zero value, unless the key is there already; null when the run sets it otherwise.</summary>
            internal Action<DictionaryKiosk> PutStepZero { get; }
        }

        /// <summary>A variable the simulation reads to decide, and what it decides with it.</summary>
        public sealed record Reading(VariableInfo Variable, string Part, string Why);

        /// <summary>A moment of the simulation, as the screen lists it.</summary>
        public sealed record Phase(string Part, string Name, string Rule);

        /// <summary>A field of a treatment's items that sets the simulation.</summary>
        public sealed record Option(string Part, string Item, string Label);

        private static Setting Set(VariableInfo variable, string part, string rule) => new(variable, part, rule, null, null);

        private static Setting Set<T>(VariableInfo variable, string part, string rule, T stepZero, string text) =>
            new(variable, part, rule, text, kiosk =>
            {
                if (!kiosk.TryGet<T>(variable, out _)) kiosk.Set(variable, stepZero);
            });

        /// <summary>
        /// Everything the simulation puts on the board. IN THE ORDER the step-zero values are put: the board keeps its
        /// keys in the order they arrive, and this is the order the run always used.
        /// </summary>
        public static IReadOnlyList<Setting> Sets { get; } = new[]
        {
            Set(K.Time.CurrentDate, Clock,
                "The day simulated, set before the day runs; the day before the first day until then."),
            Set(K.Time.CalendarDayOfYear, Clock,
                "The day of the year of the day simulated, set with it."),
            Set(K.Time.GrowthDay, Clock,
                "0 until sowing, then one more at the end of each day; held while the sowing date is searched.", 0, "0"),
            Set(K.Phenology.SowingDate, CropCalendar,
                "Tomorrow, day after day, until sowing when the simulation starts before it; then the sowing date."),
            Set(K.Stress.IsUnlimitedWater, CropCalendar,
                "False while the sowing date is searched; from sowing, the treatment's envirotyping.", false, "false"),
            Set(K.Stress.IsUnlimitedNitrogen, CropCalendar,
                "False while the sowing date is searched; from sowing, the treatment's envirotyping.", false, "false"),
            Set(K.Stress.NitrogenCompensation, CropCalendar,
                "0 while the sowing date is searched; from sowing, the treatment's nitrogen compensation level when its nitrogen is unlimited (a probe's included), 0 otherwise.", 0.0, "0"),
            Set(K.Stress.IsUnlimitedTemperature, CropCalendar,
                "False while the sowing date is searched; from sowing, the treatment's envirotyping.", false, "false"),
            Set(K.Crop.RootGrowthEnabled, CropCalendar,
                "False while the sowing date is searched; true otherwise.", true, "true"),
            Set(K.Crop.Species, CropCalendar,
                "The species sown: the treatment's, by its name in the registry of the species. Put before any Init."),
            Set(K.Crop.IsSown, CropCalendar,
                "False before the sowing date and while the sowing date is searched; true from sowing. The crop's components run under it.",
                false, "false"),
            Set(K.Stages.Calendar, StageCalendar,
                "The stage calendar the simulation chose, its species' when it chose none (registry/calendars.txt). Put before the first step."),
            Set(K.Stages.Dates, StageCalendar,
                "None before the first step; at the end of each step, the calendar's stages the phenology has reached "
                + "(phenology.calendar_stages, phenology.calendar_dates), by their names."),
        };

        /// <summary>
        /// What the simulation reads off the board to decide, written by the components. Besides its own date
        /// (<c>time.current_date</c>), which the clock and the sowing criteria read back.
        /// </summary>
        public static IReadOnlyList<Reading> Reads { get; } = new[]
        {
            new Reading(K.Phenology.MaturityReached, Clock,
                "Maturity ends the simulation when the end rule is « at maturity », or « the earlier » and it comes first."),
            new Reading(K.Weather.MinAirTemperature, Clock, "A step without weather (999 / −999) ends the simulation, said in the journal."),
            new Reading(K.Weather.MaxAirTemperature, Clock, "A step without weather (999 / −999) ends the simulation, said in the journal."),
            new Reading(K.Soil.AvailableWater, CropCalendar, "Soil moisture, for the sowing criteria while the sowing date is searched."),
            new Reading(K.Soil.MaxAvailableWater, CropCalendar, "Soil moisture, for the sowing criteria while the sowing date is searched."),
            new Reading(K.Soil.ExcessWater, CropCalendar, "Workability, for the sowing criteria while the sowing date is searched."),
        };

        /// <summary>The moments of the simulation, in the order they come.</summary>
        public static IReadOnlyList<Phase> Phases { get; } = new[]
        {
            new Phase(Clock, "Starts", "on the sowing date, a number of days before it, or on a date"),
            new Phase(Clock, "Steps", "one step; what is hourly stays inside the components"),
            new Phase(Clock, "Ends", "by the end rule: at maturity, at the harvest date, or the earlier of the two; before it, at the maximum duration from sowing or on the first day without weather, said in the journal"),
            new Phase(CropCalendar, "Sowing", "on the treatment's date, or searched day after day in the site's sowing window"),
            new Phase(CropCalendar, "Until sowing", "no crop: the weather, the soil and the management run, the crop's components wait"),
            new Phase(CropCalendar, "While searching", "no crop either; stresses on, roots held"),
            new Phase(CropCalendar, "From sowing", "the crop's components run, under the treatment's stress conditions; the step count advances"),
            new Phase(StageCalendar, "Names the stages", "in the calendar the simulation chose, or its species'; a stage is reached on the word the phenology publishes for it"),
            new Phase(Weather, "Reads the step", "from the site's weather file, before any component: temperatures, radiation, rain, wind, vapour pressure, hourly when the file is; what the file lacks worked out as published; the treatment's CO2"),
            new Phase(Management, "Fertilises", "on the treatment's dates or stages, the total split as it says, put off by rain if it says so; the step's nitrogen on the board"),
            new Phase(Management, "Irrigates as planned", "on the treatment's dates or stages, with the water each fertilisation comes with, at sowing after dry days: the calendar and the weather decide"),
            new Phase(Management, "Irrigates automatically", "at sowing or after emergence, on the soil's deficit or the transpiration ratio: the soil and the crop decide"),
        };

        /// <summary>Where a treatment sets the simulation: the item, and the field as its form labels it.</summary>
        public static IReadOnlyList<Option> Options { get; } = new[]
        {
            new Option(Clock, "Management", "Start before sowing"),
            new Option(Clock, "Management", "Days between the start and sowing, or start date"),
            new Option(Clock, "Management", "Harvest date"),
            new Option(Clock, "Management", "End rule"),
            new Option(Clock, "Management", "Maximum duration from sowing"),
            new Option(CropCalendar, "Management", "Nominal sowing date"),
            new Option(CropCalendar, "Management", "Estimate the sowing date, and its criteria"),
            new Option(CropCalendar, "Site and weather", "Sowing window"),
            new Option(CropCalendar, "Envirotyping", "Unlimited water, nitrogen, temperature"),
            new Option(Management, "Management", "Fertilisation: by dates, by stages, total and trend, nitrogen nutrition index"),
            new Option(Management, "Management", "Irrigation: by dates, by stages, automatic at sowing and after emergence"),
        };

        private static readonly HashSet<string> SetKeys =
            new(Sets.Select(s => s.Variable.Key), StringComparer.Ordinal);

        /// <summary>Whether the simulation keeps this key on the board — its clock or its crop calendar.</summary>
        public static bool IsSet(string key) => key != null && SetKeys.Contains(key);

        /// <summary>The step-zero values, put before any component's Init — and only where the key is not there yet.</summary>
        public static void PutStepZero(DictionaryKiosk kiosk)
        {
            foreach (var setting in Sets)
                setting.PutStepZero?.Invoke(kiosk);
        }
    }
}
