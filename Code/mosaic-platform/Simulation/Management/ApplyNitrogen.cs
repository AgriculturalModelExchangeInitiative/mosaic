using System;
using System.Collections.Generic;
using System.Linq;
namespace Mosaic.Simulation;

public class ApplyNitrogen
{
    /// <summary>
    /// Constructor of the ApplyNitrogen component")
    /// </summary>
    public ApplyNitrogen() { }

    private List<DateTime> _dateApplicationDates;
    public List<DateTime> dateApplicationDates
    {
        get { return this._dateApplicationDates; }
        set { this._dateApplicationDates = value; }
    }

    private List<double> _dateApplicationNitrogen;
    public List<double> dateApplicationNitrogen
    {
        get { return this._dateApplicationNitrogen; }
        set { this._dateApplicationNitrogen = value; }
    }

    private List<double> _dateApplicationAmmonium;
    public List<double> dateApplicationAmmonium
    {
        get { return this._dateApplicationAmmonium; }
        set { this._dateApplicationAmmonium = value; }
    }

    private List<string> _stageApplicationStages;
    public List<string> stageApplicationStages
    {
        get { return this._stageApplicationStages; }
        set { this._stageApplicationStages = value; }
    }

    private List<double> _stageApplicationNitrogen;
    public List<double> stageApplicationNitrogen
    {
        get { return this._stageApplicationNitrogen; }
        set { this._stageApplicationNitrogen = value; }
    }

    private List<double> _stageApplicationAmmonium;
    public List<double> stageApplicationAmmonium
    {
        get { return this._stageApplicationAmmonium; }
        set { this._stageApplicationAmmonium = value; }
    }

    private int _isTotalNitrogen;
    public int isTotalNitrogen
    {
        get { return this._isTotalNitrogen; }
        set { this._isTotalNitrogen = value; }
    }

    private double _totalNApplication;
    public double totalNApplication
    {
        get { return this._totalNApplication; }
        set { this._totalNApplication = value; }
    }

    private int _isNTrendApplied;
    public int isNTrendApplied
    {
        get { return this._isNTrendApplied; }
        set { this._isNTrendApplied = value; }
    }

    private int _sowingYear;
    public int sowingYear
    {
        get { return this._sowingYear; }
        set { this._sowingYear = value; }
    }

    private int _nTrendBaseYear;
    public int nTrendBaseYear
    {
        get { return this._nTrendBaseYear; }
        set { this._nTrendBaseYear = value; }
    }

    private int _nTrendSlope;
    public int nTrendSlope
    {
        get { return this._nTrendSlope; }
        set { this._nTrendSlope = value; }
    }

    private int _isNNIUsed;
    public int isNNIUsed
    {
        get { return this._isNNIUsed; }
        set { this._isNNIUsed = value; }
    }

    private double _nniThreshold;
    public double nniThreshold
    {
        get { return this._nniThreshold; }
        set { this._nniThreshold = value; }
    }

    private double _nniMultiplier;
    public double nniMultiplier
    {
        get { return this._nniMultiplier; }
        set { this._nniMultiplier = value; }
    }

    private int _isPrecipitationCheckUsed;
    public int isPrecipitationCheckUsed
    {
        get { return this._isPrecipitationCheckUsed; }
        set { this._isPrecipitationCheckUsed = value; }
    }

    private double _cumulativePrecipitationThreshold;
    public double cumulativePrecipitationThreshold
    {
        get { return this._cumulativePrecipitationThreshold; }
        set { this._cumulativePrecipitationThreshold = value; }
    }

    private double _maxPostponeDays;
    public double maxPostponeDays
    {
        get { return this._maxPostponeDays; }
        set { this._maxPostponeDays = value; }
    }

    public void Init(FertilisationState s, FertilisationState s1, FertilisationRate r, FertilisationAuxiliary a, FertilisationExogenous ex)
    {
        s.stageApplied = Enumerable.Repeat(0, stageApplicationStages?.Count ?? 0).ToList();
    }

