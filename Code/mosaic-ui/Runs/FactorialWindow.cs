using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Mosaic.Ui
{
    /// <summary>
    /// A factorial plan: for each factor — management, variety, site, soil… — the levels chosen, and every combination
    /// of them a treatment. A factor left with no level is not varied: its treatments take the run's own value.
    /// </summary>
    public sealed class FactorialWindow : Window
    {
        /// <summary>A factor of the plan: the treatment's property it sets, its name, the levels it can take.</summary>
        public sealed record Factor(string Property, string Label, IReadOnlyList<string> Levels);

        private static readonly Brush Faint = new SolidColorBrush(Color.FromRgb(0x6B, 0x6B, 0x76));
        private readonly List<(Factor Factor, ListBox List)> _factors = new();
        private readonly TextBlock _count = new() { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0) };
        private readonly RadioButton _replace = new() { Content = "Replace the run's treatments", IsChecked = true };
        private readonly RadioButton _append = new() { Content = "Add them to those already there", Margin = new Thickness(14, 0, 0, 0) };
        private readonly Button _ok = new() { Content = "Create the treatments", Padding = new Thickness(14, 3, 14, 3), IsDefault = true };
        private readonly Func<IReadOnlyDictionary<string, string>, bool> _keep;
        private List<Dictionary<string, string>> _plan = new();

        private FactorialWindow(string runName, IReadOnlyList<Factor> factors, int existing, Func<IReadOnlyDictionary<string, string>, bool> keep)
        {
            _keep = keep;
            Title = $"Factorial plan of “{runName}”";
            Width = 1100;
            Height = 620;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            var root = new DockPanel { Margin = new Thickness(16) };
            var head = new TextBlock
            {
                Text = "Tick the levels of each factor: each combination becomes a treatment. A factor with no level ticked "
                       + "is not varied — the treatments take the run's value.",
                TextWrapping = TextWrapping.Wrap, Foreground = Faint, Margin = new Thickness(0, 0, 0, 10),
            };
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);

            var bottom = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            var mode = new StackPanel { Orientation = Orientation.Horizontal };
            mode.Children.Add(_replace);
            mode.Children.Add(_append);
            _replace.Content = existing == 0 ? "Replace the run's treatments" : $"Replace the run's {existing} treatments";
            bottom.Children.Add(mode);
            bottom.Children.Add(_count);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            var cancel = new Button { Content = "Cancel", Padding = new Thickness(14, 3, 14, 3), Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
            _ok.Click += (_, _) => DialogResult = true;
            buttons.Children.Add(_ok);
            buttons.Children.Add(cancel);
            bottom.Children.Add(buttons);
            DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(bottom);

            var columns = new UniformGrid { Rows = 1 };
            foreach (var factor in factors)
            {
                var search = new TextBox { Padding = new Thickness(3, 1, 3, 1), Margin = new Thickness(0, 0, 0, 4), ToolTip = "Filter the levels" };
                var list = new ListBox { SelectionMode = SelectionMode.Multiple, ItemsSource = factor.Levels, ItemTemplate = Ticked };
                search.TextChanged += (_, _) =>
                    System.Windows.Data.CollectionViewSource.GetDefaultView(list.ItemsSource).Filter =
                        o => search.Text.Length == 0 || ((string)o).Contains(search.Text, StringComparison.OrdinalIgnoreCase);
                var title = new TextBlock { Text = factor.Label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
                list.SelectionChanged += (_, _) =>
                {
                    title.Text = list.SelectedItems.Count == 0 ? factor.Label : $"{factor.Label}  ({list.SelectedItems.Count}/{factor.Levels.Count})";
                    Count();
                };
                var column = new DockPanel { Margin = new Thickness(0, 0, 8, 0) };
                DockPanel.SetDock(title, Dock.Top);
                DockPanel.SetDock(search, Dock.Top);
                column.Children.Add(title);
                column.Children.Add(search);
                column.Children.Add(list);
                columns.Children.Add(column);
                _factors.Add((factor, list));
            }
            root.Children.Add(columns);
            Content = root;
            Count();
        }

        /// <summary>A level with its box, ticked when the level is chosen.</summary>
        private static readonly DataTemplate Ticked = (DataTemplate)System.Windows.Markup.XamlReader.Parse(
            "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>"
            + "<CheckBox Focusable='False' IsHitTestVisible='False' "
            + "IsChecked='{Binding IsSelected, RelativeSource={RelativeSource AncestorType=ListBoxItem}}'>"
            + "<TextBlock Text='{Binding}'/></CheckBox></DataTemplate>");   // a TextBlock: « _ » shown, not an access key

        /// <summary>The combinations of the levels ticked, factor after factor.</summary>
        private void Count()
        {
            var varied = _factors.Where(f => f.List.SelectedItems.Count > 0).ToList();
            _plan = new List<Dictionary<string, string>> { new() };
            foreach (var (factor, list) in varied)
                _plan = _plan.SelectMany(combination => list.SelectedItems.Cast<string>()
                    .Select(level => new Dictionary<string, string>(combination) { [factor.Property] = level })).ToList();

            int all = varied.Count == 0 ? 0 : _plan.Count;
            _plan = varied.Count == 0 ? new() : _plan.Where(c => _keep(c)).ToList();
            int n = _plan.Count;
            _count.Text = all == 0 ? "No level ticked."
                : $"{string.Join(" × ", varied.Select(f => f.List.SelectedItems.Count))} = {all} combination(s)"
                  + (n < all ? $", {all - n} of them left out (variety or parameters of another species than the management's)" : "")
                  + $" → {n} treatment(s)"
                  + (n > 500 ? " — many: check before running" : "");
            _ok.IsEnabled = n > 0;
        }

        /// <summary>The treatments to create, each a set of factor → level; and whether they replace the run's; null when cancelled.</summary>
        public static (List<Dictionary<string, string>> Plan, bool Replace)? Ask(Window owner, string runName, IReadOnlyList<Factor> factors,
                                                                                int existing, Func<IReadOnlyDictionary<string, string>, bool> keep)
        {
            var window = new FactorialWindow(runName, factors, existing, keep) { Owner = owner };
            return window.ShowDialog() == true ? (window._plan, window._replace.IsChecked == true) : null;
        }
    }
}
