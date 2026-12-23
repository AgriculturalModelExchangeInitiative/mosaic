using System;
using System.Collections.Generic;

namespace Mosaic.Simulation;

/// <summary>
/// The irrigations the soil or the crop trigger: at sowing on the soil's deficit, after emergence on the deficit or on
/// the transpiration ratio, between a minimum and a maximum. The one step that reads the soil, the roots and the
/// transpiration — a step without them has no automatic irrigation, and needs none for its planned ones
/// (<see cref="ScheduledIrrigation"/>). DSSAT's « automatic » irrigation, PCSE's state events.
/// </summary>
public class AutomaticIrrigation
{
    private const double MmToGramPerM2 = 1000.0;

    public int autoIrrigationAtSowing { get; set; }
    public int useCumulatedPrecipitationAtSowing { get; set; }
    public DateTime sowingDate { get; set; }
    public double soilDepthSowing { get; set; }
    public double soilWaterDeficitThresholdSowing { get; set; }
    public double targetWaterDeficitSowing { get; set; }
    public int autoIrrigationAfterEmergence { get; set; }
    public int useGrowthStageWindow { get; set; }
    public DateTime startIrrigationDate { get; set; }
    public DateTime endIrrigationDate { get; set; }
    public string startIrrigationStage { get; set; }
    public string endIrrigationStage { get; set; }
    public double soilDepthEmergence { get; set; }
    public double soilDepthThresholdEmergence { get; set; }
    public double soilWaterDeficitThresholdEmergence { get; set; }
    public double targetWaterDeficitEmergence { get; set; }
    public int triggerOnTranspirationRatio { get; set; }
    public double transpirationRatioThreshold { get; set; }
    public int irrigateRootingZone { get; set; }
    public double minIrrigation { get; set; }
    public double maxIrrigation { get; set; }
    public double extendedRootZone { get; set; }

    public void Estimate(AutomaticIrrigationState s, AutomaticIrrigationState s1, IrrigationRate r, IrrigationAuxiliary a, IrrigationExogenous ex)
    {
        var automatic = new List<double>();
        double dailyAutoIrrigation = 0;

        void Add(double amount)
        {
            if (amount <= 0) return;
            dailyAutoIrrigation += amount;
            automatic.Add(amount);
        }

        double[] availableWater = s.availableWater, maxAvailableWater = s.maxAvailableWater;

        // at sowing, on the soil's deficit
        if (autoIrrigationAtSowing != 0 && useCumulatedPrecipitationAtSowing == 0 && s.currentDate == sowingDate && s.unlimitedWater == 0)
        {
            int depth = Math.Min(availableWater.Length, (int)(soilDepthSowing / s.layerThickness));
            double threshold = 0, available = 0;
            for (int i = 0; i < depth; i++)
            {
                threshold += maxAvailableWater[i] * soilWaterDeficitThresholdSowing / 100;
                available += availableWater[i];
            }

            double amount = 0;
            if (available < threshold)
                for (int i = 0; i < depth; i++)
                    amount += Math.Max(0, maxAvailableWater[i] * (targetWaterDeficitSowing / 100) - availableWater[i]);

            Add(amount);
        }

        // after emergence, inside the window -- as decided the step before: the original model decides the window on a step
        // (Universe.cs:683-697) and its soil reads that switch at the next step's opening (SoilModelWrapper.InitDayStep)
        bool windowOpenThisStep = autoIrrigationAfterEmergence != 0 && InsideWindow(s.currentDate, s.stageDates);
        if (autoIrrigationAfterEmergence != 0 && s.unlimitedWater == 0 && s1.windowOpen != 0)
        {
            int rootDepth = Math.Min(availableWater.Length, Convert.ToInt32((s.rootLength + extendedRootZone) / s.layerThickness));
            int refillDepth = irrigateRootingZone != 0 ? rootDepth : Math.Min(availableWater.Length, Convert.ToInt32(soilDepthEmergence / s.layerThickness));
            int probeDepth = Math.Min(availableWater.Length, Convert.ToInt32(soilDepthThresholdEmergence / s.layerThickness));

            double threshold = 0, available = 0;
            for (int i = 0; i < probeDepth; i++)
            {
                threshold += maxAvailableWater[i] * soilWaterDeficitThresholdEmergence / 100;
                available += availableWater[i];
            }

            double transpirationRatio = s.actualTranspirationPreviousStep / s.potentialTranspiration;
            bool triggered = triggerOnTranspirationRatio != 0 ? transpirationRatio < transpirationRatioThreshold : available < threshold;

            double amount = 0;
            if (triggered)
                for (int i = 0; i < refillDepth; i++)
                    amount += Math.Max(0, maxAvailableWater[i] * (targetWaterDeficitEmergence / 100) - availableWater[i]);

            if (amount > maxIrrigation * MmToGramPerM2) amount = maxIrrigation * MmToGramPerM2;
            else if (amount < minIrrigation * MmToGramPerM2) amount = 0;

            Add(amount);
        }

        s.automaticIrrigation = automatic;
        s.dailyAutoIrrigation = dailyAutoIrrigation;
        s.windowOpen = windowOpenThisStep ? 1 : 0;
    }