    public void  CalculateModel(FertilisationState s, FertilisationState s1, FertilisationRate r, FertilisationAuxiliary a, FertilisationExogenous ex)
    {
        //- Name: ApplyNitrogen -Version: 001, -Time step: 1
        //- Description:
        //            * Title: ApplyNitrogen model
        //            * Institution: INRAE
        //            * ExtendedDescription: The applications the management schedules, by date and by growth stage (the day after the stage is reached, postponed while not enough rain is forecast, all the stages still owed applied at once), scaled by the nitrogen trend and, when the NNI rule is used, replaced by what the crop's nitrogen status asks for.
        //            * ShortDescription: Nitrogen fertilisation
        //- inputs:
        //            * name: currentDate
        //                          ** description : This step
        //                          ** inputtype : variable
        //                          ** variablecategory : state
        //                          ** datatype : DATE
        //                          ** unit : 
        //            * name: unlimited
        //                          ** description : 1 when nitrogen is unlimited
        //                          ** inputtype : variable
        //                          ** variablecategory : state
        //                          ** datatype : INT
        //                          ** unit : 
        //            * name: stageDates
        //                          ** description : The date each growth stage was reached
        //                          ** inputtype : variable
        //                          ** variablecategory : state
        //                          ** datatype : STAGEDATES
        //                          ** unit : 
        //            * name: nni
        //                          ** description : The previous step's nitrogen nutrition index
        //                          ** inputtype : variable
        //                          ** variablecategory : state
        //                          ** datatype : DOUBLE
        //                          ** unit : 
        //            * name: greenNitrogen
        //                          ** description : The previous step's green nitrogen
        //                          ** inputtype : variable
        //                          ** variablecategory : state
        //                          ** datatype : DOUBLE
        //                          ** unit : g/m2
        //            * name: greenDryMatter
        //                          ** description : The previous step's green dry matter
        //                          ** inputtype : variable
        //                          ** variablecategory : state
        //                          ** datatype : DOUBLE
        //                          ** unit : g/m2
        //            * name: criticalNitrogen
        //                          ** description : The previous step's critical concentration
        //                          ** inputtype : variable
        //                          ** variablecategory : state
        //                          ** datatype : DOUBLE
        //                          ** unit : %
        //            * name: forecastRain
        //                          ** description : Rain over the steps to come
        //                          ** inputtype : variable
        //                          ** variablecategory : state
        //                          ** datatype : DOUBLE
        //                          ** unit : mm
        //            * name: dateApplicationDates
        //                          ** description : Dates of the dated applications
        //                          ** inputtype : parameter
        //                          ** parametercategory : constant
        //                          ** datatype : DATELIST
        //                          ** unit : 
        //            * name: dateApplicationNitrogen
        //                          ** description : Nitrogen of the dated applications
        //                          ** inputtype : parameter
        //                          ** parametercategory : constant
        //                          ** datatype : DOUBLELIST
        //                          ** unit : g/m2
        //            * name: dateApplicationAmmonium
        //                          ** description : Ammonium fraction of the dated applications
        //                          ** inputtype : parameter
        //                          ** parametercategory : constant
        //                          ** datatype : DOUBLELIST
        //                          ** unit : 
        //            * name: stageApplicationStages
        //                          ** description : Growth stages of the staged applications
        //                          ** inputtype : parameter
        //                          ** parametercategory : constant
        //                          ** datatype : INTLIST
        //                          ** unit : 
        //            * name: stageApplicationNitrogen
        //                          ** description : Nitrogen of the staged applications
        //                          ** inputtype : parameter
        //                          ** parametercategory : constant
        //                          ** datatype : DOUBLELIST
        //                          ** unit : g/m2
        //            * name: stageApplicationAmmonium
        //                          ** description : Ammonium fraction of the staged applications
        //                          ** inputtype : parameter
        //                          ** parametercategory : constant
        //                          ** datatype : DOUBLELIST
        //                          ** unit : 
        //            * name: isTotalNitrogen
        //                          ** description : 1: applications are shares of a total
        //                          ** inputtype : parameter
        //                          ** parametercategory : constant
        //                          ** datatype : INT
        //                          ** unit : 
        //            * name: totalNApplication
        //                          ** description : Total nitrogen
        //                          ** inputtype : parameter
        //                          ** parametercategory : constant
        //                          ** datatype : DOUBLE
        //                          ** unit : g/m2
        //            * name: isNTrendApplied
        //                          ** description : 1: a nitrogen trend is applied
        //                          ** inputtype : parameter
        //                          ** parametercategory : constant
        //                          ** datatype : INT
        //                          ** unit : 
        //            * name: sowingYear
        //                          ** description : Sowing year
        //                          ** inputtype : parameter
        //                          ** parametercategory : constant
        //                          ** datatype : INT
        //                          ** unit : 
        //            * name: nTrendBaseYear
        //                          ** description : Base year of the trend
        //                          ** inputtype : parameter
        //                          ** parametercategory : constant
        //                          ** datatype : INT
        //                          ** unit : 
        //            * name: nTrendSlope
        //                          ** description : Slope of the trend
        //                          ** inputtype : parameter
        //                          ** parametercategory : constant
        //                          ** datatype : INT
        //                          ** unit : %/year
        //            * name: isNNIUsed
        //                          ** description : 1: the NNI rule sizes the applications
        //                          ** inputtype : parameter
        //                          ** parametercategory : constant
        //                          ** datatype : INT
        //                          ** unit : 
        //            * name: nniThreshold
        //                          ** description : NNI threshold
        //                          ** inputtype : parameter
        //                          ** parametercategory : constant
        //                          ** datatype : DOUBLE
        //                          ** unit : 
        //            * name: nniMultiplier
        //                          ** description : NNI multiplier
        //                          ** inputtype : parameter
        //                          ** parametercategory : constant
        //                          ** datatype : DOUBLE
        //                          ** unit : 
        //            * name: isPrecipitationCheckUsed
        //                          ** description : 1: applications wait for rain
        //                          ** inputtype : parameter
        //                          ** parametercategory : constant
        //                          ** datatype : INT
        //                          ** unit : 
        //            * name: cumulativePrecipitationThreshold
        //                          ** description : Rain to wait for
        //                          ** inputtype : parameter
        //                          ** parametercategory : constant
        //                          ** datatype : DOUBLE
        //                          ** unit : mm
        //            * name: maxPostponeDays
        //                          ** description : Longest wait
        //                          ** inputtype : parameter
        //                          ** parametercategory : constant
        //                          ** datatype : DOUBLE
        //                          ** unit : d
        //- outputs:
        //            * name: appliedThisStep
        //                          ** description : Nitrogen applied this step
        //                          ** variablecategory : state
        //                          ** datatype : DOUBLE
        //                          ** unit : g/m2
        //            * name: ammoniumFraction
        //                          ** description : Ammonium fraction of the last application
        //                          ** variablecategory : state
        //                          ** datatype : DOUBLE
        //                          ** unit : 
        //            * name: cumulativeNitrogen
        //                          ** description : Nitrogen applied since the start
        //                          ** variablecategory : state
        //                          ** datatype : DOUBLE
        //                          ** unit : g/m2
        //            * name: stageApplied
        //                          ** description : 1 for each staged application already made
        //                          ** variablecategory : state
        //                          ** datatype : INTLIST
        //                          ** unit : 
        DateTime currentDate = s.currentDate;
        int unlimited = s.unlimited;
        Dictionary<string, DateTime> stageDates = s.stageDates;
        double nni = s.nni;
        double greenNitrogen = s.greenNitrogen;
        double greenDryMatter = s.greenDryMatter;
        double criticalNitrogen = s.criticalNitrogen;
        double forecastRain = s.forecastRain;
        double appliedThisStep;
        double ammoniumFraction;
        double cumulativeNitrogen;
        List<int> stageApplied;

        stageApplied = new List<int>(s.stageApplied);
        appliedThisStep = 0;
        ammoniumFraction = s.ammoniumFraction;
        cumulativeNitrogen = s.cumulativeNitrogen;

        // the trend in whole numbers, as the legacy wrote it
        double trend = isNTrendApplied != 0 ? 1 + (sowingYear - nTrendBaseYear) * nTrendSlope / 100 : 1.0;

        if (unlimited == 0)
        {
            for (int k = 0; k < dateApplicationDates.Count; k++)
            {
                if (dateApplicationDates[k].Date != currentDate.Date) continue;
                Apply(dateApplicationNitrogen[k], dateApplicationAmmonium[k], trend, false, ref appliedThisStep, ref ammoniumFraction,
                      nni, greenNitrogen, greenDryMatter, criticalNitrogen);
            }

            for (int gs = 0; gs < stageApplicationStages.Count; gs++)
            {
                if (stageApplied[gs] != 0) continue;

                DateTime? reachedOn = StageDate(stageDates, stageApplicationStages[gs]);
                if (!reachedOn.HasValue || reachedOn.Value.AddDays(1) != currentDate) continue;

                if (isPrecipitationCheckUsed != 0)
                {
                    bool enoughRainComing = forecastRain >= cumulativePrecipitationThreshold;
                    bool waitedLongEnough = reachedOn.Value.AddDays(maxPostponeDays) <= currentDate;
                    if (!enoughRainComing && !waitedLongEnough) continue;
                }

                for (int d = 0; d <= gs; d++)
                {
                    if (stageApplied[d] != 0) continue;
                    Apply(stageApplicationNitrogen[d], stageApplicationAmmonium[d], trend, true, ref appliedThisStep, ref ammoniumFraction,
                          nni, greenNitrogen, greenDryMatter, criticalNitrogen);
                    stageApplied[d] = 1;
                }
            }
        }

        cumulativeNitrogen += appliedThisStep;

        s.appliedThisStep= appliedThisStep;
        s.ammoniumFraction= ammoniumFraction;
        s.cumulativeNitrogen= cumulativeNitrogen;
        s.stageApplied= stageApplied;
    }


