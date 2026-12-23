using System;
using System.ComponentModel;
using System.Xml.Serialization;
using Mosaic.Outputs;
using Mosaic.Project;
using System.Collections.Generic;
using System.Linq;
using System.IO;

namespace Mosaic.Runs
{
    [Serializable]
    public class MultiRunItem : Child<int>
    {
        #region override normal items definition

        private string managementItem;
        private string parameterItem;
        private string siteItem;
        private string soilItem;
        private string varietyItem;
        private string experimentItem;
        private string runIDAgMip;
        private string envirotypingItem;
        private string modelItem;

        public string RunIDAgMip
        {
            get { return runIDAgMip; }
            set { this.SetObject(ref runIDAgMip, ref value, "RunIDAgMip"); }
        }

        public string ManagementItem
        {
            get { return managementItem; }
            set { this.SetObject(ref managementItem, ref value, "ManagementItem"); }
        }

        public string ParameterItem
        {
            get { return parameterItem; }
            set { this.SetObject(ref parameterItem, ref value, "ParameterItem"); }
        }

        public string EnvirotypingItem
        {
            get { return envirotypingItem; }
            set { this.SetObject(ref envirotypingItem, ref value, "EnvirotypingItem"); }
        }

        /// <summary>The .model.xml this treatment runs; empty for the project's.</summary>
        public string ModelItem
        {
            get { return modelItem; }
            set { this.SetObject(ref modelItem, ref value, "ModelItem"); }
        }

        /// <summary>The stage calendar this treatment names the stages in; empty for its species'.</summary>
        public string StageCalendar
        {
            get { return stageCalendar; }
            set { this.SetObject(ref stageCalendar, ref value, "StageCalendar"); }
        }

        private string stageCalendar = "";

        public string SiteItem
        {
            get { return siteItem; }
            set { this.SetObject(ref siteItem, ref value, "SiteItem"); }
        }
        public string SoilItem
        {
            get { return soilItem; }
            set { this.SetObject(ref soilItem, ref value, "SoilItem"); }
        }

        public string VarietyItem
        {
            get { return varietyItem; }
            set { this.SetObject(ref varietyItem, ref value, "VarietyItem"); }
        }

        public string ExperimentItem
        {
            get { return experimentItem; }
            set { this.SetObject(ref experimentItem, ref value, "ExperimentItem"); }
        }

        #endregion

        private RunItemModeMulti RunItemModeMultiParent
        {
            get { return Parent.Cast<RunItemModeMulti>(); }
        }

        [XmlIgnore]
        public string DailyOutputFileName
        {
            get 
            {
                var outputFileName = OutputPatternVarDef.OutputPatternValue(RunItemModeMultiParent.DailyOutputPattern, ManagementItem, ParameterItem, 
                    RunItemModeMultiParent.RunItem.Name, SiteItem, SoilItem, VarietyItem, /*ParameterGlobItemSelected,*/ 
                    ExperimentItem, EnvirotypingItem, RunIDAgMip);
                outputFileName = outputFileName.Replace(RunItemModeMulti.VarMultiYearSowingYear, (RunItemModeMultiParent.MultiYear) ? "yyyy" : "");
                return outputFileName;
            }
        }

        public MultiRunItem()
        {
            ManagementItem = "";
            ParameterItem = "";
            SiteItem = "";
            SoilItem = "";
            VarietyItem = "";
            runIDAgMip = "";
            EnvirotypingItem = "";
        }

        #region IProjectItem Members

        public override bool NotifyPropertyChanged(String info)
        {
            if (RunItemModeMultiParent != null && RunItemModeMultiParent.RunItem != null && RunItemModeMultiParent.RunItem.ProjectDataFileParent != null) RunItemModeMultiParent.RunItem.ProjectDataFileParent.IsModified = true;
            if (base.NotifyPropertyChanged(info))
            {
                if (info != "DailyOutputFileName")
                {
                    NotifyPropertyChanged("DailyOutputFileName");
                }
                return true;
            }
            return false;
        }

        public override void CheckWarnings()
        {

        }

        #endregion
    }

    [Serializable]
    public class RunItemModeMulti : RunItemModeContainer1Child<MultiRunItem, int>
    {
        /// <summary>A .model.xml a run names, made absolute against the project; null for none.</summary>
        internal static string Components(string named) =>
            string.IsNullOrWhiteSpace(named) || named.Trim() == "?" ? null : ProjectFile.This.GetAbsoluteFileName(named.Trim());

