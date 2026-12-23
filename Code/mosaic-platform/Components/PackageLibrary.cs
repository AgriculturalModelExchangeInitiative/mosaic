using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;

namespace Mosaic.Components
{
    /// <summary>
    /// Where the assembly of a package is found when nothing in the platform references it — which is the
    /// point of the <c>packages</c> folder: a package is built on its own, and a component names it.
    ///
    /// <para>Looked for, in order: among the assemblies already loaded; beside the executable; in the
    /// build output of its project under the repository's <c>packages</c> folder, the newest build
    /// winning, Debug or Release (<see cref="Root"/>).</para>
    /// </summary>
    public static class PackageLibrary
    {
        public const string FolderName = "packages";

        /// <summary>The package's assembly, or null when no build of it is found.</summary>
        public static Assembly Load(string package)
        {
            if (string.IsNullOrWhiteSpace(package)) return null;

            if (InMemory)
                lock (Read)
                    if (Cache.TryGetValue(package, out var cached)) return cached;

            // in memory, an older context's copy is not the one: only the host's own are taken as they are
            var loaded = (InMemory ? AssemblyLoadContext.Default.Assemblies : AppDomain.CurrentDomain.GetAssemblies())
                .FirstOrDefault(a => string.Equals(a.GetName().Name, package, StringComparison.OrdinalIgnoreCase));
            if (loaded != null) return loaded;

            var beside = Path.Combine(AppContext.BaseDirectory, package + ".dll");
            if (File.Exists(beside)) return Assembly.LoadFrom(beside);

            var built = Built(package);
            return built == null ? null : LoadBuilt(built);
        }

        // ------------------------------------------------------------------ in memory, for an application left open

        /// <summary>
        /// Components read into memory rather than loaded from their file: the file stays free, and the package can
        /// be rebuilt while the application runs — MOSAIC's case. Off for the console and the non-regression,
        /// which load as they always did.
        /// </summary>
        public static bool InMemory { get; set; }

