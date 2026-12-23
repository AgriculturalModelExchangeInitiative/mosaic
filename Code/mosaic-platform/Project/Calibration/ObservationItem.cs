using System;
using System.Xml.Serialization;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Data;
using System.ComponentModel;

namespace Mosaic.Project
{
    ///<summary>
    ///Observation Item
    ///</summary>
    [Serializable]
    public class ObservationItem : ProjectDataFileItemNoChild, IProjectItem
    {
        [XmlIgnore]
        private List<string> observationList;
        [XmlIgnore]
        public List<string> ObservationList
        {
            get { return observationList; }
            set { this.SetObject(ref observationList, ref value, "ObservationList"); }
        }

        private Dictionary<string, DataTable> observationDictionary;

        [XmlIgnore]
        public Dictionary<string, DataTable> ObservationDictionary
        {
            get { return observationDictionary; }
            set { this.SetObject(ref observationDictionary, ref value, "ObservationDictionary"); }
        }

        #region Managements, Sites, soils, Varieties of the current optimization (in the text file)
        private List<string> optimizationManagements = new List<string>();
        private List<string> optimizationSites = new List<string>();
        private List<string> optimizationSoils = new List<string>();
        private List<string> optimizationVarieties = new List<string>();

        [XmlIgnore]
        public List<string> OptimizationManagements
        {
            get { return optimizationManagements; }
            set { optimizationManagements = value; }
        }
        [XmlIgnore]
        public List<string> OptimizationSites
        {
            get { return optimizationSites; }
            set { optimizationSites = value; }
        }
        [XmlIgnore]
        public List<string> OptimizationSoils
        {
            get { return optimizationSoils; }
            set { optimizationSoils = value; }
        }
        [XmlIgnore]
        public List<string> OptimizationVarieties
        {
            get { return optimizationVarieties; }
            set { optimizationVarieties = value; }
        }
        #endregion

        #region Observations files

        //TR - 04/23
        private string summaryObservationFile;
        private string canopyObservationFile;
        private string canopyLayerObservationFile;
        private string soilLayerObservationFile;
        private string rootLayerObservationFile;

        public string SummaryObservationFile
        {
            get { return summaryObservationFile; }
            set { this.SetObject(ref summaryObservationFile, ref value, "SummaryObservationFile"); }
        }
        public string CanopyObservationFile
        {
            get { return canopyObservationFile; }
            set { this.SetObject(ref canopyObservationFile, ref value, "CanopyObservationFile"); }
        }
        public string CanopyLayerObservationFile
        {
            get { return canopyLayerObservationFile; }
            set { this.SetObject(ref canopyLayerObservationFile, ref value, "CanopyLayerObservationFile"); }
        }
        public string SoilLayerObservationFile
        {
            get { return soilLayerObservationFile; }
            set { this.SetObject(ref soilLayerObservationFile, ref value, "SoilLayerObservationFile"); }
        }
        public string RootLayerObservationFile
        {
            get { return rootLayerObservationFile; }
            set { this.SetObject(ref rootLayerObservationFile, ref value, "RootLayerObservationFile"); }
        }
        #endregion

        #region Observations Tables
        private bool summaryObservationChecked = false;
        private bool canopyObservationChecked = false;
        private bool canopyLayerObservationChecked = false;
        private bool soilLayerObservationChecked = false;
        private bool rootLayerObservationChecked = false;

