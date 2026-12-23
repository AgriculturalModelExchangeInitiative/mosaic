using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

using Mosaic.Project;
using Mosaic.Registry;
using Mosaic.Runs;

namespace Mosaic.Ui
{
    /// <summary>
    /// The project's calibrations as a form — parameters with bounds, observations with weights, the algorithm's
    /// settings —, and the section that runs one. The run and the observations are chosen by name, among the project's.
    /// </summary>
    public static class OptimisationForm
    {
        private static FieldSpec F(string property, string label, string unit = "", string hint = "") => new(property, label, unit, hint);

        public static FormSpec Spec(Func<OptimizationItem, ItemHost, FrameworkElement> runner) => new(
            FileContainer.OptimizationID, "Calibration",
            "",
            new CustomSpec("Run and observations", Choose),
            new GroupSpec("Settings",
                F("SimplexNbOfGeneration", "Maximum iterations"),
                F("ChoosedObjFct", "Objective") with { Choices = OptimizationItem.Objectives.ToArray() }),
            new TableSpec("Parameters to calibrate", "OptimizedParameter",
                new ColumnSpec("Name", "Parameter") { ChoicesOf = item => ParameterNames(item as OptimizationItem) },
                new ColumnSpec("Name", "Kind") { Shown = row => KindOf((row as OptiParameter)?.Name) },
                new ColumnSpec("Step", "Step"),
                new ColumnSpec("Min", "Minimum"),
                new ColumnSpec("Max", "Maximum"))
            {
                AfterEdit = (_, row, property) => { if (property == "Name") Bounds(row as OptiParameter); },
            },
            new TableSpec("Target observations", "Observations",
                new ColumnSpec("Name", "Variable", "Page|ICASA CODE") { ChoicesOf = item => Optimizer.Aimable(Observations(item as OptimizationItem)) },
                new ColumnSpec("Weight", "Weight"),
                new ColumnSpec("Step", "Step"))
            {
            },
            new CustomSpec("Run", (item, host) => runner((OptimizationItem)item, host)))
        {
            NewName = "new optimisation",
            Hidden = new HashSet<string>
            {
                "CMAESNbOfRound", "CMAESNbOfGeneration", "CMAES_u", "CMAESStopFitness",
                "SimplexNbOfRound", "SimplexStopFitness", "OptiOrMaxi", "IsIterative",
                // one algorithm, Nelder–Mead
                "SingleOrBatch", "ChoosedAlgo", "Varieties",
            },
        };

        /// <summary>The project's run of that name — the calibration only names it.</summary>
        public static RunItem Run(OptimizationItem item) =>
            item?.RunItem == null ? null
            : ProjectFile.This?.FileContainer?.RunFile?.Items.FirstOrDefault(r => r.Name == item.RunItem.Name) ?? item.RunItem;

        public static ObservationItem Observations(OptimizationItem item) =>
            item?.ObservationItem == null ? null
            : ProjectFile.This?.FileContainer?.ObservationFile?.Items.FirstOrDefault(o => o.Name == item.ObservationItem.Name) ?? item.ObservationItem;

        /// <summary>
        /// The parameters a calibration can move: the varieties' first, then the species'. Their kind decides how
        /// they are fitted (<see cref="KindOf"/>), not the varieties ticked.
        /// </summary>
        private static IEnumerable<string> ParameterNames(OptimizationItem item) =>
            Keys(ParameterBook.VarietyFiles).Concat(Keys(ParameterBook.SpeciesFiles)).Distinct(StringComparer.Ordinal);

        /// <summary>
        /// What a parameter is to the calibration: a variety's own — a value per variety ticked —, or the species' —
        /// one value for all the varieties, calibrated first on all their treatments. Empty for a name neither holds.
        /// </summary>
        private static string KindOf(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "";
            if (Keys(ParameterBook.VarietyFiles).Contains(name.Trim())) return "variety";
            return Optimizer.IsSpeciesParameter(name) ? "species" : "unknown";
        }

        private static List<string> Keys(IEnumerable<string> files) =>
            files.Select(ParameterBook.File)
                .Where(f => f != null)
                .SelectMany(f => f.Items)
                .SelectMany(i => i.ParamValue.Keys)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
                .ToList();