        private static readonly Dictionary<string, (string Path, DateTime Written)> Read = new(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> Folders = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The packages read into memory, by name, in the current context.</summary>
        private static readonly Dictionary<string, Assembly> Cache = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Where they are read: a context of their own, replaced when one of them is rebuilt.</summary>
        private static PackageContext _context;
        private static int _generation;

        /// <summary>A package's build, loaded from its file — or, <see cref="InMemory"/>, from its bytes into the packages' context, its folder remembered for its dependencies.</summary>
        private static Assembly LoadBuilt(string path)
        {
            if (!InMemory) return Assembly.LoadFrom(path);

            var name = Path.GetFileNameWithoutExtension(path);
            lock (Read)
            {
                if (Cache.TryGetValue(name, out var cached)) return cached;
                _context ??= new PackageContext(++_generation);
                Folders.Add(Path.GetDirectoryName(path) ?? "");
                Read[name] = (path, File.GetLastWriteTimeUtc(path));

                var pdb = Path.ChangeExtension(path, ".pdb");
                using var code = new MemoryStream(File.ReadAllBytes(path));
                using var symbols = File.Exists(pdb) ? new MemoryStream(File.ReadAllBytes(pdb)) : null;
                var assembly = symbols == null ? _context.LoadFromStream(code) : _context.LoadFromStream(code, symbols);
                Cache[name] = assembly;
                return assembly;
            }
        }

        /// <summary>
        /// The packages' context: a dependency is the host's when the host has it (the platform, the framework), else the
        /// newest build beside a package read, or under the packages folder, read the same way.
        /// </summary>
        private sealed class PackageContext : AssemblyLoadContext
        {
            public PackageContext(int generation) : base("MOSAIC packages " + generation) { }

            protected override Assembly Load(AssemblyName name)
            {
                if (Default.Assemblies.Any(a => string.Equals(a.GetName().Name, name.Name, StringComparison.OrdinalIgnoreCase)))
                    return null;
                string[] folders;
                lock (Read) folders = Folders.ToArray();
                var file = folders.Select(f => Path.Combine(f, name.Name + ".dll")).FirstOrDefault(File.Exists) ?? Built(name.Name);
                return file == null ? null : LoadBuilt(file);
            }
        }

        /// <summary>
        /// The packages rebuilt since they were read are read again, all of them in a new context, the next time a
        /// component asks for one: a run started after a rebuild runs the new code, MOSAIC left open. Returns the
        /// rebuilt ones.
        /// </summary>
        public static IReadOnlyList<string> Refresh()
        {
            var rebuilt = Rebuilt();
            if (rebuilt.Count == 0) return rebuilt;
            lock (Read)
            {
                Cache.Clear();
                Read.Clear();
                _context = null;
            }
            return rebuilt;
        }

        /// <summary>The packages rebuilt since they were read into memory: <see cref="Refresh"/> reads them again.</summary>
        public static IReadOnlyList<string> Rebuilt()
        {
            lock (Read)
                return Read.Where(r =>
                    {
                        try { return File.Exists(r.Value.Path) && File.GetLastWriteTimeUtc(r.Value.Path) > r.Value.Written; }
                        catch (Exception) { return false; }
                    })
                    .Select(r => r.Key).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>
        /// The package's build under the packages folder, or null: its own project's output (the folder whose project
        /// is named after it), in the host's configuration (Debug, Release) when there is one — never a copy another
        /// package keeps of it as a dependency, whatever its date. Without a project of its name, the newest build of
        /// that name.
        /// </summary>
        public static string Built(string package)
        {
            var root = Root();
            if (root == null) return null;
            if (OwnBuild(root, package) is { } own) return own;

            var bin = Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar;
            return Directory.EnumerateFiles(root, package + ".dll", SearchOption.AllDirectories)
                .Where(f => f.Contains(bin))
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
        }

        private static readonly Dictionary<string, string> Projects = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The host's configuration: its own build's (Debug, Release).</summary>
        private static readonly string Configuration =
            typeof(PackageLibrary).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration ?? "Debug";

        /// <summary>The output of the package's own project, in the host's configuration first; null without a project of its name.</summary>
        private static string OwnBuild(string root, string package)
        {
            string project;
            lock (Projects)
            {
                if (!Projects.TryGetValue(package, out project) || project != null && !File.Exists(project))
                {
                    Projects.Clear();
                    var bin = Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar;
                    var obj = Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar;
                    foreach (var file in Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories)
                                                  .Where(f => !f.Contains(bin) && !f.Contains(obj)))
                    {
                        var declared = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(file), @"<AssemblyName>\s*([^<]+?)\s*</AssemblyName>");
                        Projects.TryAdd(declared.Success ? declared.Groups[1].Value : Path.GetFileNameWithoutExtension(file), file);
                    }
                    if (!Projects.TryGetValue(package, out project)) Projects[package] = project = null;
                }
            }
            if (project == null) return null;

            var output = Path.Combine(Path.GetDirectoryName(project) ?? "", "bin");
            if (!Directory.Exists(output)) return null;
            var mine = Path.Combine(output, Configuration);
            return new[] { mine, output }.Where(Directory.Exists)
                .Select(folder => Directory.EnumerateFiles(folder, package + ".dll", SearchOption.AllDirectories)
                                           .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault())
                .FirstOrDefault(f => f != null);
        }

        /// <summary>
        /// The packages folder: the one beside the executable, else the repository's — the one that holds
        /// <c>packages.targets</c>, NuGet naming its own folder the same —, or null.
        /// </summary>
        public static string Root()
        {
            var beside = Path.Combine(AppContext.BaseDirectory, FolderName);
            if (Directory.Exists(beside)) return beside;
            for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
            {
                var candidate = Path.Combine(folder.FullName, FolderName);
                if (File.Exists(Path.Combine(candidate, "packages.targets"))) return candidate;
            }

            return null;
        }
    }
}
