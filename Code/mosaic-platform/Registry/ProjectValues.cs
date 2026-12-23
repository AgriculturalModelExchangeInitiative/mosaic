using System;
using System.Collections.Generic;
using System.Linq;

using Mosaic.Project;

namespace Mosaic.Registry
{
    /// <summary>
    /// What a project can give a component's parameters: the values of its crop library, and the paths
    /// to its definitions.
    ///
    /// <para><b>Every variety and every parameter set</b> of the crop library: a parameter counts as provided
    /// when any of them carries it. The first value met is kept, for display only.</para>
    /// </summary>
    public sealed class ProjectValues
    {
        private ProjectValues(IReadOnlyDictionary<string, double> parameters) => Parameters = parameters;

        public IReadOnlyDictionary<string, double> Parameters { get; }

        public static ProjectValues Empty { get; } = new(new Dictionary<string, double>());

        /// <summary>The values of the crop library of the experiment document at that path.</summary>
        public static ProjectValues Load(string projectPath)
        {
            ProjectFile.Load(projectPath, false);
            var files = ProjectFile.This.FileContainer;

            var values = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var items in new IEnumerable<CropParameterItem>[] { files.VarietyFile?.Items, files.NonVarietyFile?.Items })
            {
                if (items == null) continue;
                foreach (var item in items)
                {
                    if (item?.ParamValue == null) continue;
                    foreach (var pair in item.ParamValue) values.TryAdd(pair.Key, pair.Value);
                }
            }

            return new ProjectValues(values);
        }

        /// <summary>The name the crop library carries for a parameter: its own, or the same up to case.</summary>
        public string FileNameFor(string name) =>
            Parameters.ContainsKey(name) ? name
            : Parameters.Keys.FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>Every path a connection can read the project by, as its experiment document names it: <c>management.sowing.density</c>.</summary>
        public static IReadOnlyList<string> DefinitionPaths => DocumentFields.DefinitionPaths;

        public static bool IsDefinitionPath(string path) => DefinitionPaths.Contains(path);

        /// <summary>The definition a parameter of that name most likely is, by the last word of its path, up to case; null when none.</summary>
        public static string DefinitionFor(string name) =>
            DefinitionPaths.FirstOrDefault(p => string.Equals(p.Substring(p.LastIndexOf('.') + 1), name, StringComparison.OrdinalIgnoreCase));
    }
}
