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
    /// A place of the plan: the simulation (its clock and crop calendar, always first), a category, a composition, a
    /// component, or a unit of a composition.
    /// </summary>
    public sealed record ModelNode(string Kind, string Name, string Category)
    {
        public const string CategoryKind = "category", ComponentKind = "component",
                            SimulationKind = "simulation", ImplementedKind = "tertiary";

        /// <summary>The category of the management steps (irrigation, fertilisation): the simulation's, not the model's.</summary>
        public const string ManagementCategory = "Management";

        /// <summary>The simulation's components, not the model's: the step's weather and the management.</summary>
        public static readonly HashSet<string> SimulationCategories = PackageCategories.Simulation.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);

        /// <summary>The category a member stands in, or the category itself.</summary>
        public string Holder => Kind == CategoryKind ? Name : Category;
    }

    /// <summary>
    /// The plan as a tree, as APSIM shows a simulation: the primary components of the plan, their secondaries,
    /// and in each what stands there — its compositions, their units, its components. Dragging moves: a category into
    /// another (or to the top, dropped on the empty space below), a component or a composition into a category, or to a
    /// place among what stands there when dropped on one of them. A unit stays in its composition; dragged to a category,
    /// it is judged there. The components the project does not run are grey.
    /// </summary>
    public sealed class ModelTree : TreeView
    {
        private static readonly Brush Faint = new SolidColorBrush(Color.FromRgb(0x6B, 0x6B, 0x76));
        private static readonly Brush Off = new SolidColorBrush(Color.FromRgb(0xA1, 0xA1, 0xAA));
        private static readonly Brush Ocre = new SolidColorBrush(Color.FromRgb(0x92, 0x40, 0x0E));
        private static readonly Brush DropFill = new SolidColorBrush(Color.FromRgb(0xDB, 0xEA, 0xFE));
        private static readonly FontFamily Mono = new("Consolas");
        private static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(0x1F, 0x1F, 0x27));

        /// <summary>A component's box, seen when the pointer is on its row — or while it is unticked in focus.</summary>
        private static readonly Style HoverBox = MakeHoverBox();

        private static Style MakeHoverBox()
        {
            var style = new Style(typeof(CheckBox), Application.Current.TryFindResource(typeof(CheckBox)) as Style);
            style.Setters.Add(new Setter(UIElement.OpacityProperty, 0.0));
            var hovered = new DataTrigger
            {
                Binding = new System.Windows.Data.Binding("IsMouseOver")
                {
                    RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(TreeViewItem), 1),
                },
                Value = true,
            };
            hovered.Setters.Add(new Setter(UIElement.OpacityProperty, 1.0));
            style.Triggers.Add(hovered);
            return style;
        }

        private ComponentBench _bench;
        private readonly HashSet<string> _open = new(StringComparer.Ordinal);
        private bool _filling;
        private int _fills;

        /// <summary>A node chosen: the page shows its category.</summary>
        public event Action<ModelNode> Chosen;

        /// <summary>A component double-clicked: opened in the components' page.</summary>
        public event Action<string> Opened;

        /// <summary>The plan changed by a drop: the page is rebuilt.</summary>
        public event Action Moved;

        /// <summary>“Add a component here…” on a case: its category, and its tertiary ("" for a category).</summary>
        public event Action<string, string> AddHere;

        public ModelTree()
        {
            AllowDrop = true;
            BorderThickness = new Thickness(0);
            Background = Brushes.Transparent;
            SelectedItemChanged += (_, _) =>
            {
                if (!_filling && SelectedItem is TreeViewItem { Tag: ModelNode node }) Chosen?.Invoke(node);
            };
            MouseDoubleClick += (_, e) =>
            {
                if (SelectedItem is TreeViewItem { Tag: ModelNode { Kind: ModelNode.ComponentKind } node })
                {
                    Opened?.Invoke(node.Name);
                    e.Handled = true;
                }
            };
            PreviewMouseLeftButtonDown += (_, e) => { _press = e.GetPosition(this); _dragged = ItemAt(e.OriginalSource); };
            PreviewMouseMove += StartDrag;
            DragOver += (_, e) => Over(e);
            DragLeave += (_, _) => Mark(null);
            Drop += (_, e) => Dropped(e);
        }

        private static string Key(ModelNode node) => node.Kind + "|" + node.Name;

        // ------------------------------------------------------------------ the tree

        /// <summary>
        /// The tree again, from the bench, the open branches kept; with words, only what they match and the categories that
        /// hold it, all open. <paramref name="choose"/> is selected — a category, or a member by its name. Every category is
        /// shown; of the members, those the project runs, or all the registry's with <paramref name="all"/>.
        /// </summary>
        public void Fill(ComponentBench bench, string search, string choose, bool all)
        {
            _bench = bench;
            // a component chosen in the tree stays chosen when it is filled again — the component being defined, renamed or new
            bool componentChosen = (SelectedItem as TreeViewItem)?.Tag is ModelNode { Kind: ModelNode.ComponentKind };
            bool simulationChosen = (SelectedItem as TreeViewItem)?.Tag is ModelNode { Kind: ModelNode.SimulationKind };
            foreach (var item in AllItems().Where(i => i.IsExpanded && i.Tag is ModelNode)) _open.Add(Key((ModelNode)item.Tag));
            foreach (var item in AllItems().Where(i => !i.IsExpanded && i.Tag is ModelNode)) _open.Remove(Key((ModelNode)item.Tag));

            _filling = true;
            Items.Clear();
            if (bench == null) { _filling = false; return; }
            var words = (search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);

            // the simulation first: what makes the step run, before what the step computes; the management steps under it
            TreeViewItem simulationItem = null;
            if (words.All(w => "simulation".Contains(w, StringComparison.CurrentCultureIgnoreCase)))
                Items.Add(simulationItem = new TreeViewItem { Header = SimulationLine(), Tag = new ModelNode(ModelNode.SimulationKind, "Simulation", ""), Padding = new Thickness(1) });

            var active = new HashSet<string>(bench.ActiveComponents, StringComparer.Ordinal);
            var packages = bench.Edits.ToDictionary(e => e.Name, e => e.Declaration.PackageComponent ?? "", StringComparer.Ordinal);
            var declared = new HashSet<string>(bench.Categories.Select(g => g.Name), StringComparer.Ordinal);
            var drawn = new HashSet<string>(StringComparer.Ordinal);

            bool Matches(string name) =>
                words.All(w => name.Contains(w, StringComparison.CurrentCultureIgnoreCase)
                               || (packages.TryGetValue(name, out var c) && c.Contains(w, StringComparison.CurrentCultureIgnoreCase)));

            TreeViewItem Item(ModelNode node, FrameworkElement header, bool open)
            {
                // the first time, the primary components open
                bool primary = node.Kind == ModelNode.CategoryKind && node.Category.Length == 0;
                bool first = _fills == 0 && primary;
                var item = new TreeViewItem
                {
                    Header = header, Tag = node, IsExpanded = open || first || _open.Contains(Key(node)),
                    // as Claude's sidebar: a primary category is a section, the rest its rows
                    Style = (Style)Application.Current.TryFindResource(primary ? "SideSectionItem" : "SideTreeItem"),
                };
                // a case of the plan takes a component: right-click, a CROP2ML package
                if (node.Kind is ModelNode.CategoryKind or ModelNode.ImplementedKind && !ModelNode.SimulationCategories.Contains(node.Name))
                {
                    var add = new MenuItem { Header = "Add a component here…" };
                    add.Click += (_, _) => AddHere?.Invoke(node.Kind == ModelNode.ImplementedKind ? node.Category : node.Name,
                                                           node.Kind == ModelNode.ImplementedKind ? node.Name : "");
                    item.ContextMenu = new ContextMenu { Items = { add } };
                }
                return item;
            }

            int Running(string group)   // the project's components under a category, its compositions counted once
            {
                var subtree = StepGrid.Catalogue.Subtree(group);
                return subtree.Sum(g => bench.Holds(g).Count(active.Contains));
            }

            TreeViewItem Member(string member, string category) =>
                (!all && !active.Contains(member)) || !Matches(member) ? null
                : Item(new ModelNode(ModelNode.ComponentKind, member, category),
                       Ticked(bench.Edits.FirstOrDefault(e => e.Name == member), member, active.Contains(member)), false);

            TreeViewItem Group(string name)
            {
                var declaration = bench.Categories.First(g => g.Name == name);
                var children = bench.Categories.Where(g => (g.Parent ?? "").Trim() == name && drawn.Add(g.Name)).Select(g => g.Name).ToList();
                var inner = children.Select(Group).Where(i => i != null).ToList();
                // each component under the tertiary component of the drawing it fills (the MOSAIC component), in the order of the first
                var members = new List<TreeViewItem>();
                var tertiaries = new Dictionary<string, TreeViewItem>(StringComparer.Ordinal);
                // a package called several times in the step (Crop.stress, then its .Leaves) is one component of its
                // tertiary: one line, its calls said on it — the graph shows them apart
                var calls = new Dictionary<(string Tertiary, string PackageComponent), (TreeViewItem Item, List<string> Names)>();
                foreach (var m in bench.Holds(name))
                {
                    var member = Member(m, name);
                    if (member == null) continue;
                    var tertiary = StepGrid.ImplementedBy(m);
                    if (tertiary.Length == 0) { members.Add(member); continue; }
                    var packageComponent = packages.TryGetValue(m, out var c) ? c : "";
                    if (packageComponent.Length > 0 && calls.TryGetValue((tertiary, packageComponent), out var first))
                    {
                        first.Names.Add(m);
                        continue;
                    }
                    if (packageComponent.Length > 0) calls[(tertiary, packageComponent)] = (member, new List<string> { m });
                    if (!tertiaries.TryGetValue(tertiary, out var node))
                    {
                        node = Item(new ModelNode(ModelNode.ImplementedKind, tertiary, name), null, words.Length > 0);
                        tertiaries[tertiary] = node;
                        members.Add(node);
                    }
                    node.Items.Add(member);
                }
                foreach (var (callItem, names) in calls.Values.Where(x => x.Names.Count > 1))
                    callItem.Header = Ticked(names.Select(n => bench.Edits.FirstOrDefault(e => e.Name == n)).Where(e => e != null).ToList(),
                                         names[0], names.Any(active.Contains), $"{names.Count} calls: {string.Join(", ", names)}");
                foreach (var (tertiary, node) in tertiaries)
                {
                    // the component the step runs, beside the tertiary's name
                    var runs = bench.Holds(name).Where(m => StepGrid.ImplementedBy(m) == tertiary && active.Contains(m)).ToList();
                    node.Header = Line(tertiary, runs.Count > 0, runs.Count > 0 ? string.Join(", ", runs) : null);
                }
                // a case of the drawing that nothing fills is not shown
                // (the whole registry shows them: a component can then be added there)
                if (inner.Count == 0 && members.Count == 0 && (words.Length > 0 ? !Matches(name) : !all)) return null;

                // a dot of the category's colour, the one of its box on the schema; a primary category's name as a section's
                bool primary = string.IsNullOrWhiteSpace(declaration.Parent) || !declared.Contains(declaration.Parent.Trim());
                var header = new StackPanel { Orientation = Orientation.Horizontal };
                header.Children.Add(new System.Windows.Shapes.Ellipse
                {
                    Width = 7, Height = 7, Margin = new Thickness(0, 0, 8, 0),
                    Fill = new SolidColorBrush(StepGrid.ColourOf(name)), VerticalAlignment = VerticalAlignment.Center,
                });
                header.Children.Add(new TextBlock { Text = name, FontSize = primary ? 12 : 13.5, VerticalAlignment = VerticalAlignment.Center });
                int running = Running(name);
                if (running > 0)
                    header.Children.Add(new TextBlock { Text = "  " + running, Foreground = Faint, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
                if (!string.IsNullOrWhiteSpace(declaration.Description)) header.ToolTip = declaration.Description;

                var item = Item(new ModelNode(ModelNode.CategoryKind, name, (declaration.Parent ?? "").Trim()), header, words.Length > 0);
                foreach (var i in inner) item.Items.Add(i);
                foreach (var i in members) item.Items.Add(i);
                return item;
            }

            // the top: the categories of no declared parent, then one of each loop of parents, so that none is lost
            var roots = bench.Categories.Where(g => string.IsNullOrWhiteSpace(g.Parent) || !declared.Contains(g.Parent.Trim())).Select(g => g.Name).ToList();
            foreach (var root in roots) drawn.Add(root);
            foreach (var root in roots)
                if (Group(root) is { } item)
                {
                    if (ModelNode.SimulationCategories.Contains(root) && simulationItem != null) simulationItem.Items.Add(item);
                    else Items.Add(item);
                }
            foreach (var g in bench.Categories.Where(g => !drawn.Contains(g.Name)).ToList())
                if (drawn.Add(g.Name) && Group(g.Name) is { } item) Items.Add(item);

            // what no category holds
            var loose = bench.Holds("").Select(m => Member(m, "")).Where(i => i != null).ToList();
            if (loose.Count > 0)
            {
                var none = Item(new ModelNode(ModelNode.CategoryKind, "", ""),
                                new TextBlock { Text = PackageRow.NoCategory, FontSize = 12, FontStyle = FontStyles.Italic }, false);
                foreach (var i in loose) none.Items.Add(i);
                Items.Add(none);
            }
            if (simulationChosen && Items.OfType<TreeViewItem>().FirstOrDefault(i => i.Tag is ModelNode { Kind: ModelNode.SimulationKind }) is { } simulation)
                simulation.IsSelected = true;   // still filling: the inspector keeps the card it shows
            else if (!(componentChosen && Select(bench.SelectedEdit?.Name))) Select(choose);
            _fills++;
            _filling = false;
        }

        /// <summary>The simulation's line: a clock, and its name.</summary>
        private static FrameworkElement SimulationLine()
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(new TextBlock
            {
                Text = "\uE916", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 12,
                Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
            });
            line.Children.Add(new TextBlock { Text = "Simulation", FontSize = 13.5 });
            line.ToolTip = Mosaic.Simulation.SimulationContract.Definition;
            return line;
        }

        /// <summary>A component's line, its box ticked when the project runs it: ticking it puts it in the step, or takes it out.</summary>
        private FrameworkElement Ticked(ComponentEdit edit, string name, bool running) =>
            Ticked(edit == null ? new List<ComponentEdit>() : new List<ComponentEdit> { edit }, name, running, null);

        /// <summary>A component's line: its box puts all its calls in the step, or takes them out.</summary>
        private FrameworkElement Ticked(IReadOnlyList<ComponentEdit> edits, string name, bool running, string note)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            // its box shown under the pointer only, as Claude's actions are: the grey of its name says it is off the step
            var box = new CheckBox
            {
                IsChecked = running, Focusable = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
                IsEnabled = edits.Count > 0, Style = HoverBox, ToolTip = running ? "In the step: untick to take it out" : "Off the step: tick to put it in",
            };
            // after the click: the step changes, and the tree is filled again under it
            box.Click += (_, _) =>
            {
                bool on = box.IsChecked == true;
                Dispatcher.BeginInvoke(new Action(() => { foreach (var edit in edits) edit.IsActive = on; }));
            };
            line.Children.Add(box);
            line.Children.Add(Line(name, running, note));
            return line;
        }

        private static FrameworkElement Line(string text, bool running, string note, bool warn = false)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(new TextBlock { Text = text, FontSize = 13.5, Foreground = running ? Ink : Off, VerticalAlignment = VerticalAlignment.Center });
            if (note != null)
                line.Children.Add(new TextBlock { Text = "  " + note, FontSize = 11, Foreground = warn ? Ocre : Faint, VerticalAlignment = VerticalAlignment.Center });
            return line;
        }

        private IEnumerable<TreeViewItem> AllItems()
        {
            var stack = new Stack<TreeViewItem>(Items.OfType<TreeViewItem>());
            while (stack.Count > 0)
            {
                var item = stack.Pop();
                yield return item;
                foreach (var child in item.Items.OfType<TreeViewItem>()) stack.Push(child);
            }
        }

        /// <summary>The node of that name selected — a category first —, its branch opened.</summary>
        /// <returns>Whether the tree has it.</returns>
        public bool Select(string name)
        {
            if (name == null) return false;
            var item = AllItems().FirstOrDefault(i => i.Tag is ModelNode { Kind: ModelNode.CategoryKind } n && n.Name == name)
                       ?? AllItems().FirstOrDefault(i => i.Tag is ModelNode n && n.Name == name);
            if (item == null) return false;
            for (var parent = item.Parent as TreeViewItem; parent != null; parent = parent.Parent as TreeViewItem) parent.IsExpanded = true;
            bool was = _filling;
            _filling = true;
            item.IsSelected = true;
            _filling = was;
            item.BringIntoView();
            return true;
        }

        // ------------------------------------------------------------------ dragging

        private Point _press;
        private TreeViewItem _dragged, _marked;

        private static TreeViewItem ItemAt(object source)
        {
            for (var at = source as DependencyObject; at != null; at = at is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
                if (at is TreeViewItem item) return item;
            return null;
        }

        private void StartDrag(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || _dragged?.Tag is not ModelNode node || node.Name.Length == 0
                || node.Kind == ModelNode.SimulationKind) return;
            var moved = e.GetPosition(this) - _press;
            if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            var dragged = _dragged;
            _dragged = null;
            DragDrop.DoDragDrop(dragged, new DataObject(typeof(ModelNode), node), DragDropEffects.Move);
            Mark(null);
        }

        /// <summary>What a drop there would do, and its target; null when it does nothing.</summary>
        private (string Group, string Tertiary, ModelNode Before, string Says)? Target(DragEventArgs e)
        {
            if (_bench == null || e.Data.GetData(typeof(ModelNode)) is not ModelNode moved) return null;
            var over = ItemAt(e.OriginalSource)?.Tag as ModelNode;
            // the simulation stays where it is, and holds nothing
            if (moved.Kind == ModelNode.SimulationKind || over?.Kind == ModelNode.SimulationKind) return null;

            // on the empty space: a category to the top; nothing else
            if (over == null)
                return moved.Kind == ModelNode.CategoryKind && moved.Category.Length > 0 ? ("", "", null, "at the top") : null;

            if (moved.Kind == ModelNode.CategoryKind)
            {
                var into = over.Holder;
                if (into == moved.Category || StepGrid.Catalogue.Subtree(moved.Name).Contains(into)) return null;
                return (into, "", null, into.Length == 0 ? "at the top" : "in “" + into + "”");
            }
            // a tertiary, with what fills it: into a category
            if (moved.Kind == ModelNode.ImplementedKind)
                return over.Holder == moved.Category || over.Holder.Length == 0 ? null : (over.Holder, moved.Name, null, "in “" + over.Holder + "”");
            // a component: into a category, under a tertiary, or before a member of one — it takes the tertiary it lands in
            var before = over.Kind is ModelNode.ComponentKind ? over : null;
            if (before != null && before.Name == moved.Name) return null;
            var tertiary = over.Kind == ModelNode.ImplementedKind ? over.Name
                         : over.Kind == ModelNode.ComponentKind ? StepGrid.ImplementedBy(over.Name) : "";
            return (over.Holder, tertiary, before, over.Holder.Length == 0 ? "without category" : "in “" + over.Holder + "”");
        }

        private void Over(DragEventArgs e)
        {
            var target = Target(e);
            e.Effects = target == null ? DragDropEffects.None : DragDropEffects.Move;
            Mark(target == null ? null : ItemAt(e.OriginalSource));
            e.Handled = true;
        }

        private void Mark(TreeViewItem item)
        {
            if (_marked == item) return;
            if (_marked?.Header is Panel old) old.Background = null;
            _marked = item;
            if (_marked?.Header is Panel now) now.Background = DropFill;
        }

        private void Dropped(DragEventArgs e)
        {
            var target = Target(e);
            Mark(null);
            if (target == null || e.Data.GetData(typeof(ModelNode)) is not ModelNode moved) return;
            var (group, tertiary, before, _) = target.Value;
            if (moved.Kind == ModelNode.CategoryKind) _bench.SetParent(moved.Name, group);
            else
            {
                // a tertiary moves with every component that fills it
                var components = moved.Kind == ModelNode.ImplementedKind
                    ? _bench.Holds(moved.Category).Where(n => StepGrid.ImplementedBy(n) == moved.Name).ToList()
                    : new List<string> { moved.Name };
                foreach (var name in components)
                {
                    _bench.AssignCategory(name, group);
                    _bench.SetImplements(name, tertiary);
                    _bench.Place(name, before?.Name);
                }
            }
            e.Handled = true;
            Moved?.Invoke();
        }
    }
}
