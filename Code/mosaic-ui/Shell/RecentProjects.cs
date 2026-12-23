using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Mosaic.Ui
{
    /// <summary>A project opened before: where it is, and when it was last opened.</summary>
    public sealed record RecentProject(string Path, DateTime Opened)
    {
        public string Name => Mosaic.Project.ExperimentDocument.Stem(Path);
        public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";
        public bool Exists => File.Exists(Path);
    }

    /// <summary>
    /// The projects opened lately, most recent first, kept per user in
    /// <c>%LOCALAPPDATA%\MOSAIC\recent.json</c>. A file that cannot be read is an empty
    /// list, never an error: losing the list costs a click, refusing to start costs the session.
    /// </summary>
    public static class RecentProjects
    {
        private const int Kept = 20;

        private static string Store => System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MOSAIC", "recent.json");

        public static IReadOnlyList<RecentProject> All()
        {
            try
            {
                if (!File.Exists(Store)) return Array.Empty<RecentProject>();
                return JsonSerializer.Deserialize<List<RecentProject>>(File.ReadAllText(Store))
                           ?.Where(p => !string.IsNullOrWhiteSpace(p.Path))
                           .OrderByDescending(p => p.Opened)
                           .ToList()
                       ?? new List<RecentProject>();
            }
            catch (Exception)
            {
                return Array.Empty<RecentProject>();
            }
        }

        /// <summary>A project just opened: first of the list.</summary>
        public static void Add(string path) =>
            Save(new[] { new RecentProject(System.IO.Path.GetFullPath(path), DateTime.Now) }
                .Concat(All().Where(p => !Same(p.Path, path))));

        public static void Remove(string path) => Save(All().Where(p => !Same(p.Path, path)));

        private static void Save(IEnumerable<RecentProject> projects)
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Store)!);
                File.WriteAllText(Store, JsonSerializer.Serialize(projects.Take(Kept).ToList(),
                    new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception)
            {
                // the list is a convenience: failing to keep it must not stop anything
            }
        }

        private static bool Same(string a, string b) =>
            string.Equals(System.IO.Path.GetFullPath(a), System.IO.Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
    }
}
