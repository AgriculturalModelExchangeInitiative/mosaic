using System;
using System.IO;

namespace Mosaic.Registry
{
    /// <summary>
    /// The modeller's library: a folder of their own whose models (<c>.model.xml</c>) and components (<see cref="ComponentsFileName"/>)
    /// take precedence, by name, over the ones shipped with the registry. A shipped model they change is written there as
    /// what differs from it (<c>base="Wheat"</c>, the shipped one), so that it follows the shipped model when it
    /// changes; a shipped component they change is written there whole, under its name. Nothing of the shipped registry is
    /// written: installed, it is the application's.
    ///
    /// <para>Set by the host — MOSAIC from its settings —, or by the environment variable <see cref="Variable"/>, which the
    /// processes a run starts inherit; none: no library, the shipped registry alone.</para>
    /// </summary>
    public static class ModelLibrary
    {
        /// <summary>The components of the library, beside its models.</summary>
        public const string ComponentsFileName = "library.components.xml";

        /// <summary>The environment variable that names the library for a process that has no settings: a worker, the console.</summary>
        public const string Variable = "MOSAIC_LIBRARY";

        private static string _folder;

        /// <summary>The library's folder; null when there is none.</summary>
        public static string Folder
        {
            get
            {
                var folder = _folder ?? Environment.GetEnvironmentVariable(Variable);
                return string.IsNullOrWhiteSpace(folder) ? null : folder.Trim();
            }
            set
            {
                _folder = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
                // the processes a run starts — the workers of a parallel run — read it from there
                Environment.SetEnvironmentVariable(Variable, _folder);
            }
        }

        /// <summary>Where a library is proposed when none is set: Documents\MOSAIC\Library.</summary>
        public static string Proposed =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "MOSAIC", "Library");

        /// <summary>The library's components file; null without a library.</summary>
        public static string ComponentsFile => Folder == null ? null : Path.Combine(Folder, ComponentsFileName);

        /// <summary>The library's file of that name (a model's .model.xml); null without a library.</summary>
        public static string FileOf(string fileName) => Folder == null ? null : Path.Combine(Folder, fileName);

        /// <summary>Whether a file is the library's.</summary>
        public static bool Holds(string path)
        {
            if (Folder == null || string.IsNullOrWhiteSpace(path)) return false;
            var folder = Path.GetFullPath(Folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(path).StartsWith(folder, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The model to read under a file name: the library's when it has one — but never for the library's own file, whose
        /// base of the same name is the shipped model —, else the shipped one, <paramref name="shipped"/>.
        /// </summary>
        public static string Resolve(string shipped, string readFrom = null)
        {
            var mine = FileOf(Path.GetFileName(shipped));
            if (mine == null || !File.Exists(mine)) return shipped;
            if (readFrom != null && string.Equals(Path.GetFullPath(readFrom), Path.GetFullPath(mine), StringComparison.OrdinalIgnoreCase))
                return shipped;
            return mine;
        }
    }
}
