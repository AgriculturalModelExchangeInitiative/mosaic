using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

using Mosaic.Orchestration;
using Mosaic.Outputs;
using Mosaic.Project;
using Mosaic.Runs;

namespace Mosaic.Ui
{
    /// <summary>
    /// Runs one run of the open project off the window's thread, the way the former application's worker and the
    /// non-regression console do: InitRun, one StepRun per treatment, EndRun, ExportRun.
    ///
    /// <para><b>One at a time.</b> The model is a set of statics — <see cref="ProjectFile.This"/>, the
    /// run instance, the treatment's .model.xml — so a second run would write over the first.</para>
    ///
    /// <para><b>What it adds to those two loops.</b> The models folder the bench edits rather than the copy
    /// beside the executable, so that what runs is what the screens show; the output tree switched on,
    /// as the console switches it on; the treatment's .model.xml forgotten afterwards; the model's console
    /// lines in the run's journal; and a stop, which lands between two treatments — a treatment cannot
    /// be interrupted part-way, the season is one call.</para>
    /// </summary>
    public sealed class RunEngine : INotifyPropertyChanged
    {
        private readonly Dispatcher _ui;
        private CancellationTokenSource _stop;

        public RunEngine(Dispatcher ui) => _ui = ui;

        /// <summary>Whether a run's treatments may run on several processes at once.</summary>
        public static bool Parallel { get; set; } = true;

        /// <summary>The run in progress; null when none is.</summary>
        public RunItem Running { get; private set; }

        public bool IsRunning => Running != null;

        /// <summary>Between 0 and 1, by treatment.</summary>
        public double Progress { get; private set; }

        public string State { get; private set; } = "";

        /// <summary>Whether the last run ended because it was asked to stop — what a queue reads to stop too.</summary>
        public bool Stopped { get; private set; }

        /// <summary>A line of the journal of a run: the engine's, or the model's own console.</summary>
        public event Action<RunItem, string> Line;

        /// <summary>A run has ended: finished, stopped or failed — the bool says whether it went through.</summary>
        public event Action<RunItem, bool> Ended;

        public event PropertyChangedEventHandler PropertyChanged;

        public void Stop()
        {
            if (_stop == null || _stop.IsCancellationRequested) return;
            _stop.Cancel();
            Show(Progress, "stop requested: the current treatment runs to its end");
        }

