using System;
using System.Linq;

namespace Mosaic.Project
{
    /// <summary>
    /// The kinds of observation files, by the word the experiment document names them with, and their files' names:
    /// <c>Trial.canopy.obs.txt</c> — tab-separated, three heading rows (long name, unit, code). A run's table is of one of
    /// these kinds too: what it is compared with.
    /// </summary>
    public static class ObservationKind
    {
        public const string Summary = "summary", Canopy = "canopy", CanopyLayers = "canopyLayers",
                            SoilLayers = "soilLayers", RootLayers = "rootLayers";

        /// <summary>What every observation file's name ends with.</summary>
        public const string Extension = ".obs.txt";

        public static readonly string[] All = { Summary, Canopy, CanopyLayers, SoilLayers, RootLayers };

        /// <summary>The end of the name of a file of that kind: <c>.canopy.obs.txt</c>.</summary>
        public static string ExtensionOf(string kind) => "." + kind + Extension;

        /// <summary>The kind an observation file's name says; null when it is none.</summary>
        public static string Of(string path) =>
            All.FirstOrDefault(k => (path ?? "").EndsWith(ExtensionOf(k), StringComparison.OrdinalIgnoreCase));

        /// <summary>Whether a table of that kind has one row per layer.</summary>
        public static bool IsLayered(string kind) => kind is CanopyLayers or SoilLayers or RootLayers;
    }
}
