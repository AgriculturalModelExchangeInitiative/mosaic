using System;
using System.IO;
using System.Linq;

using Mosaic.Orchestration;
using Mosaic.Project;

namespace Mosaic.Ui
{
    /// <summary>The project's document (<see cref="ExperimentDocument"/>) on disk, under another name.</summary>
    public static class ProjectFiles
    {
        /// <summary>A path the project actually names; « ? » and blanks are none.</summary>
        public static bool Named(string path) =>
            !string.IsNullOrWhiteSpace(path) && !path.TrimEnd().EndsWith("?", StringComparison.Ordinal);

        /// <summary>
        /// The folder of the projects: <c>projects</c>, beside the packages; "" without one. Where the dialogs open, and
        /// where an import makes its project.
        /// </summary>
        public static string Folder()
        {
            var beside = Path.GetDirectoryName(Mosaic.Components.PackageLibrary.Root() ?? "");
            var folder = string.IsNullOrEmpty(beside) ? "" : Path.Combine(beside, "projects");
            return Directory.Exists(folder) ? folder : "";
        }

        /// <summary>What a dialog that opens or saves a project offers.</summary>
        public const string Filter = "MOSAIC project (*" + ExperimentDocument.Extension + ")|*" + ExperimentDocument.Extension;

        /// <summary>
        /// The project saved, written at <paramref name="path"/> as a project of its own: its document, its parameters
        /// (one crop library, under its name) and its model (the .model.xml, under its name) are copies. The weather files
        /// and the observations stay where they are, named from the new folder; the outputs' folders keep their relative
        /// path. The project in memory
        /// is not changed: the caller opens the new one. Nothing is written over.
        /// </summary>
        public static void SaveProjectAs(string path)
        {
            var project = ProjectFile.This?.Path;
            if (!File.Exists(project)) throw new InvalidOperationException("the project is not saved on disk.");
            if (!ExperimentDocument.Is(path)) throw new InvalidOperationException($"a project is named *{ExperimentDocument.Extension}.");
            string from = Path.GetFullPath(project), to = Path.GetFullPath(path);
            if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("it is the open project: choose another name.");
            var stem = Path.Combine(Path.GetDirectoryName(to) ?? "", ExperimentDocument.Stem(to));
            string crop = stem + CropLibrary.Extension, model = stem + ComponentSelection.Extension;
            foreach (var file in new[] { to, crop, model }.Where(File.Exists))
                throw new IOException($"{Path.GetFileName(file)} already exists there: choose another project name.");

            // reading a second copy is no edit of the open one
            var open = ProjectFile.This.FileContainer;
            var modified = open.IsModified;
            var copy = new FileContainer();
            try { ExperimentDocument.Read(from, copy); }
            finally { open.IsModified = modified; }

            string Moved(string named) => ProjectFiles.Moved(named, from, to);
            foreach (var site in copy.SiteFile.Items)
                foreach (var weather in site.WeatherFiles) weather.File = Moved(weather.File);
            foreach (var observed in copy.ObservationFile.Items)
            {
                observed.SummaryObservationFile = Moved(observed.SummaryObservationFile);
                observed.CanopyObservationFile = Moved(observed.CanopyObservationFile);
                observed.CanopyLayerObservationFile = Moved(observed.CanopyLayerObservationFile);
                observed.SoilLayerObservationFile = Moved(observed.SoilLayerObservationFile);
                observed.RootLayerObservationFile = Moved(observed.RootLayerObservationFile);
            }
            foreach (var treatment in copy.RunFile.Items.SelectMany(r => r.Multi.MultiRuns)) treatment.ModelItem = Moved(treatment.ModelItem);

            var named = copy.ModelFileName;
            using var together = SafeFile.Begin();
            if (Named(named) && FileHelper.GetAbsolute(from, named) is { } location && File.Exists(location))
            {
                SafeFile.WriteBytes(model, File.ReadAllBytes(location));
                copy.ModelFileName = Path.GetFileName(model);
            }
            ExperimentDocument.Write(to, crop, copy);
            together.Commit();
        }

        /// <summary>A path written from one document's folder, written from another's; whole paths, and none, are kept.</summary>
        private static string Moved(string named, string from, string to)
        {
            if (!Named(named) || Path.IsPathRooted(named)) return named;
            return Path.GetRelativePath(Path.GetDirectoryName(to) ?? "", FileHelper.GetAbsolute(from, named));
        }
    }
}
