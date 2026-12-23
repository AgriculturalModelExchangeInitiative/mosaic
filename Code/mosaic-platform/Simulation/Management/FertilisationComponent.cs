using System;
using System.Collections.Generic;

namespace Mosaic.Simulation
{
    /// <summary>
    /// Nitrogen fertilisation.
    /// </summary>
    public class FertilisationComponent
    {

        /// <summary>
        /// Constructor of the FertilisationComponent component")
        /// </summary>
        public FertilisationComponent() { }


        //Declaration of the associated strategies
        ApplyNitrogen _ApplyNitrogen = new ApplyNitrogen();

        public List<DateTime> dateApplicationDates
        {
            get { return _ApplyNitrogen.dateApplicationDates; }
            set { _ApplyNitrogen.dateApplicationDates = value; }
        }

        public List<double> dateApplicationNitrogen
        {
            get { return _ApplyNitrogen.dateApplicationNitrogen; }
            set { _ApplyNitrogen.dateApplicationNitrogen = value; }
        }

        public List<double> dateApplicationAmmonium
        {
            get { return _ApplyNitrogen.dateApplicationAmmonium; }
            set { _ApplyNitrogen.dateApplicationAmmonium = value; }
        }

        public List<string> stageApplicationStages
        {
            get { return _ApplyNitrogen.stageApplicationStages; }
            set { _ApplyNitrogen.stageApplicationStages = value; }
        }

        public List<double> stageApplicationNitrogen
        {
            get { return _ApplyNitrogen.stageApplicationNitrogen; }
            set { _ApplyNitrogen.stageApplicationNitrogen = value; }
        }

        public List<double> stageApplicationAmmonium
        {
            get { return _ApplyNitrogen.stageApplicationAmmonium; }
            set { _ApplyNitrogen.stageApplicationAmmonium = value; }
        }

        public int isTotalNitrogen
        {
            get { return _ApplyNitrogen.isTotalNitrogen; }
            set { _ApplyNitrogen.isTotalNitrogen = value; }
        }

        public double totalNApplication
        {
            get { return _ApplyNitrogen.totalNApplication; }
            set { _ApplyNitrogen.totalNApplication = value; }
        }

        public int isNTrendApplied
        {
            get { return _ApplyNitrogen.isNTrendApplied; }
            set { _ApplyNitrogen.isNTrendApplied = value; }
        }

        public int sowingYear
        {
            get { return _ApplyNitrogen.sowingYear; }
            set { _ApplyNitrogen.sowingYear = value; }
        }

        public int nTrendBaseYear
        {
            get { return _ApplyNitrogen.nTrendBaseYear; }
            set { _ApplyNitrogen.nTrendBaseYear = value; }
        }

        public int nTrendSlope
        {
            get { return _ApplyNitrogen.nTrendSlope; }
            set { _ApplyNitrogen.nTrendSlope = value; }
        }

        public int isNNIUsed
        {
            get { return _ApplyNitrogen.isNNIUsed; }
            set { _ApplyNitrogen.isNNIUsed = value; }
        }

        public double nniThreshold
        {
            get { return _ApplyNitrogen.nniThreshold; }
            set { _ApplyNitrogen.nniThreshold = value; }
        }

        public double nniMultiplier
        {
            get { return _ApplyNitrogen.nniMultiplier; }
            set { _ApplyNitrogen.nniMultiplier = value; }
        }

        public int isPrecipitationCheckUsed
        {
            get { return _ApplyNitrogen.isPrecipitationCheckUsed; }
            set { _ApplyNitrogen.isPrecipitationCheckUsed = value; }
        }

        public double cumulativePrecipitationThreshold
        {
            get { return _ApplyNitrogen.cumulativePrecipitationThreshold; }
            set { _ApplyNitrogen.cumulativePrecipitationThreshold = value; }
        }

        public double maxPostponeDays
        {
            get { return _ApplyNitrogen.maxPostponeDays; }
            set { _ApplyNitrogen.maxPostponeDays = value; }
        }

        /// <summary>The site's weather file: the rain of the steps to come, which a postponed dose waits on.</summary>
        public Weather weatherFile { get; set; }

        /// <summary>The days of rain to come the check sums (management's CheckDaysPcpN).</summary>
        public int comingRainDays { get; set; }

        public void Estimate(FertilisationState s, FertilisationState s1, FertilisationRate r, FertilisationAuxiliary a, FertilisationExogenous ex)
        {
            // the rain the file forecasts — read from the file, as a farmer reads the forecast, not from the step's weather
            s.forecastRain = isPrecipitationCheckUsed != 0 ? FileRain.Over(weatherFile, s.currentDate, comingRainDays, backward: false) : 0;
            _ApplyNitrogen.CalculateModel(s, s1, r, a, ex);
        }

        public void Init(FertilisationState s, FertilisationState s1, FertilisationRate r, FertilisationAuxiliary a, FertilisationExogenous ex)
        {
            _ApplyNitrogen.Init(s, s1, r, a, ex);
        }

        public FertilisationComponent(FertilisationComponent toCopy): this() // copy constructor
        {
            dateApplicationDates = toCopy.dateApplicationDates;
            dateApplicationNitrogen = toCopy.dateApplicationNitrogen;
            dateApplicationAmmonium = toCopy.dateApplicationAmmonium;
            stageApplicationStages = toCopy.stageApplicationStages;
            stageApplicationNitrogen = toCopy.stageApplicationNitrogen;
            stageApplicationAmmonium = toCopy.stageApplicationAmmonium;
            isTotalNitrogen = toCopy.isTotalNitrogen;
            totalNApplication = toCopy.totalNApplication;
            isNTrendApplied = toCopy.isNTrendApplied;
            sowingYear = toCopy.sowingYear;
            nTrendBaseYear = toCopy.nTrendBaseYear;
            nTrendSlope = toCopy.nTrendSlope;
            isNNIUsed = toCopy.isNNIUsed;
            nniThreshold = toCopy.nniThreshold;
            nniMultiplier = toCopy.nniMultiplier;
            isPrecipitationCheckUsed = toCopy.isPrecipitationCheckUsed;
            cumulativePrecipitationThreshold = toCopy.cumulativePrecipitationThreshold;
            maxPostponeDays = toCopy.maxPostponeDays;
            weatherFile = toCopy.weatherFile;
            comingRainDays = toCopy.comingRainDays;
        }
    }
}