        /// <summary>
        /// A parameter just chosen gets its bounds for its species — or half to one and a half times its default when
        /// neither its package nor the model gives them; bounds already typed stay.
        /// </summary>
        private static void Bounds(OptiParameter parameter)
        {
            if (parameter == null || string.IsNullOrWhiteSpace(parameter.Name) || !(parameter.Min == 0 && parameter.Max == 10)) return;
            var key = parameter.Name.Trim();
            var model = ModelParameters.OfProject();

            // the species of an item that holds the parameter
            var species = ParameterBook.VarietyFiles.Concat(ParameterBook.SpeciesFiles)
                .SelectMany(id => (ParameterBook.File(id)?.Items ?? Enumerable.Empty<CropParameterItem>())
                    .Where(i => i.ParamValue.ContainsKey(key)).Select(i => ParameterBook.CropOf(id, i.Name)?.Name))
                .FirstOrDefault(n => n != null) ?? model.Species.FirstOrDefault(s => model.Of(key, s) != null);

            // as defined: the bounds of the package that reads it, narrowed by the model's
            var reader = ComponentRegistry.Load().Components
                .SelectMany(m => m.Parameters.Where(p => p.Source == ParameterSource.File && p.FileName == key).Select(p => (m, p)))
                .OrderBy(x => ParameterDefinitions.FromPackage(x.m, x.p) == null ? 1 : 0).FirstOrDefault();
            var defined = ParameterDefinitions.Of(reader.m, reader.p, model, species);
            var own = model.Of(key, species);

            double? min = defined?.Min ?? own?.Min, max = defined?.Max ?? own?.Max;
            if ((min == null || max == null) && (defined?.Default ?? own?.Default) is double d && d != 0)
            {
                min ??= Math.Min(0.5 * d, 1.5 * d);
                max ??= Math.Max(0.5 * d, 1.5 * d);
            }

            if (min is double low && max is double high && low < high)
            {
                parameter.Min = low;
                parameter.Max = high;
            }
        }

        /// <summary>The run and the observations, by name, among the project's own.</summary>
        private static FrameworkElement Choose(object item, ItemHost host)
        {
            var optimisation = (OptimizationItem)item;
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition());
            grid.RowDefinitions.Add(new RowDefinition());
            grid.RowDefinitions.Add(new RowDefinition());

            var runs = ProjectFile.This?.FileContainer?.RunFile?.Items.Select(r => r.Name).ToList() ?? new List<string>();
            var observations = ProjectFile.This?.FileContainer?.ObservationFile?.Items.Select(o => o.Name).ToList() ?? new List<string>();

            var run = new ComboBox { ItemsSource = runs, SelectedItem = optimisation.RunItem?.Name, Margin = new Thickness(0, 3, 0, 3) };
            run.SelectionChanged += (_, _) =>
            {
                var chosen = ProjectFile.This.FileContainer.RunFile.Items.FirstOrDefault(r => r.Name == run.SelectedItem as string);
                if (chosen == null || chosen == optimisation.RunItem) return;
                optimisation.RunItem = chosen;
                host.Changed();
            };

            var observed = new ComboBox { ItemsSource = observations, SelectedItem = optimisation.ObservationItem?.Name, Margin = new Thickness(0, 3, 0, 3) };
            observed.SelectionChanged += (_, _) =>
            {
                var chosen = ProjectFile.This.FileContainer.ObservationFile.Items.FirstOrDefault(o => o.Name == observed.SelectedItem as string);
                if (chosen == null || chosen == optimisation.ObservationItem) return;
                optimisation.ObservationItem = chosen;
                host.Changed();
            };

            void Row(int row, string label, FrameworkElement editor, string hint)
            {
                var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetRow(text, row);
                grid.Children.Add(text);
                Grid.SetRow(editor, row);
                Grid.SetColumn(editor, 1);
                grid.Children.Add(editor);
                var faint = new TextBlock { Text = hint, Foreground = Brushes.DimGray, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
                Grid.SetRow(faint, row);
                Grid.SetColumn(faint, 2);
                grid.Children.Add(faint);
            }

            Row(0, "Run", run, runs.Count == 0 ? "the project has no run" : "");
            Row(1, "Observations", observed, observations.Count == 0 ? "the project has no observations" : "");
            var offer = (TextBlock)grid.Children[grid.Children.Count - 1];

            // the varieties, each fitted on its own treatments; none ticked: all the treatments together
            var varieties = new WrapPanel { Margin = new Thickness(0, 6, 0, 3) };
            Grid.SetRow(varieties, 2);
            Grid.SetColumn(varieties, 1);
            Grid.SetColumnSpan(varieties, 2);
            var varietiesLabel = new TextBlock
            {
                Text = "Varieties", VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 0, 0),
                ToolTip = "The varieties whose treatments are calibrated. A species parameter gets one value, fitted first on all "
                          + "their treatments; a variety parameter then gets one value per variety, on its own treatments. "
                          + "None ticked: one value for everything, on all the treatments.",
            };
            Grid.SetRow(varietiesLabel, 2);
            grid.Children.Add(varietiesLabel);
            grid.Children.Add(varieties);

