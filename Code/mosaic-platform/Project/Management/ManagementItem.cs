using System;
using System.ComponentModel;
using System.Linq;
using System.Xml.Serialization;
using Mosaic.Orchestration;
using Mosaic.Registry;
using Mosaic.Simulation;
using System.Collections.Generic;

namespace Mosaic.Project
{
	public enum FertilizerName
    {
        Ammonium_Nitrate,
        Urea_Ammonium_Nitrate,
        Urea,
        Anhydrous_Ammonia,
        Ammonium_Sulfate,
        Ammonium_Phosphate,
        Calcium_Nitrate
    }

    /// <summary>
    /// A management's stages: written in its stage calendar (<see cref="ManagementItem.StageCalendar"/>, its species' when
    /// it names none), read by the simulation in the simulation's (<see cref="StageCalendarRegistry.RunCalendar"/>).
    /// </summary>
    internal static class ManagementStages
    {
        private static StageCalendarRegistry Registry()
        {
            try { return StageCalendarRegistry.Model; }
            catch (Exception) { return null; }
        }

        /// <summary>The calendar a management's stages are written in; null without a registry.</summary>
        public static StageCalendarRegistry.Calendar Of(ManagementItem management)
        {
            try { return Registry()?.For(management?.StageCalendar, management?.Species); }
            catch (Exception) { return null; }
        }

        /// <summary>
        /// A stage the management names, said in the simulation's calendar; empty when that calendar has none. By the model's
        /// phenology word when its bridges bind both calendars, else by the moment.
        /// </summary>
        public static string InSimulation(ManagementItem management, string name)
        {
            PhenologyBridge phenology;
            try { phenology = DeclaredStep.Running?.Phenology ?? DeclaredStep.ForLoadedProject()?.Phenology ?? PhenologyBridge.None; }
            catch (Exception) { phenology = PhenologyBridge.None; }
            var simulation = Registry()?.For(StageCalendarRegistry.RunCalendar, management?.Species);
            return StageCalendarRegistry.Translate(phenology.Bind(Of(management), management?.Species),
                                                   phenology.Bind(simulation, management?.Species), name) ?? "";
        }

        /// <summary>The stage's place in the management's calendar, −1 when it has none: the applications' order.</summary>
        public static int Index(ManagementItem management, string name) => Of(management)?.IndexOf(name) ?? -1;

        /// <summary>The stage's word in the output files and the warnings; its name when the calendar has none.</summary>
        public static string Word(ManagementItem management, string name) => Of(management)?.Named(name)?.Report ?? name;

        /// <summary>A new application's stage: the first of the calendar of a project that does not say its species.</summary>
        public static string FirstStage() =>
            Default(c => Registry()?.Of(c.Calendar)?.Stages.FirstOrDefault()?.Name);

        /// <summary>A new management's value, off the species of a project that does not say its own; empty without a registry.</summary>
        public static string Default(Func<SpeciesRegistry.Crop, string> of)
        {
            try
            {
                var first = SpeciesRegistry.Model.First;
                return first == null ? "" : of(first) ?? "";
            }
            catch (Exception) { return ""; }
        }
    }

    public class Mature_Crops : Attribute { }

    public class Catch_Crops : Attribute { }

    public class Manure : Attribute { }

    public enum Residues
    {
        [Mature_Crops] Cereal_Straw,
        [Mature_Crops] Sugarbeet,
        [Mature_Crops] Grain_maize,
        [Mature_Crops] Soybean,
        [Mature_Crops] Proteaginous_pea,
        [Mature_Crops] Rapeseed,
        [Catch_Crops] Wheat__Rye,
        [Catch_Crops] Mustard,
        [Catch_Crops] Phacelia,
        [Catch_Crops] Radish__Oil_seed,
        [Catch_Crops] Ryegrass,
        [Manure] Bovine_manure,
        [Manure] Ovine_manure
    }

    public enum AOMName
    {
        Mature_Crops,
        Catch_Crops,
        Manure
    }

    public enum PCName
    {
        Rapeseed,
        Grain_legume,
        Other
    }

    ///<summary>
    ///Management application of water and nitrogen.
    ///</summary>
    [Serializable]
    public abstract class Application<TKeyApp> : Child<TKeyApp>
        where TKeyApp : IComparable
    {

        private double nitrogen;
        private double water;
        private FertilizerName fertilizerName;
        private double ammoniumFraction;

        public double Nitrogen 
        {
            get { return nitrogen; }
            set 
            { 
                this.SetStruct(ref nitrogen, ref value, "Nitrogen");
                this.Assert(nitrogen, d => d >= 0, "Ni fertilisation", ">=0", null);
            }
        }

        public FertilizerName FertilizerName
        {
            get { return fertilizerName; }
            set
            {
                this.SetStruct(ref fertilizerName, ref value, "FertilizerName");
            }
        }

        public double AmmoniumFraction
        {
            get { return ammoniumFraction = fertilizerList[fertilizerName.ToString()]; }
            set { ammoniumFraction = value; }

        }

        [XmlIgnore]
        public Dictionary<string, double> fertilizerList = new Dictionary<string, double>()
            //Key=fertilizer type ; Value=ammoniumFraction
              {
                {"Ammonium_Nitrate", 0.5},
                {"Urea_Ammonium_Nitrate", 0.75},
                {"Urea", 1},
                {"Anhydrous_Ammonia", 1},
                {"Ammonium_Sulfate", 1},
                {"Ammonium_Phosphate", 1},
                {"Calcium_Nitrate", 0}
               };

        public double Water 
        {
            get { return water; }
            set 
            {
                if (this.SetStruct(ref water, ref value, "Water"))
                {
                    NotifyPropertyChanged("WaterMM");
                    this.Assert(water, d => d >= 0, "Irrigation", ">=0", null);
                }
            }
        }

        public double WaterMM
        {
            get { return Water / Run.MMwaterToGwater; }
            set { Water = value * Run.MMwaterToGwater; }
        }

        protected Application()
        {
            Nitrogen = 0;
            Water = 0;
            FertilizerName = FertilizerName.Ammonium_Nitrate;
        }

        protected Application(double water, double nitrogen, FertilizerName fertilizerName)
        {
            Nitrogen = nitrogen;
            Water = water;
            FertilizerName = fertilizerName;
            }

        public ManagementItem ManagementItemParent
        {
            get { return Parent as ManagementItem; }
        }

        public override void CheckWarnings()
        {
            Nitrogen = Nitrogen;
            Water = Water;
            FertilizerName = FertilizerName;
				
        }

        public override string WarningFileID
        {
            get
            {
                return (ManagementItemParent != null && ManagementItemParent.ProjectDataFileParent != null) ? ManagementItemParent.ProjectDataFileParent.ID : "?";
            }
        }

        public override bool NotifyPropertyChanged(string propertyName)
        {
            if (propertyName != "IsModified" && propertyName != "IsModifiedStr" && ManagementItemParent != null && ManagementItemParent.ProjectDataFileParent != null)
            {
                ManagementItemParent.ProjectDataFileParent.IsModified = true;
            }
            return base.NotifyPropertyChanged(propertyName);
        }
    }