    private bool InsideWindow(DateTime currentDate, Dictionary<string, DateTime> stageDates)
    {
        if (useGrowthStageWindow == 0)
            return currentDate >= startIrrigationDate && currentDate <= endIrrigationDate;

        DateTime? start = Stages.DateOf(stageDates, startIrrigationStage);
        DateTime? end = Stages.DateOf(stageDates, endIrrigationStage);
        return start.HasValue && currentDate >= start.Value && !end.HasValue;
    }
}

/// <summary>What <see cref="AutomaticIrrigation"/> reads and keeps.</summary>
public class AutomaticIrrigationState
{
    public AutomaticIrrigationState() { }

    public AutomaticIrrigationState(AutomaticIrrigationState toCopy, bool copyAll)
    {
        if (!copyAll) return;
        currentDate = toCopy.currentDate;
        unlimitedWater = toCopy.unlimitedWater;
        stageDates = toCopy.stageDates == null ? null : new Dictionary<string, DateTime>(toCopy.stageDates);
        layerThickness = toCopy.layerThickness;
        availableWater = toCopy.availableWater == null ? null : (double[])toCopy.availableWater.Clone();
        maxAvailableWater = toCopy.maxAvailableWater == null ? null : (double[])toCopy.maxAvailableWater.Clone();
        potentialTranspiration = toCopy.potentialTranspiration;
        actualTranspirationPreviousStep = toCopy.actualTranspirationPreviousStep;
        rootLength = toCopy.rootLength;
        automaticIrrigation = toCopy.automaticIrrigation == null ? null : new List<double>(toCopy.automaticIrrigation);
        dailyAutoIrrigation = toCopy.dailyAutoIrrigation;
        windowOpen = toCopy.windowOpen;
    }

    public DateTime currentDate { get; set; }
    public int unlimitedWater { get; set; }
    public Dictionary<string, DateTime> stageDates { get; set; } = new Dictionary<string, DateTime>();
    public double layerThickness { get; set; }
    public double[] availableWater { get; set; }
    public double[] maxAvailableWater { get; set; }
    public double potentialTranspiration { get; set; }
    public double actualTranspirationPreviousStep { get; set; }
    public double rootLength { get; set; }

    /// <summary>The step's triggered irrigations, one entry each, in order (g/m²).</summary>
    public List<double> automaticIrrigation { get; set; } = new List<double>();
    /// <summary>The step's triggered irrigation in all (g/m²).</summary>
    public double dailyAutoIrrigation { get; set; }
    /// <summary>1 when the step was inside the irrigation window after emergence: the next step irrigates on it.</summary>
    public int windowOpen { get; set; }
}
