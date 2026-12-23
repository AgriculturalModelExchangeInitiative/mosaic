using Mosaic.Orchestration;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Mosaic.Project;
using Mosaic.Simulation;
using Mosaic.Kiosk;

namespace Mosaic.Outputs
{
    /// <summary>
    /// Writes a run's files: the tables the model declares in its outputs file (<see cref="Declared.OutputTables"/>), the
    /// run's provenance (<see cref="RunMetadata"/>), and its plan, bindings and blackboard for whoever reads the model.
    /// </summary>
    public static class OutputTree
    {
        /// <summary>
        /// Whether to write the files at all. Read when the run starts — <see cref="Run"/> follows it to decide whether to
        /// freeze the blackboard each step, which is what the tables are built from and costs about a quarter of the run.
        ///
        /// <para><b>The model decides</b>: one that declares tables gets them. <see cref="Forced"/> is for the tooling that
        /// turns it on before it knows which project it is about to read.</para>
        /// </summary>
        public static bool Enabled
        {
            get
            {
                if (Forced) return true;
                try { return DeclaredStep.ForLoadedProject() is { Outputs.Tables.Count: > 0 }; }
                catch (Exception) { return false; }
            }
            set => Forced = value;
        }

        /// <summary>Switched on from outside, whatever the project asks for.</summary>
        public static bool Forced { get; set; }
            = Environment.GetEnvironmentVariable("MOSAIC_OUTPUT_TREE") == "1"
              || Environment.GetEnvironmentVariable("MOSAIC_KIOSK_SHADOW") == "1";

        /// <summary>
        /// Write one treatment's files: the tables the model declares in its outputs file, the run's provenance, then — on
        /// their own, so that one failing does not take the others down — the run's plan, bindings and blackboard.
        /// </summary>
        /// <param name="run">The run that has just finished.</param>
        /// <param name="outputDirectory">The run's directory.</param>
        /// <param name="fileName">The treatment's name — one per treatment.</param>
        public static void Write(Run run, string outputDirectory, string fileName)
        {
            if (!Enabled) return;

            Guarded(outputDirectory, fileName, "tables", () =>
            {
                // the tables the model declares in its outputs file
                if (DeclaredStep.ForLoadedProject() is { Outputs.Tables.Count: > 0 } declared)
                    Declared.OutputTables.Write(declared.Outputs, new Declared.OutputRun(fileName, run.SavedSnapshots.ToList(), run), outputDirectory);
            });

            Guarded(outputDirectory, fileName, "run files", () =>
            {
                WriteBindings(outputDirectory, fileName, run);
                WritePlan(outputDirectory);
                DumpSlots(run, outputDirectory, fileName);
            });

            Guarded(outputDirectory, fileName, "provenance", () => RunMetadata.Add(run, outputDirectory, fileName));
            Guarded(outputDirectory, fileName, "resolved run", () => ResolvedRun.Write(run, outputDirectory, fileName));
        }

        /// <summary>
        /// One part of a treatment's files. Writing must never take the run down with it: the simulation has already
        /// run, and a failure here loses files, not results. But it must be SEEN: the file exists only when something
        /// failed, so its presence is the signal (one treatment's files quietly missing looks like a model that skipped it).
        /// </summary>
        private static void Guarded(string outputDirectory, string fileName, string what, Action write)
        {
            try
            {
                write();
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"Writing the {what} failed: " + e.Message);
                try
                {
                    File.AppendAllText(Path.Combine(outputDirectory, "output-errors.txt"),
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + fileName + " (" + what + ")" + Environment.NewLine
                        + e + Environment.NewLine + Environment.NewLine);
                }
                catch
                {
                    // the directory itself is what failed; Console.Error still has it
                }
            }
        }

        /// <summary>
        /// The tree is complete: pack it if the run asked for a zip (<c>runs.&lt;name&gt;.zip</c> of the experiment document).
        ///
        /// <para><b>Called once, when every treatment has been written.</b> <see cref="Write"/> runs per
        /// treatment and cannot know it was the last; the run modes do, because their caller asks them
        /// to export exactly once.</para>
        /// </summary>
        public static void Finish(Run run, string outputDirectory)
        {
            if (!Enabled || run.RunDef?.Multi?.SaveZip != true) return;
            if (!Directory.Exists(outputDirectory)) return;

            try
            {
                var zip = outputDirectory + ".zip";
                if (File.Exists(zip)) File.Delete(zip);

                ZipFile.CreateFromDirectory(outputDirectory, zip);
                Directory.Delete(outputDirectory, recursive: true);
            }
            catch (Exception e)
            {
                // Same rule as Write: the files are already on disk, and failing to pack them must not
                // take down a run that has finished.
                Console.Error.WriteLine("Packing the output tree failed: " + e.Message);
            }
        }

