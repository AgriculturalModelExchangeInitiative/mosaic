using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

using Mosaic.Project;
using Mosaic.Runs;

namespace Mosaic.Ui
{
    /// <summary>One evaluation of the objective: whose, at which step, what it scored, whether it is the step's best yet.</summary>
    public sealed record Evaluation(int Number, string Group, int Step, double[] Values, double Objective, bool IsBest);

    /// <summary>A parameter of a group, where it started and where the fit left it.</summary>
    public sealed record ParameterResult(string Group, string Name, int Step, double Start, double? Best, double Min, double Max)
    {
        public string StartText => Optimizer.Shown(Start);
        public string BestText => Best is { } b ? Optimizer.Shown(b) : "";
        public string MinText => Optimizer.Shown(Min);
        public string MaxText => Optimizer.Shown(Max);
    }

    /// <summary>A variable aimed at, for a group: how far the run was from it before the fit, and after.</summary>
    public sealed record AimResult(string Group, string Variable, int Step, double Weight, int N,
                                   double RmseBefore, double RmseAfter, double RrmseBefore, double RrmseAfter, double BiasBefore, double BiasAfter)
    {
        public string RmseBeforeText => Optimizer.Shown(RmseBefore);
        public string RmseAfterText => Optimizer.Shown(RmseAfter);
        public string RrmseBeforeText => Optimizer.Shown(RrmseBefore);
        public string RrmseAfterText => Optimizer.Shown(RrmseAfter);
        public string BiasBeforeText => Optimizer.Shown(BiasBefore);
        public string BiasAfterText => Optimizer.Shown(BiasAfter);
    }

    /// <summary>
    /// Fits parameters of the species and variety files to observations, by running the model again and again —
    /// the way crop modellers calibrate elsewhere (DSSAT's cultivar coefficients, CroptimizR's AgMIP protocol):
    ///
    /// <para><b>Variety by variety.</b> Each variety ticked is fitted on its own treatments of the run, into its own
    /// item of the variety file. None ticked: one set of values for all the run's treatments together — what an
    /// older optimisation file means, and the way to fit a species parameter.</para>
    ///
    /// <para><b>Step by step.</b> The parameters of step 1 are fitted to the observations of step 1 (phenology, say),
    /// their values then kept while those of step 2 are fitted to its own (biomass, yield), and so on.</para>
    ///
    /// <para><b>On several processes</b>, as a multiple run: each evaluation's treatments are shared out between
    /// workers that read the project from disk and set the values tried before they run. In series when they cannot
    /// (a file the model reads modified and not saved, a run of a kind the merge does not put together): the values
    /// are then written into the items in memory and put back at the end, whatever happened.</para>
    ///
    /// <para><b>The project is left as it was found.</b> The outputs go to a folder of their own, one per group, not
    /// the run's. Keeping the best values is a separate, explicit step: <see cref="Keep"/>.</para>
    ///
    /// <para><b>The error is the comparison's</b> (<see cref="TableComparison"/>): observations of the summary, of
    /// the daily crop page and of the soil layers, paired with the run's pages by ICASA code, by date or run
    /// identifier, and by layer. Per variable, the objective's error, weighted, then summed.</para>
    ///
    /// <para><b>Nelder–Mead in the box of the bounds</b>: the parameters are scaled to [0, 1], the simplex starts
    /// from the values the files hold, and a point outside the box is brought back to its edge.</para>
    /// </summary>
    public sealed class Optimizer
    {
        /// <summary>
        /// Whether a parameter belongs to the species — in a parameter set, shared by every variety —, not to a variety.
        /// With varieties ticked it gets one value, fitted first on all their treatments (the species group).
        /// </summary>
        public static bool IsSpeciesParameter(string key) =>
            !string.IsNullOrWhiteSpace(key)
            && !ParameterBook.VarietyFiles.Select(ParameterBook.File).Where(f => f != null).SelectMany(f => f.Items).Any(i => i.ParamValue.ContainsKey(key.Trim()))
            && ParameterBook.SpeciesFiles.Select(ParameterBook.File).Where(f => f != null).SelectMany(f => f.Items).Any(i => i.ParamValue.ContainsKey(key.Trim()));