        [XmlIgnore]
        public bool SummaryObservationChecked
        {
            get { return summaryObservationChecked; }
            set { this.SetStruct(ref summaryObservationChecked, ref value, "SummaryObservationChecked"); }
        }
        [XmlIgnore]
        public bool CanopyObservationChecked
        {
            get { return canopyObservationChecked; }
            set { this.SetStruct(ref canopyObservationChecked, ref value, "CanopyObservationChecked"); }
        }
        [XmlIgnore]
        public bool CanopyLayerObservationChecked
        {
            get { return canopyLayerObservationChecked; }
            set { this.SetStruct(ref canopyLayerObservationChecked, ref value, "CanopyLayerObservationChecked"); }
        }
        [XmlIgnore]
        public bool SoilLayerObservationChecked
        {
            get { return soilLayerObservationChecked; }
            set { this.SetStruct(ref soilLayerObservationChecked, ref value, "SoilLayerObservationChecked"); }
        }
        [XmlIgnore]
        public bool RootLayerObservationChecked
        {
            get { return rootLayerObservationChecked; }
            set { this.SetStruct(ref rootLayerObservationChecked, ref value, "RootLayerObservationChecked"); }
        }

        private DataSet observationsDataSet = new DataSet("Observations");
        private DataTable summaryObservationTable = new DataTable("Summary");
        private DataTable canopyObservationTable = new DataTable("Canopy") ;
        private DataTable canopyLayerObservationTable = new DataTable("CanopyLayer");
        private DataTable soilLayerObservationTable = new DataTable("SoilLayer");
        private DataTable rootLayerObservationTable = new DataTable("RootLayer");

        [XmlIgnore]
        public DataSet ObservationsDataSet
        {
            get { return observationsDataSet; }
            set { this.SetObject(ref observationsDataSet, ref value, "ObservationsDataSet"); }
        }
        [XmlIgnore]
        public DataTable SummaryObservationTable
        {
            get { return summaryObservationTable; }
            set { this.SetObject(ref summaryObservationTable, ref value, "SummaryObservationTable"); }
        }
        [XmlIgnore]
        public DataTable CanopyObservationTable
        {
            get { return canopyObservationTable; }
            set { this.SetObject(ref canopyObservationTable, ref value, "CanopyObservationTable"); }
        }
        [XmlIgnore]
        public DataTable CanopyLayerObservationTable
        {
            get { return canopyLayerObservationTable; }
            set { this.SetObject(ref canopyLayerObservationTable, ref value, "CanopyLayerObservationTable"); }
        }
        [XmlIgnore]
        public DataTable SoilLayerObservationTable
        {
            get { return soilLayerObservationTable; }
            set { this.SetObject(ref soilLayerObservationTable, ref value, "SoilLayerObservationTable"); }
        }
        [XmlIgnore]
        public DataTable RootLayerObservationTable
        {
            get { return rootLayerObservationTable; }
            set { this.SetObject(ref rootLayerObservationTable, ref value, "RootLayerObservationTable"); }
        }
        #endregion

        private string[] dateFormats; 

        public ObservationItem(string name)
            : base(name)
        {
            SummaryObservationFile = "?";
            CanopyObservationFile = "?";
            CanopyLayerObservationFile = "?";
            SoilLayerObservationFile = "?";
            RootLayerObservationFile = "?";

            ObservationsDataSet.Tables.Add(SummaryObservationTable);
            ObservationsDataSet.Tables.Add(CanopyObservationTable);
            ObservationsDataSet.Tables.Add(canopyLayerObservationTable);
            ObservationsDataSet.Tables.Add(soilLayerObservationTable);
            ObservationsDataSet.Tables.Add(rootLayerObservationTable);

                // Link between observations and data tables 
            this.ObservationDictionary = new Dictionary<string, DataTable>();

            dateFormats = new string[] { "yyyy-MM-dd","dd/MM/yyyy" };
        }

        public ObservationItem()
            : this("")
        {

        }

        void BindingItemsListChanged(object sender, ListChangedEventArgs e)
        {
            if (e.ListChangedType == ListChangedType.ItemDeleted || (e.ListChangedType == ListChangedType.ItemChanged && e.PropertyDescriptor != null))
                NotifyPropertyChanged(e.PropertyDescriptor.Name);
        }

        public override void UpdatePath(string oldAbsolute, string newAbsolute)
        {
        }

        public override void CheckWarnings()
        {
        }
    }
}
