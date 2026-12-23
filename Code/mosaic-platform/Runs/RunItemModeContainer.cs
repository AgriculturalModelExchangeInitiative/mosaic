using Mosaic.Outputs;
using Mosaic.Project;
using Mosaic.Simulation;

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Xml.Linq;
using System.Xml.Serialization;

namespace Mosaic.Runs
{
    public static class OutputPatternVarDef 
    {
        public const string AgMipID = "$(RunIDAgMip)";
        public const string VarVVer= "$(vVer_)";
        public const string VarManagementItem = "$(ManagementName)";
        public const string VarParameterItem = "$(NonVarietalParametersName)";
        public const string VarRunItem = "$(RunName)";
        public const string VarSiteItem = "$(SiteName)";
        public const string VarSoilItem = "$(SoilName)";
        public const string VarVarietyItem = "$(VarietyName)";
        public const string VarExperimentItem = "$(ExperimentName)";
        public const string VarEnvirotypingItem = "$(EnvirotypingName)";

        private const string ValVVer = "Daily_";

        public static string OutputPatternValue(string pattern, string miName, string piName, string riName, string siiName, string soiName, string viName, string exName, string envName, string idAgMip)
        {
            var value = pattern.Replace(VarVVer, ValVVer);
            value = value.Replace(AgMipID, (!String.IsNullOrEmpty(idAgMip)) ? idAgMip : "(RunIDAgMip?)");
            value = value.Replace(VarManagementItem, (!String.IsNullOrEmpty(miName)) ? miName : "(Management?)");
            value = value.Replace(VarParameterItem, (!String.IsNullOrEmpty(piName)) ? piName : "(Non-varietal parameters?)");
            value = value.Replace(VarRunItem, (!String.IsNullOrEmpty(riName)) ? riName : "(Element?)");
            value = value.Replace(VarSiteItem, (!String.IsNullOrEmpty(siiName)) ? siiName : "(Site?)");
            value = value.Replace(VarSoilItem, (!String.IsNullOrEmpty(soiName)) ? soiName : "(Soil?)");
            value = value.Replace(VarVarietyItem, (!String.IsNullOrEmpty(viName)) ? viName : "(Variety?)");
            value = value.Replace(VarExperimentItem, (!String.IsNullOrEmpty(exName)) ? exName : "(Experiment?)");
            value = value.Replace(VarEnvirotypingItem, (!String.IsNullOrEmpty(envName)) ? envName : "(Envirotyping?)");
            return value;
        }
    }

    public static class RunCore
    {
        public static readonly Run RunInstance = new Run();

        public static bool RunFinished = false;

        /// <summary>The items a treatment names, as the project holds them; a name it does not hold is refused.</summary>
        public static void GetItems(string runItemName,
            string miName, string piName, string siiName, string soiName, string viName, string envName,
            ref ManagementItem mi, ref CropParameterItem pi, ref SiteItem sii, ref SoilItem soi, ref CropParameterItem vi, ref RunItem ru, ref EnvirotypingItem env)
        {
            mi = ProjectFile.This.FileContainer.ManagementFile[miName];
            if (mi == null) throw new Exception("Management File is missing");
            sii = ProjectFile.This.FileContainer.SiteFile[siiName];
            if (sii == null) throw new Exception("Site File is missing");
            soi = ProjectFile.This.FileContainer.SoilFile[soiName];
            if (soi == null) throw new Exception("Soil File is missing");
            ru = ProjectFile.This.FileContainer.RunFile[runItemName];
            if (ru == null) throw new Exception("Run File is missing");
            env = ProjectFile.This.FileContainer.EnvirotypingFile[envName];
            if (env == null) throw new Exception("Envirotyping File is missing");
            pi = ProjectFile.This.FileContainer.NonVarietyFile[piName];
            vi = ProjectFile.This.FileContainer.VarietyFile[viName];
            if (vi == null) throw new Exception("Varietal File is missing");

            if (mi == null) throw new RunException(runItemName, "Management not found: " + miName);
            if (pi == null) throw new RunException(runItemName, "Parameter not found: " + piName);
            if (sii == null) throw new RunException(runItemName, "Site not found: " + siiName);
            if (soi == null) throw new RunException(runItemName, "Soil not found: " + soiName);
            if (vi == null) throw new RunException(runItemName, "Variety not found: " + viName);
        }