        public static readonly string VarMultiYearSowingYear = "$(MultiYear?SowingYear)";

        /// <summary>
        /// The same day and month, in another year -- clamped to the last day of that month.
        ///
        /// <para><b>29 February is why this exists.</b> Rebasing a date onto a non-leap year with
        /// <c>new DateTime(year, 2, 29)</c> throws ArgumentOutOfRangeException: "Year, Month, and Day
        /// parameters describe an un-representable DateTime." A multi-year run whose sowing date, or
        /// any of whose management applications, fell on a 29 February died on the first common year
        /// in the range.</para>
        ///
        /// <para><b>Three guards tried to cover it and all three asked the wrong date.</b> They read
        /// <c>mi.SowingDate.Month == 2</c> and then rebuilt <c>sii.MinSowingDate</c> or
        /// <c>sii.MaxSowingDate</c> -- so a 29 February that was not the SOWING date slipped straight
        /// through, and a 29 March was clamped to the 28th when sowing happened to be in February. The
        /// management applications had no guard at all.</para>
        /// </summary>
        private static DateTime InYear(DateTime date, int year) =>
            new DateTime(year, date.Month, Math.Min(date.Day, DateTime.DaysInMonth(year, date.Month)));
        private string dailyOutputPattern;
        private bool multiYear;
        private int firstYear;
        private int lastYear;
        private DateTime dateTime;

        public RunItemModeMulti()
        {
            DailyOutputPattern = OutputPatternVarDef.VarVVer + OutputPatternVarDef.VarManagementItem + "_" + VarMultiYearSowingYear;
            OutputPattern = OutputPatternVarDef.VarVVer + OutputPatternVarDef.VarRunItem;
        }

        #region multi mode parameters

        [XmlIgnore]
        public BaseBindingList<MultiRunItem> MultiRuns
        {
            get { return BindingItems1; }
        }

        [Browsable(false)]
        public MultiRunItem[] MultiRunsArray
        {
            get { return BindingItemsArray1; }
            set { BindingItemsArray1 = value; }
        }

        public string DailyOutputPattern
        {
            get { return dailyOutputPattern; }
            set
            {
                if (this.SetObject(ref dailyOutputPattern, ref value, "DailyOutputPattern"))
                {
                    if (RunItem != null) RunItem.NotifyPropertyChanged(ModeID + "DailyOutputPattern");
                }
            }
        }

        public bool MultiYear
        {
            get { return multiYear; }
            set
            {
                if (this.SetStruct(ref multiYear, ref value, "MultiYear"))
                {
                    foreach (var runItem in MultiRuns)
                    {
                        runItem.NotifyPropertyChanged("DailyOutputFileName");
                    }
                }
            }
        }

        public int FirstYear
        {
            get { return firstYear; }
            set { this.SetStruct(ref firstYear, ref value, "FirstYear"); }
        }

        public int LastYear
        {
            get { return lastYear; }
            set { this.SetStruct(ref lastYear, ref value, "LastYear"); }
        }

        private bool saveZip;

        /// <summary>Whether the run's outputs are written as one zip (<c>run.zip</c> of the experiment document).</summary>
        public bool SaveZip
        {
            get { return saveZip; }
            set { this.SetStruct(ref saveZip, ref value, "SaveZip"); }
        }

        #endregion

        #region iterate definition

