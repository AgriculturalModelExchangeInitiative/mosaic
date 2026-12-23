using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;

namespace Mosaic.Ui
{
    /// <summary>A column offered to the chart, ticked or not.</summary>
    public sealed class ChartChoice : FoldedChoice
    {
        private readonly Action _changed;
        private bool _plotted;

        public ChartChoice(TableColumn column, Action changed)
        {
            Column = column;
            _changed = changed;
        }

        public TableColumn Column { get; }

        public bool Plotted
        {
            get => _plotted;
            set
            {
                if (_plotted == value) return;
                _plotted = value;
                Raise(nameof(Plotted));
                _changed();
            }
        }

        public override bool Ticked => _plotted;

    }

    /// <summary>
    /// An output file of the model, as a chart and as a table. On the left its numeric columns, to tick
    /// for the chart; the search filters both the list and the table's columns, because a canopy page
    /// has close to two hundred of them.
    /// </summary>
    public sealed class TableDocument : DockPanel
    {
        private static readonly Brush Faint = new SolidColorBrush(Color.FromRgb(0x6B, 0x6B, 0x76));
        private static readonly Brush Rule = new SolidColorBrush(Color.FromRgb(0xE3, 0xE3, 0xE8));

        private readonly string _path;
        private readonly TextBlock _info = new() { Foreground = Faint, Margin = new Thickness(0, 2, 0, 0) };
        private readonly TextBox _search = new() { Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(3, 2, 3, 2) };
        private readonly CheckBox _daily = new() { Content = "One point per day (mean of the hours)", IsChecked = true, Margin = new Thickness(0, 0, 0, 6) };
        private readonly ComboBox _abscissa = new() { Margin = new Thickness(6, 0, 0, 0), MinWidth = 170 };
        private readonly StackPanel _abscissaRow = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        private readonly CheckBox _stages = new() { Content = "Stages on the curves (Z10, Z30, Z65, Z92)", IsChecked = true, Margin = new Thickness(0, 0, 0, 6) };
        private readonly ComboBox _layer = new() { MinWidth = 90, Margin = new Thickness(6, 0, 0, 0) };
        private readonly StackPanel _layerRow = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        private readonly TextBlock _layerLabel = new() { VerticalAlignment = VerticalAlignment.Center };
        private readonly ListBox _choices = new() { BorderThickness = new Thickness(0) };
        private readonly LineChart _chart = new();
        private readonly DataGrid _grid = new();
        private readonly TabControl _tabs = new() { Margin = new Thickness(0, 0, 8, 8) };
        private readonly LineChart _scatter = new();
        private readonly DataGrid _gaps = new();
        private readonly TabItem _scatterTab = new() { Header = "Scatter" };
        private readonly TabItem _gapsTab = new() { Header = "Differences" };
        private readonly TabItem _phenologyTab = new() { Header = "Phenology" };
        private readonly TabItem _sensitivityTab = new() { Header = "Sensitivity" };
        private readonly TextBlock _comparedText = new() { Foreground = Faint, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
        private readonly Button _stopComparing = new() { Content = "End the comparison", Padding = new Thickness(10, 1, 10, 1), Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };

        private readonly ComboBox _observations = new() { MinWidth = 260, Margin = new Thickness(6, 0, 0, 0) };
        private readonly CheckBox _pooled = new()
        {
            Margin = new Thickness(0, 0, 0, 6),
            ToolTip = "The observed/simulated pairs of all the folder's treatments, put together: a single statistic, as a calibration judges it",
        };
        private readonly TextBlock _pooledText = new() { Foreground = Faint, Margin = new Thickness(8, 0, 0, 6), VerticalAlignment = VerticalAlignment.Center };
        private List<TableComparison> _siblings;
        private readonly StackPanel _observationRow = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 0, 0, 0), Visibility = Visibility.Collapsed };
        private bool _choosing;

        private OutputTable _table;
        private List<ChartChoice> _offered = new();
        private string _comparedPath;
        private TableComparison _comparison;