        /// <summary>The pages an objective can aim at: the observation file, and the kind of table the run writes for it (<see cref="OutputTable.Kind"/>).</summary>
        public static readonly (string Page, string Property, string Kind)[] Pages =
        {
            ("Summary", "SummaryObservationFile", ObservationKind.Summary),
            ("Crop", "CanopyObservationFile", ObservationKind.Canopy),
            ("Soil layers", "SoilLayerObservationFile", ObservationKind.SoilLayers),
        };

        public const string AllTogether = "All treatments";

        private static readonly string[] Keys = { "ID", "RUID", "DATE", "SATL", "SABL", "HOU" };

        private readonly RunEngine _engine;
        private readonly RunItem _run;
        private readonly string _objective;
        private readonly int _iterations;
        private readonly string _scratch;
        private readonly List<Aim> _aims = new();
        private readonly List<Group> _groups = new();
        private readonly int[] _steps;
        private readonly Dictionary<string, double> _cache = new();
        private int _evaluations, _planned, _runs;
        private Group _current;
        private int _step;
        private double _bestScore = double.NaN;
        private string _folder, _outputs;
        private bool _parallel;
        private RunEngine.Workers _pool;
        private readonly System.Diagnostics.Stopwatch _clock = new();

        private sealed record Target(string Key, int Step, double Min, double Max, List<(CropParameterItem Item, double Original)> Holders);

        private sealed record Aim(string Name, string Page, string Code, double Weight, int Step, OutputTable Observed, TableColumn Column);

        private sealed class Group
        {
            public string Name;
            public IReadOnlyCollection<int> Treatments;   // null: all the run's
            public List<Target> Targets = new();

            /// <summary>The best values an earlier group found — the species' for a variety —, kept in its runs.</summary>
            public List<(Target Target, double Value)> Carried = new();
            public double[] Best;
            public List<(Aim Aim, Gap Fit)> Before = new(), After = new();
        }

        private sealed record Gap(int N, double Rmse, double Rrmse, double Bias);

