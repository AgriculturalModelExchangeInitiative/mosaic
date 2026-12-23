using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Mosaic.Orchestration;
using Mosaic.Outputs;
using Mosaic.Project;

namespace Mosaic.Runs
{
    /// <summary>
    /// A multiple run's treatments on several processes at once, then put back together as one run would have written
    /// them.
    ///
    /// <para><b>Processes, not threads.</b> A treatment runs on statics — the one <see cref="RunCore.RunInstance"/>, the
    /// project's items it changes as it goes (the site's sowing window, the overrides), the output tree's aggregated
    /// pages, the treatment's .model.xml. Threads would share all of them; a process has its own. Each worker loads the
    /// project from disk, runs one block of treatments into a folder of its own, and the block's files are merged.</para>
    ///
    /// <para><b>The merge gives the bytes a single run gives.</b> A treatment's own pages are its own files: moved. The
    /// aggregated pages — the summary and the metadata, one row per treatment — are the first worker's file followed by
    /// the rows of the others, in the order of the treatments; the metadata's duration is the whole run's. The plan is
    /// the first treatment's (the first block's); the component table the last one's (the last block's); the bindings,
    /// the first treatment's census then every block's calendars, as a single run accumulates them.</para>
    ///
    /// <para><b>A block starts fresh where a single run would carry on.</b> The treatments share the project's items
    /// and change some as they run (the sowing found, the site's window): what one treatment left, the next read.
    /// Comparing a parallel run with a single one, file for file, is what says whether that mattered.</para>
    /// </summary>
    public static class ParallelRun
    {
        /// <summary>What a worker writes on its output, one line each, for the process that runs it.</summary>
        public const string Started = "@@started ", Done = "@@done ", Failed = "@@failed ", End = "@@end ";

        /// <summary>The file whose presence asks a worker to stop after the treatment it is on.</summary>
        public const string StopFile = "stop";

        /// <summary>
        /// Why the treatments of <paramref name="multi"/> cannot run in parallel; null when they can. Only the output
        /// tree is merged — a stacked view assembles its document in memory —, a zip would be packed before the merge,
        /// and a multi-year run's treatments are its years.
        /// </summary>
        public static string Refusal(RunItemModeMulti multi)
        {
            if (multi == null) return "not a multiple run";
            if (multi.MultiRuns.Count < 2) return "a single treatment";
            if (multi.MultiYear) return "run over several years";
            if (multi.SaveZip) return "zipped output";
            return null;
        }

        /// <summary>The treatments, in as many consecutive blocks as there are workers, sizes differing by one at most.</summary>
        public static List<(int From, int To)> Blocks(int count, int workers)
        {
            workers = Math.Max(1, Math.Min(workers, count));
            var blocks = new List<(int, int)>();
            for (int k = 0, from = 0; k < workers; k++)
            {
                int size = count / workers + (k < count % workers ? 1 : 0);
                blocks.Add((from, from + size));
                from += size;
            }
            return blocks;
        }

        /// <summary>
        /// Several workers share the machine: their server collectors are not pinned to the cores — pinned, every
        /// worker's heaps would sit on the same first cores. Nothing else is held back: measured on a 48-treatment run (8 workers,
        /// 26 Nov. 2026), probes in series and a share of the heaps each took 63 s, the probes in parallel and every
        /// heap 36 s — 37 s pinned —, against 88 s for the whole run in one process.
        /// </summary>
        public static void ShareTheCores(System.Diagnostics.ProcessStartInfo start, int workers)
        {
            if (workers < 2) return;
            start.Environment["DOTNET_GCNoAffinitize"] = "1";
        }

        /// <summary>How many workers for <paramref name="treatments"/>: a core each, one left to the window, eight at most.</summary>
        public static int Workers(int treatments) => Math.Max(1, Math.Min(treatments, Math.Min(8, Environment.ProcessorCount - 1)));

        // ------------------------------------------------------------------ the worker

        /// <summary>
        /// A worker that stays: one job per line of <paramref name="input"/>, the arguments of <see cref="Work"/> separated
        /// by tabs, each answered with <see cref="End"/> and its exit code; <c>quit</c> or the end of the input ends it.
        /// A calibration runs the same treatments again and again: the process, its components and their compiled code
        /// stay; the project is read again at every job, as a new process would read it.
        /// </summary>
        public static int Serve(TextReader input, TextWriter say)
        {
            string line;
            while ((line = input.ReadLine()) != null && line != "quit")
            {
                if (line.Length == 0) continue;
                int code = Work(line.Split('\t'), say);
                say.WriteLine(End + code.ToString(CultureInfo.InvariantCulture));
                say.Flush();
            }
            return 0;
        }