        /// <summary>
        /// The folder a run writes into; null when the run cannot say — an output name whose pattern is missing, a
        /// directory that is not a path.
        /// </summary>
        public static string OutputFolder(RunItem run)
        {
            try
            {
                return Path.Combine(run.Multi.AbsoluteOutputDirectory ?? "", run.Multi.OutputFileNameWithoutExtension ?? "");
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Runs <paramref name="run"/>, all its treatments, and says whether it went through. The models folder is
        /// the one the bench edits; <paramref name="projectComponents"/> is the .model.xml the bench shows for the
        /// project, which the loaded project may not name yet when the bench has just created it.
        /// </summary>
        public Task<bool> Run(RunItem run, string models, string projectComponents) =>
            Exclusive(run, models, projectComponents, run.Name, echo: true,
                      stop => Many(run, stop),
                      stopped => stopped
                          ? $"what ran is written in {OutputFolder(run)}"
                          : $"→ {OutputFolder(run)}");

        /// <summary>
        /// Many runs of <paramref name="run"/> as one piece of work — an optimisation — with the same
        /// setting up as a single run, the model's console left out of the journal (it would repeat the
        /// plan of the step at every evaluation), and the work saying itself where it is with
        /// <see cref="Report"/> and <see cref="Tell"/>.
        /// </summary>
        public Task<bool> Repeat(RunItem run, string models, string projectComponents, string title, Action<CancellationToken> work) =>
            Exclusive(run, models, projectComponents, title, echo: false, work, _ => "");

        /// <summary>
        /// One run of some of its treatments only — a variety's — by their place in the run, on the worker thread of
        /// <see cref="Repeat"/>, without its own progress.
        /// </summary>
        public void Once(RunItem run, IReadOnlyCollection<int> treatments, CancellationToken stop, Action<int, int> treated = null) =>
            Go(run, stop, quiet: true, treatments, treated);

        /// <summary>Where the work is, from its worker thread.</summary>
        public void Report(double progress, string state) => Post(() => Show(progress, state));

        /// <summary>A line of the journal, from the work's worker thread.</summary>
        public void Tell(string line)
        {
            if (Running is { } run) Say(run, line);
        }

        private async Task<bool> Exclusive(RunItem run, string models, string projectComponents, string title, bool echo,
                                           Action<CancellationToken> work, Func<bool, string> ending)
        {
            if (IsRunning) return false;

            Running = run;
            Stopped = false;
            _stop = new CancellationTokenSource();
            var stop = _stop.Token;
            Show(0, "preparing");

            var console = Console.Out;
            var clock = Stopwatch.StartNew();
            bool succeeded = false;

            Say(run, $"{title} · {DateTime.Now:dd/MM/yyyy HH:mm:ss}");
            Say(run, "models: " + models);

            try
            {
                DeclaredStep.ShippedFolder = models;
                OutputTree.Enabled = true;
                Name(projectComponents);
                Console.SetOut(echo ? new LineWriter(line => Say(run, line)) : TextWriter.Null);

                await Task.Run(() =>
                {
                    using (RunThread.Enter()) work(stop);
                });

                succeeded = true;
                Say(run, (stop.IsCancellationRequested ? $"stopped after {Elapsed(clock)}" : $"finished in {Elapsed(clock)}")
                         + " " + ending(stop.IsCancellationRequested));
            }
            catch (Exception e)
            {
                Say(run, e.Message);
                for (var inner = e.InnerException; inner != null; inner = inner.InnerException)
                    Say(run, "  ← " + inner.Message);
                Say(run, "");
                Say(run, (e.InnerException ?? e).ToString());
            }
            finally
            {
                Console.SetOut(console);
                DeclaredStep.RunComponents = null;
                StageCalendarRegistry.RunCalendar = null;
                Running = null;
                Stopped = stop.IsCancellationRequested;
                _stop = null;
                Show(succeeded ? 1 : Progress,
                     succeeded
                         ? (stop.IsCancellationRequested ? "stopped" : "finished") + " in " + Elapsed(clock)
                         : "failed after " + Elapsed(clock));
                Ended?.Invoke(run, succeeded);
            }

            return succeeded;
        }

        /// <summary>The loop itself, on a worker thread.</summary>
        private void Go(RunItem run, CancellationToken stop, bool quiet, IReadOnlyCollection<int> only = null, Action<int, int> treated = null)
        {
            IRunItemModeContainer container = run.Multi;
            int count = 0, step = -1, done = 0;
            try
            {
                count = container.InitRun(true);
                int total = only?.Count ?? count;
                for (step = 0; step < count && !stop.IsCancellationRequested; step++)
                {
                    if (only != null && !only.Contains(step)) continue;
                    treated?.Invoke(done++, total);
                    if (!quiet)
                    {
                        int at = step, of = count;
                        var treatment = Treatment(run, at);
                        Post(() => Show((double)at / of, $"treatment {at + 1} of {of} · {treatment}"));
                        Say(run, $"[{at + 1}/{of}] {treatment}");
                    }

                    container.StepRun(true, step);
                }

                container.EndRun(true);
                container.ExportRun();
            }
            catch (Exception e)
            {
                throw new InvalidOperationException(step < 0
                    ? $"Failed at the initialisation of “{run.Name}”."
                    : $"Failed at treatment {step + 1} of {count} ({Treatment(run, step)}).", e);
            }
        }

        /// <summary>
        /// A run's treatments on several processes — this application again, without a window — each a block
        /// of them into a folder of its own, merged into the run's when all are done (<see cref="ParallelRun"/>). In
        /// series when it cannot be: the project has changes the workers would not read from disk, or the run is of a
        /// kind the merge does not put together.
        /// </summary>
        private void Many(RunItem run, CancellationToken stop)
        {
            var multi = run.Multi;
            var container = ProjectFile.This?.FileContainer;
            int count = multi.MultiRuns.Count;
            int workers = ParallelRun.Workers(count);
            var why = Parallel && container?.IsModified == true ? "project modified, not saved" : Refusal(run, count);
            if (why != null)
            {
                Say(run, $"treatments in series ({why})");
                Go(run, stop, quiet: false);
                return;
            }

            multi.InitRun(true);
            var target = Path.Combine(multi.AbsoluteOutputDirectory, multi.OutputFileNameWithoutExtension);
            var blocks = ParallelRun.Blocks(count, workers).Select(b => (IReadOnlyList<int>)Enumerable.Range(b.From, b.To - b.From).ToList()).ToList();
            Say(run, $"{count} treatments over {blocks.Count} processes");
            Processes(run, blocks, target, null, stop, count, all => Post(() => Show((double)all / count, $"treatment {all} of {count} · {blocks.Count} processes")),
                      quiet: false);
        }

        /// <summary>
        /// Why some treatments of <paramref name="run"/> cannot run on several processes now; null when they can. The
        /// workers read the project from disk: a file the model reads, modified and not saved, would not be what they run.
        /// </summary>
        public static string Refusal(RunItem run, int treatments)
        {
            if (!Parallel) return "requested";
            var container = ProjectFile.This?.FileContainer;
            if (container == null) return "no project";
            foreach (var id in ModelFiles)
            {
                IProjectDataFile file;
                try { file = container[id]; }
                catch (Exception) { continue; }
                if (file?.IsModified == true) return "project modified, not saved";
            }
            if (ParallelRun.Workers(treatments) < 2) return "a single free core";
            return ParallelRun.Refusal(run.Multi);
        }

        /// <summary>The files a run reads; the others — observations, optimisations, graphs — the workers do not need.</summary>
        private static readonly string[] ModelFiles =
        {
            FileContainer.RunID, FileContainer.NonVarietyID, FileContainer.VarietyID, FileContainer.ManagementID,
            FileContainer.SiteID, FileContainer.SoilID, FileContainer.EnvirotypingID,
        };

        /// <summary>
        /// Some treatments of a run on several processes, with parameter values the files do not hold —
        /// a calibration's trial —, their outputs merged into <paramref name="target"/>. From the work's worker thread;
        /// <see cref="Refusal(RunItem, int)"/> says first whether it can.
        /// </summary>
        public void Together(RunItem run, IReadOnlyList<int> treatments, IReadOnlyList<string> values, string target,
                             CancellationToken stop, Action<int, int> treated = null, Workers pool = null)
        {
            int workers = Math.Min(ParallelRun.Workers(treatments.Count), pool?.Count ?? int.MaxValue);
            var blocks = new List<IReadOnlyList<int>>();
            for (int k = 0, from = 0; k < workers; k++)
            {
                int size = treatments.Count / workers + (k < treatments.Count % workers ? 1 : 0);
                blocks.Add(treatments.Skip(from).Take(size).ToList());
                from += size;
            }

            treated?.Invoke(0, treatments.Count);
            Processes(run, blocks.Where(b => b.Count > 0).ToList(), target, values, stop, treatments.Count,
                      all => treated?.Invoke(Math.Min(all, treatments.Count - 1), treatments.Count), quiet: true, pool);
        }

        /// <summary>Workers that stay alive for runs to come — a calibration's evaluations —; disposed, they end.</summary>
        public Workers StartWorkers(int count) =>
            new(count, Worker, line => { if (Running is { } run) Say(run, line); });

        /// <summary>
        /// This application without a window, as many times as asked, each serving blocks of treatments one after the
        /// other (<see cref="ParallelRun.Serve"/>): what starting a process costs — the runtime, the components, their
        /// compiled code — is paid once, not at every block.
        /// </summary>
        public sealed class Workers : IDisposable
        {
            private readonly Process[] _processes;
            private readonly Action<string>[] _handlers;
            private readonly ManualResetEventSlim[] _ended;

            internal Workers(int count, string executable, Action<string> error)
            {
                _processes = new Process[count];
                _handlers = new Action<string>[count];
                _ended = Enumerable.Range(0, count).Select(_ => new ManualResetEventSlim(true)).ToArray();
                for (int k = 0; k < count; k++)
                {
                    int worker = k;
                    var start = new ProcessStartInfo(executable)
                    {
                        UseShellExecute = false, CreateNoWindow = true,
                        RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                        WorkingDirectory = Environment.CurrentDirectory,
                    };
                    start.ArgumentList.Add("--serve");
                    ParallelRun.ShareTheCores(start, count);
                    var process = new Process { StartInfo = start };
                    process.OutputDataReceived += (_, e) =>
                    {
                        if (e.Data == null) return;
                        if (e.Data.StartsWith(ParallelRun.End)) _ended[worker].Set();
                        else _handlers[worker]?.Invoke(e.Data);
                    };
                    process.ErrorDataReceived += (_, e) =>
                    {
                        if (!string.IsNullOrWhiteSpace(e.Data)) error($"[process {worker + 1}] {e.Data}");
                    };
                    process.Start();
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    _processes[k] = process;
                }
            }

            public int Count => _processes.Length;

            /// <summary>A block for worker <paramref name="k"/>: the arguments a <c>--worker</c> process takes, its lines to <paramref name="handler"/>.</summary>
            internal void Send(int k, IEnumerable<string> arguments, Action<string> handler)
            {
                _ended[k].Reset();
                _handlers[k] = handler;
                _processes[k].StandardInput.WriteLine(string.Join("\t", arguments));
                _processes[k].StandardInput.Flush();
            }

            /// <summary>Whether worker <paramref name="k"/> has ended its block, waiting <paramref name="milliseconds"/> at most; a worker gone is an error.</summary>
            internal bool Ended(int k, int milliseconds)
            {
                if (_ended[k].Wait(milliseconds)) return true;
                if (_processes[k].HasExited) throw new InvalidOperationException($"Worker {k + 1} stopped (exit code {_processes[k].ExitCode}).");
                return false;
            }

            public void Dispose()
            {
                foreach (var process in _processes)
                {
                    try
                    {
                        if (process.HasExited) continue;
                        process.StandardInput.WriteLine("quit");
                        process.StandardInput.Close();
                        if (!process.WaitForExit(3000)) process.Kill(true);
                    }
                    catch (Exception) { }
                    finally { process.Dispose(); }
                }
                foreach (var ended in _ended) ended.Dispose();
            }
        }

        /// <summary>
        /// The blocks of treatments, one process each, their outputs merged into <paramref name="target"/> in the order
        /// of the blocks; <paramref name="values"/>, when given, written for the workers to set before they run.
        /// </summary>
        private void Processes(RunItem run, IReadOnlyList<IReadOnlyList<int>> blocks, string target, IReadOnlyList<string> values,
                               CancellationToken stop, int count, Action<int> finishedOne, bool quiet, Workers pool = null)
        {
            var container = ProjectFile.This.FileContainer;
            var multi = run.Multi;
            var clock = Stopwatch.StartNew();
            var scratch = Path.Combine(Path.GetTempPath(), "mosaic-ui", "parallel", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            string valuesFile = "-";
            if (values != null)
            {
                valuesFile = Path.Combine(scratch, "values.tsv");
                File.WriteAllLines(valuesFile, values);
            }

            var done = new int[blocks.Count];
            var failures = new string[blocks.Count];
            var processes = new Process[blocks.Count];
            int finished = 0;
            try
            {
                for (int k = 0; k < blocks.Count; k++)
                {
                    int block = k;
                    var folder = Path.Combine(scratch, block.ToString());
                    Directory.CreateDirectory(folder);
                    // consecutive treatments as a range, as a run has always sent them; the others listed
                    var treatments = blocks[k];
                    bool consecutive = treatments.Select((t, i) => t - i).Distinct().Count() == 1;
                    var arguments = new[]
                    {
                        ProjectFile.This.Path, run.Name,
                        consecutive ? treatments[0].ToString() : string.Join(",", treatments),
                        consecutive ? (treatments[^1] + 1).ToString() : "*",
                        folder,
                        DeclaredStep.ShippedFolder,
                        string.IsNullOrWhiteSpace(container.ModelFileName) ? "-" : container.ModelFileName.Trim(),
                        valuesFile,
                    };

                    void Line(string data)
                    {
                        if (data.StartsWith(ParallelRun.Done))
                        {
                            Interlocked.Increment(ref done[block]);
                            finishedOne(Interlocked.Increment(ref finished));
                        }
                        else if (data.StartsWith(ParallelRun.Started))
                        {
                            if (!quiet && int.TryParse(data.Substring(ParallelRun.Started.Length), out var at))
                                Say(run, $"[{at + 1}/{multi.MultiRuns.Count}] {Treatment(run, at)}");
                        }
                        else if (data.StartsWith(ParallelRun.Failed)) failures[block] = data.Substring(ParallelRun.Failed.Length);
                        // the model's own lines once, not once per process
                        else if (block == 0 && !quiet) Say(run, data);
                    }

                    if (pool != null)
                    {
                        pool.Send(k, arguments, Line);
                        continue;
                    }

                    var start = new ProcessStartInfo(Worker)
                    {
                        UseShellExecute = false, CreateNoWindow = true,
                        RedirectStandardOutput = true, RedirectStandardError = true,
                        WorkingDirectory = Environment.CurrentDirectory,
                    };
                    start.ArgumentList.Add("--worker");
                    ParallelRun.ShareTheCores(start, blocks.Count);
                    foreach (var argument in arguments) start.ArgumentList.Add(argument);

                    var process = new Process { StartInfo = start };
                    process.OutputDataReceived += (_, e) => { if (e.Data != null) Line(e.Data); };
                    process.ErrorDataReceived += (_, e) =>
                    {
                        if (!string.IsNullOrWhiteSpace(e.Data)) Say(run, $"[process {block + 1}] {e.Data}");
                    };
                    process.Start();
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    processes[k] = process;
                }

                // a stop lands between two treatments, in every process
                bool asked = false;
                bool Busy() => pool != null
                    ? Enumerable.Range(0, blocks.Count).Count(k => !pool.Ended(k, 250)) > 0
                    : processes.Any(p => !p.WaitForExit(250));
                while (Busy())
                {
                    if (!stop.IsCancellationRequested || asked) continue;
                    asked = true;
                    for (int k = 0; k < blocks.Count; k++)
                        File.WriteAllText(Path.Combine(scratch, k.ToString(), ParallelRun.StopFile), "");
                }
                if (pool == null) foreach (var process in processes) process.WaitForExit();

                if (!quiet) Post(() => Show((double)finished / count, "assembling the outputs"));
                ParallelRun.Merge(
                    blocks.Select((_, k) => Path.Combine(scratch, k.ToString(), multi.OutputFileNameWithoutExtension)).ToList(),
                    done, target, clock.Elapsed);

                var failed = failures.Select((f, k) => (f, k)).FirstOrDefault(x => x.f != null);
                if (failed.f != null)
                {
                    var space = failed.f.IndexOf(' ');
                    int.TryParse(space < 0 ? failed.f : failed.f[..space], out var at);
                    throw new InvalidOperationException(
                        $"Failed at treatment {at + 1} of {multi.MultiRuns.Count} ({Treatment(run, at)}): {(space < 0 ? "" : failed.f[(space + 1)..])}");
                }
            }
            finally
            {
                foreach (var process in processes)
                {
                    try { if (process != null && !process.HasExited) process.Kill(true); }
                    catch (Exception) { }
                    process?.Dispose();
                }
                try { Directory.Delete(scratch, true); }
                catch (Exception) { }
            }
        }

        /// <summary>This application's executable, which runs a block of treatments when told <c>--worker</c>.</summary>
        private static string Worker
        {
            get
            {
                var beside = Path.Combine(Path.GetDirectoryName(typeof(RunEngine).Assembly.Location) ?? "", "mosaic-ui.exe");
                return File.Exists(beside) ? beside : Environment.ProcessPath;
            }
        }

        /// <summary>What names a treatment for a reader: its management, which is what changes between them.</summary>
        private static string Treatment(RunItem run, int step)
        {
            try
            {
                return step >= 0 && step < run.Multi.MultiRuns.Count ? run.Multi.MultiRuns[step].ManagementItem : "?";
            }
            catch (Exception)
            {
                return "?";
            }
        }

        /// <summary>
        /// The project's .model.xml, named in the loaded project when it is not yet.
        /// </summary>
        private static void Name(string projectComponents)
        {
            var container = ProjectFile.This?.FileContainer;
            if (container == null || string.IsNullOrEmpty(projectComponents) || !File.Exists(projectComponents)) return;

            // only the project's own, beside it
            var beside = ProjectFile.This.GetAbsoluteFileName(Path.GetFileName(projectComponents));
            if (!string.Equals(Path.GetFullPath(beside), Path.GetFullPath(projectComponents), StringComparison.OrdinalIgnoreCase)) return;

            var named = container.ModelFileName?.Trim();
            if (string.IsNullOrEmpty(named) || named == "?") container.ModelFileName = Path.GetFileName(projectComponents);
        }

        private static string Elapsed(Stopwatch clock) =>
            clock.Elapsed.TotalHours >= 1 ? clock.Elapsed.ToString(@"h\:mm\:ss") : clock.Elapsed.ToString(@"m\:ss");

        private void Say(RunItem run, string line) => Post(() => Line?.Invoke(run, line));

        private void Post(Action action)
        {
            if (_ui.CheckAccess()) action();
            else _ui.BeginInvoke(action);
        }

        private void Show(double progress, string state)
        {
            Progress = progress;
            State = state;
            foreach (var name in new[] { nameof(Running), nameof(IsRunning), nameof(Progress), nameof(State) })
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        /// <summary>
        /// The model's console, a line at a time. A carriage return not followed by a line feed starts the
        /// line again, as the console's progress lines expect; followed by one, it is a Windows line end.
        /// </summary>
        private sealed class LineWriter : TextWriter
        {
            private readonly Action<string> _line;
            private readonly StringBuilder _buffer = new();
            private bool _return;

            public LineWriter(Action<string> line) => _line = line;

            public override Encoding Encoding => Encoding.UTF8;

            public override void Write(char value)
            {
                lock (_buffer)
                {
                    if (value == '\n')
                    {
                        _line(_buffer.ToString());
                        _buffer.Clear();
                        _return = false;
                        return;
                    }

                    if (_return)
                    {
                        _buffer.Clear();
                        _return = false;
                    }

                    if (value == '\r') _return = true;
                    else _buffer.Append(value);
                }
            }
        }
    }
}
