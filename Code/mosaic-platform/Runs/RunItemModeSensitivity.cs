using System;
using System.ComponentModel;
using System.Reflection;
using System.Xml.Serialization;
using Mosaic.Outputs;
using Mosaic.Project;
using System.Collections.Generic;
using System.Linq;
using System.IO;

namespace Mosaic.Runs
{
    public enum SensitivityMode
    {
        RegularMinMax,
        RegularPercent,
        Vector
    }

    [Serializable]
    public class SensitivityRunItem : Child<int>
    {
        #region Parent cast

        private RunItemModeSensitivity RunItemModeSensitivityParent { get { return Parent as RunItemModeSensitivity; } }

        private RunItem ParentRunItem
        {
            get
            {
                var runItemModeSensitivity = RunItemModeSensitivityParent;
                return runItemModeSensitivity != null ? runItemModeSensitivity.RunItem : null;
            }
        }
        #endregion
        
        #region list all double parameter ids

        public static string[] GetParameterIDs()
        {
            var managementProperties = GetParameterIDs(FileContainer.ManagementID, typeof(ManagementItem));
            var parameterProperties = GetParameterIDsCrop("Crop");
            var siteProperties = GetParameterIDs(FileContainer.SiteID, typeof(SiteItem));
            var soilProperties = GetParameterIDs(FileContainer.SoilID, typeof(SoilItem));

            var allProperties = new string[0];
            allProperties = allProperties.Merge(
                new[] { "" },
                managementProperties,
                parameterProperties,
               // runOptionProperties,
                siteProperties,
                soilProperties
                //,varietyProperties
                );

            return allProperties;
        }

        private static string[] GetParameterIDs(string fileId, Type fileItemType)
        {
            var propertyInfos = fileItemType.GetProperties(BindingFlags.Instance | BindingFlags.Public);
            var properties = new string[0];
            foreach (var propertyInfo in propertyInfos)
            {
                if (propertyInfo.CanRead && propertyInfo.CanWrite && propertyInfo.PropertyType == typeof(double)
                    && propertyInfo.GetIndexParameters().Length == 0)
                {
                    Array.Resize(ref properties, properties.Length + 1);
                    properties[properties.Length - 1] = fileId + "." + propertyInfo.Name;
                }
            }
            return properties;
        }

        private static string[] GetParameterIDsCrop(string fileId)
        {
            string[] res = new string[0];
            foreach (string parameterName in CropParameterItem.ParameterNames)
            {
                {
                    Array.Resize(ref res, res.Length + 1);
                    res[res.Length - 1] = fileId + "." + parameterName;
                }
            }
            return res;
        }

        #region define a delta step

        private string parameterID;
        public string ParameterID
        {
            get { return parameterID; }
            set
            {
                if (this.SetObject(ref parameterID, ref value, "ParameterID"))
                {
                    ClearWarnings();
                    CheckWarnings();
                    propertyInfo = null;
                }
            }
        }

        private SensitivityMode mode;
        public SensitivityMode Mode
        {
            get { return mode; }
            set
            {
                this.SetStruct(ref mode, ref value, "Mode");
                AssertModeMinMaxNbStep();
            }
        }

        private PropertyInfo propertyInfo;

        private double min;
        public double Min
        {
            get { return min; }
            set
            {
                this.SetStruct(ref min, ref value, "Min");
                AssertModeMinMaxNbStep();
            }
        }

        private double max;
        public double Max
        {
            get { return max; }
            set
            {
                this.SetStruct(ref max, ref value, "Max");
                AssertModeMinMaxNbStep();
            }
        }

        private int nbStep;
        public int NbStep
        {
            get { return nbStep; }
            set
            {
                this.SetStruct(ref nbStep, ref value, "NbStep");
                AssertModeMinMaxNbStep();
            }
        }