            void FillVarieties()
            {
                varieties.Children.Clear();
                var list = Optimizer.VarietiesOf(Run(optimisation));
                optimisation.Varieties ??= new List<string>();
                if (list.Count == 0)
                {
                    varieties.Children.Add(new TextBlock { Text = "all the run's treatments together", Foreground = Brushes.DimGray });
                    return;
                }

                var all = new CheckBox { Content = "All", Margin = new Thickness(0, 0, 18, 4), FontWeight = FontWeights.SemiBold };
                varieties.Children.Add(all);
                var boxes = new List<CheckBox>();
                bool filling = true;

                bool? Whole() => boxes.All(b => b.IsChecked == true) ? true : boxes.Any(b => b.IsChecked == true) ? null : false;

                void Changed()
                {
                    if (filling) return;
                    optimisation.Varieties = boxes.Where(b => b.IsChecked == true).Select(b => (string)b.Tag).ToList();
                    filling = true;
                    all.IsChecked = Whole();
                    filling = false;
                    host.Changed();
                }

                foreach (var (name, count) in list)
                {
                    var box = new CheckBox { Content = new TextBlock { Text = $"{name} ({count})" }, Tag = name, IsChecked = optimisation.Varieties.Contains(name), Margin = new Thickness(0, 0, 14, 4) };
                    box.Checked += (_, _) => Changed();
                    box.Unchecked += (_, _) => Changed();
                    boxes.Add(box);
                    varieties.Children.Add(box);
                }

                all.Click += (_, _) =>
                {
                    bool on = boxes.Any(b => b.IsChecked != true);
                    filling = true;
                    foreach (var b in boxes) b.IsChecked = on;
                    filling = false;
                    Changed();
                };
                all.IsChecked = Whole();
                filling = false;
            }

            FillVarieties();
            run.SelectionChanged += (_, _) =>
            {
                optimisation.Varieties = new List<string>();
                FillVarieties();
            };

            // what the chosen observations offer to aim at — or why they offer nothing
            void Offer()
            {
                var chosen = Observations(optimisation);
                offer.Text = Offered(chosen);
                offer.Foreground = Optimizer.Aimable(chosen).Any() ? Brushes.DimGray : new SolidColorBrush(Color.FromRgb(0xB9, 0x1C, 0x1C));
            }

            observed.SelectionChanged += (_, _) => Offer();
            if (observations.Count > 0) Offer();
            return grid;
        }