        /// <summary>
        /// A calibration ready to fit — or refused with every problem it has, said at once: a person fixing a form should
        /// not learn of the next problem only after fixing the last.
        /// </summary>
        public Optimizer(RunEngine engine, OptimizationItem spec, RunItem run, ObservationItem observations, string scratch)
        {
            _engine = engine;
            _run = run ?? throw new InvalidOperationException("Choose the run to launch.");
            _objective = spec.ChoosedObjFct;
            _iterations = Math.Max(1, spec.SimplexNbOfGeneration);
            _scratch = scratch;
            var problems = new List<string>();
            if (run.Multi.MultiRuns.Count == 0) problems.Add($"The run “{run.Name}” has no treatment.");

            // the parameters, as the form gives them
            var parameters = spec.OptimizedParameter.Where(p => !string.IsNullOrWhiteSpace(p.Name))
                .Select(p => (Key: p.Name.Trim(), p.Min, p.Max, Step: Math.Max(1, p.Step))).ToList();
            if (parameters.Count == 0) problems.Add("No parameter to calibrate.");
            foreach (var p in parameters.Where(p => !(p.Min < p.Max)))
                problems.Add($"“{p.Key}”: the minimum ({Shown(p.Min)}) must be below the maximum ({Shown(p.Max)}).");
            foreach (var twice in parameters.GroupBy(p => p.Key).Where(g => g.Count() > 1))
                problems.Add($"“{twice.Key}” is listed twice.");
            var unknown = parameters.Where(p => !Known(p.Key)).Select(p => p.Key).Distinct().ToList();
            foreach (var key in unknown)
                problems.Add($"“{key}” is a parameter of neither the species nor the varieties.");

            // the observations
            if (observations == null) problems.Add("Choose the observations to aim at.");
            else
                foreach (var observed in spec.Observations.Where(o => !string.IsNullOrWhiteSpace(o.Name)))
                {
                    var (page, code) = Parse(observed.Name);
                    var entry = Pages.FirstOrDefault(p => p.Page == page);
                    if (entry.Page == null)
                    {
                        problems.Add($"“{observed.Name}”: unknown page — Summary, Crop or Soil layers.");
                        continue;
                    }

                    var path = ObservationPath(observations, entry.Property);
                    if (path == null || !File.Exists(path))
                    {
                        problems.Add($"“{observed.Name}”: the observations “{observations.Name}” have no readable {page.ToLowerInvariant()} file.");
                        continue;
                    }

                    var table = OutputTable.Read(path);
                    var column = table.Columns.FirstOrDefault(c => string.Equals(c.Code, code, StringComparison.OrdinalIgnoreCase));
                    if (column == null)
                    {
                        problems.Add($"“{observed.Name}”: no {code} column in {Path.GetFileName(path)}.");
                        continue;
                    }

                    _aims.Add(new Aim(observed.Name, entry.Page, code, observed.Weight, Math.Max(1, observed.Step), table, column));
                }
            if (observations != null && spec.Observations.All(o => string.IsNullOrWhiteSpace(o.Name)))
                problems.Add("No observation to aim at.");

            // the steps: each fits its parameters to its observations
            _steps = parameters.Select(p => p.Step).Distinct().OrderBy(s => s).ToArray();
            if (_aims.Count > 0)
            {
                foreach (var step in _steps.Where(s => _aims.All(a => a.Step != s)))
                    problems.Add($"Step {step} has parameters but no observation to fit them to.");
                foreach (var idle in _aims.Where(a => !_steps.Contains(a.Step)))
                    problems.Add($"“{idle.Name}” is in step {idle.Step}, which calibrates no parameter.");
            }

            // the groups: all the treatments together, or the species first and then each variety on its own
            var known = parameters.Where(p => !unknown.Contains(p.Key)).ToList();
            var varieties = (spec.Varieties ?? new List<string>()).Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().ToList();
            if (varieties.Count == 0)
            {
                var holders = Holders(run);
                var group = new Group { Name = AllTogether };
                foreach (var p in known)
                {
                    var found = holders.Where(h => h.ParamValue.ContainsKey(p.Key)).Select(h => (h, h.ParamValue[p.Key])).ToList();
                    if (found.Count == 0) problems.Add($"“{p.Key}” is in none of the species or variety items the simulation reads.");
                    else group.Targets.Add(new Target(p.Key, p.Step, p.Min, p.Max, found));
                }
                _groups.Add(group);
            }
            else
            {
                // each ticked variety's treatments, and its item
                var chosen = new List<(string Variety, List<int> Treatments, CropParameterItem Item)>();
                foreach (var variety in varieties)
                {
                    var treatments = run.Multi.MultiRuns.Select((t, i) => (t, i)).Where(x => x.t.VarietyItem == variety).Select(x => x.i).ToList();
                    var item = ParameterBook.VarietyFiles.Select(ParameterBook.File).Where(f => f != null)
                        .SelectMany(f => f.Items).FirstOrDefault(i => i.Name == variety);
                    if (treatments.Count == 0) problems.Add($"“{variety}”: no treatment of the simulation uses this variety.");
                    else if (item == null) problems.Add($"“{variety}”: not among the project's varieties.");
                    else chosen.Add((variety, treatments, item));
                }

                // the species' parameters first: one value, fitted on all the ticked varieties' treatments together
                var species = known.Where(p => IsSpeciesParameter(p.Key)).ToList();
                if (species.Count > 0 && chosen.Count > 0)
                {
                    var holders = Holders(run);
                    var group = new Group
                    {
                        Name = "Species · " + string.Join(", ", chosen.Select(c => c.Variety)),
                        Treatments = chosen.SelectMany(c => c.Treatments).Distinct().OrderBy(i => i).ToList(),
                    };
                    foreach (var p in species)
                    {
                        var found = holders.Where(h => h.ParamValue.ContainsKey(p.Key)).Select(h => (h, h.ParamValue[p.Key])).ToList();
                        if (found.Count == 0) problems.Add($"“{p.Key}”: none of the species items the simulation reads holds it.");
                        else group.Targets.Add(new Target(p.Key, p.Step, p.Min, p.Max, found));
                    }
                    _groups.Add(group);
                }

                // then each variety's own, on its own treatments, with the species' best values in place
                var varietal = known.Where(p => !IsSpeciesParameter(p.Key)).ToList();
                if (varietal.Count > 0)
                    foreach (var (variety, treatments, item) in chosen)
                    {
                        var group = new Group { Name = variety, Treatments = treatments };
                        foreach (var p in varietal)
                        {
                            if (!item.ParamValue.TryGetValue(p.Key, out var value))
                                problems.Add($"“{p.Key}” is not a parameter of the variety “{variety}”.");
                            else group.Targets.Add(new Target(p.Key, p.Step, p.Min, p.Max, new List<(CropParameterItem, double)> { (item, value) }));
                        }
                        _groups.Add(group);
                    }
            }

            if (problems.Count == 1) throw new InvalidOperationException(problems[0]);
            if (problems.Count > 1)
                throw new InvalidOperationException($"{problems.Count} things to fix before calibrating:\n" + string.Join("\n", problems.Select(p => "• " + p)));

            // what the progress bar counts on: per group, a first run, each step's simplex, a last run
            _planned = _groups.Count * (2 + _steps.Sum(s => parameters.Count(p => p.Step == s) + 1 + 2 * _iterations));
        }