        private void AssertModeMinMaxNbStep()
        {
            this.Assert(nbStep, d => d > 0, "NbStep", "NbStep must be > 0.", null);
            if (mode == SensitivityMode.RegularMinMax)
            {
                this.Assert(min, d => true, "Min", "Min is the absolute decrease of the value in percent (must be > 0).", null);
                this.Assert(max, d => true, "Max", "Max is the absolute increase of the value in percent (must be > 0).", null);
            }
            else
            {
                this.Assert(min, d => d > 0, "Min", "Min is the absolute decrease of the value in percent (must be > 0).", null);
                this.Assert(max, d => d > 0, "Max", "Max is the absolute increase of the value in percent (must be > 0).", null);
            }
        }

        #endregion

        #region run temp values

        internal int Step { get; set; }
        internal double InitialValue { get; set; }

        #endregion

        public SensitivityRunItem()
        {
            ParameterID = "";
            Mode = SensitivityMode.RegularPercent;
            Min = 10;
            Max = 10;
            NbStep = 1;
            Step = 0;
        }


        public SensitivityRunItem(string parnam, SensitivityMode svtm,int nbstep, double max, double min)
        {
            ParameterID = parnam;
            Mode = svtm;
            Min = min;
            Max = max;
            NbStep = nbstep;
            Step = 0;
        }

        private string GetFileID()
        {
            var indexDot = parameterID.LastIndexOf('.');
            if (indexDot < 1) throw new RunException(ParentRunItem.Name, "Parameter not found : " + parameterID);
            return parameterID.Substring(0, indexDot);
        }

        private object GetItem(ManagementItem mi, SiteItem sii, SoilItem soi)
        {
            var fileID = GetFileID();
            if (fileID == FileContainer.ManagementID)
            {
                return mi;
            }
            if (fileID == FileContainer.SiteID)
            {
                return sii;
            }
            if (fileID == FileContainer.SoilID)
            {
                return soi;
            }
            throw new RunException(ParentRunItem.Name, "Unknow file ID : " + fileID);
        }

        private string GetPropertyName()
        {
            var indexDot = parameterID.LastIndexOf('.');
            if (indexDot < 1 || indexDot == parameterID.Length) throw new RunException(ParentRunItem.Name, "Parameter not found : " + parameterID);
            return parameterID.Substring(indexDot + 1);
        }

        public double GetValue(ManagementItem mi, CropParameterItem pi,SiteItem sii, SoilItem soi, CropParameterItem vi)
        {
            double result;
            var fileID = GetFileID();
            var propertyName = GetPropertyName();
            

            if (fileID == "Crop")
            {
                //look in non varietal file
                if (pi.paramValue.ContainsKey(propertyName)) { result = pi.paramValue[propertyName];}
                else
                {
                    //look in varietal file
                    if (vi.paramValue.ContainsKey(propertyName)) { result = vi.paramValue[propertyName]; }
                    else
                    {
                        throw new Exception("Parameter " + propertyName + " was not found in the varietal or non-varietal or global non-varietal files");
                    }
                }
            }
            else
            {
                var item = GetItem(mi,  sii, soi);
                if (propertyInfo == null) propertyInfo = item.GetType().GetProperty(propertyName);
                result = (double)propertyInfo.GetValue(item, null);
            }

            return result ;
        }

        public void SetValue(ManagementItem mi, CropParameterItem pi, SiteItem sii, SoilItem soi, CropParameterItem vi, double value)
        {
            var fileID =GetFileID();
            var propertyName = GetPropertyName();

            if (fileID == "Crop")
            {
                //look in non varietal file
                if (pi.paramValue.ContainsKey(propertyName)) { pi.paramValue[propertyName]=value; }
                else
                {
                    //look in varietal file
                    if (vi.paramValue.ContainsKey(propertyName)) { vi.paramValue[propertyName] = value; }
                    else
                    {
                        throw new Exception("Parameter " + propertyName + " was not found in the varietal or non-varietal or global non-varietal files");
                    }
                }
            }
            else
            {
                var item = GetItem(mi,  sii, soi);
                if (propertyInfo == null) propertyInfo = item.GetType().GetProperty(propertyName);
                propertyInfo.SetValue(item, value, null);
            }
        }

