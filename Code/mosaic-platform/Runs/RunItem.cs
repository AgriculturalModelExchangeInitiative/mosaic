using System;
using System.ComponentModel;
using System.Xml.Serialization;
using Mosaic.Outputs;
using Mosaic.Project;

namespace Mosaic.Runs
{
    [XmlInclude(typeof(RunItemModeMulti)),
    XmlInclude(typeof(RunItemModeSensitivity))]
    [Serializable]
    public class RunItem : ProjectDataFileItemNoChild, IProjectItem
    {
        #region multi

        private RunItemModeMulti multi;

        [Browsable(false)]
        public RunItemModeMulti Multi
        {
            get { return multi; }
            set
            {
                multi = value;
                multi.RunItem = this;
                NotifyPropertyChanged("Multi");
            }
        }

        [XmlIgnore]
        public string MultiOutputDirectory
        {
            get { return multi.OutputDirectory; }
        }

        [XmlIgnore]
        public string MultiOutputFileName
        {
            get { return multi.OutputFileName; }
        }

        [XmlIgnore]
        public BindingList<MultiRunItem> MultiRuns
        {
            get { return multi.MultiRuns; }
        }

        [XmlIgnore]
        public string MultiDailyOutputPattern
        {
            get { return multi.DailyOutputPattern; }
        }

        [XmlIgnore]
        public bool MultiMultiYear
        {
            get { return multi.MultiYear; }
            set { this.SetStruct(multi, "MultiYear", ref value, "MultiMultiYear"); }
        }

        [XmlIgnore]
        public int MultiFirstYear
        {
            get { return multi.FirstYear; }
            set { this.SetStruct(multi, "FirstYear", ref value, "MultiFirstYear"); }
        }

        [XmlIgnore]
        public int MultiLastYear
        {
            get { return multi.LastYear; }
            set { this.SetStruct(multi, "LastYear", ref value, "MultiLastYear"); }
        }

        #endregion

        #region sensitivity

        private RunItemModeSensitivity sensitivity;

        [Browsable(false)]
        public RunItemModeSensitivity Sensitivity
        {
            get { return sensitivity; }
            set
            {
                sensitivity = value;
                sensitivity.RunItem = this;
                NotifyPropertyChanged("Sensitivity");
            }
        }

        [XmlIgnore]
        public string SensitivityOutputDirectory
        {
            get { return sensitivity.OutputDirectory; }
        }

        [XmlIgnore]
        public string SensitivityOutputFileName
        {
            get { return sensitivity.OutputFileName; }
        }

        [XmlIgnore]
        public BindingList<SensitivityRunItem> SensitivityRuns
        {
            get { return sensitivity.SensitivityRuns; }
        }

        [XmlIgnore]
        public bool SensitivityOneByOne
        {
            get { return sensitivity.OneByOne; }
            set { this.SetStruct(sensitivity, "OneByOne", ref value, "SensitivityOneByOne"); }
        }

        [XmlIgnore]
        public string SensitivityDailyOutputPattern
        {
            get { return sensitivity.DailyOutputPattern; }
        }

        #endregion 

        #region IProjectDataFileItemWithPath

        public override void UpdatePath(string oldAbsolute, string newAbsolute)
        {
            multi.UpdatePath(oldAbsolute, newAbsolute);
            sensitivity.UpdatePath(oldAbsolute, newAbsolute);
        }

        #endregion

        #region constructor

        public RunItem()
            : this("")
        {
        }

        public RunItem(string name)
            : base(name)
        {
            multi = new RunItemModeMulti {RunItem = this};
            sensitivity = new RunItemModeSensitivity {RunItem = this};
        }

        #endregion 

        public override void ClearWarnings()
        {
            base.ClearWarnings();
            multi.ClearWarnings();
            sensitivity.ClearWarnings();
        }

        public override void CheckWarnings()
        {
            base.ClearWarnings();
            multi.CheckWarnings();
            sensitivity.CheckWarnings();
        }
    }
}
