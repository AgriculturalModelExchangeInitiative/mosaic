using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Mosaic.Ui
{
    /// <summary>
    /// A package's sources, as one works on them from MOSAIC: a CROP2ML package brought into the Components
    /// folder, a package rebuilt after its code was changed, its folder opened. Nothing in the platform references a
    /// package (packages/packages.targets builds them all with the hosts): a project in that folder is a
    /// package, and a component names it.
    /// </summary>
    public static class PackageWorkshop
    {
        /// <param name="InPlace">Written where it is, in Components: nothing copied.</param>
        public sealed record Imported(string Name, string Folder, string Project, bool InPlace = false);

        /// <summary>
        /// The package at <paramref name="from"/> brought into <paramref name="componentsRoot"/>: a project (a .csproj in the
        /// folder) copied as it is, its bin and obj left behind; else the C# sources of a CROP2ML package (its src/cs when
        /// it has one, else every .cs under it), given a project named after the folder.
        /// </summary>
        /// <exception cref="InvalidOperationException">Why it cannot be, in words.</exception>
        public static Imported Import(string from, string componentsRoot)
        {
            if (string.IsNullOrWhiteSpace(componentsRoot) || !Directory.Exists(componentsRoot))
                throw new InvalidOperationException("The repository's packages folder cannot be found.");
            from = Path.GetFullPath(from).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            var project = Directory.GetFiles(from, "*.csproj", SearchOption.TopDirectoryOnly).FirstOrDefault();
            var name = project != null ? AssemblyNameOf(project) : Clean(Path.GetFileName(from));
            if (name.Length == 0) throw new InvalidOperationException("The package name cannot make a component name.");

            // a package written where it is, in Components: taken in as it is — given a project if it has none
            var root = Path.GetFullPath(componentsRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(Path.GetDirectoryName(from), root, StringComparison.OrdinalIgnoreCase))
            {
                if (project != null) return new Imported(name, from, project, InPlace: true);
                var cs = new[] { Path.Combine(from, "src", "cs"), Path.Combine(from, "src", "csharp") }.FirstOrDefault(Directory.Exists);
                if (cs == null || !Directory.EnumerateFiles(cs, "*.cs", SearchOption.AllDirectories).Any(f => !Built(f)))
                    throw new InvalidOperationException($"packages/{Path.GetFileName(from)} has neither project (.csproj) nor C# under src/cs: "
                                                        + "write the package's C# there (or translate its CyML), then import it again.");
                var own = Path.Combine(from, name + ".csproj");
                File.WriteAllText(own,
                    "<Project Sdk=\"Microsoft.NET.Sdk\">\n\n"
                    + $"  <!-- {name}, the CROP2ML package of crop2ml/, in C# under src/cs. Nothing in MOSAIC references it: a component\n"
                    + "       names it, and the executor loads it from its build. -->\n\n"
                    + "  <PropertyGroup>\n    <TargetFramework>net8.0</TargetFramework>\n"
                    + $"    <AssemblyName>{name}</AssemblyName>\n    <RootNamespace>{name}</RootNamespace>\n"
                    + "    <Nullable>disable</Nullable>\n  </PropertyGroup>\n\n</Project>\n",
                    new UTF8Encoding(false));
                return new Imported(name, from, own, InPlace: true);
            }

            var to = Path.Combine(componentsRoot, name);
            if (Directory.Exists(to)) throw new InvalidOperationException($"packages/{name} already exists.");

            if (project != null)
            {
                Copy(from, to, _ => true);
                return new Imported(name, to, Path.Combine(to, Path.GetFileName(project)));
            }

            var sources = new[] { Path.Combine(from, "src", "cs"), Path.Combine(from, "src", "csharp") }.FirstOrDefault(Directory.Exists) ?? from;
            if (!Directory.EnumerateFiles(sources, "*.cs", SearchOption.AllDirectories).Any(f => !Built(f)))
                throw new InvalidOperationException("Neither project (.csproj) nor C# source in this folder: a CROP2ML package keeps its C# under src/cs.");
            Copy(sources, to, f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase));
            var csproj = Path.Combine(to, name + ".csproj");
            File.WriteAllText(csproj,
                "<Project Sdk=\"Microsoft.NET.Sdk\">\n\n"
                + $"  <!-- {name}: a CROP2ML package brought in by MOSAIC from {from.Replace("--", "-")}. Nothing in MOSAIC references it:\n"
                + "       a component names it, and the executor loads it from its build. -->\n\n"
                + "  <PropertyGroup>\n    <TargetFramework>net8.0</TargetFramework>\n"
                + $"    <AssemblyName>{name}</AssemblyName>\n    <RootNamespace>{name}</RootNamespace>\n"
                + "    <Nullable>disable</Nullable>\n  </PropertyGroup>\n\n</Project>\n",
                new UTF8Encoding(false));
            return new Imported(name, to, csproj);
        }

        /// <summary>The project in a package's folder; null when there is none.</summary>
        public static string ProjectIn(string folder) =>
            folder != null && Directory.Exists(folder) ? Directory.GetFiles(folder, "*.csproj").FirstOrDefault() : null;

        /// <summary>The packages the packages folder builds: its projects' assembly names.</summary>
        public static IReadOnlyList<string> Installed(string componentsRoot)
        {
            if (string.IsNullOrWhiteSpace(componentsRoot) || !Directory.Exists(componentsRoot)) return Array.Empty<string>();
            return Directory.GetDirectories(componentsRoot)
                .SelectMany(d => Directory.GetFiles(d, "*.csproj"))
                .Select(AssemblyNameOf)
                .Distinct(StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>
        /// The project built, as the non-regression builds (one node, none kept): whether it built, and its errors —
        /// or a line saying it built.
        /// </summary>
        public static async Task<(bool Ok, string Report)> Build(string project)
        {
            var start = new ProcessStartInfo("dotnet", $"build \"{project}\" -nologo -v q -m:1 -nodeReuse:false")
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            try
            {
                using var process = Process.Start(start);
                var output = process.StandardOutput.ReadToEndAsync();
                var errors = process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync();
                var lines = ((await output) + "\n" + (await errors)).Split('\n')
                    .Select(l => l.Trim()).Where(l => Regex.IsMatch(l, @"\berror\b", RegexOptions.IgnoreCase) && l.Contains(": "))
                    .Select(l => Regex.Replace(l, @"\s*\[[^\]]*\.csproj\]$", ""))
                    .Distinct().Take(12).ToList();
                return process.ExitCode == 0 && lines.Count == 0
                    ? (true, $"{Path.GetFileNameWithoutExtension(project)} built — the next run takes this version.")
                    : (false, lines.Count == 0 ? "The build failed." : string.Join("\n", lines));
            }
            catch (Exception e)
            {
                return (false, "dotnet not found or refused: " + e.Message);
            }
        }

        /// <summary>The project added to the solution beside the sources (best effort: Visual Studio shows it then).</summary>
        public static void AddToSolution(string sourceRoot, string project)
        {
            var solution = sourceRoot == null ? null : Path.Combine(sourceRoot, "Mosaic.sln");
            if (solution == null || !File.Exists(solution)) return;
            try
            {
                using var process = Process.Start(new ProcessStartInfo("dotnet", $"sln \"{solution}\" add \"{project}\"")
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                });
                process?.WaitForExit(30000);
            }
            catch (Exception)
            {
                // the solution is a convenience: the package builds without it
            }
        }

        /// <summary>The folder in the file explorer.</summary>
        public static void OpenFolder(string folder)
        {
            if (folder != null && Directory.Exists(folder))
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }

        private static string AssemblyNameOf(string project)
        {
            var declared = Regex.Match(File.ReadAllText(project), @"<AssemblyName>\s*([^<]+?)\s*</AssemblyName>");
            return declared.Success ? declared.Groups[1].Value : Path.GetFileNameWithoutExtension(project);
        }

        private static string Clean(string name) =>
            new string((name ?? "").Where(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '-').ToArray()).Trim('.');

        private static bool Built(string path)
        {
            var parts = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return parts.Any(p => p.Equals("bin", StringComparison.OrdinalIgnoreCase) || p.Equals("obj", StringComparison.OrdinalIgnoreCase)
                                  || p.Equals(".vs", StringComparison.OrdinalIgnoreCase));
        }

        private static void Copy(string from, string to, Func<string, bool> wanted)
        {
            foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(from, file);
                if (Built(relative) || !wanted(file)) continue;
                var target = Path.Combine(to, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
        }
    }
}

namespace Mosaic.Ui
{
    /// <summary>True when the value is there: a button that needs it is enabled.</summary>
    public sealed class NotNullConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
            value != null && !(value is string s && s.Length == 0);

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