        public void SetStep(int step, ManagementItem mi, CropParameterItem pi, SiteItem sii, SoilItem soi, CropParameterItem vi,dynamic vectValues=null)
        {
            Step = step;
            switch (Mode)
            {
                case SensitivityMode.RegularMinMax:
                    SetValue(mi, pi,sii, soi, vi, Min + Step * (Max - Min) / ((double)NbStep - 1));
                    break;
                case SensitivityMode.RegularPercent:
                    var minValue = Min * InitialValue / 100.0;
                    var maxValue = Max * InitialValue / 100.0;
                    SetValue(mi, pi,sii, soi, vi, minValue + Step * (maxValue - minValue) / ((double)NbStep - 1));
                    break;
                case SensitivityMode.Vector:
                    SetValue(mi, pi,sii, soi, vi, vectValues[Step]);
                    break;
                
            }
        }

        public string GetHeader() => GetPropertyName();

        #region IProjectItem Members

        public override bool NotifyPropertyChanged(String info)
        {
            if (RunItemModeSensitivityParent != null && RunItemModeSensitivityParent.RunItem != null && RunItemModeSensitivityParent.RunItem.ProjectDataFileParent != null) RunItemModeSensitivityParent.RunItem.ProjectDataFileParent.IsModified = true;
            return base.NotifyPropertyChanged(info);
        }

        public override void CheckWarnings()
        {
            NbStep = NbStep;
        }

        #endregion

        public override string WarningFileID 
            => (ParentRunItem != null && ParentRunItem.ProjectDataFileParent != null) ? ParentRunItem.ProjectDataFileParent.ID : "?";


        public override string WarningItemName 
            => (ParentRunItem != null) ? ParentRunItem.Name + " Sensitivity step " + parameterID : "?";

    }

    [Serializable]
    public class RunItemModeSensitivity : RunItemModeContainer1Child<SensitivityRunItem, int>
    {
        public const string VarDeltaSensitivity = "$(DeltaSensitivity_)";

        private bool oneByOne;
        private bool isVector;
        private bool isVectorOneByOne;
        private string dailyOutputPattern;
        private DateTime dateTime;

        private Dictionary<string, dynamic[]> SensAnlysisVector = new Dictionary<string, dynamic[]>();

        public RunItemModeSensitivity()
        {
            OutputPattern = OutputPatternVarDef.VarVVer + OutputPatternVarDef.VarRunItem;
            dailyOutputPattern = OutputPatternVarDef.VarVVer + VarDeltaSensitivity + OutputPatternVarDef.VarManagementItem + "_" + RunItemModeMulti.VarMultiYearSowingYear;
            oneByOne = true;
            isVector = false;

            SensAnlysisVector = null;
        }

        [XmlIgnore]
        //Debug Override
        public BindingList<SensitivityRunItem> SensitivityRuns
        {
            get { return BindingItems1; }
        }

        [Browsable(false)]
        public SensitivityRunItem[] SensitivityRunsArray
        {
            get { return BindingItemsArray1; }
            set { BindingItemsArray1 = value; }
        }

        public string DailyOutputPattern
        {
            get { return dailyOutputPattern; }
            set
            {
                if (this.SetObject(ref dailyOutputPattern, ref value, "DailyOutputPattern") && RunItem != null)
                    RunItem.NotifyPropertyChanged(ModeID + "DailyOutputPattern");
            }
        }

        public bool OneByOne
        {
            get { return oneByOne; }
            set { this.SetStruct(ref oneByOne, ref value, "OneByOne"); }
        }

        #region iterate definition

        private string[] BuildDeltaHeader()
        {
            var deltaHeader = new string[SensitivityRuns.Count];
            var index = 0;

            if (!oneByOne && (isVector || isVectorOneByOne))
            {
                SensitivityRuns.Iterate(
                    delegate (SensitivityRunItem item)
                    {
                        foreach (string param in SensAnlysisVector.Keys)
                        {
                            if (item.ParameterID != param) continue;
                            var indexDot = param.LastIndexOf('.');
                            if (indexDot < 1 || indexDot == param.Length) throw new RunException("", "Parameter not found : " + param);
                            deltaHeader[index++] = param.Substring(indexDot + 1);
                        }
                    });
            }
            else
            {
                SensitivityRuns.Iterate(
                    delegate (SensitivityRunItem item)
                    {
                        deltaHeader[index++] = item.GetHeader();
                    });
            }
            return deltaHeader;
        }