        /// <summary>
        /// When the current run started. Set by <see cref="Restart"/>, which every InitRun calls.
        ///
        /// </summary>
        public static DateTime RunStarted { get; private set; } = DateTime.Now;

        /// <summary>Forget the previous run's provenance, calendars and plan, and start its clock. Called when a run starts.</summary>
        public static void Restart()
        {
            RunMetadata.Restart();
            _calendars.Clear();
            _census = null;
            _planDirectory = null;
            Plan = null;
            probed = false;
            RunStarted = DateTime.Now;
        }

        /// <summary>The run is over: its real duration, into its provenance.</summary>
        public static void Complete() => RunMetadata.Complete();

        /// <summary>
        /// Whether to write the blackboard itself — every slot, every step — beside the output tree.
        /// </summary>
        public static bool DumpEnabled { get; set; }
            = Environment.GetEnvironmentVariable("MOSAIC_KIOSK_DUMP") == "1";

        /// <summary>
        /// The whole blackboard as a table: one row per simulated step, one column per slot.
        ///
        /// <para><b>What it is for.</b> The reference tree is the only surviving record of the old
        /// model, and it holds 192 published columns. When one of them goes wrong, the question is
        /// immediately which of the ~430 slots BEHIND it went wrong first — and answering that has
        /// meant guessing a suspect, writing a probe for it, and paying for another run. Every one of
        /// those runs was spent recovering a number the step's snapshot already held.</para>
        ///
        /// <para>So this writes them all, once. The snapshots are kept anyway when the shadow is on;
        /// only the writing is new. Afterwards "which slot moves on the step the column breaks" is a
        /// question about a file rather than a question about the future.</para>
        ///
        /// <para><b>Not on with the shadow.</b> It is a wide file per treatment and most runs never
        /// open it, so it waits behind <c>MOSAIC_KIOSK_DUMP</c>.</para>
        /// </summary>
        private static void DumpSlots(Run run, string root, string fileName)
        {
            if (!DumpEnabled || run.SavedSnapshots == null) return;

            var directory = Path.Combine(root, "SLOTS");
            Directory.CreateDirectory(directory);

            // A slot that appears late in the season still needs its column from the first row, so the
            // header is the union over the whole run rather than the first step's keys.
            var keys = run.SavedSnapshots.Where(s => s != null)
                                         .SelectMany(s => s.Keys)
                                         .Distinct()
                                         .OrderBy(k => k, StringComparer.Ordinal)
                                         .ToList();

            using var writer = new StreamWriter(
                Path.Combine(directory, fileName + ".slots"), false, Encoding.UTF8);
            writer.WriteLine("day\t" + string.Join("\t", keys));

            for (int step = 0; step < run.SavedSnapshots.Count; step++)
            {
                var snapshot = run.SavedSnapshots[step];
                if (snapshot == null) continue;

                writer.Write(snapshot.TryGet<object>(SimulationVariables.Time.CurrentDate, out var date)
                                 && date is DateTime moment
                             ? moment.ToString("yyyy-MM-dd")
                             : step.ToString());

                foreach (var key in keys)
                {
                    writer.Write('\t');
                    writer.Write(snapshot.TryGet<object>(key, out var value) ? Cell(value) : "");
                }
                writer.WriteLine();
            }
        }