    // atStage: a dose at a stage. the original model ADDS the NNI rule's answer to a stage dose (Universe.cs:1181, +=) where it
    // REPLACES a dated dose with it (Universe.cs:1085, =): with the rule on, a stage dose is the scheduled one plus the answer
    private void Apply(double scheduled, double ammonium, double trend, bool atStage, ref double appliedThisStep,
        ref double ammoniumFraction, double nni, double greenNitrogen, double greenDryMatter, double criticalNitrogen)
    {
        double nitrogen = isTotalNitrogen != 0 ? trend * scheduled * totalNApplication / 100 : trend * scheduled;
        if (isNNIUsed != 0)
        {
            double answer = RequiredFromNNI(nitrogen, appliedThisStep, nni, greenNitrogen, greenDryMatter, criticalNitrogen);
            nitrogen = atStage ? nitrogen + answer : answer;
        }

        appliedThisStep += nitrogen;
        ammoniumFraction = ammonium;
    }

    private double RequiredFromNNI(double scheduledAmount, double appliedThisStep, double nni, double greenNitrogen,
        double greenDryMatter, double criticalNitrogen)
    {
        if (nni >= nniThreshold) return 0;
        if (scheduledAmount > 0) return scheduledAmount;

        double actualConcentration = 100.0 * greenNitrogen / greenDryMatter;
        double need = actualConcentration < criticalNitrogen
            ? (criticalNitrogen - actualConcentration) * greenDryMatter / 100
            : 0;
        return Math.Max(0, nniMultiplier * need - appliedThisStep);
    }

    // the date the stage of that name was reached (stages.dates); null when it was not
    private static DateTime? StageDate(Dictionary<string, DateTime> stageDates, string stage) => Stages.DateOf(stageDates, stage);
}