        private void BuildSensitivityRuns(Dictionary<string, Dictionary<string, dynamic[]>> SensAnlysis)
        {
            if (SensAnlysis == null) return;

            foreach (string isobo in SensAnlysis.Keys)
            {
                if (isobo == "Vector")
                {
                    isVector = true;
                    isVectorOneByOne = false;
                    SensitivityRuns.Clear();
                }
                else if (isobo == "VectorOneByOne")
                {
                    isVector = false;
                    isVectorOneByOne = true;
                    SensitivityRuns.Clear();
                }
                else
                {
                    isVector = false;
                    isVectorOneByOne = false;
                }

                OneByOne = (isobo == "OneByOne");

                foreach (string parname in SensAnlysis[isobo].Keys)
                {
                    if (isVector || isVectorOneByOne)
                    {
                        SensAnlysisVector = SensAnlysis[isobo];
                        SensitivityRuns.Add(new SensitivityRunItem(parname, SensitivityMode.Vector, 0, 0.0, 0.0));
                        continue;
                    }

                    dynamic[] tabitem = SensAnlysis[isobo][parname];

                    SensitivityMode SvtMode;
                    switch ((string)tabitem[0])
                    {
                        case "RegularMinMax": SvtMode = SensitivityMode.RegularMinMax; break;
                        case "RegularPercent": SvtMode = SensitivityMode.RegularPercent; break;
                        default: throw new Exception("In Configuartion file, sensitivity mode has to be \"RegularMinMax\" or \"RegularPercent\"");
                    }

                    var SensRunItem = new SensitivityRunItem(parname, SvtMode, tabitem[1], tabitem[2], tabitem[3]);

                    bool isInList = false;
                    foreach (SensitivityRunItem svti in SensitivityRuns)
                    {
                        if (svti.ParameterID == parname)
                        {
                            svti.Mode = SvtMode;
                            svti.NbStep = tabitem[1];
                            svti.Max = tabitem[2];
                            svti.Min = tabitem[3];
                            isInList = true;
                        }
                    }

                    if (!isInList) SensitivityRuns.Add(SensRunItem);
                }
            }
        }

