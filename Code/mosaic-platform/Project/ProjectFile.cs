using System;
using System.IO;
using System.Reflection;
using System.Xml.Serialization;
using Mosaic.Outputs;
using System.Collections.Generic;
using System.ComponentModel;

namespace Mosaic.Project
{
    /// <summary>The project open: an experiment document (<see cref="ExperimentDocument"/>) and the items it holds.</summary>
    public class ProjectFile : ProjectItem
    {
        private readonly FileContainer[] fileContainerArray;

        public static volatile bool IsBindingSuspended;

        public static readonly string Version = typeof(ProjectFile).Assembly.GetName().Version.ToString(2);

        public static readonly string Build = typeof(ProjectFile).Assembly.GetName().Version.ToString(4);

        #region singleton design

        private static volatile ProjectFile[] Instances;

        static ProjectFile()
        {
            Instances = new ProjectFile[1] { new ProjectFile() };
        }

        public static ProjectFile This
        {
            get { return Instances[0]; }
        }

        public static ProjectFile[] ThisArray
        {
            get { return Instances; }
        }

        public ProjectFile()
        {
            fileContainerArray = new FileContainer[1];
            fileContainerArray[0] = new FileContainer();
            directory = "?";
            fileName = "?";
        }

        #endregion

        #region IProjectItem

        public override bool NotifyPropertyChanged(String info)
        {
            if (base.NotifyPropertyChanged(info))
            {
                if (info == "Path")
                {
                    foreach (var inputFileID in FileContainer.AllID)
                    {
                        fileContainerArray[0][inputFileID].NotifyPropertyChanged("AbsoluteFileName");
                    }
                }
                return true;
            }
            return false;
        }

        #endregion

        #region new, load, save

        /// <summary>An empty project, at no path.</summary>
        public static void New()
        {
            This.Path = "?\\?";
            foreach (var id in This.FileContainer.AllID) This.FileContainer.New(id);
            This.FileContainer.CropLibraries.Clear();
            This.FileContainer.Name = "";
            This.FileContainer.Comments = "";
            This.FileContainer.ModelFileName = "?";
            This.FileContainer.IsModified = false;
        }

        /// <summary>
        /// Opens the experiment document at that path (<see cref="ExperimentDocument"/>), and the crop libraries it names.
        /// A file of another kind is refused.
        /// </summary>
        public static void Load(string fileName, bool isGUI = true)
        {
            if (!ExperimentDocument.Is(fileName))
                throw new FormatException($"{System.IO.Path.GetFileName(fileName)}: a project is an experiment document ({ExperimentDocument.Extension}).");
            New();
            This.Path = System.IO.Path.GetFullPath(fileName);
            try { ExperimentDocument.Read(This.Path, This.FileContainer); }
            catch
            {
                // half read, it is no project: saved, it would write over the document
                New();
                throw;
            }
            This.FileContainer.IsModified = false;
        }

        /// <summary>
        /// Writes the project as an experiment document at that path, and its parameter sets and varieties into the
        /// crop libraries they were read from (one beside the document, under its name, when it has none).
        /// </summary>
        public static void Save(string fileName)
        {
            fileName = System.IO.Path.GetFullPath(fileName);
            var files = This.FileContainer;
            if (files.CropLibraries.Count == 0)
            {
                var crop = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(fileName), ExperimentDocument.Stem(fileName) + CropLibrary.Extension);
                if (File.Exists(crop)) throw new IOException($"{System.IO.Path.GetFileName(crop)} already exists beside the project: it is not overwritten.");
                ExperimentDocument.Write(fileName, crop, files);
                files.CropLibraries.Add((crop, ""));
                files.NonVarietyFile.AbsoluteFileName = files.VarietyFile.AbsoluteFileName = crop;
            }
            else ExperimentDocument.Write(fileName, null, files);
            This.Path = fileName;
            foreach (var id in This.FileContainer.AllID) This.FileContainer[id].IsModified = false;
            This.FileContainer.IsModified = false;
        }

        #endregion

        public FileContainer FileContainer
        {
            get { return fileContainerArray[0]; }
        }

        public FileContainer[] FileContainerArray
        {
            get { return fileContainerArray; }
        }

        #region path

        protected string directory;
        protected string fileName;

        public string Directory
        {
            get { return directory; }
            set { if (this.SetObject(ref directory, ref value, "Directory")) FileContainer.IsModified = true; }
        }

        public string FileName
        {
            get { return fileName; }
            set
            {
                if (this.SetObject(ref fileName, ref value, "FileName"))
                {
                    FileContainer.IsModified = true;
                    NotifyPropertyChanged("ProjectFileTitle");
                }
            }
        }

        public string ProjectFileTitle { get { return FileName + " - MOSAIC " + Version; } }

        public string Path
        {
            get { 
                if (Directory == "?" && FileName == "?") return "?\\?"; 
                
                return System.IO.Path.Combine(Directory, FileName); 
             }
            set
            {
                if (value != "?\\?")
                {
                    var oldPath = Path;
                    try
                    {
                        Directory = System.IO.Path.GetDirectoryName(value);
                        FileName = System.IO.Path.GetFileName(value);

                        var newPath = Path;
                        this.SetObject(ref oldPath, ref newPath, "Path");
                    }
                    catch
                    {
                        if (oldPath == "?\\?" || File.Exists(oldPath))
                        {
                            Path = oldPath;
                        }
                        else Path = "?\\?";
                        throw;
                    }
                }
                else if (Path != "?\\?")
                {
                    Directory = "?";
                    FileName = "?";
                    NotifyPropertyChanged("Path");
                }
            }
        }

        public string GetAbsoluteFileName(string relativeFileName)
        {
            return FileHelper.GetAbsolute(Path, relativeFileName);
        }

        public string GetRelativeFileName(string absoluteFileName)
        {
            return FileHelper.GetRelative(Path, absoluteFileName);
        }

        #endregion

        public override void CheckWarnings()
        {

        }
    }

}
