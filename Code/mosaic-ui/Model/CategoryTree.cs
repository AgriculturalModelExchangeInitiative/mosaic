using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

using Mosaic.Registry;

namespace Mosaic.Ui
{
    /// <summary>
    /// The installed packages in the categories their modeller gave them, those of no category last. Dragging files: a
    /// package into a category, a category into another — or to the top, dropped on the empty space. Which of them the model
    /// runs is the model's view's (<see cref="ModelTree"/>).
    /// </summary>
    public sealed class CategoryTree : TreeView
    {
        private static readonly Brush Faint = new SolidColorBrush(Color.FromRgb(0x6B, 0x6B, 0x76));
        private static readonly Brush DropFill = new SolidColorBrush(Color.FromRgb(0xDB, 0xEA, 0xFE));

        /// <summary>A line of the tree: a category, or a package; "" for the packages of no category.</summary>
        private sealed record Line(bool IsCategory, string Name, string Category, string Key);

        private readonly HashSet<string> _closed = new(StringComparer.Ordinal);
        private ComponentBench _bench;
        private bool _filling, _searching;
        private Point _press;
        private TreeViewItem _dragged, _marked;

        /// <summary>“Category…” asked for a package.</summary>
        public event Action<string> AskCategory;

        public CategoryTree()
        {
            AllowDrop = true;
            BorderThickness = new Thickness(0);
            Background = Brushes.Transparent;
            ScrollViewer.SetHorizontalScrollBarVisibility(this, ScrollBarVisibility.Disabled);
            SelectedItemChanged += (_, _) =>
            {
                if (_filling || SelectedItem is not TreeViewItem { Tag: Line { IsCategory: false } line }) return;
                _bench.SelectedPackage = _bench.Packages.FirstOrDefault(p => p.Name == line.Name);
            };
            PreviewMouseLeftButtonDown += (_, e) => { _press = e.GetPosition(this); _dragged = ItemAt(e.OriginalSource); };
            PreviewMouseMove += StartDrag;
            DragOver += (_, e) =>
            {
                var into = Target(e);
                e.Effects = into == null ? DragDropEffects.None : DragDropEffects.Move;
                Mark(into == null ? null : ItemAt(e.OriginalSource));
                e.Handled = true;
            };
            DragLeave += (_, _) => Mark(null);
            Drop += Dropped;
        }

        /// <summary>The tree again, what was closed kept closed; with words, only what they match.</summary>
        public void Fill(ComponentBench bench)
        {
            // a search opens everything: what was closed before it is not forgotten
            if (!_searching)
                foreach (var item in All())
                    if (item.Tag is Line { IsCategory: true } line)
                    {
                        if (item.IsExpanded) _closed.Remove(line.Key);
                        else _closed.Add(line.Key);
                    }
            _bench = bench;
            _filling = true;
            Items.Clear();
            if (bench != null)
            {
                _searching = bench.PackageSearch.Trim().Length > 0;
                var shown = bench.Packages.Where(bench.MatchesPackage).ToDictionary(p => p.Name, StringComparer.Ordinal);
                foreach (var category in bench.OwnCategories.Where(c => c.Parent.Length == 0))
                    if (Category(category, shown) is { } item) Items.Add(item);
                var loose = shown.Values.Where(p => p.Category == PackageRow.NoCategory).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
                if (loose.Count > 0)
                {
                    var none = Item(new Line(true, "", "", ""), Header(PackageRow.NoCategory, loose.Count, null), "SideSectionItem");
                    foreach (var package in loose) none.Items.Add(Package(package, ""));
                    Items.Add(none);
                }
            }
            _filling = false;
        }

