using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

using Mosaic.Orchestration;
using Mosaic.Registry;

namespace Mosaic.Ui
{
    /// <summary>A component of the category, at its place in the step and its rank.</summary>
    public sealed record CategoryComponentRow(int Place, int Rank, string Name, string PackageComponent);

    /// <summary>A parameter of one of the category's components.</summary>
    public sealed record CategoryParameterRow(string Component, string Parameter, string Source, string Reference);

    /// <summary>
    /// A category of the plan: its name, colour and description, the components filed in it, their parameters. A category files
    /// components and nothing else: it holds no variable and publishes none.
    /// </summary>
    public sealed class CategoryDocument : DockPanel
    {
        private static readonly Brush Faint = new SolidColorBrush(Color.FromRgb(0x6B, 0x6B, 0x76));
        private static readonly Brush Rule = new SolidColorBrush(Color.FromRgb(0xE3, 0xE3, 0xE8));

        private readonly TextBox _search = new() { Padding = new Thickness(4, 3, 4, 3) };
        private readonly ModelTree _tree = new();
        private readonly CheckBox _registry = new()
        {
            Content = "All packages", Margin = new Thickness(0, 0, 0, 6),
            ToolTip = "Also the components the project does not run (in grey)",
        };
        private readonly StackPanel _content = new() { Margin = new Thickness(18, 12, 18, 18) };

        private ComponentBench _bench;
        private Action<string> _pick;
        private bool _stale = true;
        private string _category;

        /// <summary>The plan as a tree, its search and its tools: the step's list shows it, beside the schema.</summary>
        public FrameworkElement Navigator { get; }

        /// <summary>A node of the tree chosen: a category shows its page, a component its sheet.</summary>
        public event Action<ModelNode> NodeChosen;

        /// <summary>“Add a component here…” on a case of the tree: its category, and its tertiary ("" for a category).</summary>
        public event Action<string, string> AddHere;

        public CategoryDocument()
        {
            var left = new DockPanel();
            var search = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            search.Children.Add(_search);
            var placeholder = new TextBlock
            {
                Text = "Search", Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF)), IsHitTestVisible = false,
            };
            search.Children.Add(placeholder);
            SetDock(search, Dock.Top);
            left.Children.Add(search);

            // its tools — new, move, delete — are the row under the list, in the window
            SetDock(_registry, Dock.Top);
            left.Children.Add(_registry);
            _registry.Click += (_, _) => FilterList();
            left.Children.Add(_tree);
            Navigator = left;