        /// <summary>
        /// One slot as one cell. Collections are written out in full rather than summarised — a leaf
        /// layer appearing with no nitrogen in it is exactly the kind of thing a count would hide, and
        /// that particular blindness has already cost a run on this migration.
        /// </summary>
        internal static string Cell(object value)
        {
            // Wide enough for the two shapes this model actually holds: a step of hours, and a soil
            // profile of layers. It was twelve, which summarised both of them out of existence -- the
            // hourly PAR arrays printed as "[24 items]" on the very step they were the thing to look at.
            // Wide enough for the soil, which is where the number had to be raised from 40: the
            // profile carries 42 layers, so every per-layer soil array — excess nitrogen, available
            // water, the lot — collapsed to "[42 items]" in a file whose whole purpose is to be
            // compared field by field. The dump is read by scripts, not by eye; a long line costs
            // nothing and a hidden one costs a run.
            const int Widest = 256;

            switch (value)
            {
                case null:
                    return "";
                case double number:
                    // Full precision, to match the legacy's own dump. G6 rounds away exactly the digits
                    // a migration argues over, and the two files are meant to be compared to each other.
                    return number.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
                case DateTime moment:
                    return moment.ToString("yyyy-MM-dd");
                case string text:
                    return text;
                case System.Collections.IDictionary map:
                    // Spelled out, key by key. Printing the COUNT was a placeholder that outlived its
                    // usefulness: the light reaching each leaf layer in each hour is carried as a
                    // dictionary of dictionaries, so "{24}" is what the dump said about the one
                    // quantity that explains a step's photosynthesis. Nested keys are ordered, because
                    // a dictionary's own order is not one and two dumps have to line up.
                    return "{" + string.Join(";", map.Keys.Cast<object>()
                        .OrderBy(k => k as IComparable, Comparer<IComparable>.Default)
                        .Select(k => Cell(k) + "=" + Cell(map[k]))) + "}";
                case System.Collections.IEnumerable list:
                    var items = list.Cast<object>().ToList();
                    return items.Count > Widest
                        ? "[" + items.Count + " items]"
                        : "[" + string.Join(";", items.Select(Cell)) + "]";
                default:
                    // A record of ours -- a nutrient pool, a canopy layer, a leaf compartment -- spelled
                    // out rather than left as its type name. ToString() on these gave "NutrientPool {",
                    // which is how a whole season of stem nitrogen came to be unreadable on the step it
                    // mattered: the legacy's own dump carries N.Struct and N.Labile separately, so the
                    // comparison stopped at the total and could not say which half had moved.
                    return Ours(value.GetType())
                        ? "{" + string.Join(";", value.GetType()
                            .GetProperties(System.Reflection.BindingFlags.Instance
                                           | System.Reflection.BindingFlags.Public)
                            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
                            .Select(p => p.Name + "=" + Safely(p, value))) + "}"
                        : value.ToString();
            }
        }

        /// <summary>Ours to unfold: declared in this assembly, and not something with its own text.</summary>
        private static bool Ours(Type type) =>
            type.Assembly == typeof(OutputTree).Assembly && !type.IsEnum;

        /// <summary>
        /// One property, or why it could not be read. A dump must never be the thing that stops a run,
        /// and several of these getters divide by a state that is legitimately zero early in the season.
        /// </summary>
        private static string Safely(System.Reflection.PropertyInfo property, object on)
        {
            try { return Cell(property.GetValue(on)); }
            catch { return "?"; }
        }

        // The blackboard's census: how many slots each producer publishes on the last step.
        private static bool probed;
        private static string ProbeSources(Run run)
        {
            if (probed) return "";
            probed = true;
            var snap = run.SavedSnapshots?[run.SavedSnapshots.Count - 1];
            if (snap == null) return "";
            var keys = new HashSet<string>(snap.Keys);
            var r = new StringBuilder();

            // What the blackboard actually holds on the last step, by producer. Added because the
            // calendar looked like proof that the crop's adapters were running, and it was not: the
            // bridge seeds phenology.stage_dates from the legacy, so the stage dates print whether or
            // not a single crop component has ever executed. A census cannot be misread that way.
            var census = keys.GroupBy(k => k.Contains('.') ? k.Substring(0, k.IndexOf('.')) : k)
                             .OrderBy(g => g.Key)
                             .Select(g => g.Key + "=" + g.Count());
            r.AppendLine("   [probe] " + keys.Count + " slots on the last step: " + string.Join(" ", census));
            return r.ToString();
        }