        public override int InitRun(bool serialize, Dictionary<string, Dictionary<string, dynamic[]>> SensAnlysis = null, List<string> SkipOverrideForRuns = null)
        {
            // The aggregated pages accumulate across treatments; forget the last run's.
            OutputTree.Restart();

            #region get items
            string miName, piName, riName, siiName, soiName, viName, exName, idAg, envName;
            BindingList<MultiRunItem> multiRuns = RunItem.Multi.MultiRuns;
            var multiYear = RunItem.Multi.MultiYear;

            if (multiRuns.Count == 0) throw new RunException(RunItem.Name, "the run has no treatment");
            var item = multiRuns[0];
            miName = item.ManagementItem;
            piName = item.ParameterItem;
            riName = RunItem.Name;
            siiName = item.SiteItem;
            soiName = item.SoilItem;
            viName = item.VarietyItem;
            exName = item.ExperimentItem;
            idAg = item.RunIDAgMip;
            envName = item.EnvirotypingItem;
            Mosaic.Orchestration.DeclaredStep.RunComponents = RunItemModeMulti.Components(item.ModelItem);
            Mosaic.Orchestration.StageCalendarRegistry.RunCalendar = item.StageCalendar;

            ManagementItem mi = null;
            CropParameterItem pi = null;
            SiteItem sii = null;
            SoilItem soi = null;
            CropParameterItem vi = null;
            RunItem ru = null;
            EnvirotypingItem enviro = null;
            RunCore.GetItems(riName, miName, piName, siiName, soiName, viName, envName, ref mi, ref pi, ref sii, ref soi, ref vi, ref ru, ref enviro);

            mi = mi.Clone();
            pi = pi.Clone();
            sii = sii.Clone();
            soi = soi.Clone();
            vi = vi.Clone();

            #endregion

            if (RunItem.Multi.MultiYear && RunItem.Multi.FirstYear > RunItem.Multi.LastYear) throw new RunException(RunItem.Name, "First year (" + RunItem.Multi.FirstYear + ") must be <= to last year (" + RunItem.Multi.LastYear + ")");

            BuildSensitivityRuns(SensAnlysis);


            var deltaHeader = BuildDeltaHeader();

            dateTime = DateTime.Now;
            if (OutputTree.Enabled && serialize)
            {
                string path = RunItem.Sensitivity.AbsoluteOutputDirectory + "/" + RunItem.Sensitivity.OutputFileNameWithoutExtension;
                if (Directory.Exists(path)) Directory.Delete(path, true);
                Directory.CreateDirectory(path);
            }

            // Where the day plan goes, announced AFTER the delete above and OUTSIDE its condition, as
            // in the other two modes. This mode called Restart() -- which nulls the plan -- and then
            // never named a directory, so a sensitivity run wrote no output-plan.txt whatever it did.
            OutputTree.PlanGoesTo(
                RunItem.Sensitivity.AbsoluteOutputDirectory + "/" + RunItem.Sensitivity.OutputFileNameWithoutExtension);

            return Math.Max(1, RunItem.Multi.MultiRuns.Count);
        }
        public override void StepRun(bool serialize, int i, 
                                     Dictionary<string, Dictionary<string, double>> VarietalPars = null,
                                     Dictionary<string, Dictionary<string, double>> NonVarietalPars = null,
                                     Dictionary<string, Dictionary<string, dynamic>> SoilParVals = null,
                                     Dictionary<string, Dictionary<int, Dictionary<string, double>>> SoilLayers = null,
                                     Dictionary<string, Dictionary<string, dynamic>> SiteParVals = null,
                                     Dictionary<string, Dictionary<string, dynamic>> ManParVals = null,
                                     Dictionary<string, Dictionary<DateTime, dynamic[]>> ManByDate = null,
                                     Dictionary<string, Dictionary<string, dynamic[]>> ManByGS = null, List<DateTime> DateToPrint = null,  string ItemToRun = "", int iRI = 0, string idAgMip = "")
        {
 
        Warning.fillWarnings();

            BindingList<MultiRunItem> multiRuns = RunItem.Multi.MultiRuns;
            var multiYear = RunItem.Multi.MultiYear;

            #region get items

            string miName, piName, riName, siiName, soiName, viName/*, nviName*/, exName, idAgMip0, envName;
            if (multiRuns.Count == 0) throw new RunException(RunItem.Name, "the run has no treatment");
            var item = multiRuns[i];
            miName = item.ManagementItem;
            piName = item.ParameterItem;
            riName = RunItem.Name;
            siiName = item.SiteItem;
            soiName = item.SoilItem;
            viName = item.VarietyItem;
            exName = item.ExperimentItem;
            idAgMip0 = item.RunIDAgMip;
            envName = item.EnvirotypingItem;
            Mosaic.Orchestration.DeclaredStep.RunComponents = RunItemModeMulti.Components(item.ModelItem);
            Mosaic.Orchestration.StageCalendarRegistry.RunCalendar = item.StageCalendar;

            ManagementItem mi = null;
            CropParameterItem pi = null;
            SiteItem sii = null;
            SoilItem soi = null;
            CropParameterItem vi = null;
            RunItem ri = null;
            EnvirotypingItem env = null;
            RunCore.GetItems(riName, miName, piName, siiName, soiName, viName, envName, ref mi, ref pi, ref sii, ref soi, ref vi, ref ri, ref env);

            mi = mi.Clone();
            pi = pi.Clone();
            sii = sii.Clone();
            soi = soi.Clone();
            vi = vi.Clone();
            #endregion

            var deltaHeader = BuildDeltaHeader();

            var deltaValue = new double[SensitivityRuns.Count];
            int[] index = { 0 };

            if (!multiYear)
            {

                var yy = sii.MaxSowingDate.Year - sii.MinSowingDate.Year;
                mi.SowingDate = new DateTime(mi.SowingDate.Year, mi.SowingDate.Month, mi.SowingDate.Day);
                sii.MinSowingDate = new DateTime(mi.SowingDate.Year, sii.MinSowingDate.Month, sii.MinSowingDate.Day);
                sii.MaxSowingDate = new DateTime(mi.SowingDate.Year + yy, sii.MaxSowingDate.Month, sii.MaxSowingDate.Day);

                var end = false;
                InitStepSensitivity(mi, pi, sii, soi, vi, deltaValue, index);

                var stepIndex = 0;
                while (!end)
                {
                    RunCore.Run(mi, pi, sii, soi, vi, ri, env);
                    var deltaSensitivity = "";

                    index[0] = 0;
                    SensitivityRuns.Iterate(
                        item =>
                        {
                            deltaValue[index[0]] = item.GetValue(mi, pi, sii, soi, vi);
                            deltaSensitivity += item.GetHeader() + "_" + Math.Round(deltaValue[index[0]], 4) + "_";
                            ++index[0];
                        });

                    if (OutputTree.Enabled)
                    {
                        var dailyOutputFileNameWithoutExtension = OutputPatternVarDef.OutputPatternValue(dailyOutputPattern, miName, piName, riName, siiName, soiName,
                            viName, exName, envName, idAgMip0);
                        dailyOutputFileNameWithoutExtension = dailyOutputFileNameWithoutExtension.Replace(VarDeltaSensitivity, deltaSensitivity);
                        dailyOutputFileNameWithoutExtension = dailyOutputFileNameWithoutExtension.Replace(RunItemModeMulti.VarMultiYearSowingYear, "");
                        var multiOutputFileNameWithoutExtension = OutputPatternVarDef.OutputPatternValue(RunItem.Multi.DailyOutputPattern, miName, piName, riName, siiName, soiName,
                            viName, exName, envName, idAgMip0);
                        multiOutputFileNameWithoutExtension = multiOutputFileNameWithoutExtension.Replace(RunItemModeMulti.VarMultiYearSowingYear, "");

                        // Straight to the tree: a tree view has no other output. A stacked view
                        // (AgMIP) went through extractors removed with the legacy output layer; that branch could only throw.
                        OutputTree.Write(
                                     RunCore.RunInstance,
                                     RunItem.Sensitivity.AbsoluteOutputDirectory + "/" + RunItem.Sensitivity.OutputFileNameWithoutExtension,
                                     multiOutputFileNameWithoutExtension + "_" + dailyOutputFileNameWithoutExtension);
                    }

                    end = Increment(stepIndex, mi, pi, sii, soi, vi);
                    ++stepIndex;
                }
            }
            else
            {

                var firstYear = RunItem.Multi.FirstYear;
                var lastYear = RunItem.Multi.LastYear;

                for (var j = firstYear; j <= lastYear; ++j)
                {
                    foreach (var dateApp in mi.DateApplications)
                    {
                        dateApp.Date = new DateTime(j + (dateApp.Date.Year - mi.SowingDate.Year), dateApp.Date.Month, dateApp.Date.Day);
                    }

                    var yy = sii.MaxSowingDate.Year - sii.MinSowingDate.Year;
                    mi.SowingDate = new DateTime(j, mi.SowingDate.Month, mi.SowingDate.Day);
                    sii.MinSowingDate = new DateTime(j, sii.MinSowingDate.Month, sii.MinSowingDate.Day);
                    sii.MaxSowingDate = new DateTime(j + yy, sii.MaxSowingDate.Month, sii.MaxSowingDate.Day);

                    var end = false;
                    InitStepSensitivity(mi, pi,sii, soi, vi, deltaValue, index);

                    var stepIndex = 0;

                    while (!end)
                    {
                        RunCore.Run(mi, pi, sii, soi, vi, ri, env);
                        var deltaSensitivity = "";

                        index[0] = 0;
                        var index0 = index[0];
                        SensitivityRuns.Iterate(
                            delegate (SensitivityRunItem item)
                            {
                                deltaValue[index0] = item.GetValue(mi, pi,sii, soi, vi);
                                deltaSensitivity += item.GetHeader() + "_" + Math.Round(deltaValue[index[0]], 4) + "_";
                                ++index0;

                            });

                        if (OutputTree.Enabled)
                        {
                            var dailyOutputFileNameWithoutExtension = OutputPatternVarDef.OutputPatternValue(dailyOutputPattern, miName, piName, riName, siiName, soiName,
                                viName, exName, envName, idAgMip0);
                            dailyOutputFileNameWithoutExtension = dailyOutputFileNameWithoutExtension.Replace(VarDeltaSensitivity, deltaSensitivity);
                            dailyOutputFileNameWithoutExtension = dailyOutputFileNameWithoutExtension.Replace(RunItemModeMulti.VarMultiYearSowingYear, "");
                            var multiOutputFileNameWithoutExtension = OutputPatternVarDef.OutputPatternValue(RunItem.Multi.DailyOutputPattern, miName, piName, riName, siiName, soiName,
                                viName, exName, envName, idAgMip0);
                            multiOutputFileNameWithoutExtension = multiOutputFileNameWithoutExtension.Replace(RunItemModeMulti.VarMultiYearSowingYear, "");

                            // Straight to the tree, like the other two run modes.
                            OutputTree.Write(
                                         RunCore.RunInstance,
                                         RunItem.Sensitivity.AbsoluteOutputDirectory + "/" + RunItem.Sensitivity.OutputFileNameWithoutExtension,
                                         multiOutputFileNameWithoutExtension + "_" + dailyOutputFileNameWithoutExtension);
                        }

                        end = Increment(stepIndex, mi, pi, sii, soi, vi);
                        ++stepIndex;
                    }
                }
            }
        }
	

    