        /// <summary>
        /// Run one treatment. Its files are written by the run mode afterwards (<see cref="OutputTree.Write"/>); the
        /// one stacked document this used to hand back came from extractors removed with the legacy output layer.
        /// </summary>
        internal static void Run(
            ManagementItem mi,
            CropParameterItem pi,
            SiteItem sii,
            SoilItem soi,
            CropParameterItem vi,
            RunItem ri,
            EnvirotypingItem env)
        {
            RunInstance.Start(vi, soi, sii, mi, pi, ri, env);
            RunCore.RunFinished = true;
        }

    }

    public interface IRunItemModeContainer : IWithPath, IProjectItem
    {
        string OutputDirectory { get; set; }

        string OutputPattern { get; set; }

        [XmlIgnore]
        string OutputPath { get; } 

        [XmlIgnore]
        string AbsoluteOutputPath { get; }

        [XmlIgnore]
        string AbsoluteOutputDirectory { get; set; }

        [XmlIgnore]
        string OutputFileName { get; }

        [XmlIgnore]
        string OutputFileNameWithoutExtension {
            get;
        }


        int InitRun(bool serialize, Dictionary<string, Dictionary<string, dynamic[]>> SensAnlysis = null, List<string> SkipOverrideForRuns = null);
        void StepRun(bool serialize, int i,  
                     Dictionary<string, Dictionary<string, double>> VarietalPars=null,
                     Dictionary<string, Dictionary<string, double>> NonVarietalPars=null,
                     Dictionary<string, Dictionary<string, dynamic>> SoilParVals = null,
                     Dictionary<string, Dictionary<int, Dictionary<string, double>>> SoilLayers=null,
                     Dictionary<string, Dictionary<string, dynamic>> SiteParVals=null,
                     Dictionary<string, Dictionary<string, dynamic>> ManParVals=null,
                     Dictionary<string, Dictionary<DateTime, dynamic[]>> ManByDate = null,
                     Dictionary<string, Dictionary<string, dynamic[]>> ManByGS=null, List<DateTime> DateToPrint=null
                    , string ItemToRun = "", int iRI = 0, string idAgMip = "");
        
        void EndRun(bool serialize);

        void ExportRun();

        [XmlIgnore]
        RunItem RunItem { get; set; }

        string ModeID
        {
            get;
        }
    }

    [Serializable]
    public class RunItemModeContainer1ChildKeyGenerator<TChildType, TChildKey> : ChildKeyGeneratorSorted<TChildType, TChildKey>
        where TChildKey : IComparable
        where TChildType : IChild<TChildKey>, new()
    {
        public override bool Selectable
        {
            get { return false; }
        }

        public override bool  Sorted
        {
            get { return false; }
        }

        public override bool  NullSelectable
        {
            get { return false; }
        }

        public override string  KeyPropertyName
        {
	        get { throw new NotImplementedException(); }
        }

        public override Func<TChildType,TChildKey>  KeySelector
        {
	        get { throw new NotImplementedException(); }
        }

        public override Func<TChildType, TChildKey, TChildKey> KeySetter
        {
	        get { throw new NotImplementedException(); }
        }

        public override void CreateNullSelectable(BaseBindingList<TChildType> selectable)
        {
 	        throw new NotImplementedException();
        }
    }