        /// <summary>Whether a species or a variety item of the project holds the parameter.</summary>
        private static bool Known(string key) =>
            ParameterBook.SpeciesFiles.Concat(ParameterBook.VarietyFiles).Select(ParameterBook.File).Where(f => f != null)
                .SelectMany(f => f.Items).Any(i => i.ParamValue.ContainsKey(key));

        public IReadOnlyList<string> Groups => _groups.Select(g => g.Name).ToList();

        public bool HasBest => _groups.Any(g => g.Best != null);

        public IReadOnlyList<ParameterResult> ParameterResults =>
            _groups.SelectMany(g => g.Targets.Select((t, i) =>
                new ParameterResult(g.Name, t.Key, t.Step, Math.Clamp(t.Holders[0].Original, t.Min, t.Max), g.Best?[i], t.Min, t.Max))).ToList();

        public IReadOnlyList<AimResult> AimResults =>
            _groups.SelectMany(g => g.Before.Select(b =>
            {
                var after = g.After.FirstOrDefault(a => a.Aim == b.Aim).Fit;
                return new AimResult(g.Name, b.Aim.Name, b.Aim.Step, b.Aim.Weight, after?.N ?? b.Fit.N,
                    b.Fit.Rmse, after?.Rmse ?? double.NaN, b.Fit.Rrmse, after?.Rrmse ?? double.NaN, b.Fit.Bias, after?.Bias ?? double.NaN);
            })).ToList();

        /// <summary>Raised on the worker thread at each evaluation.</summary>
        public event Action<Evaluation> Evaluated;

        // ------------------------------------------------------------------ the work

