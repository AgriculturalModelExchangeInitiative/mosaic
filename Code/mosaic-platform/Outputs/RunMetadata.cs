using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Mosaic.Project;
using Mosaic.Simulation;

namespace Mosaic.Outputs
{
    /// <summary>
    /// The run's provenance, <c>&lt;project&gt;.run.txt</c> beside the tables: the version, when the run began and how long
    /// it took, the project's files, the run's author, every warning's text, then one row per treatment saying which
    /// items it ran with and which warnings it raised.
    ///
    /// <para><b>What the other files do not say</b>: what
    /// each treatment was given is the table « Run »; the model, its packages, the registry and every value with its origin,
    /// <c>Resolved/&lt;treatment&gt;.xml</c> (<see cref="ResolvedRun"/>). It keeps the run as a whole: when, how long, who,
    /// the project's files, and the warnings. The duration is written once the run is over (<see cref="Complete"/>).</para>
    /// </summary>
    public static class RunMetadata
    {
        public const string Extension = ".run.txt";

        private static readonly (string Name, string Code)[] Columns =
        {
            ("run_id", "RUID"), ("warning_meteo", "WARNMET"), ("warning_cut_grain", "WARNGRAIN"), ("warning_climate", "WARNCLIMATE"),
        };

        // the run's file and its lines so far: the preamble and the headings from its first treatment, a row from each
        private static string _path;
        private static List<string[]> _lines;

        /// <summary>A new run: the next treatment starts the file again.</summary>
        public static void Restart() => (_path, _lines) = (null, null);

        /// <summary>One treatment's row, written into the project's file — <c>&lt;folder&gt;.run.txt</c> in the folder.</summary>
        public static void Add(Run run, string folder, string runId)
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, Path.GetFileName(folder) + Extension);
            if (_lines == null || _path != path)
            {
                _path = path;
                _lines = Provenance(run).ToList();
                _lines.Add(Columns.Select(c => c.Name).ToArray());
                _lines.Add(Columns.Select(_ => "text").ToArray());
                _lines.Add(Columns.Select(c => c.Code).ToArray());
            }
            _lines.Add(new[]
            {
                runId, Caught("warning_meteo"), Caught("warning_cut_grain"), Caught("warning_climate"),
            });
            Save();
        }

        /// <summary>The run is over: its real duration, written into the file.</summary>
        public static void Complete()
        {
            if (_lines == null) return;
            var timing = _lines.FindIndex(l => l.Length >= 4 && l[0] == "Beginning of simulation:");
            if (timing >= 0) _lines[timing][3] = (DateTime.Now - OutputTree.RunStarted).ToString();
            Save();
        }

        private static void Save()
        {
            try
            {
                using var writer = new StreamWriter(_path, false, Encoding.UTF8);
                foreach (var line in _lines)
                {
                    foreach (var cell in line) { writer.Write(cell ?? ""); writer.Write('\t'); }
                    writer.WriteLine();
                }
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("Writing the run metadata failed: " + e.Message);
            }
        }

        /// <summary>YES or NO — never blank, even for a warning never armed.</summary>
        private static string Caught(string name) =>
            Warning.warningsCatched.TryGetValue(name, out var raised) && raised ? "YES" : "NO";

        /// <summary>The version, the timing, the files, the run's own description, and every warning's text.</summary>
        private static IEnumerable<string[]> Provenance(Run run)
        {
            var project = ProjectFile.This;
            yield return new[] { "MOSAIC " + ProjectFile.Version, "build:", ProjectFile.Build };
            yield return new[] { "Beginning of simulation:", OutputTree.RunStarted.ToString("dd/MM/yyyy HH:mm:ss"),
                                 "duration:", (DateTime.Now - OutputTree.RunStarted).ToString() };
            yield return Array.Empty<string>();
            yield return new[] { "Executable path:", Directory.GetCurrentDirectory() };
            yield return new[] { "Project:", project?.Path };
            foreach (var (library, _) in project?.FileContainer.CropLibraries ?? new List<(string, string)>())
                yield return new[] { "Crop library:", library };
            yield return Array.Empty<string>();
            yield return new[] { "Comments:", run.RunDef?.Comments };
            yield return Array.Empty<string>();
            foreach (var warning in Warning.listWarning)
                yield return new[] { warning.name + ":", warning.description };
            yield return Array.Empty<string>();
        }
    }
}
