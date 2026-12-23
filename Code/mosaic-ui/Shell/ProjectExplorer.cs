using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Mosaic.Project;

namespace Mosaic.Ui
{
    /// <summary>One node of the project explorer: a section of the project (its managements, its sites…), or an item inside one.</summary>
    public sealed class ProjectNode
    {
        public string Title { get; init; } = "";
        public string Detail { get; init; } = "";

        /// <summary>The file that holds it — the project's document, its crop library, its .model.xml; null when there is none.</summary>
        public string Path { get; init; }

        /// <summary>The FileContainer id of its file; <see cref="ProjectExplorer.ComponentsId"/> for the .model.xml.</summary>
        public string FileId { get; init; }

        /// <summary>An item of a section rather than the section itself.</summary>
        public bool IsItem { get; init; }

        public bool IsMissing => !IsItem && (Path == null || !File.Exists(Path));

        public List<ProjectNode> Children { get; } = new();

        public override string ToString() => Title;
    }

    /// <summary>
    /// The project as the explorer shows it: its sections in the order a modeller works through them, each
    /// with the items it holds. Read off <see cref="ProjectFile.This"/>, which opening a project loads.
    /// </summary>
    public static class ProjectExplorer
    {
        public const string ComponentsId = "Components";

        /// <summary>The model of a project that has none yet: the entry that chooses it.</summary>
        public const string ModelId = "Model";

        /// <summary>
        /// The species and variety parameters, of every species, as one entry: their page chooses the file and the item
        /// in its own lists, so the explorer does not list them a second time.
        /// </summary>
        public const string ParametersId = "Parameters";

        private static readonly HashSet<string> ParameterFiles = new()
        {
            FileContainer.NonVarietyID, FileContainer.VarietyID,
        };

        /// <summary>The simulation of each treatment — not a file: its settings live in the management, the site, the envirotyping.</summary>
        public const string SimulationId = "Simulation";

        /// <summary>The project's items, by what they are for.</summary>
        private static readonly (string Id, string Title)[] Files =
        {
            (FileContainer.ManagementID, "Management"),
            (FileContainer.SiteID, "Site and weather"),
            (FileContainer.SoilID, "Soil"),
            (FileContainer.NonVarietyID, "Species parameters"),
            (FileContainer.VarietyID, "Variety parameters"),
            (FileContainer.RunID, "Runs"),
            (FileContainer.EnvirotypingID, "Envirotyping"),
            (FileContainer.ObservationID, "Observations"),
            (FileContainer.OptimizationID, "Calibration"),
            (FileContainer.GraphID, "Graphs"),
        };

        /// <summary>The tree for the project at <paramref name="projectPath"/>, with its active components.</summary>
        public static List<ProjectNode> Build(string projectPath, string componentsPath, IEnumerable<string> activeComponents, bool hasModel)
        {
            var nodes = new List<ProjectNode>();
            if (string.IsNullOrEmpty(projectPath) || !File.Exists(projectPath)) return nodes;

            if (!hasModel) nodes.Add(new ProjectNode { Title = "Model", Detail = "none: choose one", Path = projectPath, FileId = ModelId });

            var components = new ProjectNode
            {
                Title = "Components",
                Detail = componentsPath == null ? "no .model.xml" : System.IO.Path.GetFileName(componentsPath),
                Path = componentsPath,
                FileId = ComponentsId,
            };
            foreach (var name in activeComponents ?? Enumerable.Empty<string>())
                components.Children.Add(new ProjectNode { Title = name, Path = componentsPath, FileId = ComponentsId, IsItem = true });
            nodes.Add(components);
            nodes.Add(new ProjectNode { Title = "Simulation", Detail = "start · sowing · end", Path = projectPath, FileId = SimulationId });

            var container = ProjectFile.This?.FileContainer;
            if (container == null) return nodes;

            ProjectNode parameters = null;
            var parameterFiles = new List<string>();
            foreach (var (id, title) in Files)
            {
                IProjectDataFile file;
                try { file = container[id]; }
                catch (Exception) { continue; }

                var path = ProjectFiles.Named(file?.AbsoluteFileName) ? file.AbsoluteFileName : null;

                // the parameter files: one entry, where the first of them stands, naming the files it covers
                if (ParameterFiles.Contains(id))
                {
                    if (path != null && parameterFiles.Count == 0) parameterFiles.Add(System.IO.Path.GetFileName(path));
                    if (parameters == null)
                    {
                        parameters = new ProjectNode { Title = "Parameters", Path = projectPath, FileId = ParametersId };
                        nodes.Add(parameters);
                    }
                    continue;
                }

                var node = new ProjectNode
                {
                    Title = title,
                    Path = path,
                    FileId = id,
                };

                foreach (var item in Items(file))
                    node.Children.Add(new ProjectNode { Title = item, Path = path, FileId = id, IsItem = true });

                nodes.Add(node);
            }

            if (parameters != null)
            {
                var named = new ProjectNode
                {
                    Title = parameters.Title, Path = parameters.Path, FileId = ParametersId,
                    Detail = parameterFiles.Count == 0 ? "no file" : string.Join(" · ", parameterFiles),
                };
                nodes[nodes.IndexOf(parameters)] = named;
            }
            return nodes;
        }

        /// <summary>The names of the items a project data file holds, in its order.</summary>
        public static IEnumerable<string> Items(IProjectDataFile file)
        {
            if (file?.GetType().GetProperty("Items")?.GetValue(file) is not IEnumerable items) yield break;
            foreach (var item in items)
                if (item is IProjectDataFileItem named && !string.IsNullOrWhiteSpace(named.Name))
                    yield return named.Name;
        }
    }
}