        /// <summary>
        /// One worker: <c>project run from to folder models [components] [values]</c>. Loads the project, sends the run's
        /// output into <c>folder</c>, runs treatments <c>from</c> to <c>to</c> (excluded) and says each on its output.
        /// <c>to</c> written <c>*</c>: <c>from</c> lists the treatments, <c>3,13,23</c> — a variety's, which are not
        /// consecutive. <c>values</c>, a file of <c>file id, item, parameter, value</c> lines (tab-separated,
        /// invariant culture), sets parameters before the first treatment: the values a calibration tries, which the
        /// files on disk do not hold. Returns the process's exit code.
        /// </summary>
        public static int Work(IReadOnlyList<string> args, TextWriter say)
        {
            int at = -1;
            try
            {
                var project = args[0];
                var runName = args[1];
                var treatments = args[3] == "*"
                    ? args[2].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(t => int.Parse(t, CultureInfo.InvariantCulture)).ToList()
                    : Enumerable.Range(int.Parse(args[2], CultureInfo.InvariantCulture),
                                       int.Parse(args[3], CultureInfo.InvariantCulture) - int.Parse(args[2], CultureInfo.InvariantCulture)).ToList();
                var folder = args[4];
                var shipped = args.Count > 5 && args[5] != "-" ? args[5] : null;
                var components = args.Count > 6 && args[6] != "-" ? args[6] : null;
                var values = args.Count > 7 && args[7] != "-" ? args[7] : null;

                ProjectFile.Load(project, false);
                var container = ProjectFile.This.FileContainer;
                if (shipped != null) DeclaredStep.ShippedFolder = shipped;
                // a .model.xml the interface has just made beside the project, which the project on disk may not name yet
                if (components != null && (string.IsNullOrWhiteSpace(container.ModelFileName) || container.ModelFileName.Trim() == "?"))
                    container.ModelFileName = components;
                OutputTree.Enabled = true;

                var multi = container.RunFile[runName]?.Multi
                            ?? throw new InvalidOperationException($"run “{runName}” not found in {project}");
                multi.AbsoluteOutputDirectory = folder;
                if (values != null) Set(container, values);

                multi.InitRun(true);
                foreach (var treatment in treatments)
                {
                    at = treatment;
                    if (File.Exists(Path.Combine(folder, StopFile))) break;
                    say.WriteLine(Started + at.ToString(CultureInfo.InvariantCulture));
                    say.Flush();
                    ((IRunItemModeContainer)multi).StepRun(true, at);
                    say.WriteLine(Done + at.ToString(CultureInfo.InvariantCulture));
                    say.Flush();
                }
                at = -1;
                multi.EndRun(true);
                return 0;
            }
            catch (Exception e)
            {
                say.WriteLine(Failed + at.ToString(CultureInfo.InvariantCulture) + " " + (e.InnerException ?? e).Message.Replace('\n', ' '));
                say.WriteLine(e.ToString());
                say.Flush();
                return 1;
            }
        }

        /// <summary>The values of a values file, written into the parameter items they name.</summary>
        private static void Set(FileContainer container, string path)
        {
            foreach (var line in File.ReadAllLines(path))
            {
                var cells = line.Split('	');
                if (cells.Length != 4) continue;
                var item = (container[cells[0]] as ProjectDataFile<CropParameterItem>)?.Items.FirstOrDefault(i => i.Name == cells[1])
                           ?? throw new InvalidOperationException($"“{cells[1]}” not found in the {cells[0]} file");
                item.ParamValue[cells[2]] = double.Parse(cells[3], CultureInfo.InvariantCulture);
            }
        }

        /// <summary>A values file's line: the file, the item, the parameter, the value.</summary>
        public static string ValueLine(string fileId, string item, string parameter, double value) =>
            string.Join("	", fileId, item, parameter, value.ToString("R", CultureInfo.InvariantCulture));

        // ------------------------------------------------------------------ the merge

        /// <summary>
        /// The workers' trees, in the order of their blocks, as one: <paramref name="parts"/> are the workers' trees
        /// (their folder, then the run's output name), <paramref name="rows"/> how many treatments each finished.
        /// <paramref name="target"/> is emptied first, as a run empties its tree.
        /// </summary>
        public static void Merge(IReadOnlyList<string> parts, IReadOnlyList<int> rows, string target, TimeSpan duration)
        {
            if (Directory.Exists(target)) Directory.Delete(target, true);
            Directory.CreateDirectory(target);

            var started = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var bindings = new List<string>();

            for (int k = 0; k < parts.Count; k++)
            {
                if (!Directory.Exists(parts[k])) continue;
                foreach (var file in Directory.GetFiles(parts[k], "*", SearchOption.AllDirectories))
                {
                    var relative = Path.GetRelativePath(parts[k], file);
                    var into = Path.Combine(target, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(into));
                    bool atRoot = !relative.Contains(Path.DirectorySeparatorChar) && !relative.Contains(Path.AltDirectorySeparatorChar);

                    // the one file of the run that every treatment adds a row to
                    if (atRoot && file.EndsWith(RunMetadata.Extension, StringComparison.OrdinalIgnoreCase))
                    {
                        // the headings once, from the first block; then each block's rows
                        if (started.Add(relative)) File.Copy(file, into, true);
                        else AppendLast(file, into, rows[k]);
                    }
                    else if (atRoot && Path.GetFileName(file).Equals(Bindings, StringComparison.OrdinalIgnoreCase))
                    {
                        bindings.Add(File.ReadAllText(file));
                    }
                    else if (atRoot && Path.GetFileName(file).Equals("output-plan.txt", StringComparison.OrdinalIgnoreCase))
                    {
                        // the plan of the first treatment to build its step, as a single run keeps it
                        if (started.Add(relative)) File.Copy(file, into, true);
                    }
                    else if (atRoot && Errors.Contains(Path.GetFileName(file)))
                    {
                        // what went wrong, all of it
                        File.AppendAllText(into, File.ReadAllText(file));
                    }
                    else
                    {
                        // a treatment's own page, or what a single run leaves as the last treatment left it
                        File.Copy(file, into, true);
                    }
                }
            }

            if (bindings.Count > 0) File.WriteAllText(Path.Combine(target, Bindings), MergeBindings(bindings));

            foreach (var file in Directory.GetFiles(target, "*" + RunMetadata.Extension))
                SetDuration(file, duration);
        }