        /// <summary>What an observation item gives an optimisation, page by page, in a sentence.</summary>
        private static string Offered(ObservationItem observations)
        {
            if (observations == null) return "none chosen";

            var parts = new List<string>();
            foreach (var (page, property, _) in Optimizer.Pages)
            {
                var path = Optimizer.ObservationPath(observations, property);
                if (path == null) continue;
                if (!File.Exists(path))
                {
                    parts.Add($"{page}: file not found ({path})");
                    continue;
                }

                int count = Optimizer.Aimable(observations).Count(a => a.StartsWith(page + "|", StringComparison.Ordinal));
                parts.Add(count > 0
                    ? $"{page}: {count} variable(s)"
                    : $"{page}: no numeric column with an ICASA code on the 3rd line — a file older than the current format?");
            }

            return parts.Count == 0
                ? $"“{observations.Name}” names neither a summary file nor a crop file: nothing to aim at (Observations editor)."
                : string.Join(" · ", parts);
        }
    }

    /// <summary>
    /// The « Run » section of an optimisation: running it, its convergence as it goes, and what it found.
    /// The last result of each optimisation outlives its screen, so that coming back to it shows it.
    /// </summary>
    public sealed class OptimisationRunner : StackPanel
    {
        private static readonly Dictionary<OptimizationItem, (Optimizer Optimizer, List<Evaluation> Evaluations)> Last = new();

        private readonly OptimizationItem _item;
        private readonly ItemHost _host;
        private readonly RunEngine _engine;
        private readonly Func<string> _registry;
        private readonly Func<string> _components;
        private readonly Func<RunItem, bool> _ready;

        private readonly Button _start = ButtonLook.Primary(new Button { Content = ButtonLook.Labelled(ButtonLook.Play, "Run"), Padding = new Thickness(16, 4, 16, 4) });
        private readonly Button _stop = new() { Content = "■  Stop", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(6, 0, 0, 0) };
        private readonly Button _keep = new() { Content = "Keep the best values", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(18, 0, 0, 0), IsEnabled = false };
        private readonly TextBlock _state = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), TextWrapping = TextWrapping.Wrap };
        private readonly ProgressBar _progress = new() { Width = 180, Height = 12, Minimum = 0, Maximum = 1, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        private readonly LineChart _chart = new() { Height = 260, Empty = "The convergence shows here, evaluation after evaluation." };
        private readonly DataGrid _values = Table();
        private readonly DataGrid _aims = Table();
        private readonly TextBox _log = new()
        {
            IsReadOnly = true, FontFamily = new FontFamily("Consolas"), FontSize = 11, Height = 110,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 8, 0, 0),
        };

        private RunItem _running;

        public OptimisationRunner(OptimizationItem item, ItemHost host, RunEngine engine, Func<string> registry, Func<string> components, Func<RunItem, bool> ready)
        {
            _item = item;
            _host = host;
            _engine = engine;
            _registry = registry;
            _components = components;
            _ready = ready;

            var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(_start);
            buttons.Children.Add(_stop);
            buttons.Children.Add(_keep);
            DockPanel.SetDock(buttons, Dock.Left);
            bar.Children.Add(buttons);
            DockPanel.SetDock(_progress, Dock.Left);
            bar.Children.Add(_progress);
            bar.Children.Add(_state);
            Children.Add(bar);

            Children.Add(new Border { BorderBrush = new SolidColorBrush(Color.FromRgb(0xE3, 0xE3, 0xE8)), BorderThickness = new Thickness(1), Child = _chart });
            Children.Add(Caption("Values"));
            Children.Add(_values);
            Children.Add(Caption("Differences from the observations, before and after"));
            Children.Add(_aims);
            Children.Add(_log);

            Columns(_values, ("Variety", nameof(ParameterResult.Group)), ("Parameter", nameof(ParameterResult.Name)), ("Step", nameof(ParameterResult.Step)),
                    ("Start", nameof(ParameterResult.StartText)), ("Best", nameof(ParameterResult.BestText)),
                    ("Minimum", nameof(ParameterResult.MinText)), ("Maximum", nameof(ParameterResult.MaxText)));
            Columns(_aims, ("Variety", nameof(AimResult.Group)), ("Variable", nameof(AimResult.Variable)), ("Step", nameof(AimResult.Step)),
                    ("Weight", nameof(AimResult.Weight)), ("n", nameof(AimResult.N)),
                    ("RMSE before", nameof(AimResult.RmseBeforeText)), ("RMSE after", nameof(AimResult.RmseAfterText)),
                    ("RRMSE % before", nameof(AimResult.RrmseBeforeText)), ("RRMSE % after", nameof(AimResult.RrmseAfterText)),
                    ("Bias before", nameof(AimResult.BiasBeforeText)), ("Bias after", nameof(AimResult.BiasAfterText)));

            _start.Click += async (_, _) => await Start();
            _stop.Click += (_, _) => _engine.Stop();
            _keep.Click += (_, _) => Keep();

            Loaded += (_, _) =>
            {
                _engine.PropertyChanged += EngineChanged;
                _engine.Line += EngineLine;
                EngineChanged(null, null);
            };
            Unloaded += (_, _) =>
            {
                _engine.PropertyChanged -= EngineChanged;
                _engine.Line -= EngineLine;
            };

            if (Last.TryGetValue(item, out var last)) Show(last.Optimizer, last.Evaluations);
        }

        private async System.Threading.Tasks.Task Start()
        {
            var run = OptimisationForm.Run(_item);
            if (run == null)
            {
                Say("Choose the run to launch.");
                return;
            }

            if (!_ready(run)) return;

            // the evaluations write into a folder of their own, one per variety, not into the run's outputs
            var scratch = Path.Combine(Path.GetTempPath(), "mosaic-ui", "optimisation", Optimizer.Safe(_item.Name));
            Optimizer optimizer;
            try
            {
                optimizer = new Optimizer(_engine, _item, run, OptimisationForm.Observations(_item), scratch);
            }
            catch (Exception e)
            {
                Fail(e.Message);
                return;
            }

            _state.Foreground = Brushes.Black;

            IRunItemModeContainer container = run.Multi;
            var runs = ProjectFile.This.FileContainer.RunFile;
            var directory = container.OutputDirectory;
            bool modified = runs.IsModified;
            Directory.CreateDirectory(scratch);

            var evaluations = new List<Evaluation>();
            optimizer.Evaluated += e => Dispatcher.BeginInvoke(new Action(() =>
            {
                evaluations.Add(e);
                Draw(evaluations);
            }));

            _log.Clear();
            _running = run;
            _keep.IsEnabled = false;
            Exception failure = null;
            try
            {
                await _engine.Repeat(run, _registry(), _components(), $"Optimisation “{_item.Name}”", stop =>
                {
                    try
                    {
                        optimizer.Fit(stop);
                    }
                    catch (Exception e)
                    {
                        failure = e;
                        throw;
                    }
                });
            }
            finally
            {
                container.OutputDirectory = directory;
                runs.IsModified = modified;
                _running = null;
            }

            if (failure != null)
            {
                var inner = failure;
                while (inner.InnerException != null) inner = inner.InnerException;
                Fail(failure.Message + (inner != failure ? " ← " + inner.Message : ""));
                return;
            }

            Last[_item] = (optimizer, evaluations);
            _state.Foreground = Brushes.Black;
            _state.Text = _engine.State;
            Show(optimizer, evaluations);
            Say($"Outputs of the best values: {scratch}");
        }

        /// <summary>Why it did not start, or why it stopped: beside the button, where it is seen, and in the journal.</summary>
        private void Fail(string message)
        {
            _state.Foreground = new SolidColorBrush(Color.FromRgb(0xB9, 0x1C, 0x1C));
            _state.Text = message;
            Say(message);
        }

        private void Show(Optimizer optimizer, List<Evaluation> evaluations)
        {
            Draw(evaluations);
            _values.ItemsSource = optimizer.ParameterResults;
            _aims.ItemsSource = optimizer.AimResults;
            _keep.IsEnabled = optimizer.HasBest;
            _keep.Tag = optimizer;
        }

        private void Draw(List<Evaluation> evaluations)
        {
            if (evaluations.Count == 0)
            {
                _chart.Show(null, false);
                return;
            }

            // the best so far, one line per variety and step: their objectives do not compare
            var series = new List<ChartSeries>
            {
                new("evaluations", "objective", evaluations.Select(e => ((double)e.Number, e.Objective)).ToList()) { Style = ChartStyle.Points, Colour = 8 },
            };
            var fits = evaluations.GroupBy(e => (e.Group, e.Step)).ToList();
            bool steps = fits.Select(g => g.Key.Step).Distinct().Count() > 1;
            int colour = 0;
            foreach (var fit in fits)
            {
                double best = double.PositiveInfinity;
                var line = fit.Select(e => ((double)e.Number, best = Math.Min(best, e.Objective))).ToList();
                series.Add(new ChartSeries("best · " + fit.Key.Group + (steps ? $" · step {fit.Key.Step}" : ""), "objective", line) { Colour = colour++ % 8 });
            }

            _chart.Show(series, false);
        }

        private void Keep()
        {
            if (_keep.Tag is not Optimizer optimizer) return;
            optimizer.Keep();
            _host.Changed();
            Say("Best values written into the parameter files, each variety into its own item — “Save” writes them to disk.");
            _keep.IsEnabled = false;
        }

        private void EngineChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            bool mine = _running != null && _engine.Running == _running;
            _start.IsEnabled = !_engine.IsRunning;
            _stop.IsEnabled = mine;
            _progress.Visibility = mine ? Visibility.Visible : Visibility.Collapsed;
            if (mine)
            {
                _state.Foreground = Brushes.Black;
                _state.Text = _engine.State;
                _progress.Value = _engine.Progress;
            }
            else if (_engine.IsRunning) _state.Text = $"“{_engine.Running.Name}” is running: one run at a time.";
        }

        private void EngineLine(RunItem run, string line)
        {
            if (run == _running) Say(line);
        }

        private void Say(string line)
        {
            _log.AppendText(line + Environment.NewLine);
            _log.ScrollToEnd();
        }

        // ------------------------------------------------------------------ small pieces

        private static DataGrid Table() => new()
        {
            IsReadOnly = true, AutoGenerateColumns = false, HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, MaxHeight = 220, Margin = new Thickness(0, 4, 0, 0),
        };

        private static void Columns(DataGrid grid, params (string Header, string Path)[] columns)
        {
            foreach (var (header, path) in columns)
                grid.Columns.Add(new DataGridTextColumn { Header = header, Binding = new Binding(path) });
        }

        private static TextBlock Caption(string text) =>
            new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 0) };

    }
}
