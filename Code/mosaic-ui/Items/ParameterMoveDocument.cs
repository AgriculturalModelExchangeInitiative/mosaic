using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

using Mosaic.Project;
using Mosaic.Registry;

namespace Mosaic.Ui
{
    /// <summary>A parameter on its way between the species and the varieties, and what it will be worth there.</summary>
    public sealed record ParameterMove(string Key, bool ToVariety, double Value, string Note)
    {
        public string Direction => ToVariety ? "species → variety" : "variety → species";
        public string ValueText => Value.ToString("R", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Moving parameters between the parameter sets (the species') and the varieties.
    ///
    /// <para><b>The same rule, said before it is applied.</b> A parameter leaves every item of its side
    /// and arrives in every item of the other with one value: the one its items shared, or their mean
    /// when they did not agree — which is a loss, and each move says so. An item that already holds the
    /// parameter keeps its own value.</para>
    /// </summary>
    public sealed class ParameterMoveDocument : DockPanel
    {
        private static readonly Brush Faint = new SolidColorBrush(Color.FromRgb(0x6B, 0x6B, 0x76));
        private static readonly Brush Rule = new SolidColorBrush(Color.FromRgb(0xE3, 0xE3, 0xE8));

        private readonly Action _changed;
        private readonly TextBox _search = new() { Width = 220, Padding = new Thickness(3, 1, 3, 1), Margin = new Thickness(6, 0, 0, 0) };
        private readonly ListBox _species = ParameterList();
        private readonly ListBox _varieties = ParameterList();
        private readonly TextBlock _speciesTitle = Title(), _varietiesTitle = Title();
        private readonly ObservableCollection<ParameterMove> _moves = new();
        private readonly DataGrid _plan = new();
        private readonly TextBlock _state = new() { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };

        public ParameterMoveDocument(Action changed)
        {
            _changed = changed;

            var head = new StackPanel { Margin = new Thickness(18, 12, 18, 8) };
            head.Children.Add(new TextBlock { Text = "Parameters: species ↔ variety", FontSize = 18, FontWeight = FontWeights.SemiBold });
            var options = new WrapPanel();
            options.Children.Add(new TextBlock { Text = "Search", Foreground = Faint, VerticalAlignment = VerticalAlignment.Center, });
            options.Children.Add(_search);
            head.Children.Add(options);
            SetDock(head, Dock.Top);
            Children.Add(head);

            // ------------------------------------------------------------ the plan, below
            _plan.ItemsSource = _moves;
            _plan.IsReadOnly = true;
            _plan.AutoGenerateColumns = false;
            _plan.HeadersVisibility = DataGridHeadersVisibility.Column;
            _plan.GridLinesVisibility = DataGridGridLinesVisibility.Horizontal;
            _plan.HorizontalGridLinesBrush = Rule;
            _plan.MaxHeight = 220;
            foreach (var (header, path) in new[] { ("Parameter", nameof(ParameterMove.Key)), ("Direction", nameof(ParameterMove.Direction)), ("Value carried", nameof(ParameterMove.ValueText)) })
                _plan.Columns.Add(new DataGridTextColumn { Header = header, Binding = new Binding(path) });
            _plan.Columns.Add(new DataGridTextColumn { Header = "Note", Binding = new Binding(nameof(ParameterMove.Note)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });

            var bottom = new StackPanel { Margin = new Thickness(18, 8, 18, 12) };
            bottom.Children.Add(new TextBlock { Text = "Planned moves", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            bottom.Children.Add(_plan);
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            var apply = new Button { Content = "Apply", Padding = new Thickness(16, 3, 16, 3), FontWeight = FontWeights.SemiBold };
            var forget = new Button { Content = "Forget the moves", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(8, 0, 0, 0) };
            apply.Click += (_, _) => Apply();
            forget.Click += (_, _) => { _moves.Clear(); Refresh(); };
            bar.Children.Add(apply);
            bar.Children.Add(forget);
            bar.Children.Add(_state);
            bottom.Children.Add(bar);
            SetDock(bottom, Dock.Bottom);
            Children.Add(bottom);

            // ------------------------------------------------------------ the two files, side by side
            var lists = new Grid { Margin = new Thickness(18, 0, 18, 0) };
            lists.ColumnDefinitions.Add(new ColumnDefinition());
            lists.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            lists.ColumnDefinitions.Add(new ColumnDefinition());
            lists.Children.Add(Column(_speciesTitle, _species, 0));
            lists.Children.Add(Column(_varietiesTitle, _varieties, 2));

            var arrows = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
            var right = new Button { Content = "to the variety →", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 0, 8) };
            var left = new Button { Content = "← to the species", Padding = new Thickness(10, 3, 10, 3) };
            right.Click += (_, _) => Plan(_species, toVariety: true);
            left.Click += (_, _) => Plan(_varieties, toVariety: false);
            arrows.Children.Add(right);
            arrows.Children.Add(left);
            Grid.SetColumn(arrows, 1);
            lists.Children.Add(arrows);
            Children.Add(lists);

            _search.TextChanged += (_, _) => Filter();
            Refresh();
        }

        /// <summary>The project was read again, or its parameter files changed.</summary>
        public void Refresh()
        {
            var (species, varieties) = Files();
            var speciesKeys = Keys(species);
            var varietyKeys = Keys(varieties);

            _species.ItemsSource = speciesKeys;
            _varieties.ItemsSource = varietyKeys;
            _speciesTitle.Text = species == null ? "Species — no project" : $"Species — {Count(species)} item(s), {speciesKeys.Count} parameters";
            _varietiesTitle.Text = varieties == null ? "Variety — no project" : $"Variety — {Count(varieties)} item(s), {varietyKeys.Count} parameters";
            Filter();
        }

        private static (ProjectDataFile<CropParameterItem> Species, ProjectDataFile<CropParameterItem> Varieties) Files() =>
            (ParameterBook.File(FileContainer.NonVarietyID), ParameterBook.File(FileContainer.VarietyID));

        /// <summary>Every parameter some item of the file holds — not only the first item's.</summary>
        private static List<string> Keys(ProjectDataFile<CropParameterItem> file) =>
            file == null
                ? new List<string>()
                : file.Items.SelectMany(i => i.ParamValue.Keys).Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();

        private static int Count(ProjectDataFile<CropParameterItem> file) => file?.Items.Count ?? 0;

        private void Filter()
        {
            var words = _search.Text.Trim();
            foreach (var list in new[] { _species, _varieties })
                if (list.ItemsSource != null)
                    CollectionViewSource.GetDefaultView(list.ItemsSource).Filter = o =>
                        words.Length == 0 || ((string)o).Contains(words, StringComparison.OrdinalIgnoreCase);
        }

        // ------------------------------------------------------------------ planning, then applying

        private void Plan(ListBox from, bool toVariety)
        {
            var (species, varieties) = Files();
            var source = toVariety ? species : varieties;
            var target = toVariety ? varieties : species;
            if (source == null || target == null)
            {
                Show("No project is open.", true);
                return;
            }

            if (target.Items.Count == 0)
            {
                Show($"The {(toVariety ? "variety" : "species")} file has no item: nothing to receive the parameter.", true);
                return;
            }

            foreach (var key in from.SelectedItems.Cast<string>().ToList())
            {
                if (_moves.Any(m => m.Key == key)) continue;

                var values = source.Items.Where(i => i.ParamValue.ContainsKey(key)).Select(i => (Item: i.Name, Value: i.ParamValue[key])).ToList();
                if (values.Count == 0) continue;

                var distinct = values.Select(v => v.Value).Distinct().ToList();
                double value = distinct.Count == 1 ? distinct[0] : values.Average(v => v.Value);
                var keeping = target.Items.Where(i => i.ParamValue.ContainsKey(key)).Select(i => i.Name).ToList();

                var notes = new List<string>();
                if (distinct.Count > 1)
                    notes.Add("mean of different values: " + string.Join(", ", values.Select(v => $"{v.Item} {v.Value.ToString(CultureInfo.InvariantCulture)}")));
                if (values.Count < source.Items.Count)
                    notes.Add($"absent from {source.Items.Count - values.Count} source item(s)");
                if (keeping.Count > 0)
                    notes.Add("already there, keep their value: " + string.Join(", ", keeping));

                _moves.Add(new ParameterMove(key, toVariety, value, notes.Count == 0 ? "same value everywhere" : string.Join(" · ", notes)));
            }

            Show(_moves.Count == 0 ? "Choose parameters in a list." : $"{_moves.Count} move(s) planned: “Apply” makes them.", false);
        }

        private void Apply()
        {
            var (species, varieties) = Files();
            if (_moves.Count == 0 || species == null || varieties == null) return;

            foreach (var move in _moves)
            {
                var source = move.ToVariety ? species : varieties;
                var target = move.ToVariety ? varieties : species;

                foreach (var item in source.Items) item.ParamValue.Remove(move.Key);
                foreach (var item in target.Items)
                    if (!item.ParamValue.ContainsKey(move.Key)) item.ParamValue[move.Key] = move.Value;
            }

            species.IsModified = true;
            varieties.IsModified = true;
            var count = _moves.Count;
            _moves.Clear();
            Refresh();
            Show($"{count} parameter(s) moved. “Save” writes both files.", false);
            _changed();
        }

        // ------------------------------------------------------------------ small pieces

        private void Show(string text, bool problem)
        {
            _state.Text = text;
            _state.Foreground = problem ? new SolidColorBrush(Color.FromRgb(0xB9, 0x1C, 0x1C)) : Brushes.Black;
        }

        private static ListBox ParameterList()
        {
            var list = new ListBox { SelectionMode = SelectionMode.Extended, FontFamily = new FontFamily("Consolas"), MinHeight = 200, BorderBrush = Rule };
            VirtualizingPanel.SetIsVirtualizing(list, true);
            return list;
        }

        private static TextBlock Title() => new() { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };

        private static FrameworkElement Column(TextBlock title, ListBox list, int column)
        {
            var panel = new DockPanel();
            SetDock(title, Dock.Top);
            panel.Children.Add(title);
            panel.Children.Add(list);
            Grid.SetColumn(panel, column);
            return panel;
        }
    }
}