        private const string Bindings = "output-bindings.txt";

        /// <summary>A calendar of the bindings file: the treatments that share it, then the calendar's own line.</summary>
        private static readonly System.Text.RegularExpressions.Regex Calendar = new(
            @"^   \[(?<names>[^\]\r\n]*)\](?<end>\r?\n)(?<line>   calendar[^\n]*\n)", System.Text.RegularExpressions.RegexOptions.Multiline);

        /// <summary>
        /// The bindings of a single run, from its blocks': the census of the first treatment — the first block's —, then
        /// every calendar in the order a single run meets them, each with all the treatments that share it, in order.
        /// </summary>
        private static string MergeBindings(IReadOnlyList<string> blocks)
        {
            var first = Calendar.Match(blocks[0]);
            var census = first.Success ? blocks[0][..first.Index] : blocks[0];
            var calendars = new List<(string Line, List<string> Names)>();
            string end = Environment.NewLine;
            foreach (var block in blocks)
                foreach (System.Text.RegularExpressions.Match match in Calendar.Matches(block))
                {
                    end = match.Groups["end"].Value;
                    var line = match.Groups["line"].Value;
                    var names = match.Groups["names"].Value.Split(", ");
                    var known = calendars.FindIndex(c => c.Line == line);
                    if (known < 0) calendars.Add((line, names.ToList()));
                    else calendars[known].Names.AddRange(names);
                }

            var text = new StringBuilder(census);
            foreach (var (line, names) in calendars)
                text.Append("   [" + string.Join(", ", names) + "]" + end + line);
            return text.ToString();
        }

        /// <summary>The files a run appends what went wrong to: every block's, kept.</summary>
        private static readonly HashSet<string> Errors = new(StringComparer.OrdinalIgnoreCase) { "output-errors.txt", "output-modules-error.txt", "output-day-error.txt" };

        /// <summary>The last <paramref name="count"/> lines of <paramref name="from"/>, appended to <paramref name="to"/> as bytes.</summary>
        private static void AppendLast(string from, string to, int count)
        {
            if (count <= 0) return;
            var bytes = File.ReadAllBytes(from);
            // lines end in \r\n or \n: walk back over count line ends, the file's own last one included
            int start = bytes.Length, seen = 0;
            for (int i = bytes.Length - 1; i >= 0; i--)
            {
                if (bytes[i] != (byte)'\n') continue;
                if (i == bytes.Length - 1) continue;
                if (++seen == count) { start = i + 1; break; }
            }
            if (seen < count) start = Preamble(bytes);
            using var stream = new FileStream(to, FileMode.Append, FileAccess.Write);
            stream.Write(bytes, start, bytes.Length - start);
        }

        private static int Preamble(byte[] bytes) =>
            bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;

        /// <summary>The metadata's « duration » cell, the whole run's rather than the first block's.</summary>
        private static void SetDuration(string file, TimeSpan duration)
        {
            var bytes = File.ReadAllBytes(file);
            var text = new UTF8Encoding(false).GetString(bytes, Preamble(bytes), bytes.Length - Preamble(bytes));
            int line = text.IndexOf("Beginning of simulation:", StringComparison.Ordinal);
            if (line < 0) return;
            int end = text.IndexOf('\n', line);
            if (end < 0) end = text.Length;
            var content = text.Substring(line, end - line);
            bool carriage = content.EndsWith("\r", StringComparison.Ordinal);
            var cells = content.TrimEnd('\r').Split('\t');
            if (cells.Length < 4) return;
            cells[3] = duration.ToString();
            var rewritten = string.Join("\t", cells) + (carriage ? "\r" : "");
            text = text.Substring(0, line) + rewritten + text.Substring(end);
            using var stream = new FileStream(file, FileMode.Create, FileAccess.Write);
            stream.Write(bytes, 0, Preamble(bytes));
            var body = new UTF8Encoding(false).GetBytes(text);
            stream.Write(body, 0, body.Length);
        }
    }
}
