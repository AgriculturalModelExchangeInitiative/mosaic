using System.Collections.Generic;
using System.Linq;

using Mosaic.Project;
using Mosaic.Runs;

namespace Mosaic.Ui
{
    /// <summary>
    /// Which treatments name an item of the project, and the rename that follows into them.
    ///
    /// <para>A treatment names its management, site, soil… by their names. An item renamed without them leaves every
    /// treatment that named it pointing at nothing, and such a project is not written.</para>
    /// </summary>
    public static class RunReferences
    {
        /// <summary>The property of a treatment that names an item of that section.</summary>
        private static readonly Dictionary<string, string> Fields = new()
        {
            [FileContainer.ManagementID] = "ManagementItem",
            [FileContainer.SiteID] = "SiteItem",
            [FileContainer.SoilID] = "SoilItem",
            [FileContainer.EnvirotypingID] = "EnvirotypingItem",
            [FileContainer.ObservationID] = "ExperimentItem",
            [FileContainer.NonVarietyID] = "ParameterItem",
            [FileContainer.VarietyID] = "VarietyItem",
        };

        private static IEnumerable<RunItem> Runs =>
            ProjectFile.This?.FileContainer?.RunFile?.Items ?? Enumerable.Empty<RunItem>();

        /// <summary>The treatments that name it: their run, and their number in it.</summary>
        public static IReadOnlyList<string> UsedBy(string fileId, string name)
        {
            var users = new List<string>();
            if (!Fields.TryGetValue(fileId, out var field) || string.IsNullOrEmpty(name)) return users;

            foreach (var run in Runs)
            {
                int number = 1;
                foreach (var treatment in run.Multi.MultiRuns)
                {
                    if (RunDocument.Read(treatment, field) == name) users.Add($"{run.Name} · treatment {number}");
                    number++;
                }
            }

            return users;
        }

        /// <summary>Every treatment naming <paramref name="from"/> names <paramref name="to"/> instead; how many did.</summary>
        public static int Rename(string fileId, string from, string to)
        {
            if (!Fields.TryGetValue(fileId, out var field) || string.IsNullOrEmpty(from) || from == to) return 0;

            int renamed = 0;
            foreach (var run in Runs)
            {
                foreach (var treatment in run.Multi.MultiRuns.Where(t => RunDocument.Read(t, field) == from))
                {
                    RunDocument.Write(treatment, field, to);
                    renamed++;
                }
            }

            return renamed;
        }

        /// <summary>The calibrations of that run name it by its new name.</summary>
        public static void RenameRun(string from, string to)
        {
            foreach (var calibration in ProjectFile.This?.FileContainer?.OptimizationFile?.Items ?? Enumerable.Empty<OptimizationItem>())
                if (calibration.RunItem is { } run && run.Name == from) run.Name = to;
        }
    }
}
