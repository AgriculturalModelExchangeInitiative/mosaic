using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

using Mosaic.Project;

namespace Mosaic.Ui
{
    /// <summary>
    /// The graphs of a project: boards of charts, kept in its experiment document.
    ///
    /// <para>A board lists its charts — daily or summary, an abscissa,
    /// the variables in ordinate, observations or not — and the treatments it is drawn for, overlaid or
    /// one chart each. What changes is where the values come from: the run's output folder on disk, as
    /// the Results space reads it, rather than pages the former application kept in memory after a run.</para>
    ///
    /// <para><b>Variables are found by what the pages call them</b> — the long name, the ICASA code — so a
    /// board written by the former application, which named them its own way (« Irrigation »), says which it cannot
    /// find rather than drawing nothing.</para>
    /// </summary>
    public static class GraphBoard
    {
        public static FormSpec Spec { get; } = new(
            FileContainer.GraphID, "Graphs",
            "",
            new GroupSpec("Board",
                new FieldSpec("Overlay", "Overlay the treatments", "", "unticked: one graph each"),
                new FieldSpec("OrderByRun", "Order by treatment")),
            new CustomSpec("Graphs and treatments", (item, host) => new GraphBoardView((GraphItem)item, host)))
        {
            NewName = "new board",
        };
    }

    /// <summary>
    /// A treatment the board can be drawn for, ticked or not. The file keeps an entry only for what was
    /// ticked once — looking at a board does not change it.
    /// </summary>
    public sealed class TreatmentChoice : INotifyPropertyChanged
    {
        private readonly GraphItem _board;
        private readonly Action _changed;

        public TreatmentChoice(string name, GraphItem board, Action changed)
        {
            Name = name;
            _board = board;
            _changed = changed;
        }

        public string Name { get; }

        private CheckedRunId Entry => _board.CheckedRunsId.FirstOrDefault(c => c.Name == Name);