    [Serializable]
    public class DateApplication : Application<DateTime>
    {
        private DateTime date;

        public DateTime Date 
        {
            get { return date; }
            set 
            {
                this.SetStruct(ref date, ref value, "Date");
                this.Assert(date, delegate(DateTime d)
                {
                    if (ManagementItemParent != null)
                    {
                        return ManagementItemParent.SowingDate.CompareTo(d) <= 0;
                    }
                    return true;
                }, "Date", ">= Sowing date", null);
            }
        }

        public DateApplication()
        {
            Date = DateTime.Today;
        }

        public DateApplication(DateTime date, double water, double nitrogen, FertilizerName fertilizerName)
            : base(water, nitrogen, fertilizerName)
        {
            Date = date;

        }

        public override void CheckWarnings()
        {
            base.CheckWarnings();
            Date = date;
        }

        public override string WarningItemName
        {
            get
            {
                return (ManagementItemParent != null) ? ManagementItemParent.Name + " " + date.ToString("u").Split()[0] : date.ToString("u").Split()[0];
            }
        }
    }

    [Serializable]
    public class DateApplicationGenerator : ChildKeyGeneratorSorted<DateApplication, DateTime>
    {
        public override bool Selectable
        {
            get { return false; }
        }
        public override bool Sorted
        {
            get { return true; }
        }

        public override bool NullSelectable
        {
            get { return false; }
        }

        public override string KeyPropertyName
        {
            get { return "Date"; }
        }

        public override Func<DateApplication, DateTime> KeySelector
        {
            get { return dateApp => dateApp.Date; }
        }

        public override Func<DateApplication, DateTime, DateTime> KeySetter
        {
            get { return delegate(DateApplication dateApp, DateTime date) { dateApp.Date = date; return date; }; }
        }

        public override void CreateNullSelectable(BaseBindingList<DateApplication> selectable)
        {
            throw new NotImplementedException();
        }
    }

    [Serializable]
    public class GrowthStageApplication : Application<string>
    {

        private string growthStage;

        /// <summary>The stage, by its name in the registry of the species (<c>ZC_65_Anthesis</c>): what the document says.</summary>
        public string GrowthStage 
        {
            get { return growthStage; }
            set { this.SetObject(ref growthStage, ref value, "GrowthStage"); }
        }

        /// <summary>The stage in the simulation's calendar, what the simulation reads; empty when that calendar has none.</summary>
        [XmlIgnore]
        public string SimulationStage => ManagementStages.InSimulation(ManagementItemParent, growthStage);

        public GrowthStageApplication()
        {
            GrowthStage = ManagementStages.FirstStage();
        }
        public GrowthStageApplication(string growthStage, double water, double nitrogen, FertilizerName fertilizerName)
            : base(water, nitrogen, fertilizerName)
        {
            GrowthStage = growthStage;
        }

        public override string WarningItemName
        {
            get
            { 
                var stage = ManagementStages.Word(ManagementItemParent, growthStage);
                return (ManagementItemParent != null) ? ManagementItemParent.Name + " " + stage : stage;
            }
        }
    }

    [Serializable]
    public class GrowthStageApplicationGenerator : ChildKeyGeneratorSorted<GrowthStageApplication, string>
    {
        public override bool Selectable
        {
            get { return false; }
        }

        public override bool Sorted
        {
            get { return true; }
        }

        public override bool NullSelectable
        {
            get { return false; }
        }

        public override string KeyPropertyName
        {
            get { return "GrowthStage"; }
        }

        public override Func<GrowthStageApplication, string> KeySelector
        {
            get { return growthStageApp => growthStageApp.GrowthStage; }
        }

        /// <summary>The applications in the order of their stages in the management's calendar; a stage it does not have, first.</summary>
        public override Func<GrowthStageApplication, IComparable> SortKey
        {
            get { return growthStageApp => ManagementStages.Index(growthStageApp.ManagementItemParent, growthStageApp.GrowthStage); }
        }

        public override Func<GrowthStageApplication, string, string> KeySetter
        {
            get { return delegate(GrowthStageApplication growthStageApp, string growthStage) { growthStageApp.GrowthStage = growthStage; return growthStage; }; }
        }

        public override void CreateNullSelectable(BaseBindingList<GrowthStageApplication> selectable)
        {
            throw new NotImplementedException();
        }
    }

        ///<summary>
        ///Management values.
        ///</summary>
        [Serializable, XmlInclude(typeof(FertilizerName)), 
    XmlInclude(typeof(DateApplication)), XmlInclude(typeof(GrowthStageApplication)),]
    public class ManagementItem : ProjectDataFileItem2Child<
        DateApplication, DateTime, DateApplicationGenerator, 
        GrowthStageApplication, string, GrowthStageApplicationGenerator>
       
