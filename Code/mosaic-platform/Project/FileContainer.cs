using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Xml.Serialization;
using Mosaic.Checks;
using Mosaic.Runs;

namespace Mosaic.Project
{
    [Serializable]
    /// <summary>The project's items, by kind (managements, sites, soils...), as its experiment document holds them.</summary>
    public class FileContainer : ProjectItem
    {
        #region id definition

        public static readonly string OptimizationID = "Optimization";
        public static readonly string ObservationID = "Observation";


        public static readonly Type OptimizationType = typeof(OptimizationFile);
        public static readonly Type ObservationType = typeof(ObservationFile);

        public static readonly string ManagementID = "Management";
        public static readonly string NonVarietyID = "Species parameters";
        public static readonly string SiteID = "Site";
        public static readonly string SoilID = "Soil";
        public static readonly string VarietyID = "Genotypic parameters";
        public static readonly string RunID = "Run";

        public static readonly string ManagementProperty = "ManagementFile";
        public static readonly string NonVarietyProperty = "NonVarietyFile";
        public static readonly string SiteProperty = "SiteFile";
        public static readonly string SoilProperty = "SoilFile";
        public static readonly string VarietyProperty = "VarietyFile";
        public static readonly string RunProperty = "RunFile";

        public static readonly string EnvirotypingID = "Envirotyping";
        public static readonly string GraphID = "Graph";

        public static readonly string EnvirotypingProperty = "EnvirotypingFile";
        public static readonly string GraphProperty = "GraphFile";
        /**********************************************************************
        * *******************************************************************/

        public static readonly Type ManagementType = typeof(ManagementFile);
        public static readonly Type ParameterType = typeof(NonVarietyFile);
        public static readonly Type SiteType = typeof(SiteFile);
        public static readonly Type SoilType = typeof(SoilFile);
        public static readonly Type VarietyType = typeof(VarietyFile);
        public static readonly Type RunType = typeof(RunFile);

        //TR - 02/22
        /**********************************************************************
        * *******************************************************************/
        //Adding new SubTabs Type
        public static readonly Type EnvirotypingType = typeof(EnvirotypingFile);
        public static readonly Type GraphType = typeof(GraphFile);
        /**********************************************************************
        * *******************************************************************/

        public Type TypeFromID(string id)
        {
            return AllType[Array.IndexOf(AllID, id)];
        }

        #endregion
       
        #region file container

        [XmlIgnore]
        protected Dictionary<string, IProjectDataFile> files;

        [XmlIgnore]
        [Browsable(false)]
        public IProjectDataFile this[string id]
        {
            get { return files[id]; }
        }

        [XmlIgnore]
        public OptimizationFile OptimizationFile
        {
            get { return (OptimizationFile)files[OptimizationID]; }
        }

        [XmlIgnore]
        public ObservationFile ObservationFile
        {
            get { return (ObservationFile)files[ObservationID]; }
        }

        [XmlIgnore]
        public ManagementFile ManagementFile 
        { 
            get { return (ManagementFile)files[ManagementID]; }
        }

        [XmlIgnore]
        public NonVarietyFile NonVarietyFile 
        {
            get { return (NonVarietyFile)files[NonVarietyID]; }
        }

        [XmlIgnore]
        public SiteFile SiteFile 
        {
            get { return (SiteFile)files[SiteID]; }
        }

        [XmlIgnore]
        public SoilFile SoilFile 
        {
            get { return (SoilFile)files[SoilID]; }
        }

        [XmlIgnore]
        public VarietyFile VarietyFile 
        { 
            get { return (VarietyFile)files[VarietyID]; }
        }

        [XmlIgnore]
        public RunFile RunFile
        {
            get { return (RunFile)files[RunID]; }
        }

        /*************************************************************
        * **********************************************************/
        [XmlIgnore]
        public EnvirotypingFile EnvirotypingFile
        {
            get { return (EnvirotypingFile)files[EnvirotypingID]; }
        }

        [XmlIgnore]
        public GraphFile GraphFile
        {
            get { return (GraphFile)files[GraphID]; }
        }
        /*************************************************************
        * **********************************************************/

        #endregion

        #region is modified

        private bool isModified;
        [XmlIgnore]
        public bool IsModified
        {
            get { return isModified; }
            set
            {
                // what a run changes as it goes is not an edit (RunThread)
                if (value && RunThread.IsCurrent) return;
                if (this.SetStruct(ref isModified, ref value, "IsModified")) NotifyPropertyChanged("IsModifiedStr");
            }
        }

        [XmlIgnore]
        public string IsModifiedStr
        {
            get { return IsModified ? "*" : ""; }
        }

        #endregion

        private string modelFileName;

        /// <summary>The model the project runs (<c>model</c> of the experiment document); “?” for none.</summary>
        public string ModelFileName
        {
            get { return modelFileName; }
            set
            {
                this.SetObject(ref modelFileName, ref value, "ModelFileName");
            }
        }
        private string name;

        /// <summary>The experiment's name (<c>name</c> of the experiment document): its managements' unless they say their own.</summary>
        public string Name
        {
            get { return name; }
            set { this.SetObject(ref name, ref value, "Name"); }
        }

        /// <summary>The crop libraries the project takes its parameter sets and varieties from: their paths, whole, and their comments.</summary>
        [XmlIgnore]
        public List<(string Path, string Comment)> CropLibraries { get; } = new();

        #region Comments

        private string comments;
        [XmlElement(ElementName="Comments")]
        public string Comments
        {
            get { return comments; }
            set
            {
                var deserialized = CommentsHelper.OnDeserialize(value);
                this.SetObject(ref comments, ref deserialized, "Comments");
            }
        }

        #endregion 

        public readonly string[] AllID = new[] {
            ManagementID, SiteID, SoilID, NonVarietyID, VarietyID,
            EnvirotypingID, RunID, GraphID, OptimizationID, ObservationID };

        public readonly Type[] AllType = new[] {
            ManagementType, SiteType, SoilType, ParameterType, VarietyType,
            EnvirotypingType, RunType, GraphType, OptimizationType, ObservationType};

        public FileContainer()
        {
            files = new Dictionary<string, IProjectDataFile>();

            files.Add(ManagementID, new ManagementFile());
            files.Add(SiteID, new SiteFile());
            files.Add(SoilID, new SoilFile());
            files.Add(NonVarietyID, new NonVarietyFile());
            files.Add(VarietyID, new VarietyFile());
            files.Add(RunID, new RunFile());
            files.Add(OptimizationID, new OptimizationFile());
            files.Add(ObservationID, new ObservationFile());
            //TR - 05/22
            files.Add(EnvirotypingID, new EnvirotypingFile());
            files.Add(GraphID, new GraphFile());

            Comments = "";
            IsModified = false;
        }

        /// <summary>Empties the file of that id: a new one, at no path.</summary>
        public void New(string id)
        {
            this[id].ClearWarnings();
            this[id].CopyFrom((IProjectDataFile)Activator.CreateInstance(TypeFromID(id)));
            this[id].AbsoluteFileName = "?";
            this[id].IsModified = false;
        }

        public override bool NotifyPropertyChanged(string propertyName)
        {
            if (propertyName != "IsModified" && propertyName != "IsModifiedStr") IsModified = true;
            return base.NotifyPropertyChanged(propertyName);
        }

        public override void CheckWarnings()
        {
            
        }
    }

}