        /// <summary>
        /// What the output columns are bound to, and what the calendar says.
        ///
        /// <para><b>It was called comparison.txt and compared nothing.</b> It also appended for ever:
        /// the copy this was written from held ninety-six calendar lines — two runs' worth, of which
        /// eight were distinct and none named its treatment — and it was the one entry
        /// <c>Test_Output</c> held that the reference <c>Output</c> did not. It is rewritten from
        /// scratch each run now, and sits beside <c>output-errors.txt</c> at the tree root, which is
        /// where this model's diagnostics go.</para>
        ///
        /// <para><b>What survives is the part nothing else answers.</b> The binding census — declared,
        /// bound, published, and above all the <c>silent:</c> list, a column wired to a key no model
        /// publishes — is the answer to "why is this column blank", and there is no other way to get
        /// it. The calendar stays because a wrong stage date otherwise surfaces as an inexplicably
        /// empty summary column; it is now printed once per distinct calendar, with the treatments
        /// that share it.</para>
        /// </summary>
        private static void WriteBindings(string outputDirectory, string fileName, Run run)
        {
            var calendar = Stages(run);
            if (calendar.Length > 0)
            {
                if (!_calendars.TryGetValue(calendar, out var sharedBy))
                    _calendars[calendar] = sharedBy = new List<string>();
                sharedBy.Add(fileName);
            }

            // The census costs a walk over every declared output variable, so it is taken once -- but
            // KEPT, because every treatment rewrites the whole file and a block that were only appended
            // the first time would be truncated away by the second.
            _census ??= ProbeSources(run);

            var text = new StringBuilder(_census);

            // Every treatment rewrites the calendar block, because the last one to run is the only one
            // that has seen them all. Rewriting rather than appending is also what keeps the file to
            // THIS run rather than to every run this directory has ever held.
            foreach (var (line, sharedBy) in _calendars)
                text.Append("   [" + string.Join(", ", sharedBy) + "]" + NewLine + line);

            File.WriteAllText(Path.Combine(outputDirectory, "output-bindings.txt"), text.ToString());
        }

        private static readonly Dictionary<string, List<string>> _calendars = new();
        private static string _census;

        /// <summary>
        /// <summary>
        /// Where <c>output-plan.txt</c> goes, told to us by the run mode as soon as it has made the
        /// directory. Null until then, and cleared by <see cref="Restart"/> so a run never writes into
        /// the previous one's tree.
        /// </summary>
        private static string _planDirectory;

        /// <summary>Where this run's diagnostics go; null until the run mode has named it.</summary>
        public static string PlanDirectory => _planDirectory;

        private static string _plan;

        /// <summary>
        /// The step as the orchestrator assembled it. Written by EVERY run, and written the moment it
        /// is known — which is before the first step, not after the last.
        ///
        /// <para><b>That timing is the whole point.</b> The plan used to be written at the end, with
        /// the output tree, so a run that threw left none — and a run that throws is exactly when the
        /// question "what was in the step, and in what order" gets asked. Setting this property writes
        /// the file, so a crash on the first morning still leaves the record of what was about to
        /// happen.</para>
        ///
        /// <para><b>And it is a file because the console is not always there.</b> the former application is a
        /// WinExe: a run started from the interface has no console, so the plan printed into nothing.
        /// It lands beside the output tree with the other diagnostic, <c>output-bindings.txt</c>.
        /// <c>MOSAIC_PLAN=1</c> only adds a copy to the console.</para>
        /// </summary>
        public static string Plan
        {
            get => _plan;
            set
            {
                _plan = value;
                WritePlan(_planDirectory);
            }
        }

        /// <summary>
        /// The run mode names the directory it has just created. Called after the tree directory is
        /// made and emptied, never before — the plan is written into it and must not be swept away
        /// with the last run's output.
        /// </summary>
        public static void PlanGoesTo(string outputDirectory)
        {
            _planDirectory = outputDirectory;

            // in case the plan was settled first: the probes rebuild the orchestrator, and which of
            // the two happens first is not this class's business
            WritePlan(_planDirectory);
        }

        private static void WritePlan(string outputDirectory)
        {
            if (string.IsNullOrEmpty(_plan) || string.IsNullOrEmpty(outputDirectory)) return;

            try
            {
                Directory.CreateDirectory(outputDirectory);
                File.WriteAllText(Path.Combine(outputDirectory, "output-plan.txt"), _plan);
            }
            catch (Exception)
            {
                // A diagnostic must not be the thing that takes a run down. The rest of this class
                // writes under the same rule.
            }
        }

        private static string NewLine => Environment.NewLine;

        /// <summary>
        /// The calendar as the blackboard holds it, so a wrong stage date shows up here rather than as
        /// an inexplicably empty summary column.
        /// </summary>
        private static string Stages(Run run)
        {
            var snapshots = run.SavedSnapshots;
            if (snapshots == null || snapshots.Count == 0) return "";
            var last = snapshots[snapshots.Count - 1];

            var species = StageDates.SpeciesOn(last);

            var report = new StringBuilder("   calendar (" + species.ToLowerInvariant() + "):");
            foreach (var stage in StageDates.CalendarOn(last)?.Stages ?? Array.Empty<StageCalendarRegistry.Stage>())
                if (stage.Moment.Length > 0 && StageDates.Of(last, stage.Moment) is { } date)
                    report.Append(" " + stage.Moment + "=" + date.ToString("yyyy-MM-dd"));
            return report.AppendLine().ToString();
        }
    }
}