        public bool IsChecked
        {
            get => Entry?.IsChecked == true;
            set
            {
                if (IsChecked == value) return;
                if (Entry is { } entry) entry.IsChecked = value;
                else _board.CheckedRunsId.Add(new CheckedRunId(Name, value));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
                _changed();
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
    }

    /// <summary>A variable of the pages, in or out of a chart's ordinate.</summary>
    public sealed class AxisChoice : FoldedChoice
    {
        private readonly List<string> _ordinate;
        private readonly Action _changed;

        public AxisChoice(string name, string detail, List<string> ordinate, Action changed, bool missing = false, TableColumn column = null)
        {
            Column = column;
            Name = name;
            Detail = detail;
            Missing = missing;
            _ordinate = ordinate;
            _changed = changed;
        }

        public string Name { get; }
        public string Detail { get; }
        public bool Missing { get; }

        /// <summary>The component table's column it stands for — what ties a list's elements to its head; null otherwise.</summary>
        public TableColumn Column { get; }

        public override bool Ticked => Selected;

        public bool Selected
        {
            get => _ordinate.Contains(Name);
            set
            {
                if (value == Selected) return;
                if (value) _ordinate.Add(Name);
                else _ordinate.RemoveAll(n => n == Name);
                Raise(nameof(Selected));
                _changed();
            }
        }
    }

    /// <summary>The board's editor and its drawing.</summary>
    public sealed class GraphBoardView : StackPanel
    {
        private static readonly Brush Faint = new SolidColorBrush(Color.FromRgb(0x6B, 0x6B, 0x76));
        private static readonly Brush Warning = new SolidColorBrush(Color.FromRgb(0xB9, 0x1C, 0x1C));
        private static readonly Brush Rule = new SolidColorBrush(Color.FromRgb(0xE3, 0xE3, 0xE8));
        private static string _lastFolder;

        private readonly GraphItem _board;
        private readonly ItemHost _host;
        private readonly ComboBox _folders = new() { MinWidth = 360, DisplayMemberPath = "Title" };
        private readonly ListBox _treatments = new() { MaxHeight = 180, BorderBrush = Rule };
        private readonly ListBox _charts = new() { MinHeight = 120, MaxHeight = 220, DisplayMemberPath = "Name", BorderBrush = Rule };
        private readonly StackPanel _editor = new() { Margin = new Thickness(14, 0, 0, 0) };
        private readonly StackPanel _plots = new();
        private readonly Dictionary<string, OutputTable> _tables = new(StringComparer.OrdinalIgnoreCase);

        public GraphBoardView(GraphItem board, ItemHost host)
        {
            _board = board;
            _host = host;

            // ------------------------------------------------------------ which run, which treatments
            var source = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            source.Children.Add(new TextBlock { Text = "Simulation outputs", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            source.Children.Add(_folders);
            Children.Add(source);

            _treatments.ItemTemplate = Template(
                "<CheckBox IsChecked='{Binding IsChecked}' Content='{Binding Name}' Margin='0,1'/>");
            Children.Add(new TextBlock { Text = "Treatments (none ticked: all)", Foreground = Faint, Margin = new Thickness(0, 4, 0, 2) });
            Children.Add(_treatments);

            // ------------------------------------------------------------ the charts of the board
            var charts = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            charts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            charts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var left = new DockPanel();
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            var add = new Button { Content = "Add", Padding = new Thickness(10, 1, 10, 1) };
            var remove = new Button { Content = "Delete", Padding = new Thickness(10, 1, 10, 1), Margin = new Thickness(6, 0, 0, 0) };
            add.Click += (_, _) => AddChart();
            remove.Click += (_, _) => RemoveChart();
            buttons.Children.Add(add);
            buttons.Children.Add(remove);
            DockPanel.SetDock(buttons, Dock.Bottom);
            left.Children.Add(buttons);
            left.Children.Add(_charts);
            charts.Children.Add(left);
            Grid.SetColumn(_editor, 1);
            charts.Children.Add(_editor);
            Children.Add(new TextBlock { Text = "Board graphs", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 0) });
            Children.Add(charts);

            var draw = new Button { Content = "Draw the board", Padding = new Thickness(16, 3, 16, 3), FontWeight = FontWeights.SemiBold };
            draw.Click += (_, _) => Draw();
            // the whole board as one image, for a report: each chart also has its own, on a right click
            var export = new Button { Content = "Export the board (PNG 300 dpi)…", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(8, 0, 0, 0),
                                      ToolTip = "All the graphs drawn, in one image. Right-click a graph: the image alone, SVG, CSV." };
            export.Click += (_, _) => ExportBoard();
            var drawing = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 8) };
            drawing.Children.Add(draw);
            drawing.Children.Add(export);
            Children.Add(drawing);
            Children.Add(_plots);

            _charts.ItemsSource = _board.ChartsOption;
            _charts.SelectionChanged += (_, _) => Edit(_charts.SelectedItem as ChartOption);
            _folders.SelectionChanged += (_, _) => FolderChosen();

            var folders = ResultsExplorer.RunFolders().Select(f => new RunFolder(f.Title, f.Folder)).ToList();
            _folders.ItemsSource = folders;
            _folders.SelectedItem = folders.FirstOrDefault(f => string.Equals(f.Folder, _lastFolder, StringComparison.OrdinalIgnoreCase)) ?? folders.FirstOrDefault();
            if (folders.Count == 0)
                Children.Insert(1, new TextBlock { Text = "No run has written outputs yet: launch one from Runs.", Foreground = Warning });

            _charts.SelectedIndex = _board.ChartsOption.Count > 0 ? 0 : -1;
            if (_board.ChartsOption.Count == 0) Edit(null);
        }

        public sealed record RunFolder(string Title, string Folder);

        private void ExportBoard()
        {
            if (_plots.Children.OfType<FrameworkElement>().All(e => e is TextBlock) || _plots.ActualHeight < 1)
            {
                MessageBox.Show(Window.GetWindow(this), "Draw the board first.", "Export", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "Image PNG|*.png", DefaultExt = ".png", FileName = _board.Name ?? "board" };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
            try { ChartExport.SavePng(_plots, dialog.FileName); }
            catch (Exception e)
            {
                MessageBox.Show(Window.GetWindow(this), e.Message, "Export", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private string Folder => (_folders.SelectedItem as RunFolder)?.Folder;

        private void Changed()
        {
            if (_board.ProjectDataFileParent != null) _board.ProjectDataFileParent.IsModified = true;
            _host.Changed();
        }

        // ------------------------------------------------------------------ the run's files

        private void FolderChosen()
        {
            _lastFolder = Folder;
            _tables.Clear();

            // the treatments are the run's daily files; the board keeps the ticks it had for those names
            _treatments.ItemsSource = Daily().Select(n => new TreatmentChoice(n, _board, Changed)).ToList();
            Edit(_charts.SelectedItem as ChartOption);
        }

        /// <summary>The run's treatments: those its tables have, by name.</summary>
        private List<string> Daily() => Folder == null ? new List<string>() : OutputTable.DailyTreatments(Folder);

        /// <summary>A treatment's step-by-step tables side by side (<see cref="OutputTable.ReadDaily"/>); null without them.</summary>
        private OutputTable DailyTable(string treatment)
        {
            if (Folder == null || string.IsNullOrEmpty(treatment)) return null;
            var key = "daily|" + treatment;
            if (!_tables.TryGetValue(key, out var table)) _tables[key] = table = OutputTable.ReadDaily(Folder, treatment);
            return table;
        }

        /// <summary>The run's summary, every treatment one row; null without one.</summary>
        private OutputTable SummaryTable()
        {
            if (Folder == null) return null;
            if (!_tables.TryGetValue("summary", out var table)) _tables["summary"] = table = OutputTable.ReadSummary(Folder);
            return table;
        }

        /// <summary>
        /// A treatment's table of every component variable, day by day (its day file, Steps/&lt;treatment&gt;.steps.txt, written beside
        /// the daily pages): its lists — a value per leaf, per layer — made a sum and one column per element.
        /// </summary>
        private OutputTable ComponentTable(string treatment)
        {
            if (Folder == null || string.IsNullOrEmpty(treatment)) return null;
            var path = Mosaic.Orchestration.StepTrace.PathOf(Folder, treatment);
            if (!File.Exists(path)) return null;
            var key = path + "|listes";
            if (!_tables.TryGetValue(key, out var table)) _tables[key] = table = OutputTable.Read(path).ExpandLists();
            return table;
        }

        private List<string> Treatments()
        {
            var ticked = _board.CheckedRunsId.Where(c => c.IsChecked).Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var all = Daily();
            var chosen = all.Where(ticked.Contains).ToList();
            return chosen.Count > 0 ? chosen : all;
        }

        /// <summary>A column by what the chart calls it: the long name, the code, the label — case aside.</summary>
        private static TableColumn Find(OutputTable table, string name) =>
            table?.Columns.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? table?.Columns.FirstOrDefault(c => string.Equals(c.Code, name, StringComparison.OrdinalIgnoreCase))
            ?? table?.Columns.FirstOrDefault(c => string.Equals(c.Label, name, StringComparison.OrdinalIgnoreCase));

        // ------------------------------------------------------------------ one chart, edited

        private void AddChart()
        {
            var name = "graph " + (_board.ChartsOption.Count + 1);
            while (_board.ChartsOption.Any(c => c.Name == name)) name += "'";
            var chart = new ChartOption(name);
            _board.ChartsOption.Add(chart);
            _charts.SelectedItem = chart;
            Changed();
        }

        private void RemoveChart()
        {
            if (_charts.SelectedItem is not ChartOption chart) return;
            _board.ChartsOption.Remove(chart);
            Changed();
        }

        private void Edit(ChartOption chart)
        {
            _editor.Children.Clear();
            if (chart == null)
            {
                _editor.Children.Add(new TextBlock { Text = "No graph: “Add” creates one.", Foreground = Faint });
                return;
            }

            bool daily = chart.OutputType != "Summary";
            var table = daily ? DailyTable(Daily().FirstOrDefault()) : SummaryTable();
            // day by day, the components' variables too: those the daily tables do not already have
            var components = daily ? ComponentTable(Daily().FirstOrDefault() ?? "") : null;
            var pageLabels = table?.Columns.Select(c => c.Label).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? new HashSet<string>();
            var componentColumns = components?.Columns.Where(c => c.IsNumeric && c.Index > 0 && !pageLabels.Contains(c.Label)).OrderBy(c => c.Place).ThenBy(c => c.Index).ToList()
                                ?? new List<TableColumn>();

            var name = new TextBox { MinWidth = 260, HorizontalAlignment = HorizontalAlignment.Left, FontWeight = FontWeights.SemiBold };
            name.SetBinding(TextBox.TextProperty, new Binding(nameof(ChartOption.Name)) { Source = chart, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus });
            name.LostFocus += (_, _) => { _charts.Items.Refresh(); Changed(); };
            _editor.Children.Add(name);

            var kind = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            var perDay = new RadioButton { Content = "Step by step", IsChecked = daily, Margin = new Thickness(0, 0, 14, 0) };
            var summary = new RadioButton { Content = "Summary, one point per treatment", IsChecked = !daily };
            perDay.Checked += (_, _) => { chart.OutputType = "Daily"; Changed(); Edit(chart); };
            summary.Checked += (_, _) => { chart.OutputType = "Summary"; Changed(); Edit(chart); };
            kind.Children.Add(perDay);
            kind.Children.Add(summary);
            _editor.Children.Add(kind);

            if (table == null)
            {
                _editor.Children.Add(new TextBlock
                {
                    Text = daily ? "The run has no step-by-step table: the variables can be chosen once it has one."
                                 : "The run has no summary table: the variables can be chosen once it has one.",
                    Foreground = Warning, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
                });
                return;
            }

            // the abscissa
            var abscissas = (daily ? new[] { "Date" } : Array.Empty<string>())
                .Concat(table.Columns.Where(c => c.IsNumeric || (!daily && (c.IsDate || c.Unit == "yyyy-mm-dd"))).Select(c => c.Label))
                .Concat(componentColumns.Select(c => c.Label)).Distinct().ToList();
            var x = new ComboBox { IsEditable = true, ItemsSource = abscissas, MinWidth = 260, HorizontalAlignment = HorizontalAlignment.Left };
            x.SetBinding(ComboBox.TextProperty, new Binding(daily ? nameof(ChartOption.XDailyVariable) : nameof(ChartOption.XSummaryVariable))
                { Source = chart, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus });
            x.LostFocus += (_, _) => Changed();
            _editor.Children.Add(new TextBlock { Text = "X axis", Foreground = Faint, Margin = new Thickness(0, 8, 0, 2) });
            _editor.Children.Add(x);

            // the ordinate: a variable ticked is in it; one the pages do not have is said, to be unticked
            var ordinate = daily ? chart.YDailyVariable : chart.YSummaryVariable;
            var choices = ordinate.Where(n => Find(table, n) == null && Find(components, n) == null)
                .Select(n => new AxisChoice(n, "not found in the outputs", ordinate, Changed, missing: true))
                .Concat(table.Columns.Where(c => c.IsNumeric && c.Index != table.LayerColumn)
                    .GroupBy(c => c.Label).Select(g => g.First())
                    .Select(c => new AxisChoice(c.Label, c.Detail, ordinate, Changed)))
                .Concat(componentColumns.GroupBy(c => c.Label).Select(g => g.First())
                    .Select(c => new AxisChoice(c.Label, c.Detail.Length > 0 ? "components · " + c.Detail : "components", ordinate, Changed, column: c)))
                .ToList();

            var search = new TextBox { Width = 220, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(3, 1, 3, 1) };
            var list = new ListBox { ItemsSource = choices, MaxHeight = 240, BorderBrush = Rule };
            list.ItemTemplate = Template(
                "<StackPanel Orientation='Horizontal' Margin='{Binding Indent}'>"
                + "<ToggleButton IsChecked='{Binding Expanded}' Visibility='{Binding ArrowShown}' Content='{Binding Arrow}' Width='16' Padding='0'"
                + " Background='Transparent' BorderThickness='0' Margin='0,0,2,0' ToolTip='Expand: one element per line'/>"
                + "<CheckBox IsChecked='{Binding Selected}' Margin='0,1'><StackPanel Orientation='Horizontal'>"
                + "<TextBlock Text='{Binding Name}'/><TextBlock Text='{Binding Detail}' Foreground='#77777F' Margin='8,0,0,0'/>"
                + "</StackPanel></CheckBox></StackPanel>");
            void Narrow()
            {
                var words = search.Text.Trim();
                CollectionViewSource.GetDefaultView(list.ItemsSource).Filter = o => o is AxisChoice choice && FoldedChoice.Shown(choice, f =>
                    f is AxisChoice c && (words.Length == 0 || c.Name.Contains(words, StringComparison.OrdinalIgnoreCase)
                                                            || c.Detail.Contains(words, StringComparison.OrdinalIgnoreCase)));
            }
            FoldedChoice.Link(choices, c => c.Column, Narrow);
            Narrow();
            search.TextChanged += (_, _) => Narrow();
            _editor.Children.Add(new TextBlock { Text = "Y axis — search, tick", Foreground = Faint, Margin = new Thickness(0, 8, 0, 2) });
            _editor.Children.Add(search);
            _editor.Children.Add(list);

            // legend and observations
            var legend = new CheckBox { Content = "Legend", Margin = new Thickness(0, 8, 0, 0) };
            legend.SetBinding(CheckBox.IsCheckedProperty, new Binding(nameof(ChartOption.DisplayLegend)) { Source = chart });
            legend.Click += (_, _) => Changed();
            _editor.Children.Add(legend);

            var observed = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            var showObserved = new CheckBox { Content = "Observations from", VerticalAlignment = VerticalAlignment.Center };
            showObserved.SetBinding(CheckBox.IsCheckedProperty, new Binding(nameof(ChartOption.DisplayObs)) { Source = chart });
            showObserved.Click += (_, _) => Changed();
            var observations = new ComboBox
            {
                IsEditable = true, MinWidth = 200, Margin = new Thickness(6, 0, 0, 0),
                ItemsSource = ProjectFile.This?.FileContainer?.ObservationFile?.Items.Select(o => o.Name).ToList() ?? new List<string>(),
            };
            observations.SetBinding(ComboBox.TextProperty, new Binding(nameof(ChartOption.ObsItem)) { Source = chart, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus });
            observations.LostFocus += (_, _) => Changed();
            observed.Children.Add(showObserved);
            observed.Children.Add(observations);
            _editor.Children.Add(observed);
        }

        // ------------------------------------------------------------------ the drawing

        private void Draw()
        {
            _plots.Children.Clear();
            _tables.Clear();
            if (Folder == null)
            {
                _plots.Children.Add(new TextBlock { Text = "Choose the run whose outputs are drawn.", Foreground = Warning });
                return;
            }

            var treatments = Treatments();
            var pieces = new List<(int Chart, int Treatment, FrameworkElement Element)>();

            for (int c = 0; c < _board.ChartsOption.Count; c++)
            {
                var chart = _board.ChartsOption[c];
                if (chart.OutputType == "Summary")
                {
                    var summary = SummarySeries(chart, treatments, out var missing, out var stats);
                    pieces.Add((c, -1, Plot(chart.Name, summary, missing, chart.DisplayLegend, IsDate(chart), stats)));
                    continue;
                }

                if (_board.Overlay)
                {
                    var series = new List<ChartSeries>();
                    var missing = new HashSet<string>();
                    for (int t = 0; t < treatments.Count; t++)
                        series.AddRange(DailySeries(chart, treatments[t], t, treatments.Count > 1, missing));
                    pieces.Add((c, -1, Plot(chart.Name, series, missing, chart.DisplayLegend, chart.XDailyVariable is "Date" or "")));
                }
                else
                {
                    for (int t = 0; t < treatments.Count; t++)
                    {
                        var missing = new HashSet<string>();
                        var series = DailySeries(chart, treatments[t], 0, false, missing);
                        pieces.Add((c, t, Plot($"{chart.Name} — {treatments[t]}", series, missing, chart.DisplayLegend, chart.XDailyVariable is "Date" or "")));
                    }
                }
            }

            var ordered = _board.OrderByRun && !_board.Overlay
                ? pieces.OrderBy(p => p.Treatment).ThenBy(p => p.Chart)
                : pieces.OrderBy(p => p.Chart).ThenBy(p => p.Treatment);
            foreach (var piece in ordered) _plots.Children.Add(piece.Element);

            if (pieces.Count == 0)
                _plots.Children.Add(new TextBlock { Text = "The board has no graph: “Add” creates one.", Foreground = Faint });
        }

        /// <summary>One treatment's curves for a daily chart, and the observations over them.</summary>
        private List<ChartSeries> DailySeries(ChartOption chart, string treatment, int colourBase, bool named, HashSet<string> missing)
        {
            var series = new List<ChartSeries>();
            var table = DailyTable(treatment);
            if (table == null) return series;

            // a variable of the daily page, else of the treatment's component table
            var components = ComponentTable(treatment);
            (OutputTable Table, TableColumn Column) Lookup(string name) =>
                Find(table, name) is { } own ? (table, own) : Find(components, name) is { } component ? (components, component) : (null, null);

            var (abscissaTable, abscissa) = chart.XDailyVariable is "Date" or "" ? (null, null) : Lookup(chart.XDailyVariable);
            if (chart.XDailyVariable is not ("Date" or "") && abscissa == null) missing.Add(chart.XDailyVariable);

            var observations = chart.DisplayObs ? Observed(chart.ObsItem, "CanopyObservationFile") : null;
            var comparison = observations == null ? null : new TableComparison(table, observations);

            for (int i = 0; i < chart.YDailyVariable.Count; i++)
            {
                var (yTable, y) = Lookup(chart.YDailyVariable[i]);
                if (y == null)
                {
                    missing.Add(chart.YDailyVariable[i]);
                    continue;
                }

                var label = named ? $"{treatment} · {y.Label}" : y.Label;
                int colour = colourBase * chart.YDailyVariable.Count + i;
                var points = abscissa == null ? yTable.Points(y.Index, null, daily: true) : Pairs(abscissaTable, abscissa.Index, yTable, y.Index);
                series.Add(new ChartSeries(label, y.Unit, points) { Colour = colour });

                if (ReferenceEquals(yTable, table) && comparison?.Match(y) != null && abscissa == null)
                    series.Add(new ChartSeries(label + " · observed", y.Unit, comparison.ComparedPoints(y, null, daily: true))
                        { Colour = colour, Style = ChartStyle.Points });
            }

            return series;
        }

        /// <summary>A summary chart: one point per treatment, the observed beside it when asked.</summary>
        private List<ChartSeries> SummarySeries(ChartOption chart, List<string> treatments, out HashSet<string> missing, out List<string> stats)
        {
            missing = new HashSet<string>();
            stats = new List<string>();
            var series = new List<ChartSeries>();
            var table = SummaryTable();
            if (table == null)
            {
                missing.Add("the run's summary table");
                return series;
            }

            var abscissa = Find(table, chart.XSummaryVariable);
            if (abscissa == null)
            {
                missing.Add(string.IsNullOrEmpty(chart.XSummaryVariable) ? "the x axis" : chart.XSummaryVariable);
                return series;
            }

            var rows = Enumerable.Range(0, table.Rows.Count)
                .Where(r => treatments.Any(t => string.Equals(t, table.Cell(r, 0).Trim(), StringComparison.OrdinalIgnoreCase)))
                .ToList();
            if (rows.Count == 0) rows = Enumerable.Range(0, table.Rows.Count).ToList();

            var observations = chart.DisplayObs ? Observed(chart.ObsItem, "SummaryObservationFile") : null;
            var comparison = observations == null ? null : new TableComparison(table, observations);

            for (int i = 0; i < chart.YSummaryVariable.Count; i++)
            {
                var y = Find(table, chart.YSummaryVariable[i]);
                if (y == null)
                {
                    missing.Add(chart.YSummaryVariable[i]);
                    continue;
                }

                // the simulated as a line, in the order of the abscissa; the observed as points (as on the daily charts)
                series.Add(new ChartSeries(y.Label, y.Unit, rows.Select(r => (Value(table, r, abscissa.Index), OutputTable.Number(table.Cell(r, y.Index))))
                                                               .OrderBy(p => p.Item1).ToList())
                    { Colour = i, Style = ChartStyle.Line });

                // the observed value of a treatment, at the simulated abscissa of the same treatment
                var match = comparison?.Match(y);
                if (match == null) continue;
                var observedRows = Enumerable.Range(0, observations.Rows.Count)
                    .GroupBy(r => observations.Cell(r, 0).Trim(), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => OutputTable.Number(observations.Cell(g.First(), match.Index)), StringComparer.OrdinalIgnoreCase);
                var observedPoints = rows
                    .Where(r => observedRows.ContainsKey(table.Cell(r, 0).Trim()))
                    .Select(r => (Value(table, r, abscissa.Index), observedRows[table.Cell(r, 0).Trim()]))
                    .ToList();
                series.Add(new ChartSeries(y.Label + " · observed", y.Unit, observedPoints) { Colour = i, Style = ChartStyle.Points });

                // how far, said under the chart: simulated against observed, over the treatments both have
                var s = comparison.Stats(y, null, true);
                if (s.N > 0)
                    stats.Add($"{y.Label}: n = {s.N} · RMSE {s.RmseText}{(s.Unit.Length > 0 ? " " + s.Unit : "")} · bias {s.BiasText}"
                              + (s.R2Text.Length > 0 ? $" · R² {s.R2Text}" : "") + (s.EfficiencyText.Length > 0 ? $" · efficiency {s.EfficiencyText}" : ""));
            }

            return series;
        }

        private bool IsDate(ChartOption chart) =>
            Find(SummaryTable(), chart.XSummaryVariable) is { } x && (x.IsDate || x.Unit == "yyyy-mm-dd");

        /// <summary>A cell as an abscissa: a date as a date, anything else as a number.</summary>
        private static double Value(OutputTable table, int row, int column) =>
            OutputTable.Date(table.Cell(row, column)) is { } date ? date.ToOADate() : OutputTable.Number(table.Cell(row, column));

        /// <summary>A variable against another, one point a day — the hours of a day averaged.</summary>
        private static List<(double X, double Y)> Pairs(OutputTable table, int x, int y)
        {
            var xs = table.Points(x, null, daily: true);
            var ys = table.Points(y, null, daily: true);
            return xs.Zip(ys, (a, b) => (a.Y, b.Y)).Where(p => !double.IsNaN(p.Item1)).OrderBy(p => p.Item1).ToList();
        }

        /// <summary>A variable against another from another table: paired by date, one point a day.</summary>
        private static List<(double X, double Y)> Pairs(OutputTable xTable, int x, OutputTable yTable, int y)
        {
            if (ReferenceEquals(xTable, yTable)) return Pairs(xTable, x, y);
            var ys = yTable.Points(y, null, daily: true).GroupBy(p => p.X).ToDictionary(g => g.Key, g => g.First().Y);
            return xTable.Points(x, null, daily: true).Where(p => ys.ContainsKey(p.X)).Select(p => (p.Y, ys[p.X]))
                .Where(p => !double.IsNaN(p.Item1)).OrderBy(p => p.Item1).ToList();
        }

        private OutputTable Observed(string name, string property)
        {
            var item = ProjectFile.This?.FileContainer?.ObservationFile?.Items.FirstOrDefault(o => o.Name == name);
            var path = Optimizer.ObservationPath(item, property);
            try { return path != null && File.Exists(path) ? OutputTable.Read(path) : null; }
            catch (Exception) { return null; }
        }

        private static FrameworkElement Plot(string title, List<ChartSeries> series, HashSet<string> missing, bool legend, bool dates,
                                             List<string> stats = null)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 6, 0, 10) };
            panel.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold });
            if (missing.Count > 0)
                panel.Children.Add(new TextBlock { Text = "Not found in the outputs: " + string.Join(", ", missing), Foreground = Warning, TextWrapping = TextWrapping.Wrap });

            var shown = legend ? series : series.Select(s => s with { Label = "" }).ToList();
            var chart = new LineChart { Height = 200 + 120 * Math.Max(0, shown.Select(s => s.Unit).Distinct().Count() - 1) };
            chart.Show(shown, dates);
            panel.Children.Add(new Border { BorderBrush = Rule, BorderThickness = new Thickness(1), Child = chart });
            if (stats is { Count: > 0 })
                panel.Children.Add(new TextBlock { Text = "Simulated vs observed — " + string.Join("   ", stats), Foreground = Faint, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
            return panel;
        }

        private static DataTemplate Template(string content) =>
            (DataTemplate)System.Windows.Markup.XamlReader.Parse(
                "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" + content + "</DataTemplate>");
    }
}