        /// <summary>The whole fit, on the engine's worker thread; the project's values are put back before it returns.</summary>
        public void Fit(CancellationToken stop)
        {
            IRunItemModeContainer container = _run.Multi;
            var output = container.OutputFileNameWithoutExtension;

            // the workers, started once for every evaluation of every group — or the reason they cannot be
            int most = _groups.Max(g => Treatments(g).Count);
            var why = RunEngine.Refusal(_run, most);
            _parallel = why == null;
            try
            {
                if (_parallel) _pool = _engine.StartWorkers(ParallelRun.Workers(most));
                foreach (var group in _groups)
                {
                    if (stop.IsCancellationRequested) break;
                    _current = group;
                    _step = 0;
                    _bestScore = double.NaN;
                    _folder = Path.Combine(_scratch, Safe(group.Name));
                    Directory.CreateDirectory(_folder);
                    _outputs = Path.Combine(_folder, output ?? "");
                    int count = Treatments(group).Count;
                    _engine.Tell($"— {group.Name}: {count} treatment(s) "
                                 + (_parallel ? $"over {Math.Min(ParallelRun.Workers(count), _pool.Count)} processes" : $"in series ({why})"));

                    // where the files leave it
                    var current = group.Targets.Select(t => Math.Clamp(t.Holders[0].Original, t.Min, t.Max)).ToArray();
                    RunOnce(group, current, stop);
                    group.Before = _aims.Select(a => (a, Measure(a))).ToList();
                    foreach (var (aim, _) in group.Before.Where(b => b.Fit.N == 0))
                        _engine.Tell($"{group.Name}: “{aim.Name}” meets no observation (no date, run or layer in common): left out.");
                    foreach (var step in _steps)
                        if (group.Before.All(b => b.Aim.Step != step || b.Fit.N == 0))
                            throw new InvalidOperationException(
                                $"“{group.Name}”, step {step}: none of its observed variables meets the outputs — nothing to fit on.");

                    try
                    {
                        foreach (var step in _steps)
                        {
                            var dims = group.Targets.Select((t, i) => (t, i)).Where(x => x.t.Step == step).Select(x => x.i).ToArray();
                            if (_steps.Length > 1) _engine.Tell($"step {step}: {string.Join(", ", dims.Select(i => group.Targets[i].Key))}");
                            var best = NelderMead(group, step, dims, current, stop);
                            foreach (var i in dims) current[i] = best[i];
                            group.Best = (double[])current.Clone();
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        // stopped between two evaluations: the best so far is still the best so far
                        _engine.Tell($"stopped after {_evaluations} evaluation(s)");
                    }

                    // the best values once more, so that their outputs and their figures are the ones left
                    if (group.Best != null)
                    {
                        RunOnce(group, group.Best, CancellationToken.None);
                        group.After = _aims.Select(a => (a, Measure(a))).ToList();
                        _engine.Tell($"{group.Name}: " + string.Join(", ", group.Targets.Select((t, i) => $"{t.Key} {Shown(t.Holders[0].Original)} → {Shown(group.Best[i])}")));

                        // the species' best values stay in place for the varieties fitted after them
                        foreach (var later in _groups.SkipWhile(g => g != group).Skip(1))
                            later.Carried.AddRange(group.Targets.Select((target, i) => (target, group.Best[i])));
                    }

                    Restore(group);
                }
            }
            finally
            {
                foreach (var group in _groups) Restore(group);
                _current = null;
                _pool?.Dispose();
                _pool = null;
            }
        }

        /// <summary>The best values, written into the files' items for good — marked modified, to be saved.</summary>
        public void Keep()
        {
            foreach (var group in _groups.Where(g => g.Best != null))
                for (int i = 0; i < group.Targets.Count; i++)
                    foreach (var (item, _) in group.Targets[i].Holders)
                    {
                        item.ParamValue[group.Targets[i].Key] = group.Best[i];
                        if (item.ProjectDataFileParent != null) item.ProjectDataFileParent.IsModified = true;
                    }
        }

        /// <summary>
        /// One run of the group's treatments with <paramref name="values"/>, into the group's folder, saying treatment
        /// after treatment where the whole fit is.
        /// </summary>
        private void RunOnce(Group group, double[] values, CancellationToken stop)
        {
            if (!_clock.IsRunning) _clock.Start();
            void Treated(int done, int total) => Tell(done, total);

            if (_parallel)
            {
                var lines = group.Carried.SelectMany(c => c.Target.Holders.Select(h =>
                        ParallelRun.ValueLine(h.Item.ProjectDataFileParent.ID, h.Item.Name, c.Target.Key, c.Value)))
                    .Concat(group.Targets.SelectMany((t, i) => t.Holders.Select(h =>
                        ParallelRun.ValueLine(h.Item.ProjectDataFileParent.ID, h.Item.Name, t.Key, values[i]))))
                    .ToList();
                _engine.Together(_run, Treatments(group), lines, _outputs, stop, Treated, _pool);
            }
            else
            {
                // in this process: the values into the items, the outputs into the group's folder for the run's time only
                Write(group, values);
                IRunItemModeContainer container = _run.Multi;
                var directory = container.OutputDirectory;
                container.AbsoluteOutputDirectory = _folder;
                try
                {
                    _engine.Once(_run, Treatments(group), stop, Treated);
                }
                finally
                {
                    container.OutputDirectory = directory;
                }
            }

            _runs++;
        }

        /// <summary>The treatments a group runs, by their place in the run.</summary>
        private IReadOnlyList<int> Treatments(Group group) =>
            group.Treatments?.ToList() ?? Enumerable.Range(0, _run.Multi.MultiRuns.Count).ToList();

        /// <summary>
        /// The progress bar and the line beside it: the variety, the step, the evaluation, the treatment, the best so
        /// far — and, once a run has been timed, about how long is left (the planned evaluations are an upper bound).
        /// </summary>
        private void Tell(int done, int total)
        {
            double runs = _runs + (total > 0 ? done / (double)total : 0);
            double share = Math.Min(0.99, runs / Math.Max(1, _planned));
            var where = new List<string>
            {
                _groups.Count > 1 ? $"{_current?.Name} ({_groups.IndexOf(_current) + 1} of {_groups.Count})" : _current?.Name,
            };
            if (_steps.Length > 1 && _step > 0) where.Add($"step {_step} of {_steps.Length}");
            where.Add(_runs == 0 || _current?.Before.Count == 0 && _step == 0 ? "first run" : $"evaluation {_evaluations + 1}");
            where.Add($"treatment {Math.Min(done + 1, total)} of {total}");
            if (!double.IsNaN(_bestScore)) where.Add($"best {Shown(_bestScore)}");
            if (_runs > 0 && runs > 0)
            {
                var left = TimeSpan.FromSeconds(_clock.Elapsed.TotalSeconds / runs * Math.Max(0, _planned - runs));
                where.Add($"at most {Duration(left)} left");
            }

            _engine.Report(share, string.Join(" · ", where));
        }

        private static string Duration(TimeSpan span) =>
            span.TotalHours >= 1 ? $"{(int)span.TotalHours} h {span.Minutes:00}" : span.TotalMinutes >= 1 ? $"{(int)Math.Ceiling(span.TotalMinutes)} min" : "less than a minute";

        /// <summary>One step's simplex over its own parameters, the others held where they are; the best point found.</summary>
        private double[] NelderMead(Group group, int step, int[] dims, double[] around, CancellationToken stop)
        {
            _step = step;
            _bestScore = double.NaN;
            double[] Full(double[] unit)
            {
                var values = (double[])around.Clone();
                for (int d = 0; d < dims.Length; d++)
                {
                    var t = group.Targets[dims[d]];
                    values[dims[d]] = t.Min + Math.Clamp(unit[d], 0, 1) * (t.Max - t.Min);
                }
                return values;
            }

            double bestScore = double.PositiveInfinity;
            double[] best = (double[])around.Clone();
            double Score(double[] unit)
            {
                stop.ThrowIfCancellationRequested();
                var values = Full(unit);
                var key = group.Name + "#" + step + "#" + string.Join(";", values.Select(v => v.ToString("R", CultureInfo.InvariantCulture)));
                if (!_cache.TryGetValue(key, out var objective))
                {
                    RunOnce(group, values, stop);
                    stop.ThrowIfCancellationRequested();
                    objective = Objective(step);
                    _cache[key] = objective;
                    _evaluations++;
                }

                bool better = objective < bestScore;
                if (better)
                {
                    bestScore = objective;
                    best = values;
                    _bestScore = objective;
                }

                Evaluated?.Invoke(new Evaluation(_evaluations, group.Name, step, values, objective, better));
                return objective;
            }

            int n = dims.Length;
            var start = dims.Select(i => (Math.Clamp(around[i], group.Targets[i].Min, group.Targets[i].Max) - group.Targets[i].Min)
                                         / (group.Targets[i].Max - group.Targets[i].Min)).ToArray();
            var points = new List<double[]> { Clamp(start) };
            for (int i = 0; i < n; i++)
            {
                var point = (double[])start.Clone();
                point[i] += point[i] + 0.1 <= 1 ? 0.1 : -0.1;
                points.Add(Clamp(point));
            }

            var scores = points.Select(Score).ToList();

            for (int iteration = 0; iteration < _iterations && !stop.IsCancellationRequested; iteration++)
            {
                var order = Enumerable.Range(0, n + 1).OrderBy(i => scores[i]).ToList();
                points = order.Select(i => points[i]).ToList();
                scores = order.Select(i => scores[i]).ToList();

                if (Math.Abs(scores[n] - scores[0]) <= 1e-6 * (Math.Abs(scores[0]) + 1e-12)) break;

                var centroid = new double[n];
                for (int i = 0; i < n; i++)
                    for (int d = 0; d < n; d++) centroid[d] += points[i][d] / n;

                double[] Toward(double[] from, double factor) => Clamp(centroid.Select((c, d) => c + factor * (from[d] - c)).ToArray());

                var reflected = Toward(points[n], -1);
                var fr = Score(reflected);

                if (fr < scores[0])
                {
                    var expanded = Toward(points[n], -2);
                    var fe = Score(expanded);
                    (points[n], scores[n]) = fe < fr ? (expanded, fe) : (reflected, fr);
                }
                else if (fr < scores[n - 1])
                {
                    (points[n], scores[n]) = (reflected, fr);
                }
                else
                {
                    var contracted = fr < scores[n] ? Toward(reflected, 0.5) : Toward(points[n], 0.5);
                    var fc = Score(contracted);
                    if (fc < Math.Min(fr, scores[n]))
                    {
                        (points[n], scores[n]) = (contracted, fc);
                    }
                    else
                    {
                        for (int i = 1; i <= n; i++)
                        {
                            points[i] = Clamp(points[i].Select((x, d) => points[0][d] + 0.5 * (x - points[0][d])).ToArray());
                            scores[i] = Score(points[i]);
                        }
                    }
                }
            }

            return best;
        }

        private static double[] Clamp(double[] point) => point.Select(x => Math.Clamp(x, 0, 1)).ToArray();

        private static void Write(Group group, double[] values)
        {
            foreach (var (target, value) in group.Carried)
                foreach (var (item, _) in target.Holders)
                    item.ParamValue[target.Key] = value;
            for (int i = 0; i < group.Targets.Count; i++)
                foreach (var (item, _) in group.Targets[i].Holders)
                    item.ParamValue[group.Targets[i].Key] = values[i];
        }

        private static void Restore(Group group)
        {
            foreach (var (target, _) in group.Carried)
                foreach (var (item, original) in target.Holders)
                    item.ParamValue[target.Key] = original;
            foreach (var target in group.Targets)
                foreach (var (item, original) in target.Holders)
                    item.ParamValue[target.Key] = original;
        }

        // ------------------------------------------------------------------ the error

        /// <summary>The weighted sum, over the step's variables, of the objective's error.</summary>
        private double Objective(int step)
        {
            double sum = 0;
            foreach (var aim in _aims.Where(a => a.Step == step))
            {
                // a variable this group has no observation of says nothing about it
                var pairs = Pairs(aim);
                if (pairs.Count > 0) sum += aim.Weight * Error(pairs);
            }

            return sum;
        }

        /// <summary>The error the objective names: RMSE, RMSE over the observed mean, root mean squared or mean relative error.</summary>
        private double Error(List<(double Simulated, double Observed)> pairs)
        {
            double rmse = Math.Sqrt(pairs.Average(p => (p.Simulated - p.Observed) * (p.Simulated - p.Observed)));
            var relative = pairs.Where(p => Math.Abs(p.Observed) > 1e-12).Select(p => (p.Simulated - p.Observed) / p.Observed).ToList();
            return _objective switch
            {
                "Weighted RMSE" => rmse,
                "Weighted MRE" => relative.Count == 0 ? rmse : relative.Average(Math.Abs),
                "Weighted RMSRE" => relative.Count == 0 ? rmse : Math.Sqrt(relative.Average(r => r * r)),
                _ => rmse / Math.Max(Math.Abs(pairs.Average(p => p.Observed)), 1e-12),
            };
        }

        private Gap Measure(Aim aim)
        {
            var pairs = Pairs(aim);
            if (pairs.Count == 0) return new Gap(0, double.NaN, double.NaN, double.NaN);
            double meanSim = pairs.Average(p => p.Simulated), meanObs = pairs.Average(p => p.Observed);
            double rmse = Math.Sqrt(pairs.Average(p => (p.Simulated - p.Observed) * (p.Simulated - p.Observed)));
            return new Gap(pairs.Count, rmse, Math.Abs(meanObs) > 1e-12 ? 100 * rmse / Math.Abs(meanObs) : double.NaN, meanSim - meanObs);
        }

        /// <summary>Every (simulated, observed) pair of a variable, over the group's files of that page, layer by layer.</summary>
        private List<(double Simulated, double Observed)> Pairs(Aim aim)
        {
            var pairs = new List<(double Simulated, double Observed)>();
            var entry = Pages.First(p => p.Page == aim.Page);
            foreach (var simulated in Simulated(entry.Kind))
            {
                var comparison = new TableComparison(simulated, aim.Observed);
                var column = simulated.Columns.FirstOrDefault(c => comparison.Match(c) == aim.Column);
                if (column == null) continue;
                var layers = simulated.LayerColumn >= 0 ? simulated.Layers() : new List<string> { null };
                foreach (var layer in layers)
                    pairs.AddRange(comparison.Pairs(column, layer, daily: true).Select(p => (p.Value, p.Compared)));
            }

            return pairs;
        }

        /// <summary>
        /// The run's tables of one kind: the summary of every treatment as one table; step by step, each treatment's tables
        /// side by side; by soil layer, each treatment's table.
        /// </summary>
        private IEnumerable<OutputTable> Simulated(string kind)
        {
            if (string.IsNullOrEmpty(_outputs)) yield break;
            if (kind == ObservationKind.Summary)
            {
                if (OutputTable.ReadSummary(_outputs) is { } summary) yield return summary;
                yield break;
            }

            foreach (var treatment in OutputTable.DailyTreatments(_outputs).Where(t => !Unlimited(t)))
            {
                if (kind == ObservationKind.Canopy)
                {
                    if (OutputTable.ReadDaily(_outputs, treatment) is { } daily) yield return daily;
                    continue;
                }
                foreach (var folder in Directory.GetDirectories(OutputTable.TablesFolder(_outputs)).Where(f => OutputTable.Kind(f) == kind))
                {
                    var file = Path.Combine(folder, treatment + Mosaic.Outputs.Declared.TableFile.Extension);
                    if (File.Exists(file)) yield return OutputTable.Read(file);
                }
            }
        }

        /// <summary>The envirotyping's unlimited runs, written beside each treatment: not what was observed.</summary>
        private static bool Unlimited(string file)
        {
            var name = Path.GetFileNameWithoutExtension(file);
            return name.EndsWith("-AD", StringComparison.Ordinal) || name.EndsWith("-AS", StringComparison.Ordinal);
        }

        // ------------------------------------------------------------------ the project's side

        /// <summary>The species and variety items the run's treatments read.</summary>
        private static List<CropParameterItem> Holders(RunItem run)
        {
            var species = new List<string>();
            var varieties = new List<string>();
            foreach (var treatment in run.Multi.MultiRuns)
            {
                species.Add(treatment.ParameterItem);
                varieties.Add(treatment.VarietyItem);
            }

            var items = new List<CropParameterItem>();
            void Add(IEnumerable<string> names, IEnumerable<string> files)
            {
                foreach (var name in names.Distinct())
                    foreach (var id in files)
                        if (ParameterBook.File(id)?.Items.FirstOrDefault(i => i.Name == name) is { } item && !items.Contains(item))
                        {
                            items.Add(item);
                            break;
                        }
            }

            Add(varieties, ParameterBook.VarietyFiles);
            Add(species, ParameterBook.SpeciesFiles);
            return items;
        }

        /// <summary>The varieties a run's treatments use, with how many treatments each.</summary>
        public static IReadOnlyList<(string Variety, int Treatments)> VarietiesOf(RunItem run) =>
            run == null
                ? Array.Empty<(string, int)>()
                : run.Multi.MultiRuns.Where(t => !string.IsNullOrWhiteSpace(t.VarietyItem))
                    .GroupBy(t => t.VarietyItem).Select(g => (g.Key, g.Count())).OrderBy(v => v.Key, StringComparer.OrdinalIgnoreCase).ToList();

        public static (string Page, string Code) Parse(string name)
        {
            var parts = (name ?? "").Split('|');
            return parts.Length == 2 ? (Page(parts[0].Trim()), parts[1].Trim()) : ("Crop", (name ?? "").Trim());
        }

        /// <summary>A page as an optimisation file names it: the French names older files wrote still read.</summary>
        private static string Page(string page) => page switch { "Résumé" => "Summary", "Culture" => "Crop", _ => page };

        /// <summary>An observation file, resolved against the project's folder.</summary>
        public static string ObservationPath(ObservationItem observations, string property)
        {
            var named = observations?.GetType().GetProperty(property)?.GetValue(observations) as string;
            if (string.IsNullOrWhiteSpace(named) || named.Trim() == "?") return null;
            var folder = Path.GetDirectoryName(ProjectFile.This?.Path ?? "") ?? "";
            return Path.IsPathRooted(named) ? named : Path.GetFullPath(Path.Combine(folder, named));
        }

        /// <summary>The variables an objective can aim at, « Page|CODE », from the observation files that exist.</summary>
        public static IEnumerable<string> Aimable(ObservationItem observations)
        {
            foreach (var (page, property, _) in Pages)
            {
                var path = ObservationPath(observations, property);
                if (path == null || !File.Exists(path)) continue;

                OutputTable table;
                try { table = OutputTable.Read(path); }
                catch (Exception) { continue; }

                // a stage's date counts too: the comparison makes it days after sowing
                foreach (var column in table.Columns.Where(c => (c.IsNumeric || c.IsDate) && c.Code.Length > 0 && !Keys.Contains(c.Code, StringComparer.OrdinalIgnoreCase)))
                    yield return $"{page}|{column.Code}";
            }
        }

        public static string Shown(double value) => double.IsNaN(value) ? "" : value.ToString("G5", CultureInfo.CurrentCulture);

        public static string Safe(string name) =>
            string.Concat((name ?? "optimisation").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
    }
}