        private void InitStepSensitivity(ManagementItem mi, CropParameterItem pi, SiteItem sii, SoilItem soi, 
            CropParameterItem vi, double[] deltaValue, int[] index)
        {
            if (oneByOne)
            {
                foreach (var sri in SensitivityRuns)
                {
                    var initialValue = sri.GetValue(mi, pi,sii, soi, vi);
                    sri.InitialValue = initialValue;
                    sri.Step = 0;
                    sri.SetValue(mi, pi,sii, soi, vi, initialValue);
                    deltaValue[index[0]] = initialValue;
                }

            }
            else if (isVectorOneByOne)
            {
                foreach (var sri in SensitivityRuns)
                {
                    foreach (string parname in SensAnlysisVector.Keys)
                    {

                        if (parname == sri.ParameterID)
                        {

                            var initialValue = sri.GetValue(mi, pi,sii, soi, vi);
                            sri.Step = 0;
                            sri.InitialValue = initialValue;
                            sri.SetValue(mi, pi,sii, soi, vi, initialValue);
                            deltaValue[index[0]] = initialValue;
                        }
                    }
                }
            }
            else if (isVector)
            {
                foreach (var sri in SensitivityRuns)
                {
                    foreach (string parname in SensAnlysisVector.Keys) {

                        if (parname==sri.ParameterID) {

                            var initialValue = SensAnlysisVector[parname][0];
                            sri.InitialValue = initialValue;
                            sri.SetValue(mi, pi,sii, soi, vi, initialValue);
                            deltaValue[index[0]] = initialValue;
                        }
                    }
                }
            }
            else
            {
                foreach (var sri in SensitivityRuns)
                {
                    var initialValue = sri.GetValue(mi, pi,sii, soi, vi);
                    sri.InitialValue = initialValue;
                    sri.SetStep(0, mi, pi,sii, soi, vi);
                    deltaValue[index[0]] = sri.InitialValue;
                }
            }
        }

        
        private bool Increment(int stepIndex, ManagementItem mi, CropParameterItem pi, SiteItem sii, SoilItem soi, CropParameterItem vi)
        {
            if (oneByOne)
            {
                var sensitivityRunCount = SensitivityRuns.Count;
                var found = false;
                var i = 0;
                while (!found && i < sensitivityRunCount)
                {
                    var sensitivityRun = SensitivityRuns[i];
                    var sensitivityRunNbStep = sensitivityRun.NbStep;
                    if (stepIndex < sensitivityRunNbStep)
                    {
                        sensitivityRun.SetStep(stepIndex, mi, pi,sii, soi, vi);
                        found = true;
                    }
                    else
                    {
                        if (stepIndex == sensitivityRunNbStep)
                        {
                            sensitivityRun.SetValue(mi, pi,sii, soi, vi, sensitivityRun.InitialValue);
                        }
                        stepIndex -= sensitivityRunNbStep;
                    }
                    ++i;
                }
                return !found;
            }
            else if (isVectorOneByOne)
            {
                var sensitivityRunCount = SensitivityRuns.Count;
                var found = false;
                var i = 0;
                while (!found && i < sensitivityRunCount)
                {
                    var sensitivityRun = SensitivityRuns[i];
                    string parname = sensitivityRun.ParameterID;

                    var sensitivityRunNbStep = SensAnlysisVector[parname].Length;
                    if (stepIndex < sensitivityRunNbStep)
                    {
                        sensitivityRun.SetStep(stepIndex, mi, pi,sii, soi, vi, SensAnlysisVector[parname]);
                        found = true;
                    }
                    else
                    {
                        if (stepIndex == sensitivityRunNbStep)
                        {
                            sensitivityRun.SetValue(mi, pi,sii, soi, vi, sensitivityRun.InitialValue);
                        }
                        stepIndex -= sensitivityRunNbStep;
                    }
                    ++i;
                }
                return !found;
            }
            else if (isVector)
            {

                var end = true;
                var i = SensitivityRuns.Count - 1;

                while (i >= 0 && end)
                {
                    var sensitivityRun = SensitivityRuns[i];
                    var sensitivityRunStep = sensitivityRun.Step;

                    string parname = sensitivityRun.ParameterID;

                    if (sensitivityRunStep == SensAnlysisVector[parname].Length - 1)
                    {
                        sensitivityRun.SetStep(0, mi, pi,sii, soi, vi, SensAnlysisVector[parname]);
                    }
                    else
                    {
                        sensitivityRun.SetStep(sensitivityRunStep + 1, mi, pi,sii, soi, vi, SensAnlysisVector[parname]);
                        end = false;
                    }
                    --i;
                }
                return end;

            }
            else
            {
                var end = true;
                var i = SensitivityRuns.Count - 1;

                while (i >= 0 && end)
                {
                    var sensitivityRun = SensitivityRuns[i];
                    var sensitivityRunStep = sensitivityRun.Step;
                    if (sensitivityRunStep == sensitivityRun.NbStep - 1)
                    {
                        sensitivityRun.SetStep(0, mi, pi,sii, soi, vi);
                    }
                    else
                    {
                        sensitivityRun.SetStep(sensitivityRunStep + 1, mi, pi,sii, soi, vi);
                        end = false;
                    }
                    --i;
                }
                return end;
            }
        }

