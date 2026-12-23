using System;
using System.Xml.Serialization;
using System.Collections.Generic;

namespace Mosaic.Project
{
    [Serializable, XmlInclude(typeof(ChartOption))]
    public class GraphItem : ProjectDataFileItem2Child<
        ChartOption, string, ChartOptionGenerator,
        CheckedRunId, string, CheckedRunIdGenerator>, IProjectItem
    {
        private bool orderByRun;
        private bool overlay;

        public bool OrderByRun
        {
            get { return orderByRun; }
            set { this.SetStruct(ref orderByRun, ref value, "OrderByRun"); }
        }

        public bool Overlay
        {
            get { return overlay; }
            set { this.SetStruct(ref overlay, ref value, "Overlay"); }
        }


        ///<summary>
        ///Contains all ChartOption instances.
        ///</summary>
        [XmlIgnore]
        public BaseBindingList<ChartOption> ChartsOption { get { return BindingItems1; } }

        public ChartOption[] ChartOptionArray
        {
            get { return BindingItemsArray1; }
            set { BindingItemsArray1 = value; }
        }

        ///<summary>
        ///Contains all CheckedRunId instances.
        ///</summary>
        [XmlIgnore]
        public BaseBindingList<CheckedRunId> CheckedRunsId { get { return BindingItems2; } }

        public CheckedRunId[] CheckedRunsIdArray
        {
            get { return BindingItemsArray2; }
            set { BindingItemsArray2 = value; }
        }

        public GraphItem(string name) : base(name)
        {
            orderByRun = false;
            overlay = false;
        }
        public GraphItem() : this("")
        {
        }

        public override void UpdatePath(string oldAbsolute, string newAbsolute)
        {
        }

        public override void CheckWarnings()
        {
        }

    }


    [Serializable]
    public class ChartOption : Child<string>
    {
        private string name;
        private bool biplot;
        private bool displayObs;
        private bool displayLegend;
        private string obsItem;
        private string outputType;
        private string xDailyVariable;
        private string xSummaryVariable;
        private List<String> yDailyVariable;
        private List<String> ySummaryVariable;


        public string Name
        {
            get { return name; }
            set
            {
                this.SetObject(ref name, ref value, "Name");
            }
        }

        public bool Biplot
        {
            get { return biplot; }
            set { this.SetStruct(ref biplot, ref value, "Biplot"); }
        }

        public bool DisplayObs
        {
            get { return displayObs; }
            set { this.SetStruct(ref displayObs, ref value, "DisplayObs"); }
        }

        public bool DisplayLegend
        {
            get { return displayLegend; }
            set { this.SetStruct(ref displayLegend, ref value, "DisplayLegend"); }
        }

        public string ObsItem
        {
            get { return obsItem; }
            set
            {
                this.SetObject(ref obsItem, ref value, "ObsItem");
            }
        }

        public string OutputType
        {
            get { return outputType; }
            set { this.SetObject(ref outputType, ref value, "OutputType"); }
        }

        public string XDailyVariable
        {
            get { return xDailyVariable; }
            set
            {
                this.SetObject(ref xDailyVariable, ref value, "XDailyVariable");
            }
        }

        public string XSummaryVariable
        {
            get { return xSummaryVariable; }
            set
            {
                this.SetObject(ref xSummaryVariable, ref value, "XSummaryVariable");
            }
        }

        public List<String> YDailyVariable
        {
            get { return yDailyVariable; }
            set
            {
                this.SetObject(ref yDailyVariable, ref value, "YDailyVariable");
            }
        }

        public List<String> YSummaryVariable
        {
            get { return ySummaryVariable; }
            set
            {
                this.SetObject(ref ySummaryVariable, ref value, "YSummaryVariable");
            }
        }


        public ChartOption()
        {
            name = "chart";
            biplot = true;
            displayObs = false;
            displayLegend = true;
            obsItem = "";
            outputType = "Daily";
            xDailyVariable = "Date";
            xSummaryVariable = "";
            yDailyVariable = new List<string>();
            ySummaryVariable = new List<string>();
        }

        public ChartOption(string name)
        {
            this.name = name;
            biplot = true;
            displayObs = false;
            displayLegend = true;
            obsItem = "";
            outputType = "Daily";
            xDailyVariable = "Date";
            xSummaryVariable = "";
            yDailyVariable = new List<string>();
            ySummaryVariable = new List<string>();
        }


        public GraphItem GraphItemParent
        {
            get { return Parent as GraphItem; }
        }

        public override void CheckWarnings()
        {
        }

        public override string WarningFileID
        {
            get
            {
                return (GraphItemParent != null && GraphItemParent.ProjectDataFileParent != null) ? GraphItemParent.ProjectDataFileParent.ID : "?";
            }
        }

        public override string WarningItemName
        {
            get
            {
                return (GraphItemParent != null) ? GraphItemParent.Name + " " : "?";
            }
        }
    }

    [Serializable]
    public class ChartOptionGenerator : ChildKeyGeneratorSorted<ChartOption, string>
    {
        public override bool Selectable
        {
            get { return false; }
        }
        public override bool Sorted
        {
            get { return false; }
        }

        public override bool NullSelectable
        {
            get { return false; }
        }

        public override string KeyPropertyName
        {
            get { return "Name"; }
        }

        public override Func<ChartOption, string> KeySelector
        {
            get { return chartIndice => chartIndice.Name; }
        }

        public override Func<ChartOption, string, string> KeySetter
        {
            get { return delegate (ChartOption chartIndice, string name) { chartIndice.Name = name; return name; }; }
        }

        public override void CreateNullSelectable(BaseBindingList<ChartOption> selectable)
        {
            throw new NotImplementedException();
        }
    }

    [Serializable]
    public class CheckedRunId : Child<string>
    {
        public bool IsChecked { get; set; }
        public string Name { get; set; }

        public CheckedRunId()
        {
        }

        public CheckedRunId(string name)
        {
            IsChecked = false;
            Name = name;
        }

        public CheckedRunId(string name, bool isChecked)
        {
            IsChecked = isChecked;
            Name = name;
        }

        public GraphItem GraphItemParent
        {
            get { return Parent as GraphItem; }
        }

        public override void CheckWarnings()
        {
        }

        public override string WarningFileID
        {
            get
            {
                return (GraphItemParent != null && GraphItemParent.ProjectDataFileParent != null) ? GraphItemParent.ProjectDataFileParent.ID : "?";
            }
        }

        public override string WarningItemName
        {
            get
            {
                return (GraphItemParent != null) ? GraphItemParent.Name + " " : "?";
            }
        }
    }

    [Serializable]
    public class CheckedRunIdGenerator : ChildKeyGeneratorSorted<CheckedRunId, string>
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
            get { return "Name"; }
        }

        public override Func<CheckedRunId, string> KeySelector
        {
            get { return runIdIndice => runIdIndice.Name; }
        }

        public override Func<CheckedRunId, string, string> KeySetter
        {
            get { return delegate (CheckedRunId runIdIndice, string name) { runIdIndice.Name = name; return name; }; }
        }

        public override void CreateNullSelectable(BaseBindingList<CheckedRunId> selectable)
        {
            throw new NotImplementedException();
        }
    }
}
