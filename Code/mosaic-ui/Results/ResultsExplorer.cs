using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Mosaic.Project;
using Mosaic.Runs;

namespace Mosaic.Ui
{
    /// <summary>A run of the project, as the Simulations panel lists it.</summary>
    public sealed class RunEntry
    {
        public RunEntry(RunItem run, QueueMark mark = null)
        {
            Run = run;
            Mark = mark ?? new QueueMark();
        }

        public RunItem Run { get; }

        /// <summary>Ticked for the queue, and where the run is in it.</summary>
        public QueueMark Mark { get; }
        public string Name => Run.Name;

        public string Detail => Run.Multi.MultiRuns.Count switch
        {
            0 => "no treatment",
            1 => "1 treatment",
            var n => $"{n} treatments",
        };
    }

    /// <summary>A folder of outputs, a sub-folder of pages, or a file.</summary>
    public sealed class ResultNode
    {
        public string Title { get; init; } = "";
        public string Detail { get; init; } = "";
        public string Path { get; init; }
        public bool IsFile { get; init; }
        public bool IsExpanded { get; set; }
        public List<ResultNode> Children { get; } = new();

        public override string ToString() => Title;
    }

    /// <summary>
    /// The outputs the project's runs have written, folder by folder: what is at the root of a run's
    /// folder — the summary, the metadata, the plan of the step — then its pages, a folder each, a file
    /// per treatment.
    /// </summary>
    public static class ResultsExplorer
    {
        /// <summary>The folders the runs write into, those that exist.</summary>
        public static List<(string Title, string Folder)> RunFolders()
        {
            var folders = new List<(string, string)>();
            var runs = ProjectFile.This?.FileContainer?.RunFile?.Items;
            if (runs == null) return folders;

            foreach (var run in runs)
            {
                string folder;
                try { folder = RunEngine.OutputFolder(run); }
                catch (Exception) { continue; }   // a run whose output path does not make a path
                if (Directory.Exists(folder) && folders.All(f => !Same(f.Item2, folder)))
                    folders.Add((run.Name, folder));
            }

            return folders;
        }