            // no horizontal scrolling of the page: the tables share its width
            Children.Add(new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = _content,
            });

            _search.TextChanged += (_, _) =>
            {
                placeholder.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                FilterList();
                Show();
            };
            _tree.Chosen += node =>
            {
                if (node.Kind == ModelNode.CategoryKind && node.Name != _category)
                {
                    _category = node.Name;
                    Show();
                }
                NodeChosen?.Invoke(node);
            };
            _tree.Opened += name => _pick?.Invoke(name);
            _tree.Moved += Rebuild;
            _tree.AddHere += (group, tertiary) => AddHere?.Invoke(group, tertiary);
            IsVisibleChanged += (_, _) =>
            {
                if (!IsVisible) return;
                if (_stale) Rebuild();
                else if (_pagePending) Show();
            };
            left.IsVisibleChanged += (_, _) => { if (left.IsVisible && _stale) Rebuild(); };
        }

        public void Attach(ComponentBench bench, Action<string> pick)
        {
            _bench = bench;
            _pick = pick;
        }

        /// <summary>The project or its components changed: rebuilt now when shown, else when next shown.</summary>
        public void Invalidate()
        {
            if (IsVisible || Navigator.IsVisible) Rebuild();
            else _stale = true;
        }

        /// <summary>That component, or category, selected in the tree — chosen elsewhere, the schema or the order.</summary>
        public void SelectNode(string name) => _tree.Select(name);

        /// <summary>Shows that category, the next time the page is shown if it is not.</summary>
        public void Choose(string group)
        {
            _category = group;
            // the tree is already up to date: only the page, and only once it is shown
            if (_stale) Rebuild();
            else Show();
        }

        // ------------------------------------------------------------------ the step, as the page reads it

        private List<Component> _order = new();
        private Dictionary<Component, int> _rank = new();

        private void Rebuild()
        {
            _stale = false;
            if (_bench == null) return;
            var map = _bench.Map;

            _order = map?.Components.ToList() ?? new List<Component>();
            _rank = _order.Select((m, i) => (m, i)).ToDictionary(x => x.m, x => x.i + 1);
            if (_category != null && _category.Length > 0 && _bench.OwnCategories.All(g => g.Name != _category)) _category = null;
            _category ??= _bench.Categories.FirstOrDefault()?.Name;

            FilterList();
            Show();
        }

        /// <summary>Every word of the search, but those naming the category itself, found in one of the texts.</summary>
        private bool Matches(params string[] texts) =>
            _search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(w => _category == null || !_category.Contains(w, StringComparison.CurrentCultureIgnoreCase))
                .All(w => texts.Any(t => t != null && t.Contains(w, StringComparison.CurrentCultureIgnoreCase)));

        private void FilterList() => _tree.Fill(_bench, _search.Text, _category, _registry.IsChecked == true);

        // ------------------------------------------------------------------ the page of one category

        private bool _pagePending;

        private void Show()
        {
            // a page nobody sees is not built: a click in the tree would pay for it every time
            if (!IsVisible)
            {
                _pagePending = true;
                return;
            }
            _pagePending = false;
            _content.Children.Clear();
            if (_bench == null || _category == null) return;

            // the page shows the category and the categories under it
            var subtree = StepGrid.Catalogue.Subtree(_category);
            var members = _order.Where(m => subtree.Contains(StepGrid.CategoryOf(m))).ToList();
            var declaration = _bench.OwnCategories.FirstOrDefault(g => g.Name == _category);

            if (declaration == null)
                _content.Children.Add(new TextBlock { Text = _category, FontSize = 18, FontWeight = FontWeights.SemiBold });
            else
                _content.Children.Add(Editor(declaration));
            if (_problem != null)
            {
                _content.Children.Add(new TextBlock { Text = _problem, Foreground = Error, Margin = new Thickness(0, 4, 0, 0) });
                _problem = null;
            }
            _content.Children.Add(new TextBlock { Foreground = Faint, Margin = new Thickness(0, 2, 0, 0), Text = Count(members.Count, "component") });

            // its components, and those it takes or gives back
            var componentsHead = Section("Components");
            var components = Table(members.Select(m => new CategoryComponentRow(_rank[m], m.Level, m.Name, m.PackageComponent)).ToList(),
                ("No.", nameof(CategoryComponentRow.Place), 50, false),
                ("Component", nameof(CategoryComponentRow.Name), 300, true), ("Package", nameof(CategoryComponentRow.PackageComponent), 0, true));
            components.SelectionMode = DataGridSelectionMode.Extended;
            components.MouseDoubleClick += (_, _) => { if (components.SelectedItem is CategoryComponentRow row) _pick?.Invoke(row.Name); };
            if (members.Count > 0) _content.Children.Add(components);
            else _content.Children.Add(new TextBlock { Text = "No component of the project.", Foreground = Faint });
            if (declaration != null)
            {
                if (members.Count > 0) componentsHead.Children.Add(Release(components));
                _content.Children.Add(Membership(members));
            }
            if (members.Count == 0) return;

            // its parameters
            var parameters = members.SelectMany(m => m.Declaration.Parameters.Select(p =>
                    new CategoryParameterRow(m.Name, p.Name, p.Source.ToString(), p.Reference ?? "")))
                .Where(p => Matches(p.Parameter, p.Component, p.Reference)).ToList();
            Section($"Parameters ({parameters.Count})");
            _content.Children.Add(Table(parameters,
                ("Component", nameof(CategoryParameterRow.Component), 300, true), ("Parameter", nameof(CategoryParameterRow.Parameter), 240, true),
                ("Source", nameof(CategoryParameterRow.Source), 110, false), ("Reference", nameof(CategoryParameterRow.Reference), 0, true)));
        }

        // ------------------------------------------------------------------ editing the category

        private static readonly Brush Error = new SolidColorBrush(Color.FromRgb(0xB9, 0x1C, 0x1C));
        private string _problem;

        /// <summary>Its name, colour and description, each written back when left.</summary>
        private FrameworkElement Editor(Category group)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 520 });
            for (int i = 0; i < 4; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var name = new TextBox { Text = group.Name, FontSize = 18, FontWeight = FontWeights.SemiBold, Padding = new Thickness(3, 1, 3, 1) };
            var colour = new TextBox { Text = group.Colour, Width = 90, FontFamily = new FontFamily("Consolas"), Padding = new Thickness(3, 1, 3, 1) };
            var swatch = new Border
            {
                Width = 18, Height = 18, Margin = new Thickness(8, 0, 0, 0), BorderBrush = Rule, BorderThickness = new Thickness(1),
                Background = new SolidColorBrush(StepGrid.ColourOf(group.Name)),
            };
            var description = new TextBox { Text = group.Description, Padding = new Thickness(3, 1, 3, 1), TextWrapping = TextWrapping.Wrap };

            void Place(UIElement element, int row, int column)
            {
                Grid.SetRow(element, row);
                Grid.SetColumn(element, column);
                grid.Children.Add(element);
            }
            Place(new TextBlock { Text = "Name", Foreground = Faint, VerticalAlignment = VerticalAlignment.Center }, 0, 0);
            Place(name, 0, 1);
            var colourRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            colourRow.Children.Add(colour);
            colourRow.Children.Add(swatch);
            Place(new TextBlock { Text = "Colour", Foreground = Faint, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) }, 1, 0);
            Place(colourRow, 1, 1);
            Place(new TextBlock { Text = "Description", Foreground = Faint, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) }, 2, 0);
            description.Margin = new Thickness(0, 6, 0, 0);
            Place(description, 2, 1);

            // the category above it: a category cannot sit under itself nor under one of its own
            var below = StepGrid.Catalogue.Subtree(group.Name);
            var parents = new[] { "" }.Concat(_bench.OwnCategories.Select(g => g.Name).Where(n => !below.Contains(n))).ToList();
            var parent = new ComboBox { ItemsSource = parents, SelectedItem = parents.Contains(group.Parent ?? "") ? group.Parent ?? "" : "",
                                        Width = 300, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0),
                                        ToolTip = "The category above" };
            parent.SelectionChanged += (_, _) =>
            {
                if (parent.SelectedItem is string chosen && chosen != (group.Parent ?? "")) _bench.SetParent(group.Name, chosen);
            };
            Place(new TextBlock { Text = "In", Foreground = Faint, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) }, 3, 0);
            Place(parent, 3, 1);

            void Commit()
            {
                var from = group.Name;
                var to = name.Text.Trim();
                if (to != from)
                {
                    // the page follows the new name before the bench recomputes and the page is rebuilt
                    _category = to;
                    var refused = _bench.RenameCategory(from, to);
                    if (refused != null)
                    {
                        _category = from;
                        _problem = refused;
                        Rebuild();
                        return;
                    }
                }
                var problem = _bench.DescribeCategory(_category, colour.Text, description.Text);
                if (problem != null)
                {
                    _problem = problem;
                    Rebuild();
                }
            }

            foreach (var box in new[] { name, colour, description })
            {
                box.LostFocus += (_, _) => Commit();
                box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Commit(); e.Handled = true; } };
            }
            return grid;
        }

        /// <summary>Taking a component of the project into the category: it leaves its own.</summary>
        private FrameworkElement Membership(List<Component> members)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            var others = _order.Where(m => !members.Contains(m)).OrderBy(m => m.Name, StringComparer.Ordinal).ToList();
            var pick = new ComboBox
            {
                Width = 380, Height = 26, VerticalContentAlignment = VerticalAlignment.Center,
                ItemsSource = others.Select(m => $"{m.Name}   ({StepGrid.CategoryOf(m)})").ToList(),
                ToolTip = "A component of the project, with its current category",
            };
            var add = PageButton("Add", "The component leaves its category for this one, with its package");
            add.IsEnabled = false;
            pick.SelectionChanged += (_, _) => add.IsEnabled = pick.SelectedIndex >= 0;
            add.Click += (_, _) => { if (pick.SelectedIndex >= 0) _bench.AssignCategory(others[pick.SelectedIndex].Name, _category); };
            row.Children.Add(pick);
            row.Children.Add(add);
            return row;
        }

        /// <summary>Giving the components selected in the table back to no category.</summary>
        private Button Release(DataGrid table)
        {
            var release = PageButton("Remove selection", "The components chosen in the table will no longer have a category, nor their packages");
            release.Margin = new Thickness(16, 0, 0, 0);
            release.IsEnabled = false;
            table.SelectionChanged += (_, _) => release.IsEnabled = table.SelectedItems.Count > 0;
            release.Click += (_, _) =>
            {
                foreach (var row in table.SelectedItems.OfType<CategoryComponentRow>().ToList())
                    _bench.AssignCategory(row.Name, "");
            };
            return release;
        }

        /// <summary>A button of the page: one height, one padding, beside what it acts on.</summary>
        private static Button PageButton(string text, string tip) => new()
        {
            Content = text, ToolTip = tip, Height = 26, Padding = new Thickness(14, 0, 14, 0),
            Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };

        /// <summary>A new category: a primary one at the end, or one inside the chosen category.</summary>
        public void NewCategory(bool inChosen) => AddCategory(inChosen ? _category : "");

        /// <summary>The chosen category before (−1) or after (+1) its neighbour.</summary>
        public void MoveChosen(int by)
        {
            if (_bench == null || string.IsNullOrEmpty(_category)) return;
            _bench.MoveCategory(_category, by);
            Rebuild();
        }

        private void AddCategory(string parent)
        {
            if (_bench == null) return;
            _category = _bench.AddCategory(parent);
            _search.Text = "";
            Rebuild();
        }

        /// <summary>A category removed, after asking: what it holds goes up to the category above. False when it was not.</summary>
        public bool RemoveCategory(string name)
        {
            _category = name;
            if (_bench == null || _bench.OwnCategories.All(g => g.Name != _category)) return false;
            int named = _bench.Edits.Count(e => (e.Declaration.Category ?? "").Trim() == _category);
            var above = _bench.Categories.First(g => g.Name == _category).Parent;
            var answer = MessageBox.Show(
                $"Delete the category “{_category}”?" + (named == 0 ? "" : string.IsNullOrWhiteSpace(above)
                    ? $" Its {named} component(s) will no longer have a category."
                    : $" Its {named} component(s) move up into “{above}”."),
                "Delete a category", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return false;
            var removed = _category;
            _category = null;
            _bench.RemoveCategory(removed);
            Rebuild();
            return true;
        }

        private static string Count(int n, string one, string many = null) => $"{n} {(n > 1 ? many ?? one + "s" : one)}";

        private StackPanel Section(string title)
        {
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 6) };
            head.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 14 });
            _content.Children.Add(head);
            return head;
        }

        private static DataGrid Table<T>(IReadOnlyList<T> rows, params (string Header, string Path, double Width, bool Mono)[] columns)
        {
            var grid = new DataGrid
            {
                ItemsSource = rows, IsReadOnly = true, AutoGenerateColumns = false, HeadersVisibility = DataGridHeadersVisibility.Column,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, HorizontalGridLinesBrush = Rule, FontSize = 12,
                MaxHeight = 420, CanUserAddRows = false,
            };
            foreach (var (header, path, width, mono) in columns)
            {
                var column = new DataGridTextColumn
                {
                    Header = header, Binding = new Binding(path),
                    Width = width > 0 ? new DataGridLength(width) : new DataGridLength(1, DataGridLengthUnitType.Star),
                };
                if (mono) column.FontFamily = new FontFamily("Consolas");
                grid.Columns.Add(column);
            }
            return grid;
        }
    }
}