        public override int InitRun(bool serialize, Dictionary<string, Dictionary<string, dynamic[]>> SensAnlysis = null, List<string> SkipOverrideForRuns = null)
        {
            if (multiYear && firstYear > lastYear) throw new RunException(RunItem.Name, "First year (" + firstYear + ") must be <= to last year (" + lastYear + ")");

            // Said here rather than by DateTime three calls deeper. A multi-year run rebases every
            // sowing date onto each year of the range, so a year that is not a year fails as
            // "Year must be between 1 and 9999. (Parameter 'year')" -- which names neither the field
            // that is wrong nor the run it belongs to. Zero is the default of an unfilled box, and it
            // is the value that got here.
            if (multiYear && (firstYear < 1 || lastYear > 9999))
                throw new RunException(RunItem.Name,
                    "Multi-year sowing years must be real years: got first = " + firstYear
                    + ", last = " + lastYear + ". They are calendar years, matching the weather file "
                    + "-- 1992 and 1996, not 0 and 0 or 1 and 2.");

            if (MultiRuns.Count == 0) throw new RunException(RunItem.Name, "the run has no treatment");

            // The aggregated pages accumulate across treatments; forget the last run's.
            OutputTree.Restart();


            //TR - 06/22
            dateTime = DateTime.Now;
            if (OutputTree.Enabled && serialize)
            {
                string path = RunItem.Multi.AbsoluteOutputDirectory + "/" + RunItem.Multi.OutputFileNameWithoutExtension;
                if (Directory.Exists(path)) Directory.Delete(path, true);
                Directory.CreateDirectory(path);
            }

            // Where the day plan goes, announced AFTER the delete above and OUTSIDE its condition.
            //
            // After, because the plan is written the moment the orchestrator is built -- before the
            // first day -- and announced any earlier the file would be swept away with the previous
            // run's tree. Outside, because a run that writes no tree still has a day worth reading,
            // and this is the one artefact that survives a run which throws on its first morning.
            OutputTree.PlanGoesTo(
                RunItem.Multi.AbsoluteOutputDirectory + "/" + RunItem.Multi.OutputFileNameWithoutExtension);

            return MultiRuns.Count;
        }
        //public override void StepRun(bool serialize, int i, string variety = null, string parameterName = null, double parameterValue = 0)
        public override void StepRun(bool serialize, int i, Dictionary<string, Dictionary<string, double>> VarietalPars, Dictionary<string, Dictionary<string, double>> NonVarietalPars,
                                    Dictionary<string, Dictionary<string, dynamic>> SoilParVals,
                                     Dictionary<string, Dictionary<int, Dictionary<string, double>>> SoilLayers, Dictionary<string, Dictionary<string, dynamic>> SiteParVals,
                                     Dictionary<string, Dictionary<string, dynamic>> ManParVals = null,
                                     Dictionary<string, Dictionary<DateTime, dynamic[]>> ManByDate = null,
                                     Dictionary<string, Dictionary<string, dynamic[]>> ManByGS = null, List<DateTime> DateToPrint = null,
                                      string ItemToRun = "", int iRI = 0, string idAgMip = "")
        {
            Warning.fillWarnings();
            if (ItemToRun == "" || ItemToRun == null) iRI = i;

            #region get items
            string miName, piName, riName, siiName, soiName, viName, exName, idAgMip0, envName;
            var item = MultiRuns[/*i*/iRI];
            miName = item.ManagementItem;
            piName = item.ParameterItem;
            riName = RunItem.Name;
            siiName = item.SiteItem;
            soiName = item.SoilItem;
            viName = item.VarietyItem;
            exName = item.ExperimentItem;
            idAgMip0 = item.RunIDAgMip;
            envName = item.EnvirotypingItem;
            Mosaic.Orchestration.DeclaredStep.RunComponents = Components(item.ModelItem);
            Mosaic.Orchestration.StageCalendarRegistry.RunCalendar = item.StageCalendar;
            Mosaic.Orchestration.DeclaredStep.RunLabel = idAgMip0;
            Mosaic.Orchestration.DeclaredStep.TablePerTreatment = true;
            ManagementItem mi = null;
            CropParameterItem pi = null;
            SiteItem sii = null;
            SoilItem soi = null;
            CropParameterItem vi = null;
            RunItem ru = null;
            EnvirotypingItem env = null;
            RunCore.GetItems(riName, miName, piName, siiName, soiName, viName, envName,
                ref mi, ref pi, ref sii, ref soi, ref vi, ref ru, ref env);

            #endregion

            // The eight override families, applied to the items just resolved.
            ParameterOverrides.ApplyTo(
                mi, miName, pi, piName, sii, siiName, soi, soiName, vi, viName,
                VarietalPars, NonVarietalPars, SoilParVals, SoilLayers, SiteParVals,
                ManParVals, ManByDate, ManByGS);

            if (!multiYear)
            {

                var yy = sii.MaxSowingDate.Year - sii.MinSowingDate.Year;
                // Same clamp as the multi-year loop: MinSowingDate is rebased onto the SOWING year,
                // which need not be leap even when the site's own year was.
                sii.MinSowingDate = InYear(sii.MinSowingDate, mi.SowingDate.Year);
                sii.MaxSowingDate = InYear(sii.MaxSowingDate, mi.SowingDate.Year + yy);

                var dailyOutputFileNamewithoutExtension = OutputPatternVarDef.OutputPatternValue(dailyOutputPattern, miName, piName, riName, siiName, soiName,
                        viName, exName, envName, idAgMip0);
                dailyOutputFileNamewithoutExtension = dailyOutputFileNamewithoutExtension.Replace(VarMultiYearSowingYear, "");
                string path = AbsoluteOutputDirectory + "/" + RunItem.Multi.OutputFileNameWithoutExtension;
                ResolvedRun.Destination = (path, dailyOutputFileNamewithoutExtension);

                RunCore.Run(mi, pi, sii, soi, vi, ru, env);

                // Straight to the tree: a tree view has no other output at all. A stacked
                // view (AgMIP) assembled one document in memory through extractors removed with the legacy output layer;
                // that branch could only throw, and is gone.
                if (OutputTree.Enabled)
                    OutputTree.Write(RunCore.RunInstance, path, dailyOutputFileNamewithoutExtension);
            }
            else
            {
                mi = mi.Clone();


                for (var j = firstYear; j <= lastYear; ++j)
                {
                    foreach (var dateApp in mi.DateApplications)
                    {
                        dateApp.Date = InYear(dateApp.Date, j + (dateApp.Date.Year - mi.SowingDate.Year));
                    }

                    var yy = sii.MaxSowingDate.Year - sii.MinSowingDate.Year;

                    mi.SowingDate = InYear(mi.SowingDate, j);
                    sii.MinSowingDate = InYear(sii.MinSowingDate, j);
                    sii.MaxSowingDate = InYear(sii.MaxSowingDate, j + yy);

                    var dailyOutputFileNamewithoutExtension = OutputPatternVarDef.OutputPatternValue(dailyOutputPattern, miName, piName, riName, siiName, soiName,
                            viName, exName, envName, idAgMip0);
                    dailyOutputFileNamewithoutExtension = dailyOutputFileNamewithoutExtension.Replace(VarMultiYearSowingYear, "");
                    dailyOutputFileNamewithoutExtension = dailyOutputFileNamewithoutExtension.Replace(VarMultiYearSowingYear, sii.MinSowingDate.Year.ToString());
                    string path = AbsoluteOutputDirectory + "/" + RunItem.Multi.OutputFileNameWithoutExtension;
                    // As above; the file name carries the year, which is the only difference.
                    ResolvedRun.Destination = (path, dailyOutputFileNamewithoutExtension + "_" + j);

                    RunCore.Run(mi, pi, sii, soi, vi, ru, env);
                    if (OutputTree.Enabled)
                        OutputTree.Write(RunCore.RunInstance, path, dailyOutputFileNamewithoutExtension + "_" + j);
                }
            }
        }

