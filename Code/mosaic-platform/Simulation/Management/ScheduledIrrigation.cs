using System;
using System.Collections.Generic;
using System.Linq;

namespace Mosaic.Simulation;

/// <summary>
/// The irrigations the treatment plans: by date, by growth stage, the water a nitrogen application comes with, and the
/// one at sowing when the steps just past were dry. Decided on the calendar, the stages and the weather — never on the
/// soil: that is <see cref="AutomaticIrrigation"/>'s. DSSAT's « reported » irrigation, PCSE's timed events.
///
/// <para><b>The rain counts, it is not brought.</b> The soil takes the rain from the weather; here it only counts toward
/// the water a nitrogen application must come with (so much in all, rain included).</para>
/// </summary>
public class ScheduledIrrigation
{
    public List<DateTime> dateApplicationDates { get; set; }
    public List<double> dateApplicationWater { get; set; }
    public List<string> stageApplicationStages { get; set; }
    public List<double> stageApplicationWater { get; set; }
    /// <summary>1: the automatic irrigation after emergence replaces the dated and staged ones (the legacy's rule).</summary>
    public int autoIrrigationAfterEmergence { get; set; }
    public int autoIrrigationAtSowing { get; set; }
    public double waterAppliedWithNitrogen { get; set; }
    public DateTime sowingDate { get; set; }
    public int useCumulatedPrecipitationAtSowing { get; set; }
    public int numberCheckDays { get; set; }
    public double cumulativePrecipitationThreshold { get; set; }
    public double amountIrrigationSowing { get; set; }
    /// <summary>The site's weather file: the rain of the steps just past, which the irrigation at sowing checks.</summary>
    public Weather weatherFile { get; set; }

    public void Init(ScheduledIrrigationState s, ScheduledIrrigationState s1, IrrigationRate r, IrrigationAuxiliary a, IrrigationExogenous ex)
    {
        s.stageApplied = Enumerable.Repeat(0, stageApplicationStages?.Count ?? 0).ToList();
    }

    public void Estimate(ScheduledIrrigationState s, ScheduledIrrigationState s1, IrrigationRate r, IrrigationAuxiliary a, IrrigationExogenous ex)
    {
        var stageApplied = new List<int>(s.stageApplied);
        var scheduled = new List<double>();
        double rainAndScheduled = 0, trueDailyIrrigation = 0, cumulativeTrueIrrigation = s.cumulativeTrueIrrigation;

        void Add(double amount)
        {
            // an assignment, as the original model writes it (SoilModelWrapper.Irrigate: truedailyIrr = waterAdd), made by
            // every planned irrigation, even of no water: a staged one of 0 mm after a dated one leaves 0 for the step
            trueDailyIrrigation = amount;
            if (amount <= 0) return;
            rainAndScheduled += amount;
            scheduled.Add(amount);
            cumulativeTrueIrrigation += amount;
        }

        if (!(s.rainfall <= 0)) rainAndScheduled += s.rainfall;

        if (autoIrrigationAfterEmergence == 0)
        {
            for (int k = 0; k < dateApplicationDates.Count; k++)
                if (dateApplicationDates[k].Date == s.currentDate.Date)
                    Add(dateApplicationWater[k]);

            for (int gs = 0; gs < stageApplicationStages.Count; gs++)
            {
                if (stageApplied[gs] != 0) continue;
                DateTime? reachedOn = Stages.DateOf(s.stageDates, stageApplicationStages[gs]);
                if (!reachedOn.HasValue || reachedOn.Value.AddDays(1) != s.currentDate) continue;
                Add(stageApplicationWater[gs]);
                stageApplied[gs] = 1;
            }

            if (s.dailyFertilisation > 0 && rainAndScheduled < waterAppliedWithNitrogen)
                Add(waterAppliedWithNitrogen - rainAndScheduled);
        }

        // at sowing, on the rain of the steps just past
        if (autoIrrigationAtSowing != 0 && useCumulatedPrecipitationAtSowing != 0
            && s.currentDate == sowingDate.AddDays(numberCheckDays)
            && FileRain.Over(weatherFile, s.currentDate, numberCheckDays, backward: true) < cumulativePrecipitationThreshold)
            Add(amountIrrigationSowing);

        s.scheduledIrrigation = scheduled;
        s.trueDailyIrrigation = trueDailyIrrigation;
        s.cumulativeTrueIrrigation = cumulativeTrueIrrigation;
        s.stageApplied = stageApplied;
    }
}

/// <summary>What <see cref="ScheduledIrrigation"/> reads and keeps.</summary>
public class ScheduledIrrigationState
{
    public ScheduledIrrigationState() { }

    public ScheduledIrrigationState(ScheduledIrrigationState toCopy, bool copyAll)
    {
        if (!copyAll) return;
        currentDate = toCopy.currentDate;
        rainfall = toCopy.rainfall;
        stageDates = toCopy.stageDates == null ? null : new Dictionary<string, DateTime>(toCopy.stageDates);
        dailyFertilisation = toCopy.dailyFertilisation;
        scheduledIrrigation = toCopy.scheduledIrrigation == null ? null : new List<double>(toCopy.scheduledIrrigation);
        trueDailyIrrigation = toCopy.trueDailyIrrigation;
        cumulativeTrueIrrigation = toCopy.cumulativeTrueIrrigation;
        stageApplied = toCopy.stageApplied == null ? null : new List<int>(toCopy.stageApplied);
    }

    public DateTime currentDate { get; set; }
    public double rainfall { get; set; }
    public Dictionary<string, DateTime> stageDates { get; set; } = new Dictionary<string, DateTime>();
    public double dailyFertilisation { get; set; }

    /// <summary>The step's planned irrigations, one entry each, in order (g/m²).</summary>
    public List<double> scheduledIrrigation { get; set; } = new List<double>();
    /// <summary>The last planned irrigation of the step (g/m²).</summary>
    public double trueDailyIrrigation { get; set; }
    /// <summary>The planned irrigations since the start (g/m²).</summary>
    public double cumulativeTrueIrrigation { get; set; }
    /// <summary>1 for each staged irrigation already made.</summary>
    public List<int> stageApplied { get; set; } = new List<int>();
}

/// <summary>The date a stage was reached, by its code: a date per code, 0001-01-01 when not reached.</summary>
internal static class Stages
{
    /// <summary>The date the stage of that name was reached, off the simulation's stage calendar (stages.dates); null when not.</summary>
    public static DateTime? DateOf(Dictionary<string, DateTime> stageDates, string stage) =>
        stageDates != null && !string.IsNullOrEmpty(stage) && stageDates.TryGetValue(stage, out var date) ? date : null;
}