    [Serializable]
    public abstract class RunItemModeContainer1Child<TChildType, TChildKey>
        : Parent1Child<TChildType, TChildKey, RunItemModeContainer1ChildKeyGenerator<TChildType, TChildKey>>, IRunItemModeContainer
        where TChildKey : IComparable
        where TChildType : IChild<TChildKey>, new()
    {

        protected RunItemModeContainer1Child()
        {
            outputDirectory = "?";
            BindingItems1.ListChanged += BindingItems1ListChanged;
        }

        void BindingItems1ListChanged(object sender, ListChangedEventArgs e)
        {
            if (e.ListChangedType != ListChangedType.Reset)
            {
                if (RunItem != null && RunItem.ProjectDataFileParent != null) RunItem.ProjectDataFileParent.IsModified = true;
            }
        }

        #region IRunItemModeContainer Members

        private string outputDirectory;
        private string outputPattern;

        public string OutputDirectory
        {
            get { return outputDirectory; }
            set
            {
                if (this.SetObject(ref outputDirectory, ref value, "OutputDirectory"))
                {
                    if (RunItem != null) RunItem.NotifyPropertyChanged(ModeID + "OutputDirectory");
                }
            }
        }

        public string OutputPattern
        {
            get { return outputPattern; }
            set
            {
                if (this.SetObject(ref outputPattern, ref value, "OutputPattern"))
                {
                    if (RunItem != null) RunItem.NotifyPropertyChanged(ModeID + "OutputFileName");
                }
            }
        }

        [XmlIgnore]
        public string OutputPath
        {
            get { return OutputDirectory + "\\" + OutputFileName; }
        }

        [XmlIgnore]
        public string AbsoluteOutputPath
        {
            get
            {
                var referenceAbsoluteFile = GetReferenceAbsoluteFileName();
                return FileHelper.GetAbsolute(referenceAbsoluteFile, OutputPath);
            }
        }

        [XmlIgnore]
        public string AbsoluteOutputDirectory
        {
            get
            {
                var referenceAbsoluteFile = GetReferenceAbsoluteFileName();
                return FileHelper.GetAbsolute(referenceAbsoluteFile, OutputDirectory);
            }
            set
            {
                var referenceAbsoluteFile = GetReferenceAbsoluteFileName();
                OutputDirectory = FileHelper.GetRelative(referenceAbsoluteFile, value);
            }
        }

        [XmlIgnore]
        public string OutputFileName
        {
            get { return OutputFileNameWithoutExtension; }
        }

        [XmlIgnore]
        public abstract string OutputFileNameWithoutExtension
        {
            get;
        }


        private static string GetReferenceAbsoluteFileName()
        {
            var simpleRunFile = (ProjectFile.This != null) ? ProjectFile.This.FileContainer.RunFile : null;
            var referenceFile = (simpleRunFile != null) ? simpleRunFile.AbsoluteFileName : null;
            return referenceFile;
        }

        public abstract int InitRun(bool serialize, Dictionary<string, Dictionary<string, dynamic[]>> SensAnlysis = null, List<string> SkipOverrideForRuns = null);
        public abstract void StepRun(bool serialize, int i,
                                     Dictionary<string, Dictionary<string, double>> VarietalPars = null,
                                     Dictionary<string, Dictionary<string, double>> NonVarietalPars = null,
                                     Dictionary<string, Dictionary<string, dynamic>> SoilParVals = null,
                                     Dictionary<string, Dictionary<int, Dictionary<string, double>>> SoilLayers=null,
                                     Dictionary<string, Dictionary<string, dynamic>> SiteParVals = null,
                                     Dictionary<string, Dictionary<string, dynamic>> ManParVals = null,
                                     Dictionary<string, Dictionary<DateTime, dynamic[]>> ManByDate = null,
                                     Dictionary<string, Dictionary<string, dynamic[]>> ManByGS = null, List<DateTime> DateToPrint = null,
                                      string ItemToRun = "", int iRI = 0, string idAgMip = "");

        public abstract void ExportRun();
        public abstract void EndRun(bool serialize);

        private RunItem runItem;

        [XmlIgnore]
        public RunItem RunItem
        {
            get { return runItem; }
            set
            {
                if (this.SetObject(ref runItem, ref value, "RunItem"))
                {
                    if (RunItem != null)
                    {
                        RunItem.NotifyPropertyChanged(ModeID + "OutputDirectory");
                        RunItem.NotifyPropertyChanged(ModeID + "OutputFileName");
                    }
                }
            }
        }

        public abstract string ModeID
        {
            get;
        }

        #endregion

        #region IProjectDataFileItemWithPath Members

        public virtual void UpdatePath(string oldAbsolute, string newAbsolute)
        {
            var directoryOldAbsolute = FileHelper.GetAbsolute(oldAbsolute, OutputDirectory);
            var directoryNewAbsolute = FileHelper.GetRelative(newAbsolute, directoryOldAbsolute);
            OutputDirectory = directoryNewAbsolute;
        }

        #endregion

        public override bool NotifyPropertyChanged(string propertyName)
        {
            if (RunItem != null && RunItem.ProjectDataFileParent != null) RunItem.ProjectDataFileParent.IsModified = true;
            return base.NotifyPropertyChanged(propertyName);
        }

        public override void ClearWarnings()
        {
            base.ClearWarnings();
            foreach (var child in BindingItems1)
            {
                child.ClearWarnings();
            }
        }
    }
}