        public override void ExportRun()
        {
            // The tree is already on disk, page by page; all that is left is to pack it.
            OutputTree.Finish(
                RunCore.RunInstance,
                Path.Combine(RunItem.Multi.AbsoluteOutputDirectory,
                             RunItem.Multi.OutputFileNameWithoutExtension));
        }

        public override void EndRun(bool serialize)
        {
            // First, so everything that reads the metadata page reads the run's real duration.
            OutputTree.Complete();

            // Two branches stood here, one per tree-writing version, each computing an output path
            // that nobody read. The tree is written as the run goes and packed by ExportRun.
        }

        #endregion

        #region output path

        public override string OutputFileNameWithoutExtension
        {
            get
            {
                return OutputPatternVarDef.OutputPatternValue(OutputPattern, Shared(t => t.ManagementItem), Shared(t => t.ParameterItem), RunItem.Name,
                    Shared(t => t.SiteItem), Shared(t => t.SoilItem), Shared(t => t.VarietyItem),
                    Shared(t => t.ExperimentItem), Shared(t => t.EnvirotypingItem), Shared(t => t.RunIDAgMip));
            }
        }

        /// <summary>What every treatment of the run says alike — what the run's own folder can be named after; empty when they differ.</summary>
        internal string Shared(Func<MultiRunItem, string> of)
        {
            var values = MultiRuns.Select(of).Distinct().Take(2).ToList();
            return values.Count == 1 ? values[0] : "";
        }


        #endregion 

        #region mode definition

        public override string ModeID
        {
            get { return "Multi"; }
        }

        #endregion 
    }
}