        private TreeViewItem Category(Category category, IReadOnlyDictionary<string, PackageRow> shown)
        {
            var inner = _bench.OwnCategories.Where(c => c.Parent == category.Name).Select(c => Category(c, shown)).Where(i => i != null).ToList();
            var packages = _bench.PackagesIn(category.Name).Where(shown.ContainsKey).Select(n => shown[n]).ToList();
            if (_searching && inner.Count == 0 && packages.Count == 0) return null;

            var item = Item(new Line(true, category.Name, category.Parent, category.Name),
                            Header(category.Name, packages.Count, StepGrid.ColourOf(category.Name)),
                            category.Parent.Length == 0 ? "SideSectionItem" : "SideTreeItem");
            if (category.Description.Length > 0) ((FrameworkElement)item.Header).ToolTip = category.Description;
            foreach (var i in inner) item.Items.Add(i);
            // the alternatives of one component of the crop under its name; a package that has none stands alone
            foreach (var same in packages.GroupBy(p => p.Implements))
            {
                var holder = item;
                if (same.Key.Length > 0 && same.Key != category.Name && same.Count() > 1)
                {
                    holder = Item(new Line(true, category.Name, category.Parent, category.Name + "/" + same.Key), Header(same.Key, same.Count(), null), "SideTreeItem");
                    item.Items.Add(holder);
                }
                foreach (var package in same) holder.Items.Add(Package(package, category.Name));
            }

            var menu = new ContextMenu();
            void Add(string text, Action act)
            {
                var entry = new MenuItem { Header = text };
                entry.Click += (_, _) => act();
                menu.Items.Add(entry);
            }
            Add("New category in it…", () => New(category.Name));
            Add("Rename…", () =>
            {
                var name = NameWindow.Ask(Window.GetWindow(this), "Rename a category", "Name", category.Name, n => _bench.CategoryRefused(category.Name, n));
                if (name != null) _bench.RenameCategory(category.Name, name);
            });
            Add("Delete…", () =>
            {
                var after = category.Parent.Length == 0 ? "What it holds goes up: its packages have no category any more." : $"What it holds moves up into “{category.Parent}”.";
                if (MessageBox.Show($"Delete the category “{category.Name}”? {after}", "Delete a category", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                    _bench.RemoveCategory(category.Name);
            });
            item.ContextMenu = menu;
            return item;
        }

        /// <summary>A new category asked for by its name, at the top or in another.</summary>
        public void New(string parent)
        {
            var name = NameWindow.Ask(Window.GetWindow(this), "New category", "Name", "", n => _bench.CategoryRefused(null, n));
            if (name != null) _bench.AddCategory(parent, name);
        }

        private TreeViewItem Package(PackageRow package, string category)
        {
            var item = Item(new Line(false, package.Name, category, ""), new TextBlock { Text = package.Name, FontSize = 13.5, ToolTip = package.Line }, "SideTreeItem");
            var ask = new MenuItem { Header = "Category…" };
            ask.Click += (_, _) => AskCategory?.Invoke(package.Name);
            item.ContextMenu = new ContextMenu { Items = { ask } };
            item.IsSelected = package.Name == _bench.SelectedPackage?.Name;
            return item;
        }

        private TreeViewItem Item(Line line, FrameworkElement header, string style) => new()
        {
            Header = header, Tag = line, IsExpanded = _searching || !_closed.Contains(line.Key),
            Style = (Style)Application.Current.TryFindResource(style),
        };

        private static FrameworkElement Header(string name, int count, Color? colour)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            if (colour is { } c)
                line.Children.Add(new System.Windows.Shapes.Ellipse
                {
                    Width = 7, Height = 7, Margin = new Thickness(0, 0, 8, 0), Fill = new SolidColorBrush(c), VerticalAlignment = VerticalAlignment.Center,
                });
            line.Children.Add(new TextBlock { Text = name, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
            if (count > 0) line.Children.Add(new TextBlock { Text = "  " + count, Foreground = Faint, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
            return line;
        }

        private IEnumerable<TreeViewItem> All()
        {
            var stack = new Stack<TreeViewItem>(Items.OfType<TreeViewItem>());
            while (stack.Count > 0)
            {
                var item = stack.Pop();
                yield return item;
                foreach (var child in item.Items.OfType<TreeViewItem>()) stack.Push(child);
            }
        }

        // ------------------------------------------------------------------ dragging

        private static TreeViewItem ItemAt(object source)
        {
            for (var at = source as DependencyObject; at != null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
                if (at is TreeViewItem item) return item;
            return null;
        }

        private void StartDrag(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || _dragged?.Tag is not Line { Name.Length: > 0 } line) return;
            var moved = e.GetPosition(this) - _press;
            if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            var dragged = _dragged;
            _dragged = null;
            DragDrop.DoDragDrop(dragged, new DataObject(typeof(Line), line), DragDropEffects.Move);
            Mark(null);
        }

        /// <summary>The category a drop there puts the dragged line in — "" for none, or the top —; null when it does nothing.</summary>
        private string Target(DragEventArgs e)
        {
            if (_bench == null || e.Data.GetData(typeof(Line)) is not Line moved) return null;
            var over = ItemAt(e.OriginalSource)?.Tag as Line;
            var into = over == null ? "" : over.IsCategory ? over.Name : over.Category;
            if (into == moved.Category || moved.IsCategory && StepGrid.Catalogue.Subtree(moved.Name).Contains(into)) return null;
            return into;
        }

        private void Mark(TreeViewItem item)
        {
            if (_marked == item) return;
            if (_marked?.Header is Panel old) old.Background = null;
            _marked = item;
            if (_marked?.Header is Panel now) now.Background = DropFill;
        }

        private void Dropped(object sender, DragEventArgs e)
        {
            var into = Target(e);
            Mark(null);
            if (into == null || e.Data.GetData(typeof(Line)) is not Line moved) return;
            e.Handled = true;
            if (moved.IsCategory) _bench.SetParent(moved.Name, into);
            else _bench.FilePackage(moved.Name, into);
        }
    }
}