        public TableDocument(string path)
        {
            _path = path;

            var head = new StackPanel { Margin = new Thickness(18, 12, 18, 10) };
            head.Children.Add(new TextBlock { Text = Path.GetFileNameWithoutExtension(path.TrimEnd('\\', '/')), FontSize = 18, FontWeight = FontWeights.SemiBold });
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(new TextBlock { Text = OutputTable.Title(path), Margin = new Thickness(0, 0, 12, 0) });
            line.Children.Add(_info);
            head.Children.Add(line);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            var reload = new Button { Content = "Reload", Padding = new Thickness(10, 1, 10, 1) };
            reload.Click += (_, _) => Reload();
            var folder = new Button { Content = "Open the folder", Padding = new Thickness(10, 1, 10, 1), Margin = new Thickness(8, 0, 0, 0) };
            folder.Click += (_, _) =>
            {
                if (File.Exists(_path)) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{_path}\"") { UseShellExecute = true });
            };
            var compareFile = new Button { Content = "Compare with a file…", Padding = new Thickness(10, 1, 10, 1), Margin = new Thickness(18, 0, 0, 0),
                                           ToolTip = "Observations, the reference, another run: overlaid, as a scatter, and their differences" };
            compareFile.Click += (_, _) => ChooseFile();
            _stopComparing.Click += (_, _) => Compare(null);
            buttons.Children.Add(reload);
            buttons.Children.Add(folder);
            buttons.Children.Add(compareFile);
            buttons.Children.Add(_stopComparing);
            // the project's observations for this page, offered — and taken at once when there is no doubt which
            _observationRow.Children.Add(new TextBlock { Text = "Project observations", Foreground = Faint, VerticalAlignment = VerticalAlignment.Center });
            _observationRow.Children.Add(_observations);
            _observations.SelectionChanged += (_, _) =>
            {
                if (_choosing || _observations.SelectedItem is not ObservationChoice choice) return;
                Compare(choice.Path);
            };
            buttons.Children.Add(_observationRow);
            head.Children.Add(buttons);
            head.Children.Add(_comparedText);
            SetDock(head, Dock.Top);
            Children.Add(head);

            // ------------------------------------------------------------ the columns, to tick
            var side = new DockPanel { Width = 290, Margin = new Thickness(18, 0, 10, 8) };
            var top = new StackPanel();
            top.Children.Add(new TextBlock { Text = "Search a variable", Foreground = Faint, FontSize = 11, Margin = new Thickness(0, 0, 0, 2) });
            top.Children.Add(_search);
            top.Children.Add(_daily);
            // a biologist reads a season against the crop's own clock: days after sowing, thermal time, its stages
            _abscissaRow.Children.Add(new TextBlock { Text = "X axis", VerticalAlignment = VerticalAlignment.Center });
            _abscissaRow.Children.Add(_abscissa);
            top.Children.Add(_abscissaRow);
            top.Children.Add(_stages);
            _abscissa.SelectionChanged += (_, _) => Plot();
            _stages.Click += (_, _) => Plot();
            _layerRow.Children.Add(_layerLabel);
            _layerRow.Children.Add(_layer);
            top.Children.Add(_layerRow);
            var clear = new Button { Content = "Untick all", Padding = new Thickness(8, 0, 8, 0), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 6) };
            clear.Click += (_, _) => { foreach (var choice in _offered) choice.Plotted = false; };
            top.Children.Add(clear);
            SetDock(top, Dock.Top);
            side.Children.Add(top);
            _choices.ItemTemplate = (DataTemplate)XamlReader.Parse(
                "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>"
                + "<StackPanel Orientation='Horizontal' Margin='{Binding Indent}'>"
                + "<ToggleButton IsChecked='{Binding Expanded}' Visibility='{Binding ArrowShown}' Content='{Binding Arrow}' Width='16' Padding='0'"
                + " Background='Transparent' BorderThickness='0' VerticalAlignment='Top' Margin='0,2,2,0' ToolTip='Expand: one element per line'/>"
                + "<CheckBox IsChecked='{Binding Plotted}' Margin='0,2'><StackPanel>"
                + "<TextBlock Text='{Binding Column.Label}'/>"
                + "<TextBlock Text='{Binding Column.Detail}' FontSize='11' Foreground='#77777F'/>"
                + "</StackPanel></CheckBox></StackPanel></DataTemplate>");
            side.Children.Add(new Border { BorderBrush = Rule, BorderThickness = new Thickness(1), Child = _choices });
            SetDock(side, Dock.Left);
            Children.Add(side);

            // ------------------------------------------------------------ chart and table
            _grid.IsReadOnly = true;
            _grid.AutoGenerateColumns = false;
            _grid.EnableColumnVirtualization = true;
            _grid.EnableRowVirtualization = true;
            _grid.HeadersVisibility = DataGridHeadersVisibility.Column;
            _grid.GridLinesVisibility = DataGridGridLinesVisibility.Vertical;
            _grid.VerticalGridLinesBrush = Rule;
            _grid.FontFamily = new FontFamily("Consolas");
            _grid.FontSize = 12;
            _grid.CanUserSortColumns = false;

            _tabs.Items.Add(new TabItem { Header = "Graph", Content = new Border { BorderBrush = Rule, BorderThickness = new Thickness(1), Child = _chart } });
            _tabs.Items.Add(new TabItem { Header = "Table", Content = _grid });

            _scatterTab.Content = new Border { BorderBrush = Rule, BorderThickness = new Thickness(1), Child = _scatter };
            _scatter.Empty = "Tick variables: each as a scatter, this file on the y axis, the compared file on the x axis.";
            BuildGaps();
            var pooledBar = new StackPanel { Orientation = Orientation.Horizontal };
            pooledBar.Children.Add(_pooled);
            pooledBar.Children.Add(_pooledText);
            var gapsPanel = new DockPanel();
            DockPanel.SetDock(pooledBar, Dock.Top);
            gapsPanel.Children.Add(pooledBar);
            gapsPanel.Children.Add(_gaps);
            _gapsTab.Content = gapsPanel;
            _pooled.Click += (_, _) => ShowGaps();
            Children.Add(_tabs);

            _search.TextChanged += (_, _) => Filter();
            _daily.Click += (_, _) => { Plot(); ShowGaps(); };
            _layer.SelectionChanged += (_, _) => { Plot(); ShowGaps(); };

            Reload();
        }

        private int _loads;
        private bool _opened;

        /// <summary>Done once the file is read — off the interface's thread, an hourly page being tens of megabytes.</summary>
        public event Action Loaded;

        // ------------------------------------------------------------------ the project's observations

        /// <summary>An observation file of the project for this page, or none.</summary>
        private sealed record ObservationChoice(string Label, string Path)
        {
            public override string ToString() => Label;
        }

        /// <summary>The property of an observation item that names the file for each page.</summary>
        private static readonly Dictionary<string, string> ObservedBy = new(StringComparer.OrdinalIgnoreCase)
        {
            [Mosaic.Project.ObservationKind.Summary] = "SummaryObservationFile",
            [Mosaic.Project.ObservationKind.Canopy] = "CanopyObservationFile",
            [Mosaic.Project.ObservationKind.CanopyLayers] = "CanopyLayerObservationFile",
            [Mosaic.Project.ObservationKind.SoilLayers] = "SoilLayerObservationFile",
            [Mosaic.Project.ObservationKind.RootLayers] = "RootLayerObservationFile",
        };

        /// <summary>
        /// The observation files the project names for this kind of page, in a list above the chart. One only, or one
        /// whose item is named in the page's path (its run, its experiment): compared at once, said, and changed or
        /// dropped from the list.
        /// </summary>
        private void OfferObservations()
        {
            var choices = new List<ObservationChoice>();
            if (ObservedBy.TryGetValue(OutputTable.Kind(_path), out var property))
            {
                IEnumerable<Mosaic.Project.ObservationItem> items = null;
                try { items = Mosaic.Project.ProjectFile.This?.FileContainer?.ObservationFile?.Items; }
                catch (Exception) { }
                foreach (var item in items ?? Enumerable.Empty<Mosaic.Project.ObservationItem>())
                {
                    var file = Optimizer.ObservationPath(item, property);
                    if (file != null && File.Exists(file) && choices.All(c => !string.Equals(c.Path, file, StringComparison.OrdinalIgnoreCase)))
                        choices.Add(new ObservationChoice($"{item.Name} — {Path.GetFileName(file)}", file));
                }
            }

            _observationRow.Visibility = choices.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (choices.Count == 0) return;

            var none = new ObservationChoice("none", null);
            _choosing = true;
            _observations.ItemsSource = new[] { none }.Concat(choices).ToList();
            var named = choices.Where(c => _path.Contains(c.Label.Split(" — ")[0], StringComparison.OrdinalIgnoreCase)).ToList();
            var taken = choices.Count == 1 ? choices[0] : named.Count == 1 ? named[0] : null;
            _observations.SelectedItem = taken ?? none;
            _choosing = false;

            if (taken != null && _comparedPath == null) Compare(taken.Path);
        }

        public string FilePath => _path;

        /// <summary>
        /// Reads the file again — after a run has rewritten it — keeping what was ticked. The reading is done aside: the
        /// window stays alive meanwhile, and a later reading wins over an earlier one still under way.
        /// </summary>
        public void Reload()
        {
            int ticket = ++_loads;
            _info.Text = "reading…";
            var path = _path;
            // read aside, then back on the window's own thread — explicitly, whatever context the caller has
            System.Threading.Tasks.Task.Run(() =>
            {
                OutputTable table = null;
                Exception error = null;
                try { table = OutputTable.Read(path).ExpandLists(); }
                catch (Exception e) { error = e; }
                Dispatcher.BeginInvoke(new Action(() => Apply(ticket, table, error)));
            });
        }

        private void Apply(int ticket, OutputTable table, Exception error)
        {
            if (ticket != _loads) return;

            ReadTable(table, error);
            Compare(_comparedPath);
            if (!_opened)
            {
                _opened = true;
                OfferObservations();
                _tabs.SelectedIndex = _table?.HasDates == true ? 0 : 1;
            }
            Loaded?.Invoke();
        }

        private void ReadTable(OutputTable read, Exception error)
        {
            var ticked = _offered.Where(c => c.Plotted).Select(c => c.Column.Label).ToHashSet();

            _table = read;
            if (error != null || read == null)
            {
                var e = error ?? new InvalidOperationException("nothing read");
                _info.Text = "unreadable: " + e.Message;
                _table = null;
                _offered = new();
                _choices.ItemsSource = null;
                _grid.Columns.Clear();
                _grid.ItemsSource = null;
                _chart.Show(null, false);
                return;
            }

            int lists = _table.Columns.Count(c => c.IsListHead);
            _info.Text = $"{_table.Rows.Count:N0} rows · {_table.Columns.Count(c => !c.FromList)} columns"
                         + (lists > 0 ? $" · {lists} lists, folded under ▸ (sum Σ, mean of the hours)" : "")
                         + (_table.HourColumn >= 0 ? " · hourly" : "")
                         + (_table.LayerColumn >= 0 ? " · per layer" : "")
                         + (_table.Notes.Count > 0 ? " · " + string.Join(" · ", _table.Notes) : "");

            _offered = _table.Columns
                .Where(c => c.IsNumeric && c.Index != _table.LayerColumn && !(c.Index == 0 && _table.HasDates))
                .OrderBy(c => c.Place).ThenBy(c => c.Index)
                .Select(c => new ChartChoice(c, Plot))
                .ToList();
            FoldedChoice.Link(_offered, c => c.Column, Filter);
            foreach (var choice in _offered.Where(c => ticked.Contains(c.Column.Label))) choice.Plotted = true;
            _choices.ItemsSource = _offered;

            _daily.Visibility = _table.HourColumn >= 0 ? Visibility.Visible : Visibility.Collapsed;
            var clocks = new List<string> { Calendar };
            if (_table.HasDates && Column("DAP") >= 0) clocks.Add(DaysAfterSowing);
            if (_table.HasDates && Column("CDVD") >= 0) clocks.Add(ThermalTime);
            var clock = _abscissa.SelectedItem as string;
            _abscissa.ItemsSource = clocks;
            _abscissa.SelectedItem = clocks.Contains(clock) ? clock : Calendar;
            _abscissaRow.Visibility = clocks.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            _stages.Visibility = _table.HasDates && Column("GSTZD") >= 0 ? Visibility.Visible : Visibility.Collapsed;
            _layerRow.Visibility = _table.LayerColumn >= 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_table.LayerColumn >= 0)
            {
                var chosen = _layer.SelectedItem as string;
                _layerLabel.Text = "Layer (" + _table.Columns[_table.LayerColumn].Label + ")";
                var layers = _table.Layers();
                _layer.ItemsSource = layers;
                _layer.SelectedItem = layers.Contains(chosen) ? chosen : layers.FirstOrDefault();
            }

            BuildColumns();
            _grid.ItemsSource = _table.Rows;
            Filter();
        }

        // ------------------------------------------------------------------ comparing

        /// <summary>Where the last comparison was taken from, whatever the document: the reference, the observations.</summary>
        private static string _lastFolder;

        private void ChooseFile()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Compare with",
                Filter = "Outputs and observations|*.parquet;*.csv;*.txt|All files|*.*",
                InitialDirectory = Directory.Exists(_lastFolder) ? _lastFolder : Path.GetDirectoryName(_path),
            };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

            _lastFolder = Path.GetDirectoryName(dialog.FileName);
            Compare(dialog.FileName);
        }

        /// <summary>Compares with that file — or stops comparing, given null.</summary>
        private void Compare(string other)
        {
            _comparedPath = other;
            _comparison = null;
            _siblings = null;

            if (other != null && _table != null)
            {
                try
                {
                    _comparison = new TableComparison(_table, OutputTable.Read(other));
                }
                catch (Exception e)
                {
                    _comparedText.Text = $"{other} cannot be read: {e.Message}";
                }
            }

            bool comparing = _comparison != null;
            _stopComparing.Visibility = comparing ? Visibility.Visible : Visibility.Collapsed;
            if (comparing)
            {
                var (unpaired, empty) = _comparison.Leftovers();
                var lines = new List<string>
                {
                    $"Compared with {other} — {_comparison.Matched} column(s) in common"
                    + (_comparison.IsObservation ? ", observations, as points" : ", dotted")
                    + (_comparison.Compared.Columns.Any(c => c.Code is "ID" or "RUID") ? $" · treatment “{_comparison.TreatmentId}”" : ""),
                };
                if (_comparison.Compared.Notes.Count > 0) lines.Add("Reading: " + string.Join(" · ", _comparison.Compared.Notes) + ".");
                // what is left out silently otherwise: a code the model does not write, a column with nothing in it
                if (unpaired.Count > 0)
                    lines.Add($"{unpaired.Count} column(s) with no match in this file (different ICASA code or name): "
                              + string.Join(", ", unpaired.Take(12).Select(c => c.Code.Length > 0 ? c.Code : c.Label))
                              + (unpaired.Count > 12 ? "…" : "") + ".");
                if (empty.Count > 0)
                    lines.Add($"{empty.Count} column(s) paired but empty or “na”: "
                              + string.Join(", ", empty.Take(12).Select(c => c.Code.Length > 0 ? c.Code : c.Label)) + (empty.Count > 12 ? "…" : "") + ".");
                _comparedText.Text = string.Join("\n", lines);
            }
            else if (other == null)
                _comparedText.Text = "";

            // the list of the project's observations says what is compared, whichever way it was chosen
            if (_observations.ItemsSource is IEnumerable<ObservationChoice> offered)
            {
                _choosing = true;
                _observations.SelectedItem = offered.FirstOrDefault(c => string.Equals(c.Path, other, StringComparison.OrdinalIgnoreCase))
                                             ?? offered.First();
                _choosing = false;
            }

            Toggle(_scatterTab, comparing);
            Toggle(_gapsTab, comparing);
            Plot();
            ShowGaps();
            ShowPhenology();
        }

        /// <summary>
        /// The other files of the same page in the folder — the run's other treatments — each against the same
        /// observations; only when the observations name their treatments, else they would all be paired with everything.
        /// </summary>
        private List<TableComparison> Siblings()
        {
            if (_siblings != null) return _siblings;
            _siblings = new List<TableComparison>();
            if (_comparison == null || !_comparison.IsObservation || !_table.HasDates
                || !_comparison.Compared.Columns.Any(c => c.Code is "ID" or "RUID" || c.Name == "run_id")) return _siblings;

            try
            {
                foreach (var file in Directory.GetFiles(Path.GetDirectoryName(_path) ?? "", "*" + Path.GetExtension(_path))
                                              .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    try
                    {
                        var table = string.Equals(file, _path, StringComparison.OrdinalIgnoreCase) ? _table : OutputTable.Read(file);
                        _siblings.Add(new TableComparison(table, _comparison.Compared));
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
            return _siblings;
        }

        /// <summary>
        /// A summary with a sowing date and stages: its phenology, treatments by stages, in days after sowing — with the
        /// observed when it is compared with observations.
        /// </summary>
        private void ShowPhenology()
        {
            // a sensitivity run's summary: its responses and its tornado
            bool sensitive = _table != null && !_table.HasDates && SensitivityView.Applies(_table);
            Toggle(_sensitivityTab, sensitive);
            if (sensitive)
            {
                try { _sensitivityTab.Content = new SensitivityView(_table) { Margin = new Thickness(6) }; }
                catch (Exception e) { _sensitivityTab.Content = new TextBlock { Text = "Sensitivity unreadable: " + e.Message, Margin = new Thickness(8) }; }
            }

            bool shown = _table != null && !_table.HasDates && _table.SowingColumn >= 0 && PhenologyView.StagesOf(_table).Count >= 2;
            Toggle(_phenologyTab, shown);
            if (!shown) return;
            try { _phenologyTab.Content = new PhenologyView(_table, _comparison) { Margin = new Thickness(6) }; }
            catch (Exception e) { _phenologyTab.Content = new TextBlock { Text = "Phenology unreadable: " + e.Message, Margin = new Thickness(8) }; }
        }

        private void Toggle(TabItem tab, bool shown)
        {
            if (shown && !_tabs.Items.Contains(tab)) _tabs.Items.Add(tab);
            if (!shown && _tabs.Items.Contains(tab)) _tabs.Items.Remove(tab);
        }

        private void BuildGaps()
        {
            _gaps.IsReadOnly = true;
            _gaps.AutoGenerateColumns = false;
            _gaps.HeadersVisibility = DataGridHeadersVisibility.Column;
            _gaps.GridLinesVisibility = DataGridGridLinesVisibility.Horizontal;
            _gaps.HorizontalGridLinesBrush = Rule;
            foreach (var (header, path) in new[]
                     {
                         ("Variable", nameof(ComparisonStats.Variable)), ("Unit", nameof(ComparisonStats.Unit)), ("n", nameof(ComparisonStats.N)),
                         ("Mean", nameof(ComparisonStats.MeanText)), ("Compared mean", nameof(ComparisonStats.MeanComparedText)),
                         ("RMSE", nameof(ComparisonStats.RmseText)), ("RRMSE %", nameof(ComparisonStats.RelativeRmseText)),
                         ("Bias", nameof(ComparisonStats.BiasText)), ("R²", nameof(ComparisonStats.R2Text)),
                         ("Efficiency", nameof(ComparisonStats.EfficiencyText)), ("Max difference", nameof(ComparisonStats.MaxGapText)),
                     })
                _gaps.Columns.Add(new DataGridTextColumn { Header = header, Binding = new Binding(path) });

            // the gaps out, for a report: pasted in Excel as they show, or saved as the CSV the machine's Excel reads
            _gaps.ClipboardCopyMode = DataGridClipboardCopyMode.IncludeHeader;
            _gaps.ContextMenu = new ContextMenu();
            var copy = new MenuItem { Header = "Copy the table" };
            copy.Click += (_, _) => Clipboard.SetText(ChartExport.Grid(_gaps, "\t"));
            var csv = new MenuItem { Header = "Export as CSV…" };
            csv.Click += (_, _) =>
            {
                var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "CSV table (Excel)|*.csv", DefaultExt = ".csv",
                                                                   FileName = Path.GetFileNameWithoutExtension(_path) + " - differences" };
                if (dialog.ShowDialog(Window.GetWindow(this)) == true) ChartExport.SaveText(dialog.FileName, ChartExport.Grid(_gaps, ChartExport.Separator));
            };
            _gaps.ContextMenu.Items.Add(copy);
            _gaps.ContextMenu.Items.Add(csv);

            var differs = new Style(typeof(DataGridRow));
            var trigger = new DataTrigger { Binding = new Binding(nameof(ComparisonStats.Differs)), Value = true };
            trigger.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
            differs.Triggers.Add(trigger);
            _gaps.RowStyle = differs;

            // a variable double-clicked goes to the chart, with its comparison
            _gaps.MouseDoubleClick += (_, _) =>
            {
                if (_gaps.SelectedItem is not ComparisonStats stats) return;
                var choice = _offered.FirstOrDefault(c => c.Column.Label == stats.Variable);
                if (choice == null) return;
                choice.Plotted = true;
                _tabs.SelectedIndex = 0;
            };
        }

        /// <summary>Every column both files have, those that differ first, the widest relative gap on top.</summary>
        private void ShowGaps()
        {
            if (_comparison == null)
            {
                _gaps.ItemsSource = null;
                return;
            }

            var layer = _layer.SelectedItem as string;

            // every treatment of the folder against the same observations, when there are others to put together
            var siblings = Siblings();
            _pooled.Visibility = siblings.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            _pooled.Content = $"All the folder's treatments ({siblings.Count})";
            _pooledText.Text = "";
            if (_pooled.IsChecked == true && siblings.Count > 1)
            {
                var stats = TableComparison.Pooled(siblings, layer, _daily.IsChecked == true);
                _pooledText.Text = $"{stats.Where(s => s.N > 0).Select(s => s.N).DefaultIfEmpty(0).Max()} pairs at most per variable";
                _gaps.ItemsSource = stats.OrderByDescending(s => s.IsStage).ThenByDescending(s => s.N > 0)
                    .ThenByDescending(s => double.IsNaN(s.RelativeRmse) ? s.MaxGap : s.RelativeRmse).ToList();
                _gapsTab.Header = "Differences (all)";
                return;
            }

            // the stages first: their dates, in days after sowing, are what a phenologist looks at before anything
            _gaps.ItemsSource = _comparison.All(layer, _daily.IsChecked == true)
                .OrderByDescending(s => s.IsStage)
                .ThenByDescending(s => s.Differs)
                .ThenByDescending(s => double.IsNaN(s.RelativeRmse) ? s.MaxGap : s.RelativeRmse)
                .ToList();
            var differing = ((IEnumerable<ComparisonStats>)_gaps.ItemsSource).Count(s => s.Differs);
            _gapsTab.Header = differing == 0 ? "Differences (none)" : $"Differences ({differing})";
        }

        private void BuildColumns()
        {
            _grid.Columns.Clear();
            foreach (var column in _table.Columns.Where(c => !c.FromList))
            {
                var header = new StackPanel();
                header.Children.Add(new TextBlock { Text = column.Label, FontFamily = new FontFamily("Segoe UI"), FontWeight = FontWeights.SemiBold });
                header.Children.Add(new TextBlock { Text = column.Unit.Length > 0 ? column.Unit : " ", FontFamily = new FontFamily("Segoe UI"), Foreground = Faint, FontSize = 11 });
                _grid.Columns.Add(new DataGridTextColumn
                {
                    Header = header,
                    Binding = new Binding($"[{column.Index}]"),
                    HeaderStyle = HeaderTip(column),
                });
            }
        }

        private static Style HeaderTip(TableColumn column)
        {
            var style = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader));
            var tip = string.Join("\n", new[] { column.Name, column.Unit, column.Code }.Where(s => s.Length > 0));
            if (tip.Length > 0) style.Setters.Add(new Setter(ToolTipProperty, tip));
            return style;
        }

        /// <summary>The search narrows the list to tick and the table's columns alike; the date always stays.</summary>
        private void Filter()
        {
            if (_table == null) return;
            var words = _search.Text.Trim();

            bool Matches(TableColumn c) =>
                words.Length == 0
                || c.Name.Contains(words, StringComparison.OrdinalIgnoreCase)
                || c.Code.Contains(words, StringComparison.OrdinalIgnoreCase)
                || c.Unit.Contains(words, StringComparison.OrdinalIgnoreCase);

            var view = CollectionViewSource.GetDefaultView(_choices.ItemsSource);
            if (view != null) view.Filter = o => o is ChartChoice choice && FoldedChoice.Shown(choice, c => Matches(((ChartChoice)c).Column));

            for (int i = 0; i < _grid.Columns.Count && i < _table.Columns.Count; i++)
            {
                var column = _table.Columns[i];
                bool kept = i == 0 || i == _table.LayerColumn || i == _table.HourColumn || Matches(column);
                _grid.Columns[i].Visibility = kept ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        // ------------------------------------------------------------------ the crop's clock

        private const string Calendar = "Date", DaysAfterSowing = "Days after sowing", ThermalTime = "Thermal time since sowing";

        private int Column(string code) => _table?.Columns.FindIndex(c => c.Code.Equals(code, StringComparison.OrdinalIgnoreCase)) ?? -1;

        /// <summary>
        /// Each date of the file, as the abscissa chosen: its days after sowing (DAP), or the thermal time since sowing
        /// (CDVD) — the last value of the date for an hourly file. Null when the abscissa is the date itself.
        /// </summary>
        private Dictionary<double, double> Clock()
        {
            var chosen = _abscissa.SelectedItem as string;
            int column = chosen == DaysAfterSowing ? Column("DAP") : chosen == ThermalTime ? Column("CDVD") : -1;
            if (column < 0 || _table == null || !_table.HasDates) return null;

            var clock = new Dictionary<double, double>();
            for (int r = 0; r < _table.Rows.Count; r++)
                if (OutputTable.Date(_table.Cell(r, 0)) is { } date && OutputTable.Number(_table.Cell(r, column)) is var value && !double.IsNaN(value))
                    clock[date.ToOADate()] = value;
            return clock;
        }

        /// <summary>Points from the calendar to the crop's clock — between two dates, an hour falls between their values.</summary>
        private static List<(double X, double Y)> OnClock(IEnumerable<(double X, double Y)> points, Dictionary<double, double> clock)
        {
            if (clock == null) return points.ToList();
            var moved = new List<(double X, double Y)>();
            foreach (var (x, y) in points)
            {
                double step = Math.Floor(x), part = x - step;
                if (!clock.TryGetValue(step, out var at)) continue;
                moved.Add((part > 0 && clock.TryGetValue(step + 1, out var next) ? at + part * (next - at) : at, y));
            }
            return moved;
        }

        /// <summary>The first date each stage is reached, from the file's Zadoks column, as the abscissa chosen.</summary>
        private List<(double X, string Label)> Stages(Dictionary<double, double> clock)
        {
            var marks = new List<(double X, string Label)>();
            int zadoks = Column("GSTZD");
            if (_stages.IsChecked != true || zadoks < 0 || !_table.HasDates) return marks;

            foreach (var (threshold, label) in new[] { (10.0, "Z10 emergence"), (30.0, "Z30"), (65.0, "Z65 anthesis"), (92.0, "Z92 maturity") })
                for (int r = 0; r < _table.Rows.Count; r++)
                {
                    if (!(OutputTable.Number(_table.Cell(r, zadoks)) >= threshold) || OutputTable.Date(_table.Cell(r, 0)) is not { } date) continue;
                    var x = date.ToOADate();
                    if (clock != null && !clock.TryGetValue(x, out x)) break;
                    marks.Add((x, label));
                    break;
                }
            return marks;
        }

        private void Plot()
        {
            if (_table == null) return;
            bool daily = _daily.IsChecked == true;
            var layer = _layer.SelectedItem as string;
            var clock = Clock();

            var plotted = _offered.Where(c => c.Plotted).ToList();
            var series = new List<ChartSeries>();
            var scatter = new List<ChartSeries>();
            var compared = _comparison?.IsObservation == true ? ChartStyle.Points : ChartStyle.Dashed;

            for (int i = 0; i < plotted.Count; i++)
            {
                var column = plotted[i].Column;
                series.Add(new ChartSeries(column.Label, column.Unit, OnClock(_table.Points(column.Index, layer, daily), clock)) { Colour = i });
                if (_comparison?.Match(column) == null) continue;

                series.Add(new ChartSeries(column.Label + " · compared", column.Unit, OnClock(_comparison.ComparedPoints(column, layer, daily), clock))
                    { Colour = i, Style = compared });

                var pairs = _comparison.Pairs(column, layer, daily);
                if (pairs.Count == 0) continue;
                scatter.Add(new ChartSeries(column.Label, column.Unit, pairs.Select(p => (p.Compared, p.Value)).ToList())
                    { Colour = i, Style = ChartStyle.Points });
            }

            // the 1:1 line, once per unit, over the range the points of that unit cover
            foreach (var unit in scatter.GroupBy(s => s.Unit).ToList())
            {
                var values = unit.SelectMany(s => s.Points).SelectMany(p => new[] { p.X, p.Y }).Where(v => !double.IsNaN(v)).ToList();
                if (values.Count == 0) continue;
                double low = values.Min(), high = values.Max();
                scatter.Add(new ChartSeries("1:1", unit.Key, new List<(double X, double Y)> { (low, low), (high, high) })
                    { Colour = 8, Style = ChartStyle.Dashed });
            }

            _chart.Empty = _table.HasDates
                ? "Tick variables on the left to draw them."
                : "This file is not dated: the ticked variables are drawn row after row.";
            _chart.Markers = Stages(clock);
            _chart.XLabel = clock == null ? "" : _abscissa.SelectedItem as string == ThermalTime ? "°Cd since sowing" : "days after sowing";
            _chart.Show(series, _table.HasDates && clock == null);
            _scatter.Show(scatter, false);
            if (series.Count > 0 && _tabs.SelectedIndex == 1) _tabs.SelectedIndex = 0;
        }
    }

    /// <summary>A file of the outputs read as text: the metadata, the plan of the step.</summary>
    public sealed class TextDocument : DockPanel
    {
        private readonly TextBox _text = new()
        {
            IsReadOnly = true, FontFamily = new FontFamily("Consolas"), FontSize = 12, BorderThickness = new Thickness(0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(18, 8, 18, 8),
        };

        public TextDocument(string path)
        {
            FilePath = path;
            var head = new TextBlock { Text = Path.GetFileName(path), FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(18, 12, 18, 6) };
            SetDock(head, Dock.Top);
            Children.Add(head);
            Children.Add(_text);
            Reload();
        }

        public string FilePath { get; }

        public void Reload()
        {
            try { _text.Text = File.ReadAllText(FilePath); }
            catch (Exception e) { _text.Text = "Unreadable: " + e.Message; }
        }
    }
}