    {
        private string experimentName;
        private string species;
        private bool isSowDateEstimate;
        private bool doRelax;
        //sdueri added parameters
        private bool startBefSow;
        private int nbDays2SowWin;
        //sdueri added parameters
        private DateTime sowingDate;
		private DateTime harvestDate;							 

        private double skipDays;
        private double checkDaysTemp;
        private double checkDaysPcp;
        private double checkDepth;
        private double cumPcpThr;
        private double soilMoistThr;
        private double tAveThr;
        private double tMinThr;
        private double soilWorkabThr;
        private double sowingDensity;
        private double sowingDepth;//Lucille
        private bool isTotalNitrogen;
        private double totalNApplication;
        private double co2;
        private bool isWDinPerc;
        private double soilWaterDeficit;
        private double totalNi;
        private double topNi;
        private double midNi;
        private double nitrateFrac;
        private bool omAdded;
        private PCName preceedingCropName;
        private PCName antePrecCropName;
        private AOMName aomName;
        private Residues residues;
        private double averageDMaom;
        private double carbonContentAOM;
        private double isohumicCoeff;
        private double minC;
        private double ctoNaom;
        private double observedGrainNumber;
        private double targetFertileShootNumber;
        private bool autoIrrigAtSow;
        private bool autoIrrigAfterEmergence;
        private bool precedingCrops;
        private bool nFertilizer;
        private bool cumPrecipitationIrrSow;
        private bool soilWaterDeficitIrrSow;
        private bool gSIrrEme;
        private bool potTranspIrrEme;
        private bool rootingZoneIrrEme;
		private bool stopAtHarvest;	   
        private bool stopAtMaturityToo;
        private int maxDurationDays;
        private int numberCheckDays;
        private double cumulativePrec;
        private double amountIrrigationSow;
        private double soilWatDefThrSow;
        private double soilDepthSow;
        private double targetWatDefSow;
        private double transpRatioThr ;
        private double soilWatDefThrEme ;
        private double soilDepthThrEme;
        private double targetWatDefEme ;
        private double minIrrigation ;
        private double maxIrrigation ;
        private double soilDepthEme;
        private DateTime startIrrigDate;
        private DateTime endIrrigDate;
        private string startIrrigGS;
        private string endIrrigGS;

        //TR - 12/24
        private string optionStartSimulation;
        private DateTime dateStartSimulation;

        ///<Behnam>
        ///<Comment>Adding additional required properties related to estimating sowing date or 
        ///using a fixed sowing date
        ///</Comment>

        ///<summary>
        ///Name of the species
        ///</summary>
        /// <summary>The stage calendar its stages are written in (<c>registry/calendars.txt</c>); empty for its species'.</summary>
        public string StageCalendar
        {
            get { return stageCalendar; }
            set { this.SetObject(ref stageCalendar, ref value, "StageCalendar"); }
        }

        private string stageCalendar = "";

        public string Species
        {
            get { return species; }
            set { this.SetObject(ref species, ref value, "Species"); }
        }

        ///<summary>
        ///Name of the experiment
        ///</summary>
        public string ExperimentName
        {
            get { return experimentName; }
            set { this.SetObject(ref experimentName, ref value, "ExperimentName"); }
        }

        ///<summary>
        ///Get or set the sowing date estimation flag.
        ///</summary>
        public bool IsSowDateEstimate
        {
            get { return isSowDateEstimate; }
            set { this.SetStruct(ref isSowDateEstimate, ref value, "IsSowDateEstimate"); }
        }

        ///<summary>
        ///Get or set the sowing date criteria are relaxed over the sowing window.
        ///</summary>
        public bool DoRelax
        {
            get { return doRelax; }
            set { this.SetStruct(ref doRelax, ref value, "DoRelax"); }
        }

        ///<summary>
        ///sdueri:Get or set the "start simulation before sowing" flag
        ///</summary>
        public bool StartBefSow
        {
            get { return startBefSow; }
            set { this.SetStruct(ref startBefSow, ref value, "StartBefSow"); }
        }

        ///<summary>
        ///Get or set the sowing date.
        ///</summary>
        public DateTime SowingDate 
        {
            get { return sowingDate; }
            set { this.SetStruct(ref sowingDate, ref value, "SowingDate"); CheckWarnings(); }
        }

		public DateTime HarvestDate
        {
            get { return harvestDate; }
            set { this.SetStruct(ref harvestDate, ref value, "HarvestDate"); CheckWarnings(); }
        }
 
        ///<summary>

        // FinalSowingDate went to the crop calendar (CropCalendar.FinalSowingDate): a result of the
        // run, which this item — shared by every treatment naming it — kept for whichever ran last.

        ///<summary>
        ///sdueri: Get or set the date at which simulation starts.
        ///</summary>
        ///<summary>
        ///sdueri: Get or set the number of days between start of the simulation and start of sowing window.
        ///</summary>
        public int NbDays2SowWin
        {
            get { return nbDays2SowWin; }
            set {
                this.SetStruct(ref nbDays2SowWin, ref value, "NbDays2SowWin");
                this.Assert(nbDays2SowWin, d => d >= 1, "NbDays2SowWin", ">=1", null);
            }
        }

        //TR - 12/24
        ///<summary>
        ///Get or set the date of start of the simulation
        ///</summary>
        public DateTime DateStartSimulation
        {
            get { return dateStartSimulation; }
            set
            {
                this.SetStruct(ref dateStartSimulation, ref value, "DateStartSimulation");
            }
        }

        ///<summary>
        ///Get or set the option of start of the simulation
        ///</summary>
        public string OptionStartSimulation
        {
            get { return optionStartSimulation; }
            set
            {
                this.SetObject(ref optionStartSimulation, ref value, "OptionStartSimulation");
            }
        }

        ///<summary>
        ///Get or set the number of days that should be skipped before sowing occures.
        ///</summary>
        public double SkipDays
        {
            get { return Math.Round(skipDays, 0); }
            set
            {
                this.SetStruct(ref skipDays, ref value, "SkipDays");
                this.Assert(skipDays, d => d >= 1, "SkipDays", ">=1", null);
            }
        }

        ///<summary>
        ///Get or set the number of days that should be checked for temperature criteria.
        ///</summary>
        public double CheckDaysTemp
        {
            get { return Math.Round(checkDaysTemp, 0); }
            set
            {
                this.SetStruct(ref checkDaysTemp, ref value, "CheckDaysTemp");
                this.Assert(checkDaysTemp, d => d >= 0, "CheckDaysTemp", ">=0", null);
            }
        }

        ///<summary>
        ///Get or set the number of days that should be checked for precipitation criteria.
        ///</summary>
        public double CheckDaysPcp
        {
            get { return Math.Round(checkDaysPcp, 0); }
            set
            {
                this.SetStruct(ref checkDaysPcp, ref value, "CheckDaysPcp");
                this.Assert(checkDaysPcp, d => d >= 0, "CheckDaysPcp", ">=0", null);
            }
        }

        ///<summary>
        ///Get or set the depth of soil to be checked in cm.
        ///</summary>
        public double CheckDepth
        {
            get { return checkDepth; }
            set
            {
                this.SetStruct(ref checkDepth, ref value, "CheckDepth");
                this.Assert(checkDepth, d => d >= 0, "CheckDepth", ">=0", null);
            }
        }

        ///<summary>
        ///Get or set the soil moisture threshold for germination.
        ///</summary>
        public double CumPcpThr
        {
            get { return cumPcpThr; }
            set
            {
                this.SetStruct(ref cumPcpThr, ref value, "CumPcpThr");
                this.Assert(cumPcpThr, d => d >= 0, "Cumulative precipitation threshold", ">=0", null);
            }
        }

        ///<summary>
        ///Get or set the soil moisture threshold for germination.
        ///</summary>
        public double SoilMoistThr
        {
            get { return soilMoistThr; }
            set
            {
                this.SetStruct(ref soilMoistThr, ref value, "SoilMoistThr");
                this.Assert(soilMoistThr, d => d >= 0 && d <= 1, "Soil moisture threshold for germination", ">=0 and >=1", null);
            }
        }

        ///<summary>
        ///Get or set the average daily air temperature threshold for frost.
        ///</summary>
        public double TAveThr
        {
            get { return tAveThr; }
            set
            {
                this.SetStruct(ref tAveThr, ref value, "TAveThr");
                this.Assert(tAveThr, d => d >= -10, "Average daily air temperature threshold for frost", ">=-10", null);
            }
        }

        ///<summary>
        ///Get or set the minimum daily air temperature threshold for frost.
        ///</summary>
        public double TMinThr
        {
            get { return tMinThr; }
            set
            {
                this.SetStruct(ref tMinThr, ref value, "TMinThr");
                this.Assert(tMinThr, d => d >= -10, "Minimum daily air temperature threshold for frost", ">=-10", null);
            }
        }

        ///<summary>
        ///Get or set the soil temperature threshold for workability.
        ///</summary>
        public double SoilWorkabThr
        {
            get { return soilWorkabThr; }
            set
            {
                this.SetStruct(ref soilWorkabThr, ref value, "SoilWorkabThr");
                this.Assert(soilWorkabThr, d => d >= 0, "Soil moisture threshold for workability", ">=0", null);
            }
        }
        ///</Behnam>

        ///<summary>
        ///Get or set the stem density.
        ///</summary>
        public double SowingDensity
        {
            get { return sowingDensity; }
            set 
            {
                this.SetStruct(ref sowingDensity, ref value, "SowingDensity");
                this.Assert(targetFertileShootNumber, d => d > 0 && d >= SowingDensity, "Target fertile shoot number", ">0 and >=Sowing density", null);
                this.Assert(sowingDensity, d => d > 0 && d <= TargetFertileShootNumber, "Sowing density", ">0 and <=Target fertile shoot number", null);
            }
        }

        public double SowingDepth //Lucille sowing depth
        {
            get { return sowingDepth; }
            set
            {
                this.SetStruct(ref sowingDepth, ref value, "SowingDepth");

            }
        }

        ///<Behnam>
        ///<Comment>Adding additional required properties related to N application in percentage (i.e. shares)</Comment>

        ///<summary>
        ///Get or set the total nitrogen application flag.
        ///</summary>
        public bool IsTotalNitrogen
        {
            get { return isTotalNitrogen; }
            set { this.SetStruct(ref isTotalNitrogen, ref value, "IsTotalNitrogen"); }
        }

        ///<summary>
        ///Get or set the total N ferlisation.
        ///</summary>
        public double TotalNApplication
        {
            get { return totalNApplication; }
            set
            {
                this.SetStruct(ref totalNApplication, ref value, "TotalNApplication");
                this.Assert(totalNApplication, d => d >= 0, "TotalNApplication", ">=0", null);
            }
        }

        ///<summary>
        ///Get or set whether an annual trend is applied on N ferlisation data.
        ///</summary>
        private bool isNTrendApplied;
        public bool IsNTrendApplied
        {
            get { return isNTrendApplied; }
            set { this.SetStruct(ref isNTrendApplied, ref value, "IsNTrendApplied"); }
        }

        ///<summary>
        ///Get or set the base year of N ferlisation trend.
        ///</summary>
        private int nTrendBaseYear;
        public int NTrendBaseYear
        {
            get { return nTrendBaseYear; }
            set
            {
                this.SetStruct(ref nTrendBaseYear, ref value, "NTrendBaseYear");
                this.Assert(nTrendBaseYear, d => d >= 1900, "NTrendBaseYear", ">=0", null);
            }
        }

        ///<summary>
        ///Get or set the slope of N ferlisation trend.
        ///</summary>
        private int nTrendSlope;
        public int NTrendSlope
        {
            get { return nTrendSlope; }
            set { this.SetStruct(ref nTrendSlope, ref value, "NTrendSlope"); }
        }

        ///<summary>
        ///Get or set whether an annual trend is applied on N ferlisation data.
        ///</summary>
        private bool isCO2TrendApplied;
        public bool IsCO2TrendApplied
        {
            get { return isCO2TrendApplied; }
            set { this.SetStruct(ref isCO2TrendApplied, ref value, "IsCO2TrendApplied"); }
        }

        ///<summary>
        ///Get or set the base year of N ferlisation trend.
        ///</summary>
        private int cO2TrendBaseYear;
        public int CO2TrendBaseYear
        {
            get { return cO2TrendBaseYear; }
            set
            {
                this.SetStruct(ref cO2TrendBaseYear, ref value, "CO2TrendBaseYear");
                this.Assert(cO2TrendBaseYear, d => d >= 1900, "CO2TrendBaseYear", ">=0", null);
            }
        }

        ///<summary>
        ///Get or set the slope of N ferlisation trend.
        ///</summary>
        private double cO2TrendSlope;
        public double CO2TrendSlope
        {
            get { return cO2TrendSlope; }
            set { this.SetStruct(ref cO2TrendSlope, ref value, "CO2TrendSlope"); }
        }

        ///<summary>
        ///Get or set whether NNI is used for N fertilisation.
        ///</summary>
        private bool isNNIUsed;
        public bool IsNNIUsed
        {
            get { return isNNIUsed; }
            set { this.SetStruct(ref isNNIUsed, ref value, "IsNNIUsed"); }
        }

        ///<summary>
        ///Get or set the NNI threshold to trigger N fertilisation.
        ///</summary>
        private double nNIThreshold;
        public double NNIThreshold
        {
            get { return nNIThreshold; }
            set { this.SetStruct(ref nNIThreshold, ref value, "NNIThreshold"); }
        }

        ///<summary>
        ///Get or set the mutiplier of the amount of N fertilisation estimated based on NNI.
        ///</summary>
        private double nNIMultiplier;
        public double NNIMultiplier
        {
            get { return nNIMultiplier; }
            set { this.SetStruct(ref nNIMultiplier, ref value, "NNIMultiplier"); }
        }

        ///<summary>
        ///Get or set whether precipitation is checked for N application at growth stages.
        ///</summary>
        private bool isCheckPcpN;
        public bool IsCheckPcpN
        {
            get { return isCheckPcpN; }
            set { this.SetStruct(ref isCheckPcpN, ref value, "IsCheckPcpN"); }
        }

        ///<summary>
        ///Get or set the number of checked days for precipitation for N application at growth stages.
        ///</summary>
        private int checkDaysPcpN;
        public int CheckDaysPcpN
        {
            get { return checkDaysPcpN; }
            set
            {
                this.SetStruct(ref checkDaysPcpN, ref value, "CheckDaysPcpN");
                this.Assert(checkDaysPcpN, d => d > 0, "CheckDaysPcpN", ">0", null);
            }
        }

        ///<summary>
        ///Get or set the maximum number of days for the application event can be postponed.
        ///</summary>
        private int maxPostponeN;
        public int MaxPostponeN
        {
            get { return maxPostponeN; }
            set
            {
                this.SetStruct(ref maxPostponeN, ref value, "MaxPostponeN");
                this.Assert(maxPostponeN, d => d > 0, "MaxPostponeN", ">0", null);
            }
        }

        ///<summary>
        ///Get or set the minimum cumulative precipitation to apply N at or after growth stages.
        ///</summary>
        private double cumPcpThrN;
        public double CumPcpThrN
        {
            get { return cumPcpThrN; }
            set
            {
                this.SetStruct(ref cumPcpThrN, ref value, "CumPcpThrN");
                this.Assert(cumPcpThrN, d => d >= 0, "CumPcpThrN", ">=0", null);
            }
        }

        ///</Behnam>

        ///<summary>
        ///Get or set the CO2 concentration.
        ///</summary>
        public double CO2
        {
            get { return co2; }
            set 
            {
                this.SetStruct(ref co2, ref value, "CO2");
                this.Assert(co2, d => d > 0, "CO2", ">0", null);
            }
        }

        ///<summary>
        ///Get or set the initial water deficit type (is in percentage?).
        ///</summary>
        public bool IsWDinPerc
        {
            get { return isWDinPerc; }
            set { this.SetStruct(ref isWDinPerc, ref value, "IsWDinPerc"); }
        }

        ///<summary>
        ///Get or set the initial water deficit.
        ///</summary>
        public double SoilWaterDeficit
        {
            get { return soilWaterDeficit; }
            set 
            {
                this.SetStruct(ref soilWaterDeficit, ref value, "SoilWaterDeficit");
                if (IsWDinPerc)
                {
                    this.Assert(soilWaterDeficit, d => d >= 0 && d <= 100, "Soil water deficit percentage at sowing", ">=0 and <=100", null);
                }
                else
                {
                    this.Assert(soilWaterDeficit, d => d >= 0, "Soil water deficit at sowing", ">=0", null);
                }
            }
        }

        ///<summary>
        ///Get or set the total inorganic Ni at sowing.
        ///</summary>
        public double TotalNi
        {
            get { return totalNi; }
            set 
            {
                this.SetStruct(ref totalNi, ref value, "TotalNi");
                this.Assert(totalNi, d => d >= 0, "Total inorganic N", ">=0", null);
            }
        }

        ///<summary>
        ///Get or set top (0, 1/3) soilDef Layer concentration in inorganic Ni.
        ///</summary>
        public double TopNi
        {
            get { return topNi; }
            set 
            {
                this.SetStruct(ref topNi, ref value, "TopNi");
                this.Assert(topNi, d => d >= 0 && d <= 100, "% inorganic in top 33%", ">=0 and <=100", null);
                AssertTopMidNi();
            }
        }

        private void AssertTopMidNi()
        {
            this.Assert(topNi + midNi, d => d >= 0 && d <= 100, "% inorganic in top and middle 33%", ">=0 and <=100", null);
        }

        ///<summary>
        ///Get or set middle (1/3, 2/3) soilDef Layer concentration in inorganic Ni.
        ///</summary>
        public double MidNi
        {
            get { return midNi; }
            set 
            {
                this.SetStruct(ref midNi, ref value, "MidNi");
                this.Assert(midNi, d => d >= 0 && d <= 100, "% inorganic in middle 33%", ">=0 and <=100", null);
                
            }
        }
        public double NitrateFrac
        {
            get { return nitrateFrac; }
            set
            {
                this.SetStruct(ref nitrateFrac, ref value, "NitrateFrac");
                this.Assert(nitrateFrac, d => d >= 0 && d <= 1, "fraction of soil inorganic nitrogen that is nitrate", ">=0 and <=1", null);               
            }
        }
        public bool OMAdded
        {
            get { return omAdded; }
            set { this.SetStruct(ref omAdded, ref value, "OMAdded"); }
        }

        public PCName PreceedingCropName
        {
            get { return preceedingCropName; }
            set { this.SetStruct(ref preceedingCropName, ref value, "PreceedingCropName"); }
        }

        public PCName AntePrecCropName
        {
            get { return antePrecCropName; }
            set { this.SetStruct(ref antePrecCropName, ref value, "AntePrecCropName"); }
        }

        public AOMName AOMName
        {
            get { return aomName; }
            set { this.SetStruct(ref aomName, ref value, "AOMName"); }
        }

        public Residues Residues
        {
            get { return residues; }
            set { this.SetStruct(ref residues, ref value, "Residues"); }
        }

        public double AverageDMaom
        {
            get { return averageDMaom; }
            set { this.SetStruct(ref averageDMaom, ref value, "AverageDMaom"); }
        }

        public double CarbonContentAOM
        {
            get { return carbonContentAOM; }
            set { this.SetStruct(ref carbonContentAOM, ref value, "CarbonContentAOM"); }
        }

        public double IsohumicCoeff
        {
            get { return isohumicCoeff; }
            set { this.SetStruct(ref isohumicCoeff, ref value, "IsohumicCoeff"); }
        }

        public double MinC
        {
            get { return minC; }
            set { this.SetStruct(ref minC, ref value, "MinC"); }
        }

        public double CtoNaom
        {
            get { return ctoNaom; }
            set { this.SetStruct(ref ctoNaom, ref value, "CtoNaom"); }
        }
       
        ///<summary>
        ///Get or set grain number value, used if CalculateGrainNumber is false.
        ///</summary>
        public double ObservedGrainNumber
        {
            get { return observedGrainNumber; }
            set 
            {
                this.SetStruct(ref observedGrainNumber, ref value, "ObservedGrainNumber");
                this.Assert(observedGrainNumber, d => d == -1 || (d > 0 && d == (((int)d))), "Observed grain number", "=-1 or (>0 and integer)", null); 
            }
        }

        public double TargetFertileShootNumber
        {
            get { return targetFertileShootNumber; }
            set 
            {
                this.SetStruct(ref targetFertileShootNumber, ref value, "TargetFertileShootNumber");
                this.Assert(sowingDensity, d => d > 0 && d <= TargetFertileShootNumber, "Sowing density", ">0 and <=Target fertile shoot number", null);
                this.Assert(targetFertileShootNumber, d => d > 0 && d >= SowingDensity, "Target fertile shoot number", ">0 and >=Sowing density", null);
            }
        }

        public double TotalNfertilisation
        {
            get
            {
                ///<Behnam (2015.10.23)>
                ///<Comment>To make sure the sum of N application shares is less than or equal to 100%, if applicable</Comment>
                var totalfert = DateApplications.Sum(dateApp => dateApp.Nitrogen)
                        + GrowthStageApplications.Sum(growthStageApp => growthStageApp.Nitrogen);
                if (IsTotalNitrogen) 
                    this.Assert(totalfert, d => d >= 0 && d <= 100, "Sum of N application shares", ">=0 and <=100", null);
                return totalfert;
                ///</Behnam>
            }
        }

        public double TotalIrrigation
        {
            get
            {
                return
                    DateApplications.Sum(dateApp => dateApp.WaterMM)
                    + GrowthStageApplications.Sum(growthStageApp => growthStageApp.WaterMM);
            }
        }

        public bool AutoIrrigAtSow
        {
            get { return autoIrrigAtSow; }
            set { this.SetStruct(ref autoIrrigAtSow, ref value, "AutoIrrigAtSow"); }
        }

        public bool AutoIrrigAfterEmergence
        {
            get { return autoIrrigAfterEmergence; }
            set { this.SetStruct(ref autoIrrigAfterEmergence, ref value, "AutoIrrigAfterEmergence"); }
        }
            
        public bool PrecedingCrops
        {
            get { return precedingCrops; }
            set { this.SetStruct(ref precedingCrops, ref value, "PrecedingCrops"); }
        }

        public bool NFertilizer
        {
            get { return nFertilizer; }
            set { this.SetStruct(ref nFertilizer, ref value, "NFertilizer"); }
        }

        public bool CumPrecipitationIrrSow
        {
            get { return cumPrecipitationIrrSow; }
            set { this.SetStruct(ref cumPrecipitationIrrSow, ref value, "CumPrecipitationIrrSow"); }
        }

        public bool SoilWaterDeficitIrrSow
        {
            get { return soilWaterDeficitIrrSow; }
            set { this.SetStruct(ref soilWaterDeficitIrrSow, ref value, "SoilWaterDeficitIrrSow"); }
        }

        public bool GSIrrEme
        {
            get { return gSIrrEme; }
            set { this.SetStruct(ref gSIrrEme, ref value, "GSIrrEme"); }
        }

        public bool PotTranspIrrEme
        {
            get { return potTranspIrrEme; }
            set { this.SetStruct(ref potTranspIrrEme, ref value, "PotTranspIrrEme"); }
        }

        public bool RootingZoneIrrEme
        {
            get { return rootingZoneIrrEme; }
            set { this.SetStruct(ref rootingZoneIrrEme, ref value, "RootingZoneIrrEme"); }
        }

        public bool StopAtHarvest
        {
            get { return stopAtHarvest; }
            set { if (this.SetStruct(ref stopAtHarvest, ref value, "StopAtHarvest")) NotifyPropertyChanged("EndRule"); }
        }

        /// <summary>
        /// Under <see cref="StopAtHarvest"/>, end at maturity too, if it comes first: the rule « the earlier of the
        /// two » (PCSE's <c>earliest</c>). Without <see cref="StopAtHarvest"/> the simulation ends at maturity anyway.
        /// </summary>
        public bool StopAtMaturityToo
        {
            get { return stopAtMaturityToo; }
            set { if (this.SetStruct(ref stopAtMaturityToo, ref value, "StopAtMaturityToo")) NotifyPropertyChanged("EndRule"); }
        }

        /// <summary>
        /// The most days from sowing the simulation may run, 0 for no limit: a guard (PCSE's <c>max_duration</c>) for
        /// a crop that would not reach the end rule, a cold climate that never ripens it.
        /// </summary>
        public int MaxDurationDays
        {
            get { return maxDurationDays; }
            set { this.SetStruct(ref maxDurationDays, ref value, "MaxDurationDays");
                this.Assert(maxDurationDays, d => d >= 0, "Maximum duration from sowing", ">=0 (0: no limit)", null);
            }
        }

        /// <summary>The end rules, as the form offers them: maturity, harvest, the earlier of the two.</summary>
        public static readonly string[] EndRules = { "At maturity", "At the harvest date", "At maturity or the harvest date, the earlier" };

        /// <summary>
        /// The end rule, one of <see cref="EndRules"/>: what the form shows of <see cref="StopAtHarvest"/> and
        /// <see cref="StopAtMaturityToo"/>, which the file keeps — a treatment written before the rule reads as it ran.
        /// </summary>
        [XmlIgnore]
        public string EndRule
        {
            get { return !StopAtHarvest ? EndRules[0] : StopAtMaturityToo ? EndRules[2] : EndRules[1]; }
            set
            {
                int rule = Array.IndexOf(EndRules, value);
                if (rule < 0) return;
                StopAtHarvest = rule > 0;
                StopAtMaturityToo = rule == 2;
            }
        }

        public int NumberCheckDays
        {
            get { return numberCheckDays; }
            set { this.SetStruct(ref numberCheckDays, ref value, "NumberCheckDays");
                this.Assert(numberCheckDays, d => d >= 0 , "Number of checked days after sowing for precipitation", ">=0" , null);
            }
        }

        public double CumulativePrec
        {
            get { return cumulativePrec; }
            set
            {
                this.SetStruct(ref cumulativePrec, ref value, "CumulativePrec");
                this.Assert(cumulativePrec, d => d >= 0, "Cumulative precipitation threshold (mm)", ">=0", null);
            }
        }

        public double AmountIrrigationSow
        {
            get { return amountIrrigationSow; }
            set
            {
                this.SetStruct(ref amountIrrigationSow, ref value, "AmountIrrigationSow");
                this.Assert(amountIrrigationSow, d => d >= 0, "amount of irrigation at sowing", ">=0", null);
            }
        }

        public double SoilWatDefThrSow
        {
            get { return soilWatDefThrSow; }
            set
            {
                this.SetStruct(ref soilWatDefThrSow, ref value, "SoilWatDefThrSow");
                this.Assert(soilWatDefThrSow, d => d >= 0 && d <= 100, "Soil water deficit threshold %", ">=0 && d <= 100", null);
            }
        }

        public double SoilDepthSow
        {
            get { return soilDepthSow; }
            set
            {
                this.SetStruct(ref soilDepthSow, ref value, "SoilDepthSow");
                this.Assert(soilDepthSow, d => d >= 0 , "Soil depth", ">=0", null);
            }
        }

        public double TargetWatDefSow
        {
            get { return targetWatDefSow; }
            set
            {
                this.SetStruct(ref targetWatDefSow, ref value, "TargetWatDefSow");
                this.Assert(targetWatDefSow, d => d >= 0 && d <= 100, "Target water deficit %", ">=0 && d <= 100", null);
            }
        }

        public double TranspRatioThr
        {
            get { return transpRatioThr; }
            set
            {
                this.SetStruct(ref transpRatioThr, ref value, "TranspRatioThr");
                this.Assert(transpRatioThr, d => d >= 0 && d <= 1, "Transpiration ratio threshold", ">=0 && d <= 1", null);
            }
        }

        public double SoilWatDefThrEme
        {
            get { return soilWatDefThrEme; }
            set
            {
                this.SetStruct(ref soilWatDefThrEme, ref value, "SoilWatDefThrEme");
                this.Assert(soilWatDefThrEme, d => d >= 0 && d <= 100, "Soil water deficit threshold (%)", ">=0 && d <= 100", null);
            }
        }

        public double SoilDepthThrEme
        {
            get { return soilDepthThrEme; }
            set
            {
                this.SetStruct(ref soilDepthThrEme, ref value, "SoilDepthThrEme");
                this.Assert(soilDepthThrEme, d => d > 0 , "Soil depth for water deficit threshold (m)", ">0", null);
            }
        }

        public double TargetWatDefEme
        {
            get { return targetWatDefEme; }
            set
            {
                this.SetStruct(ref targetWatDefEme, ref value, "TargetWatDefEme");
                this.Assert(targetWatDefEme, d => d >= 0 && d <= 100, "Target water deficit (% pf AWC)", ">=0 && d <= 100", null);
            }
        }

        public double MinIrrigation
        {
            get { return minIrrigation; }
            set
            {
                this.SetStruct(ref minIrrigation, ref value, "MinIrrigation");
                this.Assert(minIrrigation, d => d >= 0 , "Minimum amout per irrigation", ">=0 ", null);
            }
        }

        public double MaxIrrigation
        {
            get { return maxIrrigation; }
            set
            {
                this.SetStruct(ref maxIrrigation, ref value, "MaxIrrigation");
                this.Assert(maxIrrigation, d => d >= 0, "Maximum amout per irrigation", ">=0 ", null);
            }
        }

        public double SoilDepthEme
        {
            get { return soilDepthEme; }
            set
            {
                this.SetStruct(ref soilDepthEme, ref value, "SoilDepthEme");
                this.Assert(soilDepthEme, d => d >= 0, "Soil Depth (m)", ">=0 ", null);
            }
        }

        public DateTime StartIrrigDate
        {
            get { return startIrrigDate; }
            set { this.SetStruct(ref startIrrigDate, ref value, "StartIrrigDate"); }
        }

        public DateTime EndIrrigDate
        {
            get { return endIrrigDate; }
            set { this.SetStruct(ref endIrrigDate, ref value, "EndIrrigDate"); }
        }

        /// <summary>The stage the automatic irrigation window opens at, by its name in the registry of the species.</summary>
        public string StartIrrigGS
        {
            get { return startIrrigGS; }
            set { this.SetObject(ref startIrrigGS, ref value, "StartIrrigGS"); }
        }

        /// <summary>The stage the automatic irrigation window closes at, by its name in the registry of the species.</summary>
        public string EndIrrigGS
        {
            get { return endIrrigGS; }
            set { this.SetObject(ref endIrrigGS, ref value, "EndIrrigGS"); }
        }

        /// <summary>The window's stages in the simulation's calendar: what the irrigation reads.</summary>
        [XmlIgnore]
        public string StartIrrigationStage => ManagementStages.InSimulation(this, startIrrigGS);

        [XmlIgnore]
        public string EndIrrigationStage => ManagementStages.InSimulation(this, endIrrigGS);

        ///<summary>
        ///Management applications by date.
        ///</summary>
        public BindingList<DateApplication> DateApplications { get { return BindingItems1; } }

        ///<summary>
        ///Management applications by crop growth stage.
        ///</summary>
        public BindingList<GrowthStageApplication> GrowthStageApplications { get { return BindingItems2; } }

        ///<summary>
        ///Create a new Management.
        ///</summary>
        public ManagementItem(string name, string experimentName = "no experiment")
                    : base(name)
        {
            ExperimentName = experimentName;
            Species = "";
            IsSowDateEstimate = false;
            DoRelax = true;
            //sdueri
            StartBefSow = false;
            NbDays2SowWin = 30;
            //sdueri
            SowingDate = new DateTime(2005, 12, 10);
			HarvestDate = new DateTime(2005, 12, 10);
            DateStartSimulation = new DateTime(2005, 12, 10);
            OptionStartSimulation = "In days";				
            SkipDays = 21;
            CheckDaysTemp = 10;
            CheckDaysPcp = 3;
            CheckDepth = 30;
            CumPcpThr = 10;
            SoilMoistThr = 0.75;
            TAveThr = 10;
            TMinThr = -4;
            SoilWorkabThr = 1.2;
            TargetFertileShootNumber = 550;
            SowingDensity = 200;
            SowingDepth = 4;
            IsTotalNitrogen = false;
            TotalNApplication = 0;
            IsNTrendApplied = false;
            NTrendBaseYear = 2000;
            NTrendSlope = 0;
            IsCO2TrendApplied = false;
            CO2TrendBaseYear = 2000;
            CO2TrendSlope = 0;
            IsNNIUsed = false;
            NNIThreshold = 0.8;
            NNIMultiplier = 1;
            IsCheckPcpN = false;
            CumPcpThrN = 7;
            CheckDaysPcpN = 3;
            MaxPostponeN = 10;
            CO2 = 350;
            IsWDinPerc = false;
            SoilWaterDeficit = 0;
            TotalNi = 5.0;
            TopNi = 50.0;
            MidNi = 40.0;
            NitrateFrac = 0.75;
            OMAdded = false;
            AverageDMaom=9;
            CarbonContentAOM = 40;
            IsohumicCoeff=0.15;
            MinC=0.001;
            CtoNaom = 90;
            PreceedingCropName = PCName.Other;
            AntePrecCropName = PCName.Other;
            AOMName = AOMName.Mature_Crops;
            Residues = Residues.Cereal_Straw;
            ObservedGrainNumber = -1;
            AutoIrrigAtSow = false;
            AutoIrrigAfterEmergence = false;
            NumberCheckDays = 10;
            CumulativePrec = 1;
            AmountIrrigationSow = 15;
            SoilWatDefThrSow = 70;
            SoilDepthSow = 0.3;
            TargetWatDefSow = 100;
            TranspRatioThr = 0.9;
            SoilWatDefThrEme = 70;
            SoilDepthThrEme = 0.3;
            TargetWatDefEme = 100;
            MinIrrigation = 10;
            MaxIrrigation = 50;
            CumPrecipitationIrrSow = true;
            GSIrrEme = true;
            PotTranspIrrEme = true;
            RootingZoneIrrEme = true;
			StopAtHarvest = false;											
            SoilDepthEme = 0.3;
            StartIrrigDate = SowingDate;
            EndIrrigDate= SowingDate;
            StartIrrigGS = ManagementStages.Default(c => c.IrrigationStart);
            EndIrrigGS = ManagementStages.Default(c => c.IrrigationEnd);

        }

        public ManagementItem()
            : this("")
        {
            BindingItems1.ListChanged += BindingItemsListChanged;
            BindingItems2.ListChanged += BindingItemsListChanged;
        }

        void BindingItemsListChanged(object sender, ListChangedEventArgs e)
        {
            if (e.ListChangedType == ListChangedType.ItemChanged && e.PropertyDescriptor != null)
            {
                if (e.PropertyDescriptor.Name == "Nitrogen")
                {
                    NotifyPropertyChanged("TotalNfertilisation");
                }
                else if (e.PropertyDescriptor.Name == "Water")
                {
                    NotifyPropertyChanged("TotalIrrigation");
                }
            }
            else if (e.ListChangedType == ListChangedType.ItemDeleted)
            {
                NotifyPropertyChanged("TotalNfertilisation");
                NotifyPropertyChanged("TotalIrrigation");
            }
        }

        public override void UpdatePath(string oldAbsolute, string newAbsolute)
        {
        }

        public override void CheckWarnings()
        {
            base.CheckWarnings();
            SowingDensity = SowingDensity;
        }
    }
}