        public override void EndRun(bool serialize)
        {
            // First, so everything that reads the metadata page reads the run's real duration.
            OutputTree.Complete();

            // Nothing to end on a tree-writing version: OutputTree wrote each treatment's files as it
            // went, and the aggregated ones are appended to rather than assembled here. It built a
            // delta header for the summary line it no longer writes.
        }

        public override void ExportRun()
        {
            OutputTree.Finish(
                RunCore.RunInstance,
                Path.Combine(RunItem.Sensitivity.AbsoluteOutputDirectory,
                             RunItem.Sensitivity.OutputFileNameWithoutExtension));
        }

        #endregion

        #region output path

        public override string OutputFileNameWithoutExtension
        {
            get
            {
                var runs = RunItem.Multi;
                return OutputPatternVarDef.OutputPatternValue(OutputPattern, runs.Shared(t => t.ManagementItem), runs.Shared(t => t.ParameterItem), RunItem.Name,
                    runs.Shared(t => t.SiteItem), runs.Shared(t => t.SoilItem), runs.Shared(t => t.VarietyItem),
                    runs.Shared(t => t.ExperimentItem), runs.Shared(t => t.EnvirotypingItem), runs.Shared(t => t.RunIDAgMip));
            }
        }

        #endregion

        #region mode definition

        public override string ModeID
        {
            get { return "Sensitivity"; }
        }

        #endregion
    }
}
    #endregion