        public static List<ResultNode> Build(IEnumerable<(string Title, string Folder)> roots, string expanded)
        {
            var nodes = new List<ResultNode>();
            foreach (var (title, folder) in roots)
            {
                if (!Directory.Exists(folder)) continue;

                // when it was run, and whether what it read has changed since
                var written = Files(folder).Select(f => { try { return File.GetLastWriteTime(f); } catch (Exception) { return DateTime.MinValue; } })
                                           .DefaultIfEmpty(DateTime.MinValue).Max();
                var changed = written == DateTime.MinValue ? new List<string>() : ChangedSince(written);
                var root = new ResultNode
                {
                    Title = title,
                    Detail = System.IO.Path.GetFileName(folder.TrimEnd('\\', '/'))
                             + (written == DateTime.MinValue ? "" : $" · {written:dd/MM HH:mm}")
                             + (changed.Count == 0 ? "" : $" · to run again ({string.Join(", ", changed.Take(3))}{(changed.Count > 3 ? "…" : "")} changed)"),
                    Path = folder,
                    IsExpanded = expanded != null && Same(folder, expanded),
                };

                foreach (var file in Files(folder).Where(f => !Technical(f))) root.Children.Add(Leaf(file, true));

                foreach (var sub in Listed(() => Directory.GetDirectories(folder)).Where(d => !Technical(d)).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                {
                    if (Same(sub, OutputTable.TablesFolder(folder)))
                    {
                        // the tables the model declares: one node each, its runs together first, then each run
                        foreach (var table in Listed(() => Directory.GetDirectories(sub)).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                        {
                            var runs = Files(table).Where(OutputTable.IsTable).ToList();
                            if (runs.Count == 0) continue;
                            var tableNode = new ResultNode
                            {
                                Title = System.IO.Path.GetFileName(table),
                                Detail = $"{runs.Count} run(s)",
                                Path = table,
                            };
                            tableNode.Children.Add(new ResultNode { Title = "Every run", Detail = "one after the other", Path = table, IsFile = true });
                            foreach (var file in runs) tableNode.Children.Add(Leaf(file, false));
                            root.Children.Add(tableNode);
                        }
                        continue;
                    }

                    var files = Files(sub).ToList();
                    if (files.Count == 0) continue;

                    var node = new ResultNode
                    {
                        Title = System.IO.Path.GetFileName(sub),
                        Detail = $"{files.Count} file(s)",
                        Path = sub,
                    };
                    foreach (var file in files) node.Children.Add(Leaf(file, false));
                    root.Children.Add(node);
                }

                nodes.Add(root);
            }

            return nodes;
        }

        /// <summary>
        /// The project's input files written after <paramref name="since"/> — the document, its crop library, its .model.xml —
        /// by name: the outputs older than them no longer say what the project would give.
        /// </summary>
        public static List<string> ChangedSince(DateTime since)
        {
            var project = ProjectFile.This;
            if (project?.FileContainer == null) return new List<string>();

            var inputs = new List<string> { project.Path };
            foreach (var id in new FileContainer().AllID)
            {
                try { inputs.Add(project.FileContainer[id].AbsoluteFileName); }
                catch (Exception) { }
            }
            var components = project.FileContainer.ModelFileName;
            if (!string.IsNullOrWhiteSpace(components) && components.Trim() != "?") inputs.Add(project.GetAbsoluteFileName(components.Trim()));

            return inputs.Where(p => !string.IsNullOrWhiteSpace(p) && !p.TrimEnd().EndsWith("?"))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(p =>
                {
                    try { return File.Exists(p) && File.GetLastWriteTime(p) > since.AddSeconds(2); }
                    catch (Exception) { return false; }
                })
                .Select(System.IO.Path.GetFileName)
                .ToList();
        }

        /// <summary>
        /// The model's own traces — the step's plan, the bindings, the components' table, the calls of each step and their folders —: a modeler's
        /// reading, shown in the modeler's mode only. What went wrong (<c>output-errors.txt</c>) stays in sight.
        /// </summary>
        private static bool Technical(string path)
        {
            if (DesignSettings.Modeler) return false;
            var name = System.IO.Path.GetFileName(path.TrimEnd('\\', '/'));
            return name.Equals("output-plan.txt", StringComparison.OrdinalIgnoreCase)
                   || name.Equals("output-bindings.txt", StringComparison.OrdinalIgnoreCase)
                   || (name.StartsWith("output-modules", StringComparison.OrdinalIgnoreCase)
                       || name.StartsWith("output-calls", StringComparison.OrdinalIgnoreCase)) && !name.Contains("error", StringComparison.OrdinalIgnoreCase);
        }

        private static IEnumerable<string> Files(string folder) =>
            Listed(() => Directory.GetFiles(folder))
                .Where(f => !f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// A folder's content, or nothing when it cannot be listed — protected, on a network gone, deleted in between:
        /// the tree shows what it can read rather than stopping.
        /// </summary>
        private static string[] Listed(Func<string[]> list)
        {
            try { return list(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return Array.Empty<string>();
            }
        }

        /// <summary>At a folder's root a file is told by what it is; in a page's folder, by its treatment.</summary>
        private static ResultNode Leaf(string path, bool atRoot)
        {
            // two parts in these names: what the file is, then its format
            string Named(string extension) => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase)
                ? System.IO.Path.GetFileName(path)[..^extension.Length] : null;
            var page = Named(Mosaic.Outputs.RunMetadata.Extension) != null ? "Simulation metadata" : null;
            return new ResultNode
            {
                Title = atRoot && page != null ? page : Named(Mosaic.Orchestration.StepTrace.Extension) ?? System.IO.Path.GetFileNameWithoutExtension(path),
                Detail = atRoot ? System.IO.Path.GetFileName(path) : "",
                Path = path,
                IsFile = true,
            };
        }

        public static bool Same(string a, string b)
        {
            static string Full(string path)
            {
                try { return System.IO.Path.GetFullPath(path).TrimEnd('\\', '/'); }
                catch (Exception) { return (path ?? "").TrimEnd('\\', '/'); }
            }
            return string.Equals(Full(a), Full(b), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The file a run's folder opens on: its summary, else its first table.</summary>
        public static string FirstFile(string folder)
        {
            if (!Directory.Exists(folder)) return null;
            var summary = Listed(() => Directory.GetDirectories(OutputTable.TablesFolder(folder)))
                .Where(t => OutputTable.Kind(t) == Mosaic.Project.ObservationKind.Summary).OrderBy(t => t, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            if (summary != null) return summary;
            return Listed(() => Directory.GetFiles(folder, "*", SearchOption.AllDirectories)).Where(OutputTable.IsTable)
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        }
    }
}
