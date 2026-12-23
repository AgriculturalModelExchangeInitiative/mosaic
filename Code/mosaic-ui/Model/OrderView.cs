using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

using Mosaic.Components;
using Mosaic.Orchestration;
using Mosaic.Registry;

namespace Mosaic.Ui
{
    /// <summary>
    /// The second screen: the derived order, drawn — and handled like a whiteboard, with the controls of
    /// Excalidraw, the blocks excepted: they are components, edited on the first screen, not here.
    ///
    /// <para><b>What the order decides, and what the hand decides.</b> The derived layout puts each
    /// component at its number, down the page; from there the components can be moved anywhere, and the links
    /// follow. Moving a component changes nothing in the step — the order is still derived, and the number
    /// on each block is still its place. <i>Rearrange</i> puts every component back at its number.</para>
    ///
    /// <list type="bullet">
    /// <item>drag a component: move it, with the rest of the selection; Shift+click adds or removes one;
    /// drag on the empty board: select what the box encloses; Ctrl+A: everything; Esc: nothing;</item>
    /// <item>arrows: move the selection by one point, Shift+arrows by twenty;</item>
    /// <item>Space+drag, middle button, or the hand (H): move the view; V goes back to selecting;</item>
    /// <item>wheel: scroll, Shift+wheel: scroll sideways, Ctrl+wheel: zoom at the pointer;
    /// Ctrl+= / Ctrl+- / Ctrl+0: zoom in, out, back to 100 %; Shift+1: everything, Shift+2: the
    /// selection;</item>
    /// <item>double-click a component: open its sheet;</item>
    /// <item>click a link: the table of the variables it carries opens beside the graph, and the component
    /// that writes it is selected; what the link does to each value — an element of a table, a
    /// conversion — is edited there. A link that transforms wears a badge.</item>
    /// </list>
    ///
    /// <para>Positions live as long as the window and are forgotten when another project opens.</para>
    /// </summary>
    public sealed class OrderView : Grid
    {
        private const double NodeWidth = 230;
        private const double NodeHeight = 46;
        private const double RowGap = 24;
        private const double Left = 24;
        private const double Top = 40;

        // the order: the gap between two components side by side in a layer
        private const double OrderGap = 30;

        // the graph in layers: the gap between two layers, where the links of the step run, and the room over the layers
        // for the links read from the previous step, which go back
        private const double LayerGap = 110;
        private const double BackRoom = 70;
        private const double MinZoom = 0.1;
        private const double MaxZoom = 5;

        private static readonly Brush Board = Rgb(0xFF, 0xFF, 0xFF);

        /// <summary>The board's ground: white, a faint dot every 18 px.</summary>
        private static readonly Brush Dotted = new DrawingBrush
        {
            TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 18, 18), ViewportUnits = BrushMappingMode.Absolute,
            Drawing = new DrawingGroup
            {
                Children =
                {
                    new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, 18, 18))),
                    new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0xD9, 0xDB, 0xE1)), null, new EllipseGeometry(new Point(9, 9), 0.9, 0.9)),
                },
            },
        };
        private static readonly Brush Ink = Rgb(0x22, 0x22, 0x22);
        private static readonly Brush Faint = Rgb(0x66, 0x66, 0x66);
        private static readonly Brush ThisStepLine = Rgb(0x8A, 0x8A, 0x8A);
        private static readonly Brush PreviousStepLine = Rgb(0x8A, 0x8F, 0x98);
        private static readonly Brush LagLine = Rgb(0xC2, 0x41, 0x0C);
        private static readonly Brush WrongLine = Rgb(0xB9, 0x1C, 0x1C);
        private static readonly Brush CheckLine = Rgb(0xD9, 0x77, 0x06);
        private static readonly Brush ChainLine = Rgb(0x93, 0xB4, 0xF5);
        private static readonly Brush ChainFill = Rgb(0xEE, 0xF3, 0xFF);
        private static readonly Brush ValidDot = Rgb(0x16, 0xA3, 0x4A);
        private static readonly Brush SimFill = Rgb(0xF1, 0xF2, 0xF7);
        private static readonly Brush SimLine = Rgb(0xB8, 0xBC, 0xCB);
        private static readonly Brush Picked = Rgb(0x25, 0x63, 0xEB);
        private static readonly Brush BandFill = Argb(0x18, 0x25, 0x63, 0xEB);
        private static readonly Brush NodeFill = Rgb(0xF6, 0xF6, 0xF6);
        private static readonly Brush FlaggedFill = Rgb(0xFF, 0xF7, 0xED);
        private static readonly Brush NodeBorder = Rgb(0xBB, 0xBB, 0xBB);
        private static readonly Brush ToolOn = Rgb(0xEC, 0xEC, 0xF4);

        /// <summary>This step; the previous step's value of a state (read at dawn); a flux of the previous step (it lags one step); wrong.</summary>
        private enum Family { ThisStep, PreviousStep, Lag, Wrong }

        private static bool Late(Family family) => family is Family.PreviousStep or Family.Lag;

        private enum Gesture { None, Pan, Move, Band }

        /// <summary>One line per pair of components and kind of link, whatever the number of variables.</summary>
        private sealed class Edge
        {
            public Component From;
            public Component To;
            public Family Family;
            public Path Line;
            public Polygon Head;

            /// <summary>The line, wide and invisible: what the pointer finds. The drawn line is too thin to aim at.</summary>
            public Path Hit;
            public Canvas Group;

            /// <summary>What it does to the values it carries, on the line; null when it carries them as they are.</summary>
            public Border Badge;

            /// <summary>On a period its writer does not run: what the reader gets — “held” for a state, “= 0” for a flux.</summary>
            public Border Held;
            public IReadOnlyList<ComponentLink> Links;
        }

        private readonly Border _surface;
        private readonly Canvas _world = new();
        private readonly MatrixTransform _view = new(Matrix.Identity);
        private readonly Rectangle _band;
        private readonly TextBlock _zoomText = new() { MinWidth = 44, TextAlignment = TextAlignment.Center };
        private readonly Button _selectTool;
        private readonly Button _handTool;

        private ComponentMap _map;

        // the simulation, a block of its own: above the plan, at the head of the order; its links to the components reading
        // what it sets, drawn when it is chosen
        private const double SimHeight = 54, SimGap = 30;
        private Border _simBlock;
        private Rect _simRect = Rect.Empty;
        private bool _simChosen;
        private string _lastFocus;
        private readonly List<(Path Line, Polygon Head, Component To)> _simLinks = new();

        /// <summary>The simulation's block, clicked: what the pointer finds.</summary>
        private sealed record SimulationHandle;

        // what the order says about the definition: a tag on each block concerned, and the line that sums it up
        private OrderCheck _check = OrderCheck.Of(null);

        // the step as derived — what the graph shows —; _map is what is drawn: the step, or the model made of it
        private ComponentMap _stepMap;

        /// <summary>
        /// What the view draws: the graph, the step as it runs, checked; the model, one block per component of the plan —
        /// a composite's packages back in their cases, a package called several times in its tertiary once, the simulation's
        /// management and the outputs left out — and no check: its findings are the graph's.
        /// </summary>
        private void Present()
        {
            _map = _byPlan ? ModelOf(_stepMap) : StepOf(_stepMap);
            _check = _byPlan ? OrderCheck.Of(null) : OrderCheck.Of(_stepMap);
            ShowSummary();
        }

        private static readonly HashSet<string> OutsideTheModel = new(ModelNode.SimulationCategories.Append("Outputs"), StringComparer.Ordinal);

        /// <summary>What the simulation's management steps write (irrigation, fertilisation): drawn from its block.</summary>
        private readonly HashSet<string> _managementKeys = new(StringComparer.Ordinal);

        private static bool IsManagement(ComponentDeclaration d) =>
            StepGrid.TopOf((d.Category ?? "").Trim()) == ModelNode.ManagementCategory;

        /// <summary>
        /// The graph: the step as it runs, without the simulation's management steps — irrigation and fertilisation are
        /// the simulation's, as its clock and its crop calendar: what they bring is drawn from the simulation's block to
        /// the components that read it.
        /// </summary>
        private ComponentMap StepOf(ComponentMap step)
        {
            _managementKeys.Clear();
            if (step == null) return null;
            var management = step.Components.Where(m => IsManagement(m.Declaration)).ToList();
            if (management.Count == 0) return step;
            foreach (var m in management) _managementKeys.UnionWith(m.Declaration.Outputs);
            return ComponentMap.Of(step.Components.Where(m => !IsManagement(m.Declaration)).Select(m => m.Declaration));
        }

        /// <summary>A link the simulation feeds: what its clock and crop calendar set, what its management steps bring.</summary>
        private bool FromSimulation(ComponentLink l) =>
            l.Kind == LinkKind.Simulation || (l.Kind == LinkKind.Exogenous && _managementKeys.Contains(l.Key));

        private static ComponentMap ModelOf(ComponentMap step)
        {
            if (step == null) return null;
            // a composite's entries gathered back into the packages they call: the arbitrator, the leaves, the grain…
            var declared = new List<ComponentDeclaration>();
            foreach (var component in step.Components.Select(m => m.Declaration))
            {
                if (!(component.IsComposite && component.Units.Count > 0)) { declared.Add(component); continue; }
                foreach (var entries in component.Units.GroupBy(u => string.IsNullOrWhiteSpace(u.PartOf) ? u.Name : u.PartOf))
                    declared.Add(Merged(entries.Key, entries.ToList()));
            }
            // a package called several times in the step for one tertiary (Crop.stress and its .Leaves): one component
            var model = new List<ComponentDeclaration>();
            foreach (var same in declared.GroupBy(d => StepGrid.ImplementedBy(d.Name) is { Length: > 0 } t && !string.IsNullOrWhiteSpace(d.PackageComponent)
                                                          ? t + "|" + d.PackageComponent : "#" + d.Name))
                model.Add(same.Count() == 1 ? same.First() : Merged(same.First().Name, same.ToList()));
            model.RemoveAll(d => OutsideTheModel.Contains(StepGrid.TopOf((d.Category ?? "").Trim())));
            return ComponentMap.Of(model);
        }

        /// <summary>Several calls as one block: what they read from outside them, what they write.</summary>
        private static ComponentDeclaration Merged(string name, List<ComponentDeclaration> calls)
        {
            var merged = calls[0].Copy();
            merged.Name = name;
            merged.Units = new List<ComponentDeclaration>();
            merged.Outputs = calls.SelectMany(c => c.Outputs).Distinct(StringComparer.Ordinal).ToList();
            var written = merged.Outputs.ToHashSet(StringComparer.Ordinal);
            merged.Inputs = calls.SelectMany(c => c.Inputs)
                                 .Where(i => i.PreviousStep || string.IsNullOrWhiteSpace(i.Key) || !written.Contains(i.Key))
                                 .Distinct().ToList();
            return merged;
        }
        private readonly Dictionary<string, Border> _tags = new(StringComparer.Ordinal);
        private readonly TextBlock _summaryText = new() { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
        private readonly System.Windows.Shapes.Ellipse _summaryDot = new() { Width = 8, Height = 8, Margin = new Thickness(2, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        private Border _summary;
        private int _nextFlagged;

        // each layout keeps its own positions: the plan's boxes, and the order's columns
        private readonly Dictionary<string, Point> _planPositions = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Point> _orderPositions = new(StringComparer.Ordinal);
        private Dictionary<string, Point> _positions => _byPlan ? _planPositions : _orderPositions;
        /// <summary>The components the modeller moved by hand in the plan's view: the others follow the plan's layout.</summary>
        private readonly HashSet<string> _planMoved = new(StringComparer.Ordinal);
        private bool _byPlan = true;
        private readonly HashSet<string> _selection = new(StringComparer.Ordinal);
        private Button _allLinksTool, _previousStepTool;
        private bool _allLinks;
        private bool _showPreviousStep;
        private readonly Dictionary<string, Border> _nodes = new(StringComparer.Ordinal);
        private readonly List<Edge> _edges = new();
        private bool _fitted;

        // the link under the pointer, drawn a little heavier; and the card a click on a link pins
        private Edge _hovered;
        private readonly LinkTable _table = new();
        private Window _watched;

        private Gesture _gesture;
        private Point _pressed;
        private Point _last;
        private bool _moved;
        private bool _space;
        private bool _hand;
        private string _pressedOn;

        /// <summary>A component was clicked; true when it was a double-click, which opens its sheet.</summary>
        public Action<Component, bool> Pick { get; set; }

        /// <summary>The simulation's block was clicked: its details are shown.</summary>
        public Action SimulationChosen { get; set; }

        /// <summary>
        /// An entry of a composite's step moved (composite, from, to — the indexes of its &lt;Call&gt; or &lt;Round&gt;): null
        /// when done, else why not.
        /// </summary>
        public Func<string, int, int, (bool Moved, string Note)> MoveEntry { get; set; }

        /// <summary>
        /// An input of a composite's call wired anew (composite, component, variable, old key, old previous step, key,
        /// previous step): how to undo it, or why not.
        /// </summary>
        public Func<string, string, string, string, bool, string, bool, (Action Undo, string Note)> WireInput { get; set; }

        /// <summary>
        /// The order tried by a move the step refused — the composite's calls as the file now orders them, drawn from the
        /// last step that ran it —; null when the step runs the composite as its file says.
        /// </summary>
        private List<ComponentDeclaration> _draft;
        private bool _moving;

        /// <summary>A composite opened (true) or left (false): its crumb takes the place of the Model/Graph switch.</summary>
        public Action<bool> InsideChanged { get; set; }

        /// <summary>The simulation's block was double-clicked: its page, to set it, opens.</summary>
        public Action SimulationOpened { get; set; }

        /// <summary>The summary line walked to a component concerned: its order check is to be shown.</summary>
        public Action Diagnose { get; set; }

        /// <summary>A group's box or block was clicked: its page is shown.</summary>
        public Action<string> CategoryChosen { get; set; }


        /// <summary>
        /// The plan's layout — a column per primary component, its cases boxed inside — or the order's, the components down the page.
        /// </summary>
        public bool ByPlan
        {
            get => _byPlan;
            set
            {
                if (_byPlan == value) return;
                _byPlan = value;
                Present();
                Rebuild();
                if (_nodes.Count > 0) Home();
            }
        }

        /// <summary>A link's transformation was edited in the link table; false when it could not be written.</summary>
        public Func<ComponentLink, LinkTransform, bool> EditLink
        {
            get => _table.EditLink;
            set => _table.EditLink = value;
        }

        public OrderView()
        {
            _world.RenderTransform = _view;

            // the board is zoomed: glyphs laid out for the screen would be scaled as bitmaps of pixels
            TextOptions.SetTextFormattingMode(_world, TextFormattingMode.Ideal);

            _band = new Rectangle
            {
                Stroke = Picked,
                StrokeThickness = 1,
                Fill = BandFill,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
            };

            var layers = new Canvas { ClipToBounds = true };
            layers.Children.Add(_world);
            _interior.RenderTransform = _view;
            _view.Changed += (_, _) => StickLabels();
            _interior.Visibility = Visibility.Collapsed;
            layers.Children.Add(_interior);
            layers.Children.Add(_band);

            _surface = new Border
            {
                Background = Dotted,
                Focusable = true,
                FocusVisualStyle = null,
                ClipToBounds = true,
                Child = layers,
            };
            _surface.MouseDown += Pressed;
            _surface.MouseMove += Dragged;
            _surface.MouseUp += Released;
            _surface.MouseRightButtonUp += GroundMenu;
            _surface.LostMouseCapture += (_, _) => EndGesture();
            _surface.MouseWheel += Wheeled;
            _surface.PreviewKeyDown += KeyPressed;
            _surface.PreviewKeyUp += KeyReleased;
            _surface.SizeChanged += (_, e) =>
            {
                // the page wider or narrower — a side panel opened or folded beside it —: the drawing keeps its centre,
                // as a page that reflows, instead of the panel eating its right side
                if (_fitted && e.PreviousSize.Width > 0 && e.WidthChanged)
                    Pan(new Vector((e.NewSize.Width - e.PreviousSize.Width) / 2, 0));
                FitOnce();
            };
            Children.Add(_surface);

            // the grid of the phases: handed to the window's right panel (PhasesPane), it neither pans nor zooms
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = _gridPanel,
            };
            _gridHead.Margin = new Thickness(0, 0, 0, 2);
            _gridHead.HorizontalAlignment = HorizontalAlignment.Left;
            _gridPanel.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetRow(scroll, 1);
            _dockArea = new Grid();
            _dockArea.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _dockArea.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _dockArea.Children.Add(_gridHead);
            _dockArea.Children.Add(scroll);

            _selectTool = Tool("Select", "V or 1: select and move the components", () => SetHand(false));
            _handTool = Tool("Hand", "H: move the view (or Space + drag, or middle click)", () => SetHand(true));
            _allLinksTool = Tool("All links", "Also show the links of the components not selected",
                () => { _allLinks = !_allLinks; ShowToggles(); Restyle(); });
            _previousStepTool = Tool("Previous step", "Show the links read from the previous step, except those of the selected component",
                () => { _showPreviousStep = !_showPreviousStep; ShowToggles(); Restyle(); });
            Children.Add(Floating(HorizontalAlignment.Left, VerticalAlignment.Top, _selectTool, _handTool,
                new Separator { Margin = new Thickness(4, 2, 4, 2) }, _allLinksTool, _previousStepTool));
            _crumb = Crumb();
            Children.Add(_crumb);
            _composer = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _composerList, Background = Board, Visibility = Visibility.Collapsed };
            _surface.AllowDrop = true;
            _surface.DragOver += PaletteOver;
            _surface.DragLeave += (_, _) => HideMark();
            _surface.Drop += PaletteDrop;
            ShowToggles();

            Children.Add(Floating(HorizontalAlignment.Left, VerticalAlignment.Bottom,
                Tool("−", "Ctrl + -: zoom out", () => ZoomAt(Centre(), 1 / 1.2)),
                Tool(_zoomText, "Ctrl + 0: back to 100 %", () => ZoomAt(Centre(), 1 / Zoom)),
                Tool("+", "Ctrl + =: zoom in", () => ZoomAt(Centre(), 1.2)),
                Tool("Fit all", "Shift + 1: fit the view to all the components", () => Fit(All(), 1.0)),
                Tool("Rearrange", "Puts each component back in its place: in its box, or at its number in the order", Relayout)));

            // the check of the definition in one line, at the bottom: a click goes to the next component concerned
            _summary = Floating(HorizontalAlignment.Center, VerticalAlignment.Bottom, _summaryDot, _summaryText);
            _summary.Padding = new Thickness(10, 5, 12, 6);
            _summary.CornerRadius = new CornerRadius(14);
            _summary.Cursor = Cursors.Hand;
            _summary.Visibility = Visibility.Collapsed;
            _summary.MouseLeftButtonDown += (_, e) =>
            {
                NextFlagged();
                e.Handled = true;
            };
            Children.Add(_summary);

            Children.Add(_table);
            // a drawer: never more than half the graph, its rows scroll beyond
            SizeChanged += (_, _) => _table.MaxHeight = Math.Max(120, ActualHeight * 0.45);

            // the table closes on any click outside it, in the window, and when the tab is left
            Loaded += (_, _) =>
            {
                var window = Window.GetWindow(this);
                if (window == null || _watched == window) return;
                window.PreviewMouseDown += ClickedSomewhere;
                _watched = window;
            };
            IsVisibleChanged += (_, e) => { if (!(bool)e.NewValue) _table.Hide(); };

            SetHand(false);
            ShowZoom();
        }

        private double Zoom => _view.Matrix.M11;

        // ------------------------------------------------------------------ what is shown

        /// <summary>
        /// The step to draw, and the component whose sheet is open. Positions, zoom and selection survive:
        /// the map is recomputed on every edit, and the board must not jump each time.
        /// </summary>
        public void Show(ComponentMap map, Component focus)
        {
            // the same map shown again — another component chosen —: the summary's walk through the components goes on
            if (!ReferenceEquals(_stepMap, map)) _nextFlagged = 0;
            _stepMap = map;
            Present();
            ShowSummary();

            // the component chosen changed: it is the selection; the same one shown again (the map redrawn) leaves alone what
            // was chosen since on the schema — the simulation, a group
            bool newFocus = focus?.Name != _lastFocus;
            _lastFocus = focus?.Name;
            if (newFocus && focus != null)
            {
                _simChosen = false;
                _selection.Clear();
                _selection.Add(focus.Name);
            }

            Rebuild();
            FitOnce();
            // a composite just made: the view goes inside it
            if (_enterAfter != null && !_byPlan && _byName != null && _byName.TryGetValue(_enterAfter, out var made) && made.Declaration.IsComposite)
            {
                _enterAfter = null;
                Enter(made);
                if (_enterNote != null) { _crumbNote.Text = "   " + _enterNote; _crumbNote.ToolTip = _enterNote; }
                _enterNote = null;
            }
        }

        private string _enterAfter, _enterNote;

        /// <summary>A right click on the ground of the graph: what can be made there.</summary>
        private void GroundMenu(object sender, MouseButtonEventArgs e)
        {
            if (_inside != null || _byPlan || Bench == null || !Bench.HasSelection) return;
            if (ComponentAt(World(e.GetPosition(_surface))) != null) return;
            var menu = new ContextMenu { PlacementTarget = _surface, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
            var make = new MenuItem { Header = "Make a composite…" };
            make.Click += (_, _) => CompositeForm();
            menu.Items.Add(make);
            menu.IsOpen = true;
            e.Handled = true;
        }

        /// <summary>
        /// A new composite: its name, its package, the components it calls — each once, in the order ticked —, its arbitrator
        /// if it allocates already. Made, the view goes inside it; refused, the form says why and nothing is left behind.
        /// </summary>
        private void CompositeForm()
        {
            TextBlock Caption(string text) => new TextBlock { Text = text, Foreground = Faint, FontSize = 11 };
            var name = new TextBox { Text = "New composite", Margin = new Thickness(0, 2, 0, 6) };
            var ticked = new List<string>();
            var components = new StackPanel();
            foreach (var m in Bench.CompositeChoices())
            {
                var box = new CheckBox
                {
                    Content = $"{m.Name}  ·  {m.PackageComponent}", Tag = m.Name, Margin = new Thickness(0, 1, 0, 1),
                    ToolTip = string.Join(" ", PackageUnits.Of(m.PackageComponent).Units.Select(u => u.Name)),
                };
                box.Checked += (_, _) => ticked.Add((string)box.Tag);
                box.Unchecked += (_, _) => ticked.Remove((string)box.Tag);
                components.Children.Add(box);
            }
            var list = new ScrollViewer { Content = components, MaxHeight = 240, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 2, 0, 6) };
            var arbitrator = new ComboBox { Margin = new Thickness(0, 2, 0, 6) };
            arbitrator.Items.Add(new ComboBoxItem { Content = "None yet (chosen with its first allocation)", Tag = "" });
            foreach (var a in Bench.ArbitratorChoices()) arbitrator.Items.Add(new ComboBoxItem { Content = a.Name, Tag = a.Name });
            arbitrator.SelectedIndex = 0;
            var why = new TextBlock { Foreground = WrongLine, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
            var make = new Button { Content = "Make", Padding = new Thickness(12, 2, 12, 2), IsDefault = true, Margin = new Thickness(0, 4, 6, 0) };
            var cancel = new Button { Content = "Cancel", Padding = new Thickness(12, 2, 12, 2), IsCancel = true, Margin = new Thickness(0, 4, 0, 0) };
            var form = new StackPanel { Margin = new Thickness(12), Width = 340 };
            foreach (var part in new UIElement[]
                     {
                         Caption("Name"), name, Caption("Calls (in the order ticked)"), list,
                         Caption("Arbitrator"), arbitrator, why, new StackPanel { Orientation = Orientation.Horizontal, Children = { make, cancel } },
                     })
                form.Children.Add(part);
            var popup = new System.Windows.Controls.Primitives.Popup
            {
                PlacementTarget = _surface, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint, StaysOpen = false,
                Child = new Border { Background = Board, BorderBrush = NodeBorder, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Child = form },
            };
            cancel.Click += (_, _) => popup.IsOpen = false;
            make.Click += (_, _) =>
            {
                why.Text = "";
                var (made, note) = Bench.MakeComposite(name.Text, ticked.ToList(), (string)((ComboBoxItem)arbitrator.SelectedItem).Tag);
                if (!made) { why.Text = note; return; }
                popup.IsOpen = false;
                _enterAfter = name.Text.Trim();
                _enterNote = note;
            };
            popup.IsOpen = true;
            name.Focus();
            name.SelectAll();
        }

        /// <summary>Another project: its components start again from the derived layout.</summary>
        public void Forget()
        {
            _planPositions.Clear();
            _planMoved.Clear();
            _orderPositions.Clear();
            _collapsed.Clear();
            _blockAt.Clear();
            _selection.Clear();
            _lastFocus = null;
            _simChosen = false;
            _fitted = false;
            _table.Hide();
        }

        /// <summary>These components selected, their links lit, the view on them: a group unfolded.</summary>
        public void Focus(IEnumerable<string> names)
        {
            _selection.Clear();
            _chosenBlocks.Clear();
            foreach (var name in names.Where(_nodes.ContainsKey)) _selection.Add(name);
            Restyle();
            if (_selection.Count > 0) Fit(Bounds(_selection), 1.0);
        }

        private void Rebuild()
        {
            _world.Children.Clear();
            _nodes.Clear();
            _tags.Clear();
            _simLinks.Clear();
            _simBlock = null;
            _simRect = Rect.Empty;
            _edges.Clear();
            _blocks.Clear();
            _boxes.Clear();
            _hovered = null;
            if (_map == null || _map.Components.Count == 0) return;
            _byName = _map.Components.ToDictionary(m => m.Name, StringComparer.Ordinal);

            if (_inside != null)
            {
                bool found = _byName.TryGetValue(_inside.Name, out var again) && again.Declaration.IsComposite;
                // a move that broke the composite: the step no longer runs it, the view stays on the order tried
                if (!found && !_byPlan && (_moving || _draft != null)) { if (!_moving) BuildInterior(); }
                else if (!found || _byPlan) Leave();
                else { _inside = again; _draft = null; BuildInterior(); }
            }

            var derived = _byPlan ? PlanDerived() : Derived();
            // in the plan's view, each component where the plan puts it — a component added or moved to another case shifts the
            // others, never lands on them —, but those moved by hand
            foreach (var m in _map.Components)
                if (_byPlan ? !_planMoved.Contains(m.Name) : !_positions.ContainsKey(m.Name)) _positions[m.Name] = derived[m.Name];

            var pairs = _map.Links
                .Where(l => l.Kind is LinkKind.ThisStep or LinkKind.PreviousStep or LinkKind.Initial)
                .SelectMany(l => l.From.Where(writer => writer != l.To).Select(writer => (Link: l, From: writer)))
                .GroupBy(x => (x.From, x.Link.To, Family: FamilyOf(x.Link)));

            foreach (var pair in pairs)
            {
                var (from, to, family) = pair.Key;
                var edge = new Edge
                {
                    From = from,
                    To = to,
                    Family = family,
                    Line = new Path
                    {
                        StrokeThickness = 1.4,
                        StrokeDashArray = Late(family) ? new DoubleCollection { 4, 3 } : null,
                        IsHitTestVisible = false,
                    },
                    Head = new Polygon { IsHitTestVisible = false },
                    Group = new Canvas(),
                    Links = pair.Select(x => x.Link).OrderBy(l => l.Key, StringComparer.Ordinal).ToList(),
                };
                edge.Hit = HitPath(edge);
                edge.Badge = Badge(edge);
                edge.Held = HeldBadge(edge);
                edge.Group.Children.Add(edge.Line);
                edge.Group.Children.Add(edge.Head);
                edge.Group.Children.Add(edge.Hit);
                if (edge.Badge != null) edge.Group.Children.Add(edge.Badge);
                edge.Group.Children.Add(edge.Held);
                _edges.Add(edge);
                _world.Children.Add(edge.Group);
            }

            // the simulation's links, under the blocks: one per component reading what it sets
            foreach (var reader in _map.Links.Where(FromSimulation).Select(l => l.To).Distinct())
            {
                var line = new Path { StrokeThickness = 1.4, StrokeDashArray = new DoubleCollection { 2, 3 }, IsHitTestVisible = false, Stroke = Picked };
                var head = new Polygon { IsHitTestVisible = false, Fill = Picked };
                _simLinks.Add((line, head, reader));
                _world.Children.Add(line);
                _world.Children.Add(head);
            }

            _sequences.Clear();
            foreach (var m in _map.Components)
            {
                var node = !_byPlan && m.Declaration.IsComposite ? CompositeNode(m) : Node(m);
                _nodes[m.Name] = node;
                _world.Children.Add(node);
            }

            _simBlock = SimulationBlock();
            _world.Children.Add(_simBlock);

            _stageRows.Clear();
            _gridPanel.Children.Clear();
            _sequencePeriod = _period;
            BuildStages();

            // what the check found, on the block's corner: red to fix, amber to check
            foreach (var m in _map.Components)
                if (_check.For(m).FirstOrDefault() is { } found)
                {
                    var tag = StateTag(found, _check.For(m).Count);
                    _tags[m.Name] = tag;
                    _world.Children.Add(tag);
                }

            // a folded group: one block where its components were
            if (_byPlan)
                foreach (var group in Folded())
                {
                    if (!_blockAt.ContainsKey(group))
                    {
                        var members = _map.Components.Where(m => HiddenIn(m.Name) == group).Select(m => _positions[m.Name]).ToList();
                        _blockAt[group] = new Point(members.Min(at => at.X), members.Min(at => at.Y));
                    }
                    var block = Block(group);
                    _blocks[group] = block;
                    _world.Children.Add(block);
                }
            _selection.RemoveWhere(name => !Shown(name));

            Place();
            Restyle();
        }

        /// <summary>
        /// The layout the order derives, as the step runs it: the graph in layers, top to bottom — a layer per level, the
        /// components that wait for nothing first, each component in the layer after the last one it waits for; in a layer, the
        /// components side by side in the order of the step. A link of the step goes down, to a later layer; a link read from
        /// the previous step goes back up, left of the layers. Only the chosen component's links are drawn, unless all are asked for.
        /// </summary>
        private Dictionary<string, Point> Derived()
        {
            var place = new Dictionary<string, Point>(StringComparer.Ordinal);
            double y = Top;
            foreach (var layer in _map.Components.GroupBy(m => m.Level).OrderBy(g => g.Key))
            {
                double x = Left + BackRoom;
                foreach (var m in layer.OrderBy(m => m.Index))
                {
                    place[m.Name] = new Point(x, y);
                    x += SizeOf(m.Name).Width + OrderGap;
                }
                y += layer.Max(m => SizeOf(m.Name).Height) + LayerGap;
            }
            return place;
        }

        /// <summary>A column of the layout, its components placed from its own corner.</summary>
        private sealed class Column
        {
            public double Width, Height;
            public readonly Dictionary<string, Point> At = new(StringComparer.Ordinal);
        }

        /// <summary>
        /// The columns side by side, in rows: as many to a row as makes the whole closest to the view's proportions,
        /// so that it fills the view rather than a strip of it.
        /// </summary>
        private Dictionary<string, Point> Pack(List<Column> columns, double gap, double rowGap)
        {
            var place = new Dictionary<string, Point>(StringComparer.Ordinal);
            if (columns.Count == 0) return place;
            double aspect = _surface.ActualWidth > 0 && _surface.ActualHeight > 0 ? _surface.ActualWidth / _surface.ActualHeight : 1.8;

            List<List<Column>> Rows(int perRow) =>
                columns.Select((c, i) => (c, i)).GroupBy(x => x.i / perRow).Select(g => g.Select(x => x.c).ToList()).ToList();
            double Score(int perRow)
            {
                var rows = Rows(perRow);
                double width = rows.Max(r => r.Sum(c => c.Width) + gap * (r.Count - 1));
                double height = rows.Sum(r => r.Max(c => c.Height)) + rowGap * (rows.Count - 1);
                return Math.Abs(Math.Log(width / Math.Max(1, height) / aspect));
            }

            int best = Enumerable.Range(1, columns.Count).OrderBy(Score).First();
            double y = Top;
            foreach (var row in Rows(best))
            {
                double x = Left;
                foreach (var column in row)
                {
                    foreach (var (name, at) in column.At) place[name] = new Point(x + at.X, y + at.Y);
                    x += column.Width + gap;
                }
                y += row.Max(c => c.Height) + rowGap;
            }
            return place;
        }

        private void Relayout()
        {
            if (_map == null) return;
            _positions.Clear();
            _blockAt.Clear();
            Rebuild();
            Home();
        }

        // ------------------------------------------------------------------ drawing

        /// <summary>Every block where its position says, every link routed between them.</summary>
        private void Place()
        {
            foreach (var (name, node) in _nodes)
            {
                Canvas.SetLeft(node, _positions[name].X);
                Canvas.SetTop(node, _positions[name].Y);
                node.Visibility = Shown(name) ? Visibility.Visible : Visibility.Collapsed;
            }
            foreach (var (name, tag) in _tags)
            {
                // over the block's top right corner, half outside it
                tag.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(tag, _positions[name].X + SizeOf(name).Width - tag.DesiredSize.Width + 6);
                Canvas.SetTop(tag, _positions[name].Y - tag.DesiredSize.Height / 2 - 1);
                tag.Visibility = Shown(name) ? Visibility.Visible : Visibility.Collapsed;
            }
            foreach (var (group, block) in _blocks)
            {
                Canvas.SetLeft(block, _blockAt[group].X);
                Canvas.SetTop(block, _blockAt[group].Y);
            }

            Boxes();
            RouteAll();
            PlaceSimulation();
            PlaceStages();
        }

        // ------------------------------------------------------------------ the phases grid, anchored under the board

        private const double GridLabel = 190;
        private const double GridRow = 19;
        private const double PhaseWidth = 18;

        /// <summary>The phases' names lean back this much from the horizontal, read bottom-up.</summary>
        private const double HeadAngle = 75;
        private static readonly Brush ChosenColumn = Rgb(0xEE, 0xF4, 0xFF);
        private static readonly Brush ChosenRow = Rgb(0xE3, 0xEC, 0xFD);
        private static readonly Brush GridLine = Rgb(0xEC, 0xEC, 0xEF);

        /// <summary>The rows of the grid, by component: the component's own row and, for a composite, a row per package.</summary>
        private readonly Dictionary<string, List<FrameworkElement>> _stageRows = new(StringComparer.Ordinal);

        /// <summary>The group headings of the Model's grid, by group: shown when one of its components is.</summary>
        private readonly Dictionary<FrameworkElement, List<string>> _groupHeads = new();

        /// <summary>The head of the grid, out of its scroll: the phases' names, a click chooses one.</summary>
        private readonly Grid _gridHead = new();
        private readonly StackPanel _gridPanel = new();
        private readonly List<Border> _columnShades = new();
        private Grid _dockArea;

        /// <summary>The grid of the phases, for the window's right panel: in the order of the step on the Graph, by group on the Model.</summary>
        public FrameworkElement PhasesPane => _dockArea;

        /// <summary>Each component's phases, first included, last excluded: the window <c>[from, until)</c> on the calendar.</summary>
        private readonly Dictionary<string, (int Start, int End)> _spans = new(StringComparer.Ordinal);

        private List<string> _stages = new();
        private List<string> _phases = new();

        /// <summary>The phase chosen on the grid's head, -1 for none: the components out of their window fade.</summary>
        private int _period = -1;
        private readonly List<TextBlock> _periodHeads = new();

        /// <summary>Out of its window on the chosen phase.</summary>
        private bool Off(string component) =>
            _period >= 0 && _spans.TryGetValue(component, out var span) && !(span.Start <= _period && _period < span.End);

        /// <summary>Stripes over a bar: the component runs, but a stage flag it reads switches what it computes.</summary>
        private static readonly Brush Switched = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 0), EndPoint = new Point(5, 5),
            SpreadMethod = GradientSpreadMethod.Repeat,
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF), 0), new GradientStop(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF), 0.45),
                new GradientStop(Colors.Transparent, 0.45), new GradientStop(Colors.Transparent, 1),
            },
        };

        /// <summary>The phases a window covers, first included, last excluded.</summary>
        private (int Start, int End) SpanOf(IEnumerable<ComponentInput> inputs)
        {
            var window = StageWindow.Of(inputs.Where(i => i.Condition).ToList());
            int start = window == null ? 0 : 1 + _stages.IndexOf(window.Value.From);
            int end = window?.Until == null ? _phases.Count : 1 + _stages.IndexOf(window.Value.Until);
            return (start, end);
        }

        /// <summary>A row of the grid's columns: the label, then a star column per phase, so that the phases share the width.</summary>
        private Grid GridOfColumns(double height)
        {
            var grid = new Grid { Height = height };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(GridLabel) });
            foreach (var _ in _phases) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PhaseWidth) });
            return grid;
        }

        /// <summary>
        /// The grid under the board, as Airflow's: a column per phase — before sowing, then from each stage to the next —,
        /// a row per component with a bar over the phases its window covers. The Graph lists the components in the order of the
        /// step, a composite's packages under it; the Model, by group. A click on a phase's head chooses it — the components
        /// out of their window fade —; a click on a row chooses its component.
        /// </summary>
        private void BuildStages()
        {
            _gridPanel.Children.Clear();
            _gridHead.Children.Clear();
            _gridHead.ColumnDefinitions.Clear();
            _stageRows.Clear();
            _groupHeads.Clear();
            _rowGroup.Clear();
            _periodHeads.Clear();
            _columnShades.Clear();
            _spans.Clear();
            var stages = StageWindow.Stages(_map.Links.Select(l => l.Key)
                .Concat(_map.Components.SelectMany(m => m.Declaration.Called.SelectMany(d => d.Inputs).Where(i => i.Condition).SelectMany(i => new[] { i.Key, i.Until })))
                .Where(k => k != null));
            _stages = stages;
            _phases = new[] { "before sowing" }.Concat(stages.Select(StageWindow.Words)).ToList();
            if (_period >= _phases.Count) _period = -1;

            // the head: the phases' names, out of the scroll
            _gridHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(GridLabel) });
            foreach (var _ in _phases) _gridHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PhaseWidth) });
            double rise = Math.Sin(HeadAngle * Math.PI / 180), lean = Math.Cos(HeadAngle * Math.PI / 180);
            double headHeight = 0;
            for (int i = 0; i < _phases.Count; i++)
            {
                var label = new TextBlock
                {
                    Text = _phases[i], FontSize = 10.5, Foreground = Faint, Padding = new Thickness(2, 1, 2, 1),
                    RenderTransform = new RotateTransform(-HeadAngle), RenderTransformOrigin = new Point(0, 1),
                    Background = Brushes.Transparent, Cursor = Cursors.Hand,
                    ToolTip = i == 0 ? "Before the crop is in the ground: only the components of every step run" : $"From {_phases[i]} to the next stage",
                };
                label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                headHeight = Math.Max(headHeight, label.DesiredSize.Width * rise + label.DesiredSize.Height * lean + 4);
                // its foot at the middle of its column, the name leaning up and to the right
                var foot = new Canvas { ClipToBounds = false };
                Canvas.SetLeft(label, PhaseWidth / 2 - label.DesiredSize.Height * 0.25);
                Canvas.SetBottom(label, 0);
                foot.Children.Add(label);
                int phase = i;
                label.MouseLeftButtonDown += (_, e) =>
                {
                    _period = _period == phase ? -1 : phase;
                    Restyle();
                    e.Handled = true;
                };
                Grid.SetColumn(foot, i + 1);
                _gridHead.Children.Add(foot);
                _periodHeads.Add(label);
            }
            _gridHead.Height = headHeight;
            // the last names lean past the last column: room for them
            double reach = _periodHeads.Select(l => l.DesiredSize.Width * lean).DefaultIfEmpty(0).Max();
            _gridHead.Margin = new Thickness(0, 0, reach, 2);

            foreach (var m in _map.Components) _spans[m.Name] = SpanOf(m.Declaration.Inputs);
            if (_byPlan)
            {
                // the Model: a heading per group, its components under it
                var order = StepGrid.Ordered(_map.Components.Select(StepGrid.CategoryOf));
                foreach (var group in _map.Components.OrderBy(m => m.Index).GroupBy(m => StepGrid.CategoryOf(m)).OrderBy(g => order.IndexOf(g.Key)))
                {
                    string title = string.IsNullOrEmpty(group.Key) ? "Other" : group.Key;
                    var head = GridOfColumns(GridRow + 4);
                    var colour = StepGrid.ColourOf(group.Key);
                    head.Children.Add(new StackPanel
                    {
                        Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 2),
                        Children =
                        {
                            Chevron("group:" + title),
                            new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(colour), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center },
                            new TextBlock { Text = title, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center },
                            new TextBlock { Text = $"  {group.Count()}", FontSize = 10.5, Foreground = Faint, VerticalAlignment = VerticalAlignment.Center },
                        },
                    });
                    _gridPanel.Children.Add(head);
                    _groupHeads[head] = group.Select(m => m.Name).ToList();
                    foreach (var m in group)
                    {
                        _rowGroup[m.Name] = "group:" + title;
                        AddRows(m, (StepGrid.ImplementedBy(m.Name) is { Length: > 0 } t ? t : m.Name), "", indent: 14);
                    }
                }
            }
            else
                foreach (var m in _map.Components.OrderBy(m => m.Index))
                    AddRows(m, m.Name, (m.Index + 1).ToString(), indent: 0);

            // the chosen phase, a shade down its column behind the rows
            foreach (var row in _gridPanel.Children.OfType<Grid>())
                for (int i = 0; i < _phases.Count; i++)
                {
                    var shade = new Border { Background = Brushes.Transparent, BorderBrush = GridLine, BorderThickness = new Thickness(1, 0, 0, 0), IsHitTestVisible = false };
                    Grid.SetColumn(shade, i + 1);
                    row.Children.Insert(0, shade);
                    _columnShades.Add(shade);
                }
        }

        /// <summary>The rows folded by their chevron: a composite's packages, a group's components.</summary>
        private readonly HashSet<string> _folded = new(StringComparer.Ordinal);

        /// <summary>The group a component's row sits under, on the Model's grid.</summary>
        private readonly Dictionary<string, string> _rowGroup = new(StringComparer.Ordinal);

        /// <summary>The rows of one component: its own, and for a composite on the Graph one per package under it.</summary>
        private void AddRows(Component m, string name, string number, double indent)
        {
            var colour = StepGrid.ColourOf(StepGrid.CategoryOf(m));
            // a stage flag read as a value, not as its window: from that stage on, it computes otherwise
            var switches = m.Declaration.Called.SelectMany(d => d.Inputs)
                .Where(i => !i.Condition && StageWindow.StageOf(i.Key) is { } st && _stages.Contains(st))
                .Select(i => 1 + _stages.IndexOf(StageWindow.StageOf(i.Key))).ToList();
            var rows = new List<FrameworkElement>();
            if (!_byPlan && m.Declaration.IsComposite)
            {
                var lanes = LanesOf(m.Declaration).Select(lane =>
                {
                    var calls = m.Declaration.Units.Where(u => (u.PartOf ?? u.Name) == lane).ToList();
                    var spans = calls.Select(u => SpanOf(u.Inputs)).ToList();
                    return (Lane: lane, Span: (spans.Min(s => s.Start), spans.Max(s => s.End)), Arbitrator: calls.Any(u => u.IsArbitrator));
                }).ToList();
                var whole = (lanes.Min(l => l.Span.Item1), lanes.Max(l => l.Span.Item2));
                _spans[m.Name] = whole;
                rows.Add(Row(m, number, name, indent, whole, -1, colour, null, false, false, fold: m.Name));
                foreach (var (lane, span, arbitrator) in lanes)
                {
                    // the arbitrator: on a phase where some of its rounds have no demand to serve, striped
                    var idle = arbitrator ? Enumerable.Range(0, _phases.Count).Where(p => IdleRounds(m.Declaration, p) > 0).ToList() : null;
                    rows.Add(Row(m, "", lane, indent + 16, span, -1, colour, idle, arbitrator, true, fold: null));
                }
            }
            else
                rows.Add(Row(m, number, name, indent, _spans[m.Name], switches.Count == 0 ? -1 : switches.Min(), colour, null, false, false, fold: null));
            _stageRows[m.Name] = rows;
            foreach (var row in rows) _gridPanel.Children.Add(row);
        }

        /// <summary>A chevron that folds or unfolds the rows under it.</summary>
        private TextBlock Chevron(string fold)
        {
            var chevron = new TextBlock
            {
                Text = _folded.Contains(fold) ? "\u25B8" : "\u25BE", Width = 14, FontSize = 10, Foreground = Faint,
                VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, Cursor = Cursors.Hand,
            };
            chevron.MouseLeftButtonDown += (_, e) =>
            {
                if (!_folded.Add(fold)) _folded.Remove(fold);
                chevron.Text = _folded.Contains(fold) ? "\u25B8" : "\u25BE";
                PlaceStages();
                e.Handled = true;
            };
            return chevron;
        }

        /// <summary>One row, as Airflow's grid: its chevron, number and name, then a cell per phase — filled where it runs,
        /// striped where it switches or idles, empty elsewhere.</summary>
        private Grid Row(Component m, string number, string name, double indent, (int Start, int End) span, int switchAt, Color colour,
            List<int> idle, bool arbitrator, bool sub, string fold)
        {
            var row = GridOfColumns(GridRow);
            row.Background = Brushes.Transparent;
            row.Cursor = Cursors.Hand;
            row.Tag = sub ? "sub" : null;
            var label = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(indent, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            label.Children.Add(fold != null ? Chevron(fold) : new FrameworkElement { Width = 14 });
            if (!sub && number.Length > 0)
                label.Children.Add(new TextBlock { Text = number, Width = 20, FontSize = 10, Foreground = Faint, VerticalAlignment = VerticalAlignment.Center });
            label.Children.Add(new TextBlock
            {
                Text = name, FontSize = sub ? 11 : 11.5, Foreground = arbitrator ? CardLook.Link : sub ? Faint : Ink,
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, ToolTip = name,
                MaxWidth = GridLabel - indent - (sub || number.Length == 0 ? 20 : 40),
            });
            row.Children.Add(label);

            var (start, end) = span;
            var on = new SolidColorBrush(Color.FromArgb(sub ? (byte)0x90 : (byte)0xE0, colour.R, colour.G, colour.B));
            var none = new SolidColorBrush(Color.FromArgb(0x0A, 0, 0, 0));
            for (int p = 0; p < _phases.Count; p++)
            {
                bool runs = start <= p && p < end;
                string tip = !runs ? null
                    : idle != null && idle.Contains(p) ? "Some of its allocations have no demand to serve on this phase: they answer 0"
                    : switchAt > 0 && p >= switchAt ? $"From {_phases[switchAt]}, a stage flag it reads switches what it computes"
                    : null;
                // a small cube per phase, as Airflow's grid
                double side = sub ? 9 : 12;
                var cell = new Border
                {
                    Width = side, Height = side, CornerRadius = new CornerRadius(2),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    Background = runs ? on : none, ToolTip = tip,
                    Child = tip != null ? new Border { Background = Switched, CornerRadius = new CornerRadius(2) } : null,
                };
                Grid.SetColumn(cell, p + 1);
                row.Children.Add(cell);
            }
            var component = m;
            row.MouseLeftButtonDown += (_, e) =>
            {
                _selection.Clear();
                _chosenBlocks.Clear();
                _selection.Add(component.Name);
                Restyle();
                Pick?.Invoke(component, e.ClickCount >= 2);
                e.Handled = true;
            };
            return row;
        }

        /// <summary>The grid shown or folded, its rows of the components shown, the chosen ones and the chosen phase marked.</summary>
        private void PlaceStages()
        {
            if (_dockArea == null) return;
            foreach (var (name, rows) in _stageRows)
                foreach (var row in rows)
                {
                    bool folded = (row.Tag as string == "sub" && _folded.Contains(name))
                                  || (_rowGroup.TryGetValue(name, out var group) && _folded.Contains(group));
                    row.Visibility = Shown(name) && !folded ? Visibility.Visible : Visibility.Collapsed;
                    if (row is Panel panel) panel.Background = _selection.Contains(name) ? ChosenRow : Brushes.Transparent;
                }
            foreach (var (head, names) in _groupHeads)
                head.Visibility = names.Any(Shown) ? Visibility.Visible : Visibility.Collapsed;
            for (int i = 0; i < _periodHeads.Count; i++)
            {
                _periodHeads[i].Foreground = i == _period ? Picked : Faint;
                _periodHeads[i].FontWeight = i == _period ? FontWeights.SemiBold : FontWeights.Normal;
                _periodHeads[i].Background = i == _period ? ChosenColumn : Brushes.Transparent;
            }
            for (int i = 0; i < _columnShades.Count; i++)
                _columnShades[i].Background = i % Math.Max(1, _phases.Count) == _period ? ChosenColumn : Brushes.Transparent;
        }

        // ------------------------------------------------------------------ a composite, unfolded: its calls in sequence

        /// <summary>The width a folded composite gives its calls, however many: a strip per package.</summary>
        private const double FoldedWidth = 320, EntryColumn = 12;

        /// <summary>The entries of a composite's step as its units run: the units of one call or one allocation together.</summary>
        private static List<List<int>> EntriesOf(IReadOnlyList<ComponentDeclaration> units)
        {
            var entries = new List<List<int>>();
            for (int i = 0; i < units.Count; i++)
            {
                if (entries.Count > 0 && units[i].EntryIndex != null && units[entries[^1][0]].EntryIndex == units[i].EntryIndex) entries[^1].Add(i);
                else entries.Add(new List<int> { i });
            }
            return entries;
        }

        /// <summary>The width of a folded composite's sequence: a column an entry, never narrower than the others.</summary>
        private static double SequenceWidth(ComponentDeclaration d) => Math.Max(FoldedWidth, EntriesOf(d.Units).Count * EntryColumn);
        private const double SeqLane = 22;
        private const double SeqLabel = 160;
        private const double SeqHead = 28;
        private const double SeqFoot = 16;

        /// <summary>The composite's lanes: a package each, in the order it is first called, the arbitrators last.</summary>
        private static List<string> LanesOf(ComponentDeclaration composite)
        {
            var units = composite.Units;
            var arbitrators = units.Where(u => u.IsArbitrator).Select(u => u.PartOf ?? u.Name).Distinct().ToList();
            return units.Select(u => u.PartOf ?? u.Name).Distinct().Where(l => !arbitrators.Contains(l)).Concat(arbitrators).ToList();
        }

        /// <summary>The size of a block: a composite on the graph is its sequence, every other block one size.</summary>
        private Size SizeOf(string component) =>
            !_byPlan && _byName != null && _byName.TryGetValue(component, out var m) && m.Declaration.IsComposite
                ? new Size(SeqLabel + SequenceWidth(m.Declaration) + 16, SeqHead + LanesOf(m.Declaration).Count * SeqLane + SeqFoot)
                : new Size(NodeWidth, NodeHeight);

        /// <summary>Whether a call runs on a phase.</summary>
        private bool RunsOn(ComponentDeclaration unit, int phase)
        {
            var (start, end) = SpanOf(unit.Inputs);
            return start <= phase && phase < end;
        }

        /// <summary>How many rounds of a composite have, on a phase, no demand written: they answer 0.</summary>
        private int IdleRounds(ComponentDeclaration composite, int phase)
        {
            var units = composite.Units;
            int idle = 0;
            for (int i = 0; i < units.Count; i++)
            {
                var round = RoundOf(units[i]);
                if (round == null || !RunsOn(units[i], phase)) continue;
                // idle: the demands' writers found, none of them called on the phase; a demand whose writer is unknown says nothing
                if (IdleRound(units, i, phase)) idle++;
            }
            return idle;
        }

        /// <summary>Whether the round called at <paramref name="i"/> has, on a phase, no demand written.</summary>
        private bool IdleRound(List<ComponentDeclaration> units, int i, int phase)
        {
            var round = RoundOf(units[i]);
            var writers = round.Demands.Select(k => units.Take(i).LastOrDefault(w => !w.IsArbitrator && w.Outputs.Contains(k))).Where(w => w != null).ToList();
            return writers.Count > 0 && writers.All(w => !RunsOn(w, phase));
        }

        private static ArbitrationRound RoundOf(ComponentDeclaration unit) =>
            unit.IsArbitrator ? unit.Rounds.FirstOrDefault(r => unit.Name.EndsWith(" · " + r.Name, StringComparison.Ordinal)) : null;

        private readonly Dictionary<string, Canvas> _sequences = new(StringComparer.Ordinal);
        private int _sequencePeriod = -2;

        /// <summary>
        /// A composite's block on the graph, unfolded as Airflow unfolds a group: a lane per package, the arbitrator's
        /// last, a column per call in the order the composite makes them. A round of the arbitrator: a filled dot on the
        /// lane whose demand it serves, a ring on each lane it draws on. On the chosen phase, a call out of its window is
        /// hollow, a round with no demand to serve answers 0, striped.
        /// </summary>
        private Border CompositeNode(Component m)
        {
            var size = SizeOf(m.Name);
            var entriesOfUnits = EntriesOf(m.Declaration.Units);
            int rounds = entriesOfUnits.Count(st => st.Any(i => RoundOf(m.Declaration.Units[i]) != null));
            var title = new TextBlock
            {
                Text = $"#{m.Index + 1}  {m.Name}", FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Ink,
            };
            var detail = new TextBlock
            {
                Text = $"   {entriesOfUnits.Count - rounds} calls · {rounds} allocations" + (m.Window == null ? "" : " · " + m.Window),
                FontSize = 11, Foreground = Faint, VerticalAlignment = VerticalAlignment.Bottom,
            };
            var sequence = new Canvas { Width = size.Width - 2, Height = size.Height - SeqHead };
            _sequences[m.Name] = sequence;
            FillSequence(m, sequence);
            var body = new Canvas();
            var head = new StackPanel { Orientation = Orientation.Horizontal, Children = { title, detail } };
            Canvas.SetLeft(head, 8);
            Canvas.SetTop(head, 5);
            var unfold = ButtonLook.Glyph("\uE740", 11);
            unfold.Foreground = Faint;
            unfold.Background = Brushes.Transparent;
            unfold.Cursor = Cursors.Hand;
            unfold.ToolTip = "Unfold: every call of the composite (double-click)";
            var component = m;
            unfold.MouseLeftButtonDown += (_, e) => { Enter(component); e.Handled = true; };
            Canvas.SetLeft(unfold, size.Width - 22);
            Canvas.SetTop(unfold, 7);
            body.Children.Add(unfold);
            Canvas.SetTop(sequence, SeqHead - 4);
            body.Children.Add(head);
            body.Children.Add(sequence);
            return new Border
            {
                Width = size.Width,
                Height = size.Height,
                CornerRadius = new CornerRadius(4),
                Background = NodeFill,
                Cursor = Cursors.SizeAll,
                ToolTip = $"#{m.Index + 1}  {m.Name}\n{(m.Window == null ? "every step" : "runs " + m.Window)}"
                          + CheckTip(m),
                Child = body,
            };
        }

        private void FillSequence(Component m, Canvas canvas)
        {
            canvas.Children.Clear();
            var units = m.Declaration.Units;
            var lanes = LanesOf(m.Declaration);
            var arbitrators = units.Where(u => u.IsArbitrator).Select(u => u.PartOf ?? u.Name).ToHashSet();
            for (int i = 0; i < lanes.Count; i++)
            {
                var label = new TextBlock
                {
                    Text = lanes[i], FontSize = 11, Width = SeqLabel - 12, TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = arbitrators.Contains(lanes[i]) ? CardLook.Link : Ink,
                };
                Canvas.SetLeft(label, 8);
                Canvas.SetTop(label, i * SeqLane + (SeqLane - 15) / 2);
                canvas.Children.Add(label);
                canvas.Children.Add(new Line
                {
                    X1 = SeqLabel - 4, X2 = canvas.Width - 4, Y1 = i * SeqLane + SeqLane / 2, Y2 = i * SeqLane + SeqLane / 2,
                    Stroke = NodeBorder, StrokeThickness = 0.5,
                });
            }
            double Mid(string lane) => lanes.IndexOf(lane) * SeqLane + SeqLane / 2;
            bool Runs(ComponentDeclaration u) => _period < 0 || RunsOn(u, _period);
            // one cube per entry of the step — a call of a package's units, an allocation —; the arbitrator's own units one each
            var entries = EntriesOf(units);
            double column = SequenceWidth(m.Declaration) / Math.Max(1, entries.Count), cube = Math.Min(9, column - 3);

            int round = 0;
            for (int c = 0; c < entries.Count; c++)
            {
                var entry = entries[c];
                var first = units[entry[0]];
                double x = SeqLabel + c * column + (column - cube) / 2, cx = x + cube / 2;
                string lane = first.PartOf ?? first.Name;
                var roundOf = entry.Select(i => RoundOf(units[i])).FirstOrDefault(r => r != null);
                if (roundOf == null)
                {
                    bool runs = entry.Any(i => Runs(units[i]));
                    var names = entry.Select(i => SplitAgain(ShortName(units[i])).Call).ToList();
                    var call = new Rectangle
                    {
                        Width = cube, Height = cube, RadiusX = 1.5, RadiusY = 1.5,
                        Fill = first.IsArbitrator ? NodeBorder : runs ? Faint : Brushes.Transparent,
                        Stroke = runs ? null : Faint, StrokeDashArray = runs ? null : new DoubleCollection { 2, 2 },
                        ToolTip = $"#{m.Index + 1}.{c + 1}  {lane}\n{string.Join(" · ", names)}" + (runs ? "" : "\nnot called on this phase"),
                    };
                    Canvas.SetLeft(call, x);
                    Canvas.SetTop(call, Mid(lane) - cube / 2);
                    canvas.Children.Add(call);
                    continue;
                }

                // an allocation: where its demands and sources were last written before it
                round++;
                int at = entry[0];
                string WriterLane(string key) =>
                    units.Take(at).LastOrDefault(w => !w.IsArbitrator && w.Outputs.Contains(key)) is { } w ? w.PartOf ?? w.Name : null;
                var demandLanes = roundOf.Demands.Select(WriterLane).Where(l => l != null).Distinct().ToList();
                var sourceLanes = roundOf.Sources.Select(WriterLane).Where(l => l != null).Distinct().ToList();
                bool idle = _period >= 0 && IdleRound(units, at, _period);
                var ys = demandLanes.Concat(sourceLanes).Append(lane).Select(Mid).ToList();
                canvas.Children.Add(new Line { X1 = cx, X2 = cx, Y1 = ys.Min(), Y2 = ys.Max(), Stroke = CardLook.Link, StrokeThickness = 1, Opacity = 0.7 });
                foreach (var l in sourceLanes) AddDot(canvas, cx, Mid(l), 5, Board, CardLook.Link);
                foreach (var l in demandLanes) AddDot(canvas, cx, Mid(l), 5.5, CardLook.Link, CardLook.Link);
                var box = new Rectangle
                {
                    Width = cube, Height = cube, RadiusX = 1.5, RadiusY = 1.5,
                    Fill = idle ? Switched : CardLook.Link, Stroke = idle ? CardLook.Link : null,
                    ToolTip = $"Allocation {round} · {roundOf.Name} · {roundOf.Rule}{(roundOf.SizedBy != null ? " by " + roundOf.SizedBy : "")}\n"
                              + "● " + string.Join(", ", roundOf.Demands) + "\n○ " + string.Join(" → ", roundOf.Sources)
                              + (idle ? "\nnothing asks on this phase: it answers 0" : ""),
                };
                Canvas.SetLeft(box, x);
                Canvas.SetTop(box, Mid(lane) - cube / 2);
                canvas.Children.Add(box);
                var number = new TextBlock { Text = round.ToString(), FontSize = 10, Foreground = CardLook.Link, Width = 14, TextAlignment = TextAlignment.Center };
                Canvas.SetLeft(number, cx - 7);
                Canvas.SetTop(number, lanes.Count * SeqLane);
                canvas.Children.Add(number);
            }
        }

        /// <summary>What the checks say of a component, short: one line each, the first five; the rest counted.</summary>
        private string CheckTip(Component m)
        {
            // a finding that lists what it is about (“Outside, it reads:” then one key a line): its first line and how many
            static string First(string says)
            {
                var lines = says.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
                if (lines.Count == 0) return "";
                return lines[0].EndsWith(":", StringComparison.Ordinal) && lines.Count > 1
                    ? $"{lines[0].TrimEnd(':')} {lines.Count - 1} value{(lines.Count > 2 ? "s" : "")} held."
                    : lines[0];
            }
            var said = _check.For(m).Select(f => First(f.Says)).Where(l => l.Length > 0).ToList();
            if (said.Count == 0) return "";
            return "\n\n" + string.Join("\n", said.Take(5).Select(l => "• " + (l.Length > 140 ? l[..139] + "…" : l)))
                   + (said.Count > 5 ? $"\n+ {said.Count - 5} more" : "");
        }

        // ------------------------------------------------------------------ inside a composite: every call, unfolded


        /// <summary>The composite opened in place of the graph, null on the graph.</summary>
        private Component _inside;
        private readonly Canvas _interior = new();
        private Rect _interiorRect = Rect.Empty;
        private int _interiorPeriod = -2;
        private Border _crumb;
        private TextBlock _crumbName;
        private TextBlock _crumbNote;

        /// <summary>The last change made inside the composite — an entry moved, an input wired —, to undo it (Ctrl+Z).</summary>
        private Action _undo;

        /// <summary>The call chosen inside: its writers and readers lit.</summary>
        private int? _interiorPicked;

        /// <summary>Where each call sits inside: its card, or its round's mark on the arbitrator's lane.</summary>
        private readonly Canvas _interiorLinks = new() { IsHitTestVisible = false };

        /// <summary>The composite opened: its calls in place of the graph, a crumb to come back.</summary>
        private void Enter(Component m)
        {
            _inside = m;
            _interiorPicked = null;
            _selection.Clear();
            _selection.Add(m.Name);
            BuildInterior();
            _world.Visibility = Visibility.Collapsed;
            _interior.Visibility = Visibility.Visible;
            _crumbName.Text = m.Name;
            _crumb.Visibility = Visibility.Visible;
            _composer.Visibility = Visibility.Visible;
            FillComposer();
            InsideChanged?.Invoke(true);
            Restyle();
            Home();
        }

        /// <summary>Back to the graph.</summary>
        private void Leave()
        {
            _inside = null;
            _interiorPicked = null;
            _interior.Children.Clear();
            _bpMark = null;
            _interiorRect = Rect.Empty;
            _interior.Visibility = Visibility.Collapsed;
            _world.Visibility = Visibility.Visible;
            if (_crumb != null) _crumb.Visibility = Visibility.Collapsed;
            if (_composer != null) { _composer.Visibility = Visibility.Collapsed; _composerList.Children.Clear(); }
            if (_crumbNote != null) _crumbNote.Text = "";
            _undo = null;
            _draft = null;
            InsideChanged?.Invoke(false);
            Home();
        }

        /// <summary>The crumb over the board, inside a composite: the graph, then the composite.</summary>
        private Border Crumb()
        {
            var back = new TextBlock { Text = "Graph", Foreground = CardLook.Link, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
            back.MouseLeftButtonDown += (_, e) => { Leave(); e.Handled = true; };
            var arrow = ButtonLook.Glyph("\uE72B", 11);
            arrow.Foreground = CardLook.Link;
            arrow.Cursor = Cursors.Hand;
            arrow.MouseLeftButtonDown += (_, e) => { Leave(); e.Handled = true; };
            _crumbName = new TextBlock { FontWeight = FontWeights.SemiBold, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center };
            _crumbNote = new TextBlock { Foreground = WrongLine, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 520, TextTrimming = TextTrimming.CharacterEllipsis };
            var crumb = Floating(HorizontalAlignment.Center, VerticalAlignment.Top, arrow, back,
                new TextBlock { Text = "  /  ", Foreground = Faint, VerticalAlignment = VerticalAlignment.Center }, _crumbName, _crumbNote);
            crumb.Visibility = Visibility.Collapsed;
            return crumb;
        }

        /// <summary>
        /// The composite's step as a blueprint, as Unreal's visual scripts read: a node per call (the units of one package
        /// called together) and per round of its arbitrator, left to right in the order the step makes them, the thick
        /// grey wire saying that order. A data wire goes from the output pin that writes a value to each input pin that
        /// reads it; orange when it is a round's answer, dashed when it is read as it stood at the previous step. What
        /// comes from outside the composite has no pin: the node's tooltip says it. The calls between two rounds stand in
        /// a frame. A click on a node lights its wires.
        /// </summary>
        private void BuildInterior()
        {
            _interior.Children.Clear();
            _bpMark = null;
            _interiorLinks.Children.Clear();
            _laneLabels.Clear();
            _bp.Clear();
            _wires.Clear();
            _interiorPeriod = _period;
            var m = _inside;
            var units = _draft ?? m.Declaration.Units;
            bool Runs(ComponentDeclaration u) => _period < 0 || RunsOn(u, _period);
            static string Tail(string key) => key.Contains('.') ? key[(key.LastIndexOf('.') + 1)..] : key;
            // a round's answer is named after what it answers: its last two words (“nitrogen_offer.given”)
            static string Pair(string key)
            {
                var parts = key.Split('.');
                return parts.Length >= 2 ? parts[^2] + "." + parts[^1] : key;
            }

            // the nodes: a round each, a call each run of consecutive units of one package
            _bpOf = new int[units.Count];
            int roundNumber = 0;
            for (int i = 0; i < units.Count; i++)
            {
                var round = RoundOf(units[i]);
                var package = units[i].PartOf ?? units[i].Name;
                // one node per entry of the package's step — its <Call>, its <Allocation> —; the arbitrator's own units apart
                if (_bp.Count > 0 && units[i].EntryIndex != null && _bp[^1].Entry == units[i].EntryIndex)
                    _bp[^1].Last = i;
                else _bp.Add(new BpNode { First = i, Last = i, Round = round, RoundNumber = round != null ? ++roundNumber : 0, Package = package, Entry = units[i].EntryIndex });
                _bpOf[i] = _bp.Count - 1;
            }
            IEnumerable<ComponentDeclaration> UnitsOf(BpNode node) => Enumerable.Range(node.First, node.Last - node.First + 1).Select(i => units[i]);
            int LastWriter(string key)
            {
                for (int w = units.Count - 1; w >= 0; w--) if (units[w].Outputs.Contains(key)) return w;
                return -1;
            }

            // the input pins, and the wires that reach them; what comes from outside counted for the tooltip
            var read = new HashSet<(int Node, string Key)>();
            for (int n = 0; n < _bp.Count; n++)
            {
                var node = _bp[n];
                var inputs = node.Round != null
                    ? node.Round.Demands.Select(k => (Key: k, Label: "demand  " + Tail(k), PreviousStep: false, Var: (string)null, Component: (string)null))
                        .Concat(node.Round.Sources.Select(k => (Key: k, Label: "source  " + Tail(k), PreviousStep: Writer(units, node.First, k) < 0, Var: (string)null, Component: (string)null)))
                        .ToList()
                    : Enumerable.Range(node.First, node.Last - node.First + 1).SelectMany(i => units[i].Inputs
                        .Where(input => !input.Condition && !input.IsConstant && !string.IsNullOrEmpty(input.Key))
                        // what an earlier unit of the same call wrote stays inside the node
                        .Where(input => input.PreviousStep || Writer(units, i, input.Key) < node.First)
                        .Select(input => (Key: input.Key, Label: string.IsNullOrWhiteSpace(input.Var) ? Tail(input.Key) : input.Var, PreviousStep: input.PreviousStep,
                                          Var: input.Var, Component: units[i].PartOf)))
                        .ToList();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var (key, label, previousStep, var, component) in inputs)
                {
                    if (!seen.Add(key + (previousStep ? "|previous" : ""))) continue;
                    int w = previousStep ? LastWriter(key) : Writer(units, node.First, key);
                    // read before any call writes it, though one does later: the order is wrong there — a red wire back
                    bool wrong = false;
                    if (w < 0 && !previousStep && LastWriter(key) > node.Last) { w = LastWriter(key); wrong = true; }
                    // from outside the composite: a pin all the same, to be wired
                    if (w < 0) { node.Outside.Add(key); node.Ins.Add(new BpPin(key, label, previousStep, var, component, Outside: true)); continue; }
                    int from = _bpOf[w];
                    node.Ins.Add(new BpPin(key, label, previousStep, var, component));
                    read.Add((from, key));
                    _wires.Add(new BpWire { From = from, To = n, Key = key, PreviousStep = previousStep, Answer = _bp[from].Round != null, Wrong = wrong });
                }
            }
            // the output pins: what a node writes that another reads
            for (int n = 0; n < _bp.Count; n++)
            {
                var node = _bp[n];
                foreach (var key in UnitsOf(node).SelectMany(u => u.Outputs).Distinct(StringComparer.Ordinal).Where(k => read.Contains((n, k))))
                {
                    var writer = UnitsOf(node).Last(u => u.Outputs.Contains(key));
                    var label = node.Round != null ? "answer  " + Pair(key)
                        : writer.OutputVariables.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : Tail(key);
                    node.Outs.Add(new BpPin(key, label, false));
                }
            }

            // where each node stands: left to right, the calls between two rounds in a frame
            var packages = _bp.Where(b => b.Round == null).Select(b => b.Package).Distinct().ToList();
            double x = 28, bottom = 0;
            int? open = null;
            var frames = new List<(int First, int Last, string Title)>();
            for (int n = 0; n < _bp.Count; n++)
            {
                var node = _bp[n];
                if (node.Round != null)
                {
                    if (open != null) frames.Add((open.Value, n - 1, $"Until allocation {node.RoundNumber} · {node.Round.Name}"));
                    open = null;
                    x += BpFrame;
                }
                else open ??= n;
                double height = BpHead + BpSub + 1 + (node.Ins.Count + node.Outs.Count) * BpRow + 8;
                node.Box = new Rect(x, BpTop + BpTitle, BpWidth, height);
                bottom = Math.Max(bottom, node.Box.Bottom);
                x += BpWidth + BpGap + (node.Round != null ? BpFrame : 0);
            }
            if (open != null && _bp.Any(b => b.Round != null)) frames.Add((open.Value, _bp.Count - 1, "After the last allocation"));
            double ground = bottom + BpFrame;
            _interiorRect = new Rect(0, 0, x, ground + 160);

            foreach (var (first, last, title) in frames)
            {
                double left = _bp[first].Box.Left - 14, right = _bp[last].Box.Right + 14;
                var frame = new Border
                {
                    Width = right - left, Height = ground - BpTop, CornerRadius = new CornerRadius(6),
                    Background = Argb(0x0A, 0x40, 0x40, 0x50), BorderBrush = Rgb(0xDD, 0xDD, 0xE2), BorderThickness = new Thickness(1),
                    Child = new TextBlock { Text = title, FontSize = 11.5, Foreground = Faint, Margin = new Thickness(10, 6, 10, 0), TextTrimming = TextTrimming.CharacterEllipsis },
                    IsHitTestVisible = false,
                };
                Place(frame, left, BpTop);
            }

            // the order: a thick grey wire from each node to the next
            for (int n = 0; n + 1 < _bp.Count; n++)
            {
                double y = _bp[n].Box.Y + BpHead / 2;
                double y2 = _bp[n + 1].Box.Y + BpHead / 2;
                _interior.Children.Add(new Line { X1 = _bp[n].Box.Right, Y1 = y, X2 = _bp[n + 1].Box.Left, Y2 = y2, Stroke = ExecWire, StrokeThickness = 3, IsHitTestVisible = false });
            }

            // the nodes
            for (int n = 0; n < _bp.Count; n++)
            {
                var node = _bp[n];
                bool runs = UnitsOf(node).Any(Runs);
                bool isRound = node.Round != null;
                var colour = isRound ? CardLook.Link : PackageInk(packages.IndexOf(node.Package));
                var panel = new StackPanel();
                var head = new DockPanel { Height = BpHead, Background = isRound ? CardLook.Link : Argb(0x1C, ((SolidColorBrush)colour).Color.R, ((SolidColorBrush)colour).Color.G, ((SolidColorBrush)colour).Color.B) };
                var unitTitle = string.Join(" · ", UnitsOf(node).Select(u => SplitAgain(ShortName(u)).Call));
                head.Children.Add(new TextBlock
                {
                    Text = isRound ? $"Allocation {node.RoundNumber} · {node.Round.Name}" : unitTitle,
                    ToolTip = isRound ? null : string.Join("\n", UnitsOf(node).Select(u => SplitAgain(ShortName(u)).Call)),
                    FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = isRound ? Brushes.White : Ink,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 6, 0), TextTrimming = TextTrimming.CharacterEllipsis,
                });
                panel.Children.Add(head);
                // under the title, the package the units are of; a round, its rule
                var subtitle = isRound
                    ? node.Round.Rule + (node.Round.SizedBy != null ? " by " + Tail(node.Round.SizedBy) : "")
                    : node.Package;
                panel.Children.Add(new TextBlock
                {
                    Text = subtitle, FontSize = 10.5, Foreground = Faint, Height = BpSub, Margin = new Thickness(8, 1, 8, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
                int at = n;
                foreach (var pin in node.Ins)
                {
                    var row = PinRow(pin, true, PinTip(units, node, pin));
                    if (pin.Var != null && WireInput != null) Wirable(row, at, pin);
                    panel.Children.Add(row);
                }
                foreach (var pin in node.Outs)
                    panel.Children.Add(PinRow(pin, false, pin.Key));
                var card = new Border
                {
                    Width = node.Box.Width, Height = node.Box.Height, CornerRadius = new CornerRadius(5), ClipToBounds = true,
                    Background = Board, BorderBrush = isRound ? CardLook.Link : NodeBorder, BorderThickness = new Thickness(1),
                    Child = panel, Cursor = Cursors.Hand, Opacity = runs ? 1 : 0.55,
                    ToolTip = node.Outside.Count == 0 ? null
                        : $"{node.Outside.Count} value{(node.Outside.Count > 1 ? "s" : "")} from outside the composite:\n  " + string.Join("\n  ", node.Outside),
                };
                int index = n;
                card.MouseLeftButtonDown += (_, e) =>
                {
                    _bpPress = (index, e.GetPosition(_interior), false);
                    card.CaptureMouse();
                    e.Handled = true;
                };
                card.MouseMove += (_, e) => DragNode(e.GetPosition(_interior));
                card.MouseLeftButtonUp += (_, e) =>
                {
                    DropNode(e.GetPosition(_interior));
                    card.ReleaseMouseCapture();
                    e.Handled = true;
                };
                card.LostMouseCapture += (_, _) => { if (_bpPress is { Dragging: true }) BuildInterior(); _bpPress = null; };
                if (node.Entry != null) card.Cursor = Cursors.SizeWE;
                card.MouseRightButtonUp += (_, e) =>
                {
                    var menu = NodeMenu(index);
                    if (menu.Items.Count > 0) { menu.PlacementTarget = card; menu.IsOpen = true; }
                    e.Handled = true;
                };
                Place(card, node.Box.X, node.Box.Y);
                node.Card = card;

                // the pins' places, on the card's edges
                double py = node.Box.Y + BpHead + BpSub + 1 + BpRow / 2;
                foreach (var pin in node.Ins) { node.InAt[pin.Key + (pin.PreviousStep ? "|previous" : "")] = new Point(node.Box.Left, py); py += BpRow; }
                foreach (var pin in node.Outs) { node.OutAt[pin.Key] = new Point(node.Box.Right, py); py += BpRow; }
                // the order's pins, on the head
                ExecPin(node.Box.Left, node.Box.Y + BpHead / 2);
                ExecPin(node.Box.Right - 7, node.Box.Y + BpHead / 2);
            }

            // the data wires, under the pins' dots: square, as a circuit's — to the next node across the gap between them,
            // further or back along a channel under the row, each wire on its own lane
            var leaving = new Dictionary<int, int>();
            var arriving = new Dictionary<int, int>();
            int channel = 0;
            double rowBottom = _bp.Count == 0 ? 0 : _bp.Max(x => x.Box.Bottom);
            int Lane(Dictionary<int, int> lanes, int node) => lanes[node] = lanes.TryGetValue(node, out var k) ? k + 1 : 0;
            foreach (var wire in _wires)
            {
                var from = _bp[wire.From];
                var to = _bp[wire.To];
                if (!from.OutAt.TryGetValue(wire.Key, out var a) || !to.InAt.TryGetValue(wire.Key + (wire.PreviousStep ? "|previous" : ""), out var b)) continue;
                double outX = a.X + 8 + Lane(leaving, wire.From) % 6 * 4;
                double inX = b.X - 8 - Lane(arriving, wire.To) % 6 * 4;
                var points = new List<Point> { a };
                if (wire.To == wire.From + 1 && b.X > a.X)
                {
                    double cross = Math.Min(outX, inX);
                    points.AddRange(new[] { new Point(cross, a.Y), new Point(cross, b.Y) });
                }
                else
                {
                    double low = rowBottom + 18 + channel++ % 14 * 6;
                    points.AddRange(new[] { new Point(outX, a.Y), new Point(outX, low), new Point(inX, low), new Point(inX, b.Y) });
                }
                points.Add(b);
                var figure = Square(points, 5);
                wire.Path = new Path
                {
                    Data = new PathGeometry(new[] { figure }), StrokeThickness = 1.6, IsHitTestVisible = false,
                    Stroke = wire.Wrong ? WrongLine : wire.PreviousStep ? PreviousStepLine : wire.Answer ? AnswerWire : DataWire,
                    StrokeDashArray = wire.PreviousStep ? new DoubleCollection { 4, 3 } : null,
                };
                _interiorLinks.Children.Add(wire.Path);
                AddDot(_interior, a.X, a.Y, 7, (Brush)wire.Path.Stroke, Board);
                AddDot(_interior, b.X, b.Y, 7, (Brush)wire.Path.Stroke, Board);
            }
            _interior.Children.Insert(0, _interiorLinks);
            PaintInterior();
        }

        private const double BpWidth = 230, BpHead = 24, BpSub = 17, BpRow = 18, BpGap = 54, BpFrame = 18, BpTop = 56, BpTitle = 26;
        private static readonly Brush ExecWire = Rgb(0x9A, 0x9A, 0xA3);
        private static readonly Brush DataWire = Rgb(0x7F, 0x77, 0xDD);
        private static readonly Brush AnswerWire = Rgb(0xD8, 0x5A, 0x30);

        private sealed record BpPin(string Key, string Label, bool PreviousStep, string Var = null, string Component = null, bool Outside = false);

        /// <summary>A node of the blueprint: a call — consecutive units of one package — or a round of the arbitrator.</summary>
        private sealed class BpNode
        {
            public int First, Last, RoundNumber;
            public int? Entry;
            public ArbitrationRound Round;
            public string Package = "";
            public Rect Box;
            public Border Card;
            public readonly List<BpPin> Ins = new(), Outs = new();
            public readonly List<string> Outside = new();
            public readonly Dictionary<string, Point> InAt = new(StringComparer.Ordinal), OutAt = new(StringComparer.Ordinal);
        }

        private sealed class BpWire
        {
            public int From, To;
            public string Key;
            public bool PreviousStep, Answer, Wrong;
            public Path Path;
        }

        private readonly List<BpNode> _bp = new();

        /// <summary>The bench a composite's step is edited through: its entries, its rounds, its wires.</summary>
        public ComponentBench Bench { get; set; }

        // ------------------------------------------------------------------ the palette: calls and rounds added to the step

        private ScrollViewer _composer;
        private readonly StackPanel _composerList = new() { Margin = new Thickness(10, 4, 10, 10) };
        private const string PaletteFormat = "mosaic-palette";

        /// <summary>
        /// The side section of a composite, in place of the details: what can be added to its step — a round, a call of
        /// each package of its composition, dragged onto the row —, then the node chosen: what it reads, from where, and
        /// what it writes.
        /// </summary>
        public FrameworkElement ComposerPane => _composer;

        private TextBlock Heading(string text) => new()
        {
            Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Ink, Margin = new Thickness(0, 10, 0, 4),
        };

        private void FillComposer()
        {
            _composerList.Children.Clear();
            if (_inside == null) return;
            _composerList.Children.Add(Heading("Add to the step"));
            if (Bench != null)
            {
                var items = new WrapPanel();
                items.Children.Add(PaletteItem("+ Allocation", "Drag onto the row where the allocation goes: its rule, a first demand and a first source",
                    "allocation", CardLook.Link, Brushes.White));
                var packages = _bp.Where(b => b.Round == null).Select(b => b.Package).Distinct().ToList();
                foreach (var (model, component, its) in Bench.StepParticipants(_inside.Name))
                {
                    var ink = (SolidColorBrush)PackageInk(packages.IndexOf(component) is int i and >= 0 ? i : packages.Count);
                    items.Children.Add(PaletteItem("+ " + component, $"Drag onto the row where the call goes: {model}, all its units or one\n" + string.Join("\n", its),
                        "call:" + model, Argb(0x1C, ink.Color.R, ink.Color.G, ink.Color.B), Ink));
                }
                _composerList.Children.Add(items);
            }

            if (_interiorPicked is not int n || n >= _bp.Count) return;
            var node = _bp[n];
            var units = _draft ?? _inside.Declaration.Units;
            var chosen = Enumerable.Range(node.First, node.Last - node.First + 1).Select(i => units[i]).ToList();
            _composerList.Children.Add(Heading(node.Round != null ? $"Allocation {node.RoundNumber} · {node.Round.Name}"
                : string.Join(" · ", chosen.Select(u => SplitAgain(ShortName(u)).Call))));
            _composerList.Children.Add(new TextBlock
            {
                Text = node.Round != null ? node.Round.Rule : node.Package, Foreground = Faint, FontSize = 11, Margin = new Thickness(0, -2, 0, 4),
            });
            void Lines(string title, IEnumerable<(string Left, string Right, Brush Ink)> rows)
            {
                var list = rows.ToList();
                if (list.Count == 0) return;
                _composerList.Children.Add(new TextBlock { Text = title, Foreground = Faint, FontSize = 11, Margin = new Thickness(0, 6, 0, 2) });
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                foreach (var (left, right, ink) in list)
                {
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    var l = new TextBlock { Text = left, FontFamily = new FontFamily("Consolas"), FontSize = 11, Foreground = Ink, Margin = new Thickness(0, 1, 10, 1) };
                    var r = new TextBlock { Text = right, FontSize = 11, Foreground = ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1) };
                    Grid.SetRow(l, grid.RowDefinitions.Count - 1);
                    Grid.SetRow(r, grid.RowDefinitions.Count - 1);
                    Grid.SetColumn(r, 1);
                    grid.Children.Add(l);
                    grid.Children.Add(r);
                }
                _composerList.Children.Add(grid);
            }
            string From(BpPin pin)
            {
                if (pin.Outside) return "outside the composite";
                var wire = _wires.FirstOrDefault(w => w.To == n && w.Key == pin.Key && w.PreviousStep == pin.PreviousStep);
                if (wire == null) return pin.Key;
                var source = _bp[wire.From];
                var who = source.Round != null ? $"allocation {source.Round.Name}" : source.Package;
                return who + (pin.PreviousStep ? ", previous step" : "") + (wire.Wrong ? " — read before it is written" : "");
            }
            if (node.Round != null)
            {
                Lines("Ranks", node.Round.Demands.Select(k => (k.Split('.').Last(), k, Faint)));
                Lines("Draws on", node.Round.Sources.Select(k => (k.Split('.').Last(), k, Faint)));
            }
            Lines("Reads", node.Ins.Where(p => node.Round == null).Select(p => (p.Label, From(p),
                p.Outside ? Faint : _wires.Any(w => w.To == n && w.Key == p.Key && w.Wrong) ? WrongLine : Ink)));
            Lines("Writes", chosen.SelectMany(u => u.Outputs.Select(k => (u.OutputVariables.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v) ? v : k, k, Faint)))
                .GroupBy(x => x.Item2).Select(g => g.First()));
        }

        private FrameworkElement PaletteItem(string text, string tip, string tag, Brush fill, Brush ink)
        {
            var item = new Border
            {
                Background = fill, CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(2),
                Cursor = Cursors.SizeAll, ToolTip = tip,
                Child = new TextBlock { Text = text, FontSize = 11.5, Foreground = ink },
            };
            Point? pressed = null;
            item.MouseLeftButtonDown += (_, e) => { pressed = e.GetPosition(item); e.Handled = true; };
            item.MouseLeftButtonUp += (_, _) => pressed = null;
            item.MouseMove += (_, e) =>
            {
                if (pressed == null || e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(item) - pressed.Value).Length < 4) return;
                pressed = null;
                DragDrop.DoDragDrop(item, new DataObject(PaletteFormat, tag), DragDropEffects.Copy);
                HideMark();
            };
            return item;
        }

        private void PaletteOver(object sender, DragEventArgs e)
        {
            if (_inside == null || !e.Data.GetDataPresent(PaletteFormat)) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
            e.Effects = DragDropEffects.Copy;
            MarkGap(-1, e.GetPosition(_interior).X);
            e.Handled = true;
        }

        private void PaletteDrop(object sender, DragEventArgs e)
        {
            HideMark();
            if (_inside == null || Bench == null || e.Data.GetData(PaletteFormat) is not string tag) return;
            int gap = GapAt(-1, e.GetPosition(_interior).X);
            int at = EntryAt(gap);
            e.Handled = true;
            if (tag == "allocation") { RoundForm(gap, at); return; }
            var model = tag["call:".Length..];
            var participant = Bench.StepParticipants(_inside.Name).FirstOrDefault(p => p.Model == model);
            if (participant.Units == null) return;
            // all its units, or one: the step calls what it says
            var menu = new ContextMenu { PlacementTarget = _surface, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
            menu.Items.Add(new MenuItem { Header = $"Call {model}:", IsEnabled = false });
            var all = new MenuItem { Header = "All its units", ToolTip = string.Join(" ", participant.Units) };
            all.Click += (_, _) => Edit(() => Bench.AddStepCall(_inside.Name, at, model, participant.Units));
            menu.Items.Add(all);
            menu.Items.Add(new Separator());
            foreach (var unit in participant.Units)
            {
                var one = new MenuItem { Header = unit };
                one.Click += (_, _) => Edit(() => Bench.AddStepCall(_inside.Name, at, model, new[] { unit }));
                menu.Items.Add(one);
            }
            menu.IsOpen = true;
        }

        /// <summary>What the composite's calls write, by package: what a round can rank or draw on.</summary>
        private List<(string Key, string Package, string Label, int Node)> Written()
        {
            var units = _draft ?? _inside.Declaration.Units;
            var result = new List<(string, string, string, int)>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = units.Count - 1; i >= 0; i--)
            {
                var u = units[i];
                if (u.IsArbitrator) continue;
                foreach (var key in u.Outputs.Where(seen.Add))
                    result.Add((key, u.PartOf ?? u.Name, u.OutputVariables.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : key, _bpOf[i]));
            }
            return result.OrderBy(r => r.Item2, StringComparer.Ordinal).ThenBy(r => r.Item3, StringComparer.Ordinal).ToList();
        }

        /// <summary>A menu of what the calls write, a submenu per package: <paramref name="chosen"/> takes the key and its node.</summary>
        private MenuItem WrittenMenu(string header, Action<string, int> chosen)
        {
            var menu = new MenuItem { Header = header };
            foreach (var package in Written().GroupBy(w => w.Package))
            {
                var sub = new MenuItem { Header = package.Key };
                foreach (var (key, _, label, node) in package)
                {
                    var item = new MenuItem { Header = label, ToolTip = key };
                    item.Click += (_, _) => chosen(key, node);
                    sub.Items.Add(item);
                }
                menu.Items.Add(sub);
            }
            return menu;
        }

        /// <summary>A node's menu: take its entry out of the step; for a round, add or take out a demand or a source.</summary>
        private ContextMenu NodeMenu(int n)
        {
            var menu = new ContextMenu();
            var node = _bp[n];
            if (Bench == null || node.Entry is not int entry) return menu;
            if (node.Round != null)
            {
                menu.Items.Add(WrittenMenu("Add a demand", (key, _) => Edit(() => Bench.AddToStepRound(_inside.Name, entry, "Demand", key, false))));
                menu.Items.Add(WrittenMenu("Add a source", (key, from) => Edit(() => Bench.AddToStepRound(_inside.Name, entry, "Source", key, from >= n))));
                var demands = node.Round.Demands.Select(k => (Kind: "Demand", Key: k)).Concat(node.Round.Sources.Select(k => (Kind: "Source", Key: k))).ToList();
                if (demands.Count > 0)
                {
                    var take = new MenuItem { Header = "Take out" };
                    foreach (var (kind, key) in demands)
                    {
                        var item = new MenuItem { Header = $"{kind.ToLowerInvariant()}  {key}" };
                        item.Click += (_, _) => Edit(() => Bench.RemoveFromStepRound(_inside.Name, entry, kind, key));
                        take.Items.Add(item);
                    }
                    menu.Items.Add(take);
                }
                menu.Items.Add(new Separator());
            }
            var remove = new MenuItem { Header = "Remove from the step", InputGestureText = "Del" };
            remove.Click += (_, _) => Edit(() => Bench.RemoveEntry(_inside.Name, entry));
            menu.Items.Add(remove);
            return menu;
        }

        /// <summary>
        /// A new round, before the node at <paramref name="gap"/>: its name, its rule, the demand it first ranks and the
        /// source it first draws on — at the previous step when what writes it comes later.
        /// </summary>
        private void RoundForm(int gap, int at)
        {
            var written = Written();
            ComboBox Pick(IEnumerable<(string Key, string Package, string Label, int Node)> items)
            {
                var box = new ComboBox { Margin = new Thickness(0, 2, 0, 6), MinWidth = 260 };
                foreach (var w in items) box.Items.Add(new ComboBoxItem { Content = $"{w.Package} › {w.Label}", Tag = w, ToolTip = w.Key });
                return box;
            }
            var name = new TextBox { Text = $"Allocation {_bp.Count(b => b.Round != null) + 1}", Margin = new Thickness(0, 2, 0, 6) };
            var rule = new ComboBox { Margin = new Thickness(0, 2, 0, 6), ItemsSource = new[] { "priority", "proRata" }, SelectedIndex = 0 };
            var demand = Pick(written.Where(w => w.Node < gap));
            var source = Pick(written);
            // its first allocation: the composite names the arbitrator that decides it
            ComboBox decides = null;
            if (!Bench.HasArbitrator(_inside.Name))
            {
                decides = new ComboBox { Margin = new Thickness(0, 2, 0, 6) };
                foreach (var a in Bench.ArbitratorChoices()) decides.Items.Add(new ComboBoxItem { Content = a.Name, Tag = a.Name });
                decides.SelectedIndex = decides.Items.Count == 1 ? 0 : -1;
            }
            var add = new Button { Content = "Add", Padding = new Thickness(12, 2, 12, 2), IsDefault = true, Margin = new Thickness(0, 4, 6, 0) };
            var cancel = new Button { Content = "Cancel", Padding = new Thickness(12, 2, 12, 2), IsCancel = true, Margin = new Thickness(0, 4, 0, 0) };
            TextBlock Caption(string text) => new TextBlock { Text = text, Foreground = Faint, FontSize = 11 };
            var form = new StackPanel { Margin = new Thickness(12), Width = 300 };
            foreach (var part in new UIElement[]
                     {
                         decides == null ? null : Caption("Arbitrator"), decides,
                         Caption("Name"), name, Caption("Rule"), rule, Caption("Demand it ranks (written before it)"), demand,
                         Caption("Source it draws on"), source, new StackPanel { Orientation = Orientation.Horizontal, Children = { add, cancel } },
                     })
                if (part != null) form.Children.Add(part);
            var popup = new System.Windows.Controls.Primitives.Popup
            {
                PlacementTarget = _surface, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint, StaysOpen = false,
                Child = new Border { Background = Board, BorderBrush = NodeBorder, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Child = form },
            };
            cancel.Click += (_, _) => popup.IsOpen = false;
            add.Click += (_, _) =>
            {
                if (demand.SelectedItem is not ComboBoxItem { Tag: ValueTuple<string, string, string, int> d }
                    || source.SelectedItem is not ComboBoxItem { Tag: ValueTuple<string, string, string, int> sr }
                    || string.IsNullOrWhiteSpace(name.Text)) return;
                if (decides != null && decides.SelectedItem is not ComboBoxItem) return;
                popup.IsOpen = false;
                var arbitrator = (decides?.SelectedItem as ComboBoxItem)?.Tag as string;
                Edit(() => Bench.AddStepRound(_inside.Name, at, name.Text.Trim(), (string)rule.SelectedItem, d.Item1, sr.Item1, sr.Item4 >= gap, arbitrator));
            };
            popup.IsOpen = true;
            name.Focus();
            name.SelectAll();
        }

        /// <summary>A change of the composite's step through the bench: drawn again as the step now runs it, undone by Ctrl+Z.</summary>
        private void Edit(Func<(Action Undo, string Note)> change)
        {
            if (_inside == null || Bench == null) return;
            var before = _draft ?? _inside.Declaration.Units;
            _moving = true;
            (Action undo, string note) = (null, null);
            try { (undo, note) = change(); }
            finally { _moving = false; }
            if (undo == null) { _crumbNote.Text = "   " + note; _crumbNote.ToolTip = note; BuildInterior(); return; }
            _undo = () =>
            {
                _moving = true;
                try { undo(); }
                finally { _moving = false; }
                AfterChange(before, null);
            };
            AfterChange(before, note);
            FillComposer();
        }

        /// <summary>An input pin pressed to be wired: its node, the pin, the wire drawn to the mouse.</summary>
        private (int Node, BpPin Pin, Point From)? _wiring;
        private Path _wireDraft;

        /// <summary>
        /// An input pin of a call: pressed and dragged onto another node, a menu offers what that node writes — its
        /// outputs, a round's answers —; the one chosen is what the input now reads, at the previous step when the node
        /// comes after. A drag, not a click: the card under it is not picked.
        /// </summary>
        private void Wirable(FrameworkElement row, int node, BpPin pin)
        {
            row.Cursor = Cursors.Cross;
            row.MouseLeftButtonDown += (_, e) =>
            {
                var box = _bp[node].Box;
                var anchor = _bp[node].InAt.TryGetValue(pin.Key + (pin.PreviousStep ? "|previous" : ""), out var a) ? a : new Point(box.Left, box.Top + BpHead);
                _wiring = (node, pin, anchor);
                row.CaptureMouse();
                e.Handled = true;
            };
            row.MouseMove += (_, e) =>
            {
                if (_wiring is not { } w) return;
                var at = e.GetPosition(_interior);
                if (_wireDraft == null)
                {
                    if ((at - w.From).Length < 6) return;
                    _wireDraft = new Path { Stroke = Picked, StrokeThickness = 2, StrokeDashArray = new DoubleCollection { 3, 2 }, IsHitTestVisible = false };
                    _interior.Children.Add(_wireDraft);
                }
                var figure = new PathFigure { StartPoint = at };
                figure.Segments.Add(new BezierSegment(new Point(at.X + 60, at.Y), new Point(w.From.X - 60, w.From.Y), w.From, true));
                _wireDraft.Data = new PathGeometry(new[] { figure });
            };
            row.MouseLeftButtonUp += (_, e) =>
            {
                row.ReleaseMouseCapture();
                e.Handled = true;
                if (_wiring is not { } w) return;
                _wiring = null;
                bool dragged = _wireDraft != null;
                if (_wireDraft != null) { _interior.Children.Remove(_wireDraft); _wireDraft = null; }
                if (!dragged) { _interiorPicked = _interiorPicked == w.Node ? null : w.Node; PaintInterior(); return; }
                var at = e.GetPosition(_interior);
                int source = _bp.FindIndex(b => b.Box.Contains(at));
                if (source < 0 || source == w.Node) return;
                SourcesMenu(w.Node, w.Pin, source).IsOpen = true;
            };
        }

        /// <summary>What a node writes that the pin could read: a call's outputs, a round's answers.</summary>
        private ContextMenu SourcesMenu(int node, BpPin pin, int source)
        {
            var units = _draft ?? _inside.Declaration.Units;
            var from = _bp[source];
            var menu = new ContextMenu { PlacementTarget = _surface, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
            bool previousStep = from.Round == null && source > node;
            menu.Items.Add(new MenuItem
            {
                Header = $"{pin.Var} reads{(previousStep ? ", at the previous step," : "")} from {(from.Round != null ? "allocation " + from.Round.Name : from.Package)}:",
                IsEnabled = false,
            });
            var written = Enumerable.Range(from.First, from.Last - from.First + 1)
                .SelectMany(i => units[i].Outputs.Select(k => (Key: k, Unit: units[i]))).GroupBy(x => x.Key).Select(g => g.Last()).ToList();
            foreach (var (key, unit) in written)
            {
                var label = from.Round != null ? "answer  " + string.Join(".", key.Split('.').TakeLast(2))
                    : unit.OutputVariables.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : key;
                var item = new MenuItem { Header = label, ToolTip = key, IsChecked = key == pin.Key && previousStep == pin.PreviousStep };
                item.Click += (_, _) => Wire(pin, key, previousStep);
                menu.Items.Add(item);
            }
            if (written.Count == 0) menu.Items.Add(new MenuItem { Header = "(writes nothing)", IsEnabled = false });
            return menu;
        }

        private void Wire(BpPin pin, string key, bool previousStep)
        {
            if (_inside == null || WireInput == null || (key == pin.Key && previousStep == pin.PreviousStep)) return;
            var before = _draft ?? _inside.Declaration.Units;
            _moving = true;
            (Action undo, string note) = (null, null);
            try { (undo, note) = WireInput(_inside.Name, pin.Component, pin.Var, pin.Key, pin.PreviousStep, key, previousStep); }
            finally { _moving = false; }
            if (undo == null) { _crumbNote.Text = "   " + note; _crumbNote.ToolTip = note; BuildInterior(); return; }
            _undo = () =>
            {
                _moving = true;
                try { undo(); }
                finally { _moving = false; }
                AfterChange(before, null);
            };
            // the input as now wired, in the order drawn
            AfterChange(before.Select(u =>
            {
                if (u.PartOf != pin.Component || !u.Inputs.Any(i => i.Var == pin.Var && i.Key == pin.Key)) return u;
                var copy = u.Copy();
                copy.Inputs = u.Inputs.Select(i => i.Var == pin.Var && i.Key == pin.Key && i.PreviousStep == pin.PreviousStep ? i with { Key = key, PreviousStep = previousStep } : i).ToList();
                return copy;
            }).ToList(), note);
        }

        /// <summary>
        /// After a change made inside: the composite as the step now runs it, or — the step refusing it — as it was drawn,
        /// with why the step refuses it in the crumb.
        /// </summary>
        private void AfterChange(List<ComponentDeclaration> drawn, string note)
        {
            Component again = null;
            bool runs = _byName != null && _byName.TryGetValue(_inside.Name, out again) && again.Declaration.IsComposite;
            _crumbNote.Text = note == null ? "" : "   " + note;
            _crumbNote.ToolTip = note;
            if (runs) { _inside = again; _draft = null; }
            else _draft = drawn;
            BuildInterior();
        }

        /// <summary>The node pressed: where, and whether it is being dragged.</summary>
        private (int Node, Point At, bool Dragging)? _bpPress;
        private Line _bpMark;

        /// <summary>Where a node dropped at <paramref name="x"/> would go: before the node of that index, the others counted.</summary>
        private int GapAt(int dragged, double x) =>
            Enumerable.Range(0, _bp.Count).Count(k => k != dragged && _bp[k].Box.Left + _bp[k].Box.Width / 2 < x);

        private void DragNode(Point at)
        {
            if (_bpPress is not { } press) return;
            var node = _bp[press.Node];
            if (!press.Dragging)
            {
                if (node.Entry == null || (at - press.At).Length < 6) return;
                _bpPress = press with { Dragging = true };
                Panel.SetZIndex(node.Card, 100);
                node.Card.Opacity = 0.85;
            }
            Canvas.SetLeft(node.Card, node.Box.X + at.X - press.At.X);
            Canvas.SetTop(node.Card, node.Box.Y + at.Y - press.At.Y);
            MarkGap(press.Node, at.X);
        }

        /// <summary>The blue mark where a node dropped at <paramref name="x"/> would go, the node <paramref name="dragged"/> left out (-1: a new one).</summary>
        private int MarkGap(int dragged, double x)
        {
            if (_bpMark == null)
            {
                _bpMark = new Line { Stroke = Picked, StrokeThickness = 3, IsHitTestVisible = false };
                _interior.Children.Add(_bpMark);
            }
            var others = Enumerable.Range(0, _bp.Count).Where(k => k != dragged).ToList();
            int gap = GapAt(dragged, x);
            double at = others.Count == 0 ? 28
                     : gap == 0 ? _bp[others[0]].Box.Left - BpGap / 2
                     : gap >= others.Count ? _bp[others[^1]].Box.Right + BpGap / 2
                     : (_bp[others[gap - 1]].Box.Right + _bp[others[gap]].Box.Left) / 2;
            _bpMark.X1 = _bpMark.X2 = at;
            _bpMark.Y1 = BpTop;
            _bpMark.Y2 = BpTop + BpTitle + (_bp.Count == 0 ? 120 : _bp.Max(b => b.Box.Height)) + BpFrame;
            return gap;
        }

        private void HideMark()
        {
            if (_bpMark != null) _interior.Children.Remove(_bpMark);
            _bpMark = null;
        }

        /// <summary>The entry of the step a new one goes before, at a gap of the row: the next node's, the end when none.</summary>
        private int EntryAt(int gap)
        {
            var next = _bp.Skip(gap).Select(b => b.Entry).FirstOrDefault(s => s != null);
            return next ?? _bp.Where(b => b.Entry != null).Select(b => b.Entry.Value).DefaultIfEmpty(-1).Max() + 1;
        }

        /// <summary>
        /// A node let go: a click picks it; a drag moves its entry of the package's step before the entry of the node it
        /// lands before — the step's file rewritten, the composite drawn again from it.
        /// </summary>
        private void DropNode(Point at)
        {
            if (_bpPress is not { } press) return;
            _bpPress = null;
            if (!press.Dragging)
            {
                _interiorPicked = _interiorPicked == press.Node ? null : press.Node;
                PaintInterior();
                return;
            }
            int from = _bp[press.Node].Entry.Value;
            var others = Enumerable.Range(0, _bp.Count).Where(k => k != press.Node).ToList();
            int gap = GapAt(press.Node, at.X);
            // the entry it lands before, counted once its own is taken out; the end when none follows
            var next = others.Skip(gap).Select(k => _bp[k].Entry).FirstOrDefault(s => s != null && s != from);
            int entries = _bp.Where(b => b.Entry != null).Select(b => b.Entry.Value).Distinct().Count();
            int to = next == null ? entries - 1 : next.Value > from ? next.Value - 1 : next.Value;
            Move(from, to, true);
        }

        /// <summary>The calls in the order a move makes: each entry's calls where it now stands, the arbitrator's own with the entry they precede.</summary>
        private static List<ComponentDeclaration> Reordered(List<ComponentDeclaration> units, int from, int to)
        {
            int Moved(int entry) =>
                entry == from ? to
                : from < to && entry > from && entry <= to ? entry - 1
                : from > to && entry >= to && entry < from ? entry + 1
                : entry;
            var keyed = new List<(double Key, int At, ComponentDeclaration Unit)>();
            for (int i = 0; i < units.Count; i++)
            {
                // the arbitrator's own: with the entry that follows them, the end of the day after the last
                var next = units.Skip(i).FirstOrDefault(u => u.EntryIndex != null)?.EntryIndex;
                double key = units[i].EntryIndex is int s ? Moved(s) : next is int n ? Moved(n) - 0.5 : double.MaxValue;
                keyed.Add((key, i, units[i]));
            }
            return keyed.OrderBy(k => k.Key).ThenBy(k => k.At).Select(k =>
            {
                var copy = k.Unit.Copy();
                if (copy.EntryIndex is int s) copy.EntryIndex = Moved(s);
                return copy;
            }).ToList();
        }

        private void Move(int from, int to, bool remember)
        {
            if (from == to || _inside == null || MoveEntry == null) { BuildInterior(); return; }
            var before = _draft ?? _inside.Declaration.Units;
            _moving = true;
            (bool moved, string note) = (false, null);
            try { (moved, note) = MoveEntry(_inside.Name, from, to); }
            finally { _moving = false; }
            _crumbNote.Text = note == null ? "" : "   " + note;
            _crumbNote.ToolTip = note;
            if (!moved) { BuildInterior(); return; }
            _undo = remember ? () => Move(to, from, false) : null;
            if (note != null) _draft = Reordered(before, from, to);
            else
            {
                _draft = null;
                if (_byName != null && _byName.TryGetValue(_inside.Name, out var again) && again.Declaration.IsComposite) _inside = again;
            }
            BuildInterior();
        }
        private readonly List<BpWire> _wires = new();
        private int[] _bpOf = Array.Empty<int>();

        /// <summary>A package's ink: a few quiet colours, one per package of the composite.</summary>
        private static Brush PackageInk(int i)
        {
            var inks = new[] { Rgb(0x53, 0x4A, 0xB7), Rgb(0x0F, 0x6E, 0x56), Rgb(0x99, 0x3C, 0x1D), Rgb(0x99, 0x35, 0x56), Rgb(0x3B, 0x6D, 0x11), Rgb(0x18, 0x5F, 0xA5), Rgb(0x85, 0x4F, 0x0B), Rgb(0x5F, 0x5E, 0x5A) };
            return inks[Math.Max(0, i) % inks.Length];
        }

        /// <summary>A pin's row: its label, on the left for an input, on the right for an output.</summary>
        private static FrameworkElement PinRow(BpPin pin, bool input, string tip) => new TextBlock
        {
            Text = pin.Label + (pin.PreviousStep ? "  (previous step)" : pin.Outside ? "  (outside)" : ""), FontSize = 11, FontFamily = new FontFamily("Consolas"),
            Foreground = pin.PreviousStep || pin.Outside ? Faint : Ink, Background = Brushes.Transparent, Height = BpRow, Padding = new Thickness(12, 2, 12, 0),
            TextAlignment = input ? TextAlignment.Left : TextAlignment.Right, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = tip,
        };

        /// <summary>Where an input pin's value comes from, said on hover: the call that writes it, or the previous step.</summary>
        private string PinTip(List<ComponentDeclaration> units, BpNode node, BpPin pin)
        {
            int w = pin.PreviousStep ? -1 : Writer(units, node.First, pin.Key);
            var later = units.Select((u, i) => (u, i)).LastOrDefault(x => x.i > node.Last && x.u.Outputs.Contains(pin.Key)).u;
            var from = pin.Outside ? "from outside the composite"
                     : pin.PreviousStep ? "as it stood at the previous step"
                     : w >= 0 ? "← " + units[w].Name
                     : later != null ? $"read before it is written: {later.Name} writes it later in the step" : "";
            return pin.Key + "\n" + from;
        }

        /// <summary>A pin of the order: a small grey arrow head.</summary>
        private void ExecPin(double x, double y)
        {
            _interior.Children.Add(new Polygon
            {
                Points = new PointCollection { new(x, y - 5), new(x + 7, y), new(x, y + 5) },
                Fill = Brushes.White, IsHitTestVisible = false,
            });
        }

        private readonly List<Border> _laneLabels = new();

        /// <summary>The lanes' names at the view's left edge, wherever the view is panned to.</summary>
        private void StickLabels()
        {
            if (_inside == null) return;
            var m = _view.Matrix;
            double left = Math.Max(0, -m.OffsetX / m.M11);
            foreach (var label in _laneLabels) Canvas.SetLeft(label, left);
        }

        private void Place(UIElement element, double left, double top)
        {
            Canvas.SetLeft(element, left);
            Canvas.SetTop(element, top);
            _interior.Children.Add(element);
        }

        /// <summary>A call's name without its package: “LeafNitrogenOffer · 2”.</summary>
        private static string ShortName(ComponentDeclaration unit)
        {
            string prefix = (unit.PartOf ?? "") + " · ";
            return unit.Name.StartsWith(prefix, StringComparison.Ordinal) ? unit.Name[prefix.Length..] : unit.Name;
        }

        /// <summary>A call's name and, for a call made again, its number: (“LeafNitrogenOffer”, “2”).</summary>
        private static (string Call, string Again) SplitAgain(string name)
        {
            int at = name.LastIndexOf(" · ", StringComparison.Ordinal);
            return at > 0 && int.TryParse(name[(at + 3)..], out _) ? (name[..at], name[(at + 3)..]) : (name, null);
        }

        /// <summary>The call before <paramref name="i"/> that last wrote the key, -1 if none: it comes from outside.</summary>
        private static int Writer(IReadOnlyList<ComponentDeclaration> units, int i, string key)
        {
            for (int w = i - 1; w >= 0; w--)
                if (units[w].Outputs.Contains(key)) return w;
            return -1;
        }

        /// <summary>The calls after <paramref name="i"/> that read what it wrote, before it is written again.</summary>
        private static IEnumerable<int> Readers(IReadOnlyList<ComponentDeclaration> units, int i)
        {
            foreach (var key in units[i].Outputs.Distinct())
                for (int r = i + 1; r < units.Count; r++)
                {
                    if (units[r].Inputs.Any(input => input.Key == key && !input.Condition)) yield return r;
                    if (units[r].Outputs.Contains(key)) break;
                }
        }

        private string CallTip(int i, bool runs)
        {
            var units = _inside.Declaration.Units;
            var u = units[i];
            var text = new System.Text.StringBuilder($"#{_inside.Index + 1}.{i + 1}  {ShortName(u)}");
            if (!runs) text.Append("\nnot called on this phase");
            var reads = u.Inputs.Where(input => !input.Condition).Select(input => input.Key).Distinct().ToList();
            if (reads.Count > 0)
            {
                text.Append("\n\nReads");
                foreach (var key in reads)
                {
                    int w = Writer(units, i, key);
                    string from = w >= 0 ? ShortName(units[w])
                        : string.Join(", ", _map.Links.Where(l => l.To == _inside && l.Key == key).SelectMany(l => l.From).Select(f => f.Name).Distinct()) is { Length: > 0 } outside
                            ? outside : "the previous step";
                    text.Append($"\n  {key}  ← {from}");
                }
            }
            var writes = u.Outputs.Distinct().ToList();
            if (writes.Count > 0) text.Append("\n\nWrites\n  " + string.Join("\n  ", writes));
            return text.ToString();
        }

        /// <summary>The chosen node's wires lit, the others faint; with none chosen, every wire half lit.</summary>
        private void PaintInterior()
        {
            FillComposer();
            int? picked = _interiorPicked is int p && p < _bp.Count ? p : null;
            var near = new HashSet<int>();
            foreach (var wire in _wires)
            {
                bool mine = picked != null && (wire.From == picked || wire.To == picked);
                if (mine) { near.Add(wire.From); near.Add(wire.To); }
                if (wire.Path == null) continue;
                // what is read at the previous step runs back over the whole step: shown for the chosen node only
                wire.Path.Opacity = mine ? 1 : picked == null && !wire.PreviousStep ? 0.55 : 0.06;
                if (wire.PreviousStep && !mine) wire.Path.Opacity = 0;
                // a read before the write is always shown
                if (wire.Wrong) { wire.Path.Opacity = 1; wire.Path.StrokeThickness = 2.4; }
                wire.Path.StrokeThickness = mine ? 2.4 : 1.6;
            }
            for (int n = 0; n < _bp.Count; n++)
            {
                var card = _bp[n].Card;
                if (card == null) continue;
                bool chosen = picked == n;
                card.BorderBrush = chosen ? Picked : near.Contains(n) ? ChainLine : _bp[n].Round != null ? CardLook.Link : NodeBorder;
                card.BorderThickness = new Thickness(chosen ? 2 : near.Contains(n) ? 1.5 : 1);
            }
        }

        /// <summary>The composites' sequences again when the chosen phase changed.</summary>
        private void RefreshSequences()
        {
            if (_sequencePeriod == _period) return;
            _sequencePeriod = _period;
            foreach (var (name, canvas) in _sequences)
                if (_byName.TryGetValue(name, out var m)) FillSequence(m, canvas);
        }

        private static void AddDot(Canvas canvas, double cx, double cy, double size, Brush fill, Brush stroke)
        {
            var dot = new Ellipse { Width = size, Height = size, Fill = fill, Stroke = stroke, StrokeThickness = 1.2, IsHitTestVisible = false };
            Canvas.SetLeft(dot, cx - size / 2);
            Canvas.SetTop(dot, cy - size / 2);
            canvas.Children.Add(dot);
        }

        /// <summary>
        /// The simulation's block where the step starts: above the plan's columns, or the order's layers, as wide as they
        /// are. Its links to its readers routed from it.
        /// </summary>
        private void PlaceSimulation()
        {
            if (_simBlock == null) return;
            var shown = _positions.Where(p => _nodes.ContainsKey(p.Key) && Shown(p.Key)).Select(p => p.Value).ToList();
            var blocks = _blockAt.Where(p => _blocks.ContainsKey(p.Key)).Select(p => p.Value).ToList();
            var all = shown.Concat(blocks).ToList();
            if (all.Count == 0) return;
            double left = all.Min(p => p.X), top = all.Min(p => p.Y), right = all.Max(p => p.X) + NodeWidth;
            // on the plan, over the groups' boxes, which stand out of their components
            foreach (var box in _rects.Values.Where(r => !r.IsEmpty))
            {
                left = Math.Min(left, box.Left);
                top = Math.Min(top, box.Top);
                right = Math.Max(right, box.Right);
            }
            double width = Math.Max(NodeWidth, right - left);
            _simRect = new Rect(left, top - SimGap - SimHeight, width, SimHeight);
            _simBlock.Width = width;
            Canvas.SetLeft(_simBlock, _simRect.X);
            Canvas.SetTop(_simBlock, _simRect.Y);

            foreach (var (line, head, reader) in _simLinks)
            {
                var to = Anchor(reader.Name);
                Point start, c1, c2, end;
                // from above, into the top of its reader: the graph runs down the page, the plan's columns too
                start = new Point(Math.Clamp(to.X + NodeWidth / 2, _simRect.Left + 12, _simRect.Right - 12), _simRect.Bottom);
                end = new Point(to.X + NodeWidth / 2, to.Y);
                c1 = new Point(start.X, start.Y + 40);
                c2 = new Point(end.X, end.Y - 40);
                var figure = new PathFigure { StartPoint = start };
                figure.Segments.Add(new BezierSegment(c1, c2, end, true));
                line.Data = new PathGeometry(new[] { figure });
                double angle = Math.Atan2(end.Y - c2.Y, end.X - c2.X);
                const double size = 8;
                Point Wing(double turn) => new(end.X - size * Math.Cos(angle + turn), end.Y - size * Math.Sin(angle + turn));
                head.Points = new PointCollection { end, Wing(0.42), Wing(-0.42) };
            }
        }

        /// <summary>The simulation's block: larger than a component's, its clock and its crop calendar, how many components read it.</summary>
        private Border SimulationBlock()
        {
            int readers = _simLinks.Count;
            var glyph = new TextBlock
            {
                Text = "\uE916", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 18, Foreground = Ink,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 12, 0),
            };
            DockPanel.SetDock(glyph, Dock.Left);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(new TextBlock { Text = "Simulation", FontWeight = FontWeights.SemiBold, FontSize = 14.5, Foreground = Ink });
            words.Children.Add(new TextBlock
            {
                Text = $"clock · crop calendar{(_managementKeys.Count > 0 ? " · irrigation · fertilisation" : "")}  →  {readers} component{(readers > 1 ? "s" : "")}",
                FontSize = 11.5, Foreground = Faint,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            return new Border
            {
                Height = SimHeight, Padding = new Thickness(12, 6, 12, 6), CornerRadius = new CornerRadius(9),
                Background = SimFill, BorderBrush = SimLine, BorderThickness = new Thickness(1.5), Cursor = Cursors.Hand,
                Tag = new SimulationHandle(), ToolTip = "Click: what it sets, and who reads it · double-click: set it per treatment",
                Child = new DockPanel { Children = { glyph, words } },
            };
        }

        /// <summary>The simulation chosen from elsewhere — the plan's list —: its block lit, its links drawn.</summary>
        public void ChooseSimulation()
        {
            _simChosen = true;
            _selection.Clear();
            _chosenBlocks.Clear();
            Restyle();
        }

        /// <summary>The links shown when they were last routed: another set shown, their ends are shared out again.</summary>
        private readonly HashSet<Edge> _routed = new();

        /// <summary>
        /// Every link routed. On the plan, only the links shown share the sides of the blocks: each end gets its own
        /// point on a side, so that no two links meet on one point. On the order, each link on its own.
        /// </summary>
        private void RouteAll()
        {
            _routed.Clear();
            foreach (var edge in _edges.Where(e => e.Group.Visibility == Visibility.Visible)) _routed.Add(edge);
            var shown = _edges.Where(_routed.Contains).ToList();
            if (_byPlan) RoutePlan(shown);
            else RouteLayered(shown);
        }

        /// <summary>
        /// The graph in layers, top to bottom, every link square: out of its block at the bottom, into the other at the
        /// top. Between two layers one above the other, one elbow in the gap between them; further — a layer skipped, or
        /// back to an earlier one —, across the gap after its writer, along a channel between two columns of blocks,
        /// across the gap before its reader. Each link its own lane in a gap and its own track in a channel: none lies on
        /// another, none crosses a block. Routed as if the layers ran left to right (x and y swapped), then turned back.
        /// </summary>
        private void RouteLayered(List<Edge> shown)
        {
            const double Margin = 6, Corner = 6, Lane = 7;
            static Rect Turn(Rect r) => new(r.Y, r.X, r.Height, r.Width);
            static Point TurnPoint(Point p) => new(p.Y, p.X);
            Rect RectOf(string component) => Turn(new Rect(Anchor(component), SizeOf(component)));
            string KeyOf(string component) => HiddenIn(component) is { } group ? "group:" + group : "component:" + component;
            if (shown.Count == 0) return;

            // the columns and the rows, as the blocks stand now
            var rects = _map.Components.Where(m => Shown(m.Name) && _positions.ContainsKey(m.Name)).Select(m => RectOf(m.Name)).ToList();
            var lefts = rects.Select(r => Math.Round(r.Left)).Distinct().OrderBy(x => x).ToList();
            int ColumnOf(Rect r) => lefts.IndexOf(lefts.OrderBy(x => Math.Abs(x - r.Left)).First());
            var rights = lefts.Select(l => rects.Where(r => Math.Abs(Math.Round(r.Left) - l) < 1).Max(r => r.Right)).ToList();
            (double From, double To) Gap(int after) => (rights[after] + 3,
                after + 1 < lefts.Count ? lefts[after + 1] - 3 : rights[after] + LayerGap - 3);
            // the channels: above the blocks, under each block, below them all — kept only where the stretch they carry is clear
            double first = rects.Min(r => r.Top), last = rects.Max(r => r.Bottom);
            var channels = new List<(double From, double To)> { (first - BackRoom + 4, first - 3) };
            foreach (var bottom in rects.Select(r => Math.Round(r.Bottom)).Distinct().OrderBy(y => y))
                channels.Add((bottom + 3, bottom + OrderGap - 3));
            channels.Add((last + 3, last + 40));
            channels = channels.Distinct().ToList();
            bool Clear(int channel, double x1, double x2)
            {
                var (top, bottom) = channels[channel];
                var band = new Rect(Math.Min(x1, x2), top, Math.Abs(x2 - x1) + 0.1, bottom - top);
                return !rects.Any(r => r.IntersectsWith(band));
            }

            // each end its own point on its side: the ends ordered by where the other end stands
            var sides = new Dictionary<(string, Side), List<LinkEnd>>();
            var ends = new Dictionary<Edge, (LinkEnd From, LinkEnd To)>();
            foreach (var edge in shown)
            {
                Rect a = RectOf(edge.From.Name), b = RectOf(edge.To.Name);
                double tie = edge.Family == Family.ThisStep ? 0 : Late(edge.Family) ? 0.1 : 0.2;
                var from = new LinkEnd { Edge = edge, IsSource = true, Side = Side.Right, Band = 1, Order = b.Y + tie };
                var to = new LinkEnd { Edge = edge, Side = Side.Left, Band = 1, Order = a.Y + tie };
                foreach (var (key, end) in new[] { (KeyOf(edge.From.Name), from), (KeyOf(edge.To.Name), to) })
                {
                    if (!sides.TryGetValue((key, end.Side), out var list)) sides[(key, end.Side)] = list = new List<LinkEnd>();
                    list.Add(end);
                }
                ends[edge] = (from, to);
            }
            foreach (var ((_, side), list) in sides)
            {
                var component = list[0].IsSource ? list[0].Edge.From : list[0].Edge.To;
                var rect = RectOf(component.Name);
                double x = side == Side.Left ? rect.Left : rect.Right;
                // a composite: each end at the lane of the package that reads or writes what it carries, those of one lane spread on it
                // (a composite's lanes are rows across its block: top to bottom, its links come in on top and leave at the bottom)
                var byLane = list.GroupBy(e => rect.Top + rect.Height / 2);
                foreach (var lane in byLane)
                {
                    double top = rect.Top + Margin;
                    double height = rect.Height - 2 * Margin;
                    var sorted = lane.OrderBy(e => e.Order).ThenBy(e => e.IsSource ? e.Edge.To.Name : e.Edge.From.Name, StringComparer.Ordinal).ToList();
                    for (int i = 0; i < sorted.Count; i++)
                    {
                        sorted[i].At = new Point(x, top + height * (i + 0.5) / sorted.Count);
                        sorted[i].Room = height / sorted.Count;
                    }
                }
            }

            // the plan of each link: its gaps, and its channel when it has to go round
            var plans = new Dictionary<Edge, (int Out, int In, int Channel)>();
            foreach (var edge in shown)
            {
                var (from, to) = ends[edge];
                int a = ColumnOf(RectOf(edge.From.Name)), b = ColumnOf(RectOf(edge.To.Name));
                if (b == a + 1) { plans[edge] = (a, a, -1); continue; }
                double x1 = Gap(a).From, x2 = b > 0 ? Gap(b - 1).To : to.At.X - 12;
                int c = Enumerable.Range(0, channels.Count)
                    .OrderBy(i => Clear(i, x1, x2) ? 0 : 1)
                    .ThenBy(i => Math.Abs((channels[i].From + channels[i].To) / 2 - from.At.Y) + Math.Abs((channels[i].From + channels[i].To) / 2 - to.At.Y))
                    .First();
                // into the first column: no gap before it, the link comes in straight along its channel
                plans[edge] = (a, b - 1, c);
            }

            // lanes in the gaps: a vertical stretch each, packed so that two that overlap never share a lane
            var vertical = new List<(Edge Edge, bool First, int Gap, double Top, double Bottom)>();
            var trackOf = new Dictionary<Edge, double>();
            // tracks in the channels: a horizontal stretch each, packed the same way
            foreach (var group in shown.Where(e => plans[e].Channel >= 0).GroupBy(e => plans[e].Channel))
            {
                var (top, bottom) = channels[group.Key];
                var placed = new List<(double L, double R, int Track)>();
                var stretches = group.Select(e =>
                {
                    double x1 = plans[e].Out >= 0 ? Gap(plans[e].Out).From : ends[e].From.At.X;
                    double x2 = plans[e].In >= 0 ? Gap(plans[e].In).To : ends[e].To.At.X - 20;
                    return (Edge: e, L: Math.Min(x1, x2), R: Math.Max(x1, x2));
                }).OrderBy(t => t.R - t.L).ToList();
                int tracks = 0;
                var chosen = new Dictionary<Edge, int>();
                foreach (var (e, l, r) in stretches)
                {
                    int track = placed.Where(p => p.L <= r && l <= p.R).Select(p => p.Track).DefaultIfEmpty(-1).Max() + 1;
                    placed.Add((l, r, track));
                    chosen[e] = track;
                    tracks = Math.Max(tracks, track + 1);
                }
                double step = Math.Min(Lane, (bottom - top) / (tracks + 1));
                foreach (var (e, track) in chosen) trackOf[e] = top + step * (track + 1);
            }
            foreach (var edge in shown)
            {
                var (from, to) = ends[edge];
                var plan = plans[edge];
                if (plan.Channel < 0) { vertical.Add((edge, true, plan.Out, Math.Min(from.At.Y, to.At.Y), Math.Max(from.At.Y, to.At.Y))); continue; }
                double y = trackOf[edge];
                if (plan.Out >= 0) vertical.Add((edge, true, plan.Out, Math.Min(from.At.Y, y), Math.Max(from.At.Y, y)));
                if (plan.In >= 0) vertical.Add((edge, false, plan.In, Math.Min(to.At.Y, y), Math.Max(to.At.Y, y)));
            }
            var laneOf = new Dictionary<(Edge, bool), double>();
            foreach (var group in vertical.GroupBy(v => v.Gap))
            {
                var (left, right) = Gap(group.Key);
                var placed = new List<(double T, double B, int Lane)>();
                var chosen = new List<((Edge, bool) Key, int Lane, double Order)>();
                // the shortest nearest the middle of the gap is not asked for: in the order of where they go, so that they do not cross
                foreach (var v in group.OrderBy(v => v.Bottom - v.Top))
                {
                    int lane = placed.Where(p => p.T <= v.Bottom + 1 && v.Top <= p.B + 1).Select(p => p.Lane).DefaultIfEmpty(-1).Max() + 1;
                    placed.Add((v.Top, v.Bottom, lane));
                    chosen.Add(((v.Edge, v.First), lane, v.Top));
                }
                int lanes = chosen.Select(c => c.Lane).DefaultIfEmpty(0).Max() + 1;
                double step = Math.Min(Lane, (right - left) / (lanes + 1));
                double start = (left + right) / 2 - step * (lanes - 1) / 2;
                foreach (var (key, lane, _) in chosen) laneOf[key] = start + step * lane;
            }

            foreach (var edge in shown)
            {
                var (from, to) = ends[edge];
                var plan = plans[edge];
                var points = new List<Point> { from.At };
                if (plan.Channel < 0)
                {
                    double x = laneOf[(edge, true)];
                    points.Add(new Point(x, from.At.Y));
                    points.Add(new Point(x, to.At.Y));
                }
                else
                {
                    double y = trackOf[edge];
                    double x1 = plan.Out >= 0 ? laneOf[(edge, true)] : from.At.X + 12;
                    double x2 = plan.In >= 0 ? laneOf[(edge, false)] : to.At.X - 12;
                    points.Add(new Point(x1, from.At.Y));
                    points.Add(new Point(x1, y));
                    points.Add(new Point(x2, y));
                    points.Add(new Point(x2, to.At.Y));
                }
                points.Add(to.At);
                var middle = plan.Channel < 0 ? new Point(points[1].X, (points[1].Y + points[2].Y) / 2)
                                              : new Point((points[2].X + points[3].X) / 2, points[2].Y);
                points = points.Select(TurnPoint).ToList();
                Draw(edge, Square(points, Corner), points[^2], TurnPoint(middle), to.Room);
            }
        }

        /// <summary>A line through the points, each turn rounded.</summary>
        private static PathFigure Square(List<Point> points, double corner)
        {
            var figure = new PathFigure { StartPoint = points[0] };
            for (int i = 1; i < points.Count - 1; i++)
            {
                Point before = points[i - 1], at = points[i], after = points[i + 1];
                double r = Math.Min(corner, Math.Min((at - before).Length, (after - at).Length) / 2);
                if (r < 0.5) { figure.Segments.Add(new LineSegment(at, true)); continue; }
                var into = at - before; into.Normalize();
                var outOf = after - at; outOf.Normalize();
                figure.Segments.Add(new LineSegment(at - into * r, true));
                figure.Segments.Add(new QuadraticBezierSegment(at, at + outOf * r, true));
            }
            figure.Segments.Add(new LineSegment(points[^1], true));
            return figure;
        }


        private enum Side { Left, Right }

        /// <summary>One end of a link on a side of a block: where it sits on that side is decided with the others there.</summary>
        private sealed class LinkEnd
        {
            public Edge Edge;
            public bool IsSource;
            public Side Side;

            /// <summary>0: a bracket going up from here; 1: a link to another column; 2: a bracket going down from here.</summary>
            public int Band;
            public double Order;
            public Point At;

            /// <summary>The height each end has on its side: the head of an arrow no wider than it.</summary>
            public double Room;
        }

        /// <summary>A link between two blocks of one column: out of a side, down or up a lane beside the column, back in.</summary>
        private sealed class Bracket
        {
            public Edge Edge;
            public Side Side;
            public double Column, Top, Bottom;
            public int Lane;
        }

        /// <summary>
        /// The plan: a link to another column leaves by the side facing it and comes in by the side facing back, along
        /// its own track (<see cref="Tracks"/>). A link within a column runs in a lane beside it, never through its blocks: a
        /// link of the step going down on the left, the previous step's and any going back up on the right — as on the order —,
        /// the longer ones outside the shorter ones. On each side, its links share its height: the brackets going up
        /// on top, those going down at the bottom, the others in between in the order of where they go, so that they
        /// fan out without crossing next to the block.
        /// </summary>
        private void RoutePlan(List<Edge> shown)
        {
            const double Margin = 6, Corner = 6;
            // the lanes beside a column, between the frames of its groups, which stand every Pad from its blocks: one
            // between two frames when the column has few, two when it has more
            static double LaneOffset(int lane, bool crowded) => crowded ? 4 + Pad * (lane / 2) + 4 * (lane % 2) : Pad / 2 + Pad * lane;
            Rect RectOf(string component) => new(Anchor(component), new Size(NodeWidth, NodeHeight));
            string KeyOf(string component) => HiddenIn(component) is { } group ? "group:" + group : "component:" + component;

            var sides = new Dictionary<(string, Side), List<LinkEnd>>();
            var brackets = new Dictionary<Edge, Bracket>();
            var ends = new Dictionary<Edge, (LinkEnd From, LinkEnd To)>();
            void Add(string key, LinkEnd end)
            {
                if (!sides.TryGetValue((key, end.Side), out var list)) sides[(key, end.Side)] = list = new List<LinkEnd>();
                list.Add(end);
            }

            foreach (var edge in shown)
            {
                Rect a = RectOf(edge.From.Name), b = RectOf(edge.To.Name);
                double ay = a.Y + NodeHeight / 2, by = b.Y + NodeHeight / 2;
                // a tie between two links of the same blocks: the step's first, then by what they carry
                double tie = (edge.Family == Family.ThisStep ? 0 : Late(edge.Family) ? 0.1 : 0.2);
                LinkEnd from, to;
                if (Math.Abs(a.X - b.X) < NodeWidth * 0.75)
                {
                    var side = !Late(edge.Family) && by > ay ? Side.Left : Side.Right;
                    double span = Math.Abs(by - ay);
                    // seen from each end: going up or down, the nearer the closer to the column
                    from = new LinkEnd { Edge = edge, IsSource = true, Side = side, Band = by < ay ? 0 : 2, Order = by < ay ? span : -span };
                    to = new LinkEnd { Edge = edge, Side = side, Band = ay < by ? 0 : 2, Order = ay < by ? span : -span };
                    brackets[edge] = new Bracket
                    {
                        Edge = edge, Side = side,
                        Column = side == Side.Left ? Math.Min(a.Left, b.Left) : Math.Max(a.Right, b.Right),
                    };
                }
                else
                {
                    bool right = b.X > a.X;
                    from = new LinkEnd { Edge = edge, IsSource = true, Side = right ? Side.Right : Side.Left, Band = 1, Order = by + tie };
                    to = new LinkEnd { Edge = edge, Side = right ? Side.Left : Side.Right, Band = 1, Order = ay + tie };
                }
                Add(KeyOf(edge.From.Name), from);
                Add(KeyOf(edge.To.Name), to);
                ends[edge] = (from, to);
            }

            // each side's height shared by its ends
            foreach (var ((key, side), list) in sides)
            {
                var rect = RectOf(list[0].IsSource ? list[0].Edge.From.Name : list[0].Edge.To.Name);
                double x = side == Side.Left ? rect.Left : rect.Right;
                var sorted = list.OrderBy(e => e.Band).ThenBy(e => e.Order)
                                 .ThenBy(e => e.IsSource ? e.Edge.To.Name : e.Edge.From.Name, StringComparer.Ordinal).ToList();
                for (int i = 0; i < sorted.Count; i++)
                {
                    sorted[i].At = new Point(x, rect.Top + Margin + (NodeHeight - 2 * Margin) * (i + 0.5) / sorted.Count);
                    sorted[i].Room = (NodeHeight - 2 * Margin) / sorted.Count;
                }
            }

            // the brackets' lanes: the shortest nearest the column, each outside those it overlaps
            var placed = new List<Bracket>();
            foreach (var bracket in brackets.Values
                         .Select(b => { b.Top = Math.Min(ends[b.Edge].From.At.Y, ends[b.Edge].To.At.Y); b.Bottom = Math.Max(ends[b.Edge].From.At.Y, ends[b.Edge].To.At.Y); return b; })
                         .OrderBy(b => b.Bottom - b.Top).ThenBy(b => b.Top))
            {
                bracket.Lane = placed.Where(p => p.Side == bracket.Side && Math.Abs(p.Column - bracket.Column) < NodeWidth * 0.75
                                                 && p.Top <= bracket.Bottom + 1 && bracket.Top <= p.Bottom + 1)
                                     .Select(p => p.Lane + 1).DefaultIfEmpty(0).Max();
                placed.Add(bracket);
            }
            bool Crowded(Bracket bracket) => placed.Any(p => p.Side == bracket.Side && p.Lane > 2 && Math.Abs(p.Column - bracket.Column) < NodeWidth * 0.75);

            var tracks = Tracks(shown.Where(e => !brackets.ContainsKey(e)).Select(e => (e, ends[e].From.At, ends[e].To.At)).ToList());

            foreach (var edge in shown)
            {
                var (from, to) = ends[edge];
                Point start = from.At, end = to.At;
                bool tracked = tracks.TryGetValue(edge, out var track);
                if (brackets.TryGetValue(edge, out var bracket))
                {
                    double outward = bracket.Side == Side.Left ? -1 : 1;
                    double lane = bracket.Column + outward * LaneOffset(bracket.Lane, Crowded(bracket));
                    Draw(edge, Elbow(start, lane, end, Corner), new Point(lane, end.Y), new Point(lane, (start.Y + end.Y) / 2), to.Room);
                }
                else if (tracked && track.Gutter)
                    Draw(edge, Elbow(start, track.X, end, Corner + 2), new Point(track.X, end.Y), new Point(track.X, (start.Y + end.Y) / 2), to.Room);
                else
                {
                    double toward = Math.Sign(end.X - start.X);
                    double bend = Math.Max(36, Math.Abs(end.X - start.X) * 0.45);
                    Point c1 = new(start.X + toward * bend, start.Y), c2 = new(end.X - toward * bend, end.Y);
                    // over a column: the curve turns about its own track, so that those between the same columns spread
                    if (tracked) (c1, c2) = (new Point(track.X, start.Y), new Point(track.X, end.Y));
                    var figure = new PathFigure { StartPoint = start };
                    figure.Segments.Add(new BezierSegment(c1, c2, end, true));
                    Draw(edge, figure, c2, BezierMiddle(start, c1, c2, end), to.Room);
                }
            }
        }

        /// <summary>
        /// The links between two columns side by side: each down or up its own track in the gap between them, never
        /// through a block — the gap shared out so that they do not cross where it can be helped: of two links going up
        /// to the right, the higher keeps to the left; going down, to the right. The links that skip a column get a
        /// track as well, over the columns between, that their curve turns about; those whose columns overlap, none.
        /// </summary>
        private Dictionary<Edge, (double X, bool Gutter)> Tracks(List<(Edge Edge, Point Start, Point End)> links)
        {
            const double Least = 3;
            var found = new Dictionary<Edge, (double, bool)>();
            var columns = Tops().Where(_rects.ContainsKey).Select(t => _rects[t]).Where(r => !r.IsEmpty).ToList();
            Rect? ColumnOf(string component)
            {
                var group = HiddenIn(component) ?? (_byName.TryGetValue(component, out var m) ? StepGrid.CategoryOf(m) : null);
                return group != null && _rects.TryGetValue(StepGrid.TopOf(group), out var rect) && !rect.IsEmpty ? rect : null;
            }

            var gaps = new Dictionary<(double, double), List<(Edge Edge, double Left, double Right)>>();
            foreach (var (edge, start, end) in links)
            {
                if (ColumnOf(edge.From.Name) is not { } a || ColumnOf(edge.To.Name) is not { } b) continue;
                bool rightward = end.X > start.X;
                Rect left = rightward ? a : b, right = rightward ? b : a;
                if (left.Right > right.Left + 0.5) continue;
                var key = (Math.Round(left.Right), Math.Round(right.Left));
                if (!gaps.TryGetValue(key, out var list)) gaps[key] = list = new();
                // where it meets the left column and the right one
                list.Add((edge, rightward ? start.Y : end.Y, rightward ? end.Y : start.Y));
            }

            foreach (var ((from, to), list) in gaps)
            {
                bool gutter = !columns.Any(c => c.Left >= from - 0.5 && c.Right <= to + 0.5 && c.Width > 0);
                double spacing = gutter ? 6 : 10;
                // from left to right: those going up, the higher first; then those going down, the lower first
                var ordered = list.Where(l => l.Right <= l.Left).OrderBy(l => l.Left).ThenBy(l => l.Right)
                    .Concat(list.Where(l => l.Right > l.Left).OrderByDescending(l => l.Left).ThenByDescending(l => l.Right))
                    .ToList();
                // a track each, left to right; two links that never stand at the same height may share one
                var track = new Dictionary<Edge, int>();
                for (int i = 0; i < ordered.Count; i++)
                {
                    double top = Math.Min(ordered[i].Left, ordered[i].Right) - 4, bottom = Math.Max(ordered[i].Left, ordered[i].Right) + 4;
                    track[ordered[i].Edge] = Enumerable.Range(0, i)
                        .Where(j => Math.Min(ordered[j].Left, ordered[j].Right) <= bottom && Math.Max(ordered[j].Left, ordered[j].Right) >= top)
                        .Select(j => track[ordered[j].Edge] + 1).DefaultIfEmpty(0).Max();
                }
                int count = track.Values.Max() + 1;
                double gap = to - from, step = Math.Max(Least, Math.Min(spacing, gap / (count + 1)));
                double first = (from + to) / 2 - step * (count - 1) / 2;
                foreach (var (edge, n) in track) found[edge] = (first + step * n, gutter);
            }
            return found;
        }

        /// <summary>Out level to the lane, along it, back in level: the corners rounded; straight where there is no room for them.</summary>
        private static PathFigure Elbow(Point start, double lane, Point end, double corner)
        {
            var figure = new PathFigure { StartPoint = start };
            double down = Math.Sign(end.Y - start.Y), outward = Math.Sign(lane - start.X), inward = Math.Sign(end.X - lane);
            double r = Math.Min(corner, Math.Min(Math.Abs(end.Y - start.Y) / 2, Math.Min(Math.Abs(lane - start.X), Math.Abs(end.X - lane))));
            if (r < 0.5)
            {
                figure.Segments.Add(new LineSegment(new Point(lane, start.Y), true));
                figure.Segments.Add(new LineSegment(new Point(lane, end.Y), true));
            }
            else
            {
                figure.Segments.Add(new LineSegment(new Point(lane - outward * r, start.Y), true));
                figure.Segments.Add(new QuadraticBezierSegment(new Point(lane, start.Y), new Point(lane, start.Y + down * r), true));
                figure.Segments.Add(new LineSegment(new Point(lane, end.Y - down * r), true));
                figure.Segments.Add(new QuadraticBezierSegment(new Point(lane, end.Y), new Point(lane + inward * r, end.Y), true));
            }
            figure.Segments.Add(new LineSegment(end, true));
            return figure;
        }

        private static Point BezierMiddle(Point start, Point c1, Point c2, Point end) => new(
            0.125 * start.X + 0.375 * c1.X + 0.375 * c2.X + 0.125 * end.X,
            0.125 * start.Y + 0.375 * c1.Y + 0.375 * c2.Y + 0.125 * end.Y);

        /// <summary>A link's line, what the pointer finds of it, its badge at <paramref name="middle"/>, its head along the last stretch.</summary>
        private static void Draw(Edge edge, PathFigure figure, Point before, Point middle, double room = double.PositiveInfinity)
        {
            edge.Line.Data = new PathGeometry(new[] { figure });
            edge.Hit.Data = edge.Line.Data;

            if (edge.Badge != null)
            {
                Canvas.SetLeft(edge.Badge, middle.X - 6);
                Canvas.SetTop(edge.Badge, middle.Y - 9);
            }
            Canvas.SetLeft(edge.Held, middle.X - 14);
            Canvas.SetTop(edge.Held, middle.Y + (edge.Badge != null ? 10 : -9));

            var end = figure.Segments[^1] switch
            {
                BezierSegment b => b.Point3,
                LineSegment l => l.Point,
                _ => figure.StartPoint,
            };
            double angle = Math.Atan2(end.Y - before.Y, end.X - before.X);
            double size = Math.Clamp(room * 1.25, 5, 8);
            Point Wing(double turn) => new(end.X - size * Math.Cos(angle + turn), end.Y - size * Math.Sin(angle + turn));
            edge.Head.Points = new PointCollection { end, Wing(0.42), Wing(-0.42) };
        }

        /// <summary>The selection in blue, its links lit, the rest faded — nothing faded when nothing is selected.</summary>
        private void Restyle()
        {
            // one component chosen: the chain that places it — the component that holds it at its number, the one that holds
            // that one, and so on — lit in a lighter blue, with the links between them
            var picked = _selection.Count == 1 && _byName.TryGetValue(_selection.First(), out var one) ? one : null;
            var chain = picked == null ? new List<Component>() : _check.Chain(picked).ToList();
            var inChain = chain.Where(m => m != picked).Select(m => m.Name).ToHashSet(StringComparer.Ordinal);
            var chainLinks = chain.Zip(chain.Skip(1), (a, b) => (a.Name, b.Name)).ToHashSet();

            foreach (var m in _map?.Components ?? Array.Empty<Component>())
            {
                if (!_nodes.TryGetValue(m.Name, out var node)) continue;
                bool selected = _selection.Contains(m.Name);
                var state = _check.StateOf(m);
                node.BorderBrush = selected ? Picked
                                 : state == OrderSeverity.Fix ? WrongLine
                                 : state == OrderSeverity.Check ? CheckLine
                                 : inChain.Contains(m.Name) ? ChainLine
                                 : m.Declaration.IsArbitrator ? CardLook.Link
                                 : NodeBorder;
                bool marked = m.Declaration.IsArbitrator;
                node.BorderThickness = new Thickness(selected || state == OrderSeverity.Fix ? 2 : state != null || inChain.Contains(m.Name) || marked ? 1.5 : 1);
                node.Background = inChain.Contains(m.Name) ? ChainFill : m.Window == null || _byPlan ? NodeFill : FlaggedFill;
                node.Opacity = Off(m.Name) ? 0.4 : 1.0;
            }
            if (_simBlock != null)
            {
                _simBlock.BorderBrush = _simChosen ? Picked : SimLine;
                _simBlock.BorderThickness = new Thickness(_simChosen ? 2.5 : 1.5);
            }
            foreach (var (line, head, _) in _simLinks)
            {
                line.Visibility = _simChosen ? Visibility.Visible : Visibility.Collapsed;
                head.Visibility = line.Visibility;
            }

            foreach (var (group, block) in _blocks)
            {
                bool chosen = _chosenBlocks.Contains(group);
                block.BorderBrush = chosen ? Picked : new SolidColorBrush(StepGrid.ColourOf(group));
                block.BorderThickness = new Thickness(chosen ? 2.5 : 1.5);
            }

            bool any = _selection.Count > 0 || _chosenBlocks.Count > 0;
            var drawn = new HashSet<(string, string, Family)>();
            foreach (var edge in _edges)
            {
                var fromBlock = HiddenIn(edge.From.Name);
                var toBlock = HiddenIn(edge.To.Name);
                bool touches = _selection.Contains(edge.From.Name) || _selection.Contains(edge.To.Name)
                               || (fromBlock != null && _chosenBlocks.Contains(fromBlock))
                               || (toBlock != null && _chosenBlocks.Contains(toBlock))
                               || (!Late(edge.Family) && chainLinks.Contains((edge.From.Name, edge.To.Name)));
                // the model has no order: a link read before it is written is no error there, the graph says it
                bool wrong = edge.Family == Family.Wrong && !_byPlan;
                var brush = any && touches ? Picked
                          : edge.Family == Family.PreviousStep ? PreviousStepLine : edge.Family == Family.Lag ? LagLine : wrong ? WrongLine : ThisStepLine;
                bool hovered = edge == _hovered;
                edge.Line.Stroke = hovered ? Picked : brush;
                edge.Line.StrokeThickness = (any && touches ? 2.2 : 1.4) + (hovered ? 1.2 : 0);
                edge.Head.Fill = hovered ? Picked : brush;
                edge.Group.Opacity = !any || touches || hovered ? 1.0 : 0.25;
                // a crowded step: the selection's links, a wrong one always, the rest only when asked for; none inside a
                // folded group
                bool inside = fromBlock != null && fromBlock == toBlock;
                bool shown = !inside && (touches || hovered || wrong
                             || (_allLinks && (!Late(edge.Family) || _showPreviousStep)));
                // to or from a block: one line per pair of ends, whatever the components behind it
                if (shown && (fromBlock ?? toBlock) != null
                    && !drawn.Add((fromBlock ?? edge.From.Name, toBlock ?? edge.To.Name, edge.Family)))
                    shown = false;
                edge.Group.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
                // the chosen phase: a writer out of its window hands its reader what it last wrote, or nothing
                bool held = !_byPlan && Off(edge.From.Name) && !Off(edge.To.Name);
                edge.Held.Visibility = held ? Visibility.Visible : Visibility.Collapsed;
                if (held && !(any && touches) && !hovered) { edge.Line.Stroke = Faint; edge.Head.Fill = Faint; }
                if (!_byPlan && Off(edge.From.Name) && Off(edge.To.Name)) edge.Group.Opacity = Math.Min(edge.Group.Opacity, 0.3);
            }

            // other links shown: the sides of the blocks shared out again between them
            if (_edges.Any(e => (e.Group.Visibility == Visibility.Visible) != _routed.Contains(e))) RouteAll();

            // the grid: the chosen components' rows, the chosen phase; the composites' calls on that phase
            PlaceStages();
            RefreshSequences();
            if (_inside != null && _interiorPeriod != _period) BuildInterior();
        }

        /// <summary>The wide invisible twin of a link's line: what the pointer finds, lighting the link it is over.</summary>
        private Path HitPath(Edge edge)
        {
            var hit = new Path
            {
                Stroke = Brushes.Transparent,
                StrokeThickness = 12,
                Cursor = Cursors.Hand,
                Tag = edge,
            };

            hit.MouseEnter += (_, _) => { _hovered = edge; Restyle(); };
            hit.MouseLeave += (_, _) => { if (_hovered == edge) { _hovered = null; Restyle(); } };
            return hit;
        }

        /// <summary>A click anywhere in the window: outside the open link table, it closes it.</summary>
        private void ClickedSomewhere(object sender, MouseButtonEventArgs e)
        {
            if (!_table.IsOpen) return;
            for (var element = e.OriginalSource as DependencyObject; element != null; element = Parent(element))
                if (element == _table) return;
            _table.Hide();
        }

        /// <summary>The visual parent, or the logical one for what is not drawn on its own — a run of text.</summary>
        private static DependencyObject Parent(DependencyObject element) =>
            element is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(element) ?? LogicalTreeHelper.GetParent(element)
                : LogicalTreeHelper.GetParent(element);

        /// <summary>A click on a link: its table beside the graph, and the component that writes it selected.</summary>
        private void Open(Edge edge)
        {
            _selection.Clear();
            _selection.Add(edge.From.Name);
            Restyle();

            _table.Show(edge.From, edge.To, edge.Links);
            Pick?.Invoke(edge.From, false);
        }

        /// <summary>
        /// What a link does to the values it carries, written on its line: “[0]”, “×0,0175”; the
        /// distinct ones when it carries several. Null when it carries them as they are.
        /// </summary>
        private Border Badge(Edge edge)
        {
            var badges = edge.Links.Select(l => l.Transform).Where(t => !t.IsNone)
                .Select(t => t.Badge()).Distinct().ToList();
            if (badges.Count == 0) return null;

            return new Border
            {
                Tag = edge,
                Cursor = Cursors.Hand,
                Background = Board,
                BorderBrush = Picked,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(3, 0, 3, 1),
                Child = new TextBlock
                {
                    Text = string.Join(" ; ", badges),
                    FontSize = 10,
                    FontFamily = new FontFamily("Consolas"),
                    Foreground = Picked,
                },
            };
        }

        /// <summary>The badge a link wears on a period its writer does not run: “= 0” when it carries a flux, “held” otherwise.</summary>
        private static Border HeldBadge(Edge edge) => new()
        {
            Tag = edge,
            Visibility = Visibility.Collapsed,
            Background = Board,
            BorderBrush = Faint,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(3, 0, 3, 1),
            Child = new TextBlock
            {
                Text = edge.Links.Any(l => l.From.Count == 1 && OrderCheck.KindOf(l.From[0], l.Key) == "flux") ? "= 0" : "held",
                FontSize = 10,
                Foreground = Faint,
            },
        };

        /// <summary>The link an element under the pointer belongs to — its line, or its badge — or null.</summary>
        private Edge EdgeOf(object source)
        {
            for (var element = source as DependencyObject; element != null && element != _surface;
                 element = VisualTreeHelper.GetParent(element))
                if (element is FrameworkElement { Tag: Edge edge }) return edge;
            return null;
        }

        private Border Node(Component m)
        {
            // the model: the tertiary component of the drawing it fills — the MOSAIC component —, the package under it;
            // the graph: its place in the step, one after the other, or as the order derives it
            var tertiary = _byPlan ? StepGrid.ImplementedBy(m.Name) : "";
            var title = new TextBlock
            {
                Text = $"#{m.Index + 1}  " + (tertiary.Length > 0 ? tertiary : m.Name),
                FontWeight = FontWeights.SemiBold,
                Foreground = Ink,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            // a unit of a package, an arbitrator, a reserve's keeper: said on the block, the reserve kept outlined
            var d = m.Declaration;
            var what = string.IsNullOrWhiteSpace(d.Unit) ? m.PackageComponent : $"{m.PackageComponent} · {d.Unit}";
            if (d.IsArbitrator) what = $"arbitrator · {d.Rounds.Count} allocation{(d.Rounds.Count > 1 ? "s" : "")}";
            if (tertiary.Length > 0) what = m.Name;
            // under the name, only what it does not already say: its package when named otherwise, its stage window
            if (string.Equals(what, tertiary.Length > 0 ? tertiary : m.Name, StringComparison.Ordinal)) what = "";
            var detail = new TextBlock
            {
                Text = m.Window == null ? what : what.Length == 0 ? m.Window : $"{what} · {m.Window}",
                FontSize = 11,
                Foreground = Faint,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };

            var band = new Border
            {
                Width = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 7, 0),
                Background = new SolidColorBrush(StepGrid.ColourOf(StepGrid.CategoryOf(m))),
            };
            DockPanel.SetDock(band, Dock.Left);
            // hourly: a badge, at the title's end
            var head = new DockPanel();
            if (m.Declaration.ByTheHour)
            {
                var hourly = new Border
                {
                    Background = CardLook.AccentFill, CornerRadius = new CornerRadius(6), Padding = new Thickness(5, 0, 5, 1),
                    Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = "Hourly: it computes hour by hour inside each step",
                    Child = new TextBlock { Text = "hourly", FontSize = 10, Foreground = CardLook.Link },
                };
                DockPanel.SetDock(hourly, Dock.Right);
                head.Children.Add(hourly);
            }
            head.Children.Add(title);
            return new Border
            {
                Width = NodeWidth,
                Height = NodeHeight,
                Padding = new Thickness(4, 5, 8, 5),
                CornerRadius = new CornerRadius(4),
                Background = m.Window == null || _byPlan ? NodeFill : FlaggedFill,
                Cursor = Cursors.SizeAll,
                ToolTip = $"#{m.Index + 1}  {m.Name}\ncomponent {m.PackageComponent}\nmethod {m.Method}\n"
                          + (m.Window == null ? "every step" : "runs " + m.Window)
                          + (m.InCycle ? "" : $"\nlevel {m.Level}: components of one level do not depend on each other")
                          + CheckTip(m),
                Child = new DockPanel { Children = { band, new StackPanel { Children = { head, detail } } } },
            };
        }

        // ------------------------------------------------------------------ the mouse

        private void Pressed(object sender, MouseButtonEventArgs e)
        {
            _surface.Focus();
            _pressed = _last = e.GetPosition(_surface);
            _moved = false;
            _pressedOn = null;

            if (e.ChangedButton == MouseButton.Middle
                || (e.ChangedButton == MouseButton.Left && (_space || _hand)))
            {
                Begin(Gesture.Pan, e);
                return;
            }

            if (e.ChangedButton != MouseButton.Left) return;

            // inside a composite: the board is its calls; a press on the ground pans
            if (_inside != null)
            {
                if (_interiorPicked != null) { _interiorPicked = null; PaintInterior(); }
                Begin(Gesture.Pan, e);
                return;
            }

            // a link: what it carries, pinned, and the component that writes it selected
            if (EdgeOf(e.OriginalSource) is Edge link)
            {
                Open(link);
                e.Handled = true;
                return;
            }

            // the simulation's block: a click shows what it sets, a double-click its page
            if (IsSimulation(e.OriginalSource))
            {
                if (e.ClickCount >= 2) SimulationOpened?.Invoke();
                else
                {
                    ChooseSimulation();
                    SimulationChosen?.Invoke();
                }
                e.Handled = true;
                return;
            }
            _simChosen = false;

            // a group's title or its folded block: a click folds or unfolds it — a group has no page of its own
            if (GroupAt(e.OriginalSource) is string group)
            {
                if (e.ClickCount == 1) Fold(group);
                e.Handled = true;
                return;
            }

            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            var hit = ComponentAt(World(_pressed));

            if (hit == null)
            {
                if (!shift)
                {
                    _selection.Clear();
                    _chosenBlocks.Clear();
                }
                Restyle();
                _band.Width = _band.Height = 0;
                Canvas.SetLeft(_band, _pressed.X);
                Canvas.SetTop(_band, _pressed.Y);
                _band.Visibility = Visibility.Visible;
                Begin(Gesture.Band, e);
                return;
            }

            if (e.ClickCount >= 2 && !_byPlan && hit.Declaration.IsComposite)
            {
                Enter(hit);
                e.Handled = true;
                return;
            }
            if (e.ClickCount >= 2)
            {
                Pick?.Invoke(hit, true);
                e.Handled = true;
                return;
            }

            if (shift)
            {
                if (!_selection.Remove(hit.Name)) _selection.Add(hit.Name);
            }
            else if (!_selection.Contains(hit.Name))
            {
                _selection.Clear();
                _selection.Add(hit.Name);
            }

            _pressedOn = hit.Name;
            Restyle();
            if (_selection.Contains(hit.Name)) Pick?.Invoke(hit, false);
            // the plan's layout is the plan's: its boxes are not moved by hand, and a component changes group in the tree
            if (_byPlan)
            {
                e.Handled = true;
                return;
            }
            Begin(Gesture.Move, e);
        }

        private void Begin(Gesture gesture, MouseButtonEventArgs e)
        {
            _gesture = gesture;
            _surface.CaptureMouse();
            if (gesture == Gesture.Pan) _surface.Cursor = Cursors.ScrollAll;
            e.Handled = true;
        }

        private void Dragged(object sender, MouseEventArgs e)
        {
            if (_gesture == Gesture.None) return;

            var now = e.GetPosition(_surface);
            var step = now - _last;
            _last = now;
            if ((now - _pressed).Length > 3) _moved = true;

            switch (_gesture)
            {
                case Gesture.Pan:
                    Pan(step);
                    break;

                case Gesture.Move when _moved:
                    MoveSelection(step / Zoom);
                    break;

                case Gesture.Band:
                    Canvas.SetLeft(_band, Math.Min(now.X, _pressed.X));
                    Canvas.SetTop(_band, Math.Min(now.Y, _pressed.Y));
                    _band.Width = Math.Abs(now.X - _pressed.X);
                    _band.Height = Math.Abs(now.Y - _pressed.Y);
                    break;
            }
        }

        private void Released(object sender, MouseButtonEventArgs e)
        {
            if (_gesture == Gesture.Band)
            {
                var a = World(_pressed);
                var b = World(e.GetPosition(_surface));
                var box = new Rect(a, b);
                foreach (var (name, at) in _positions.Where(p => _nodes.ContainsKey(p.Key) && Shown(p.Key)))
                    if (box.Contains(new Rect(at, SizeOf(name)))) _selection.Add(name);
                Restyle();

                if (_selection.Count == 1)
                    Pick?.Invoke(_map.Components.First(m => _selection.Contains(m.Name)), false);
            }
            else if (_gesture == Gesture.Move && _moved)
            {
                // dropped on whole pixels, so its text stays sharp
                foreach (var name in _selection.Where(_positions.ContainsKey).ToList())
                    _positions[name] = new Point(Math.Round(_positions[name].X), Math.Round(_positions[name].Y));
                if (_byPlan) _planMoved.UnionWith(_selection);
                Place();
            }
            else if (_gesture == Gesture.Move && !_moved && _pressedOn != null
                     && (Keyboard.Modifiers & ModifierKeys.Shift) == 0 && _selection.Count > 1)
            {
                // a click, not a drag, on one component of several selected: that one alone
                _selection.Clear();
                _selection.Add(_pressedOn);
                Restyle();
            }

            if (_gesture != Gesture.None) _surface.ReleaseMouseCapture();
            EndGesture();
        }

        private void EndGesture()
        {
            _gesture = Gesture.None;
            _band.Visibility = Visibility.Collapsed;
            _surface.Cursor = _hand || _space ? Cursors.ScrollAll : null;
        }

        private void Wheeled(object sender, MouseWheelEventArgs e)
        {
            var modifiers = Keyboard.Modifiers;
            if ((modifiers & ModifierKeys.Control) != 0)
                ZoomAt(e.GetPosition(_surface), Math.Pow(1.1, e.Delta / 120.0));
            else if ((modifiers & ModifierKeys.Shift) != 0)
                Pan(new Vector(e.Delta * 0.5, 0));
            else
                Pan(new Vector(0, e.Delta * 0.5));
            e.Handled = true;
        }

        // ------------------------------------------------------------------ the keyboard

        private void KeyPressed(object sender, KeyEventArgs e)
        {
            var modifiers = Keyboard.Modifiers;
            bool ctrl = (modifiers & ModifierKeys.Control) != 0;
            bool shift = (modifiers & ModifierKeys.Shift) != 0;

            switch (e.Key)
            {
                case Key.Space:
                    if (!e.IsRepeat) { _space = true; if (_gesture == Gesture.None) _surface.Cursor = Cursors.ScrollAll; }
                    break;
                case Key.H when !ctrl:
                    SetHand(true);
                    break;
                case Key.V when !ctrl:
                case Key.D1 when !ctrl && !shift:
                case Key.NumPad1 when !ctrl:
                    SetHand(false);
                    break;
                case Key.Escape when _inside != null:
                    Leave();
                    break;
                case Key.Delete when _inside != null && _interiorPicked is int picked && picked < _bp.Count && _bp[picked].Entry is int entry:
                    Edit(() => Bench.RemoveEntry(_inside.Name, entry));
                    break;
                case Key.Z when ctrl && _inside != null && _undo is { } undo:
                    _undo = null;
                    undo();
                    break;
                case Key.Escape:
                    _selection.Clear();
                    _table.Hide();
                    Restyle();
                    break;
                case Key.A when ctrl:
                    foreach (var name in _nodes.Keys) _selection.Add(name);
                    Restyle();
                    break;
                case Key.Left: MoveSelection(new Vector(shift ? -20 : -1, 0)); break;
                case Key.Right: MoveSelection(new Vector(shift ? 20 : 1, 0)); break;
                case Key.Up: MoveSelection(new Vector(0, shift ? -20 : -1)); break;
                case Key.Down: MoveSelection(new Vector(0, shift ? 20 : 1)); break;
                case Key.OemPlus when ctrl:
                case Key.Add when ctrl:
                    ZoomAt(Centre(), 1.2);
                    break;
                case Key.OemMinus when ctrl:
                case Key.Subtract when ctrl:
                    ZoomAt(Centre(), 1 / 1.2);
                    break;
                case Key.D0 when ctrl:
                case Key.NumPad0 when ctrl:
                    ZoomAt(Centre(), 1 / Zoom);
                    break;
                case Key.D1 when shift:
                    Fit(All(), 1.0);
                    break;
                case Key.D2 when shift:
                    Fit(Bounds(_selection.Count > 0 ? _selection : _nodes.Keys), 1.0);
                    break;
                default:
                    return;
            }

            e.Handled = true;
        }

        private void KeyReleased(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Space) return;
            _space = false;
            if (_gesture == Gesture.None) _surface.Cursor = _hand ? Cursors.ScrollAll : null;
            e.Handled = true;
        }

        /// <summary>The links shown: those of the selection always; the others, and the previous step's, when asked for.</summary>
        private void ShowToggles()
        {
            _allLinksTool.Background = _allLinks ? ToolOn : Brushes.Transparent;
            _previousStepTool.Background = _showPreviousStep ? ToolOn : Brushes.Transparent;
        }

        private void SetHand(bool hand)
        {
            _hand = hand;
            _selectTool.Background = hand ? Brushes.Transparent : ToolOn;
            _handTool.Background = hand ? ToolOn : Brushes.Transparent;
            _surface.Cursor = hand ? Cursors.ScrollAll : null;
        }

        // ------------------------------------------------------------------ moving things

        private void MoveSelection(Vector by)
        {
            if (_selection.Count == 0) return;
            foreach (var name in _selection.Where(_positions.ContainsKey).ToList())
                _positions[name] += by;
            Place();
        }

        private void Pan(Vector by)
        {
            var m = _view.Matrix;
            m.Translate(by.X, by.Y);
            _view.Matrix = Snap(m);
        }

        /// <summary>
        /// The view on whole pixels, and at exactly 100 % when it is meant to be: text drawn half a pixel
        /// off, or at 0.9999999 of its size, comes out blurred.
        /// </summary>
        private static Matrix Snap(Matrix m)
        {
            double scale = Math.Abs(m.M11 - 1) < 1e-6 ? 1 : m.M11;
            return new Matrix(scale, 0, 0, scale, Math.Round(m.OffsetX), Math.Round(m.OffsetY));
        }

        private void ZoomAt(Point screen, double factor)
        {
            var target = Math.Clamp(Zoom * factor, MinZoom, MaxZoom);
            factor = target / Zoom;
            var m = _view.Matrix;
            m.ScaleAt(factor, factor, screen.X, screen.Y);
            _view.Matrix = Snap(m);
            ShowZoom();
        }

        /// <summary>The view on a region of the board, zoomed no further in than <paramref name="cap"/>.</summary>
        private void Fit(Rect region, double cap)
        {
            if (region.IsEmpty || _surface.ActualWidth <= 0 || _surface.ActualHeight <= 0) return;

            region.Inflate(40, 40);
            double zoom = Math.Clamp(
                Math.Min(_surface.ActualWidth / region.Width, (_surface.ActualHeight - 50) / region.Height),
                MinZoom, cap);

            var m = Matrix.Identity;
            m.Scale(zoom, zoom);
            m.Translate(
                (_surface.ActualWidth - region.Width * zoom) / 2 - region.X * zoom,
                Math.Max(40, (_surface.ActualHeight - region.Height * zoom) / 2) - region.Y * zoom);
            _view.Matrix = Snap(m);
            ShowZoom();
        }

        /// <summary>The first time there is something to see and room to see it: at 100 %.</summary>
        private void FitOnce()
        {
            if (_fitted || _nodes.Count == 0 || _surface.ActualWidth <= 0) return;
            Home();
            _fitted = true;
        }

        /// <summary>
        /// The board at 100 %: centred where it fits, from its top left where it does not — “Fit all” shrinks it to
        /// fit.
        /// </summary>
        private void Home()
        {
            var region = All();
            if (region.IsEmpty || _surface.ActualWidth <= 0 || _surface.ActualHeight <= 0) return;
            region.Inflate(40, 40);
            var m = Matrix.Identity;
            m.Translate(
                region.Width <= _surface.ActualWidth ? (_surface.ActualWidth - region.Width) / 2 - region.X : -region.X,
                region.Height <= _surface.ActualHeight - 50 ? Math.Max(40, (_surface.ActualHeight - region.Height) / 2) - region.Y : 40 - region.Y);
            _view.Matrix = Snap(m);
            ShowZoom();
        }

        private Rect All()
        {
            if (_inside != null) return _interiorRect;
            var all = Bounds(_nodes.Keys.Where(Shown));
            // the graph in layers: the links going back, left of it, are part of the view
            if (!_byPlan && !all.IsEmpty)
                all.Union(new Rect(all.X - BackRoom, all.Y, all.Width + BackRoom, all.Height));
            foreach (var (group, at) in _blockAt.Where(b => _blocks.ContainsKey(b.Key)))
                all.Union(new Rect(at, new Size(NodeWidth, NodeHeight)));
            foreach (var rect in _rects.Values.Where(r => !r.IsEmpty)) all.Union(rect);
            if (!_simRect.IsEmpty) all.Union(_simRect);
            return all;
        }

        private Rect Bounds(IEnumerable<string> names)
        {
            var rect = Rect.Empty;
            foreach (var name in names)
                if (_positions.TryGetValue(name, out var at))
                    rect.Union(new Rect(at, SizeOf(name)));
            return rect;
        }

        private void ShowZoom() => _zoomText.Text = $"{Math.Round(Zoom * 100)} %";

        // ------------------------------------------------------------------ geometry

        private Point World(Point screen)
        {
            var inverse = _view.Matrix;
            inverse.Invert();
            return inverse.Transform(screen);
        }

        private Point Centre() => new(_surface.ActualWidth / 2, _surface.ActualHeight / 2);

        /// <summary>The topmost component under a point of the board, or null.</summary>
        private Component ComponentAt(Point world)
        {
            if (_map == null) return null;
            return _map.Components.LastOrDefault(m =>
                Shown(m.Name) && _positions.TryGetValue(m.Name, out var at)
                && new Rect(at, SizeOf(m.Name)).Contains(world));
        }

        // ------------------------------------------------------------------ the plan: groups as boxes

        private const double Pad = 12;
        private const double TitleHeight = 24;
        private const double CaseGap = 14;
        private const double PrimaryGap = 40;

        /// <summary>A group's title or folded block, as the pointer finds it.</summary>
        private sealed record GroupHandle(string Name);

        private Dictionary<string, Component> _byName = new(StringComparer.Ordinal);
        private readonly HashSet<string> _collapsed = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Point> _blockAt = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Border> _blocks = new(StringComparer.Ordinal);
        private readonly List<UIElement> _boxes = new();
        private Dictionary<string, Rect> _rects = new(StringComparer.Ordinal);

        private static string ParentOf(string group) => (StepGrid.Catalogue.Find(group)?.Parent ?? "").Trim();

        private static IEnumerable<string> ChildrenOf(string group) =>
            StepGrid.Categories.Where(g => g != group && ParentOf(g) == group);

        /// <summary>The primary components, in the plan's order, then “no group” when a component stands in none.</summary>
        private IEnumerable<string> Tops()
        {
            foreach (var g in StepGrid.Categories.Where(g => StepGrid.TopOf(g) == g)) yield return g;
            if (_map.Components.Any(m => !StepGrid.Categories.Contains(StepGrid.CategoryOf(m)))) yield return StepGrid.None;
        }

        /// <summary>The folded group a component is hidden in — the topmost of its line —, or null.</summary>
        private string HiddenIn(string component)
        {
            if (!_byPlan || !_byName.TryGetValue(component, out var m)) return null;
            string hidden = null;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var g = StepGrid.CategoryOf(m); !string.IsNullOrEmpty(g) && seen.Add(g); g = ParentOf(g))
                if (_collapsed.Contains(g)) hidden = g;
            return hidden;
        }

        private bool Shown(string component) => HiddenIn(component) == null;

        /// <summary>The folded groups drawn as blocks: each holding a component of the step, none inside another folded one.</summary>
        private IEnumerable<string> Folded() =>
            _map.Components.Select(m => HiddenIn(m.Name)).Where(g => g != null).Distinct();

        /// <summary>Where a link starts or ends: its component, or the block of the folded group it is hidden in.</summary>
        private Point Anchor(string component) =>
            HiddenIn(component) is { } group && _blockAt.TryGetValue(group, out var at) ? at : _positions[component];

        /// <summary>
        /// The plan's layout: a column per primary component, its own components first, then its cases, each a box of its
        /// components in the order of the step.
        /// </summary>
        private Dictionary<string, Point> PlanDerived()
        {
            var place = new Dictionary<string, Point>(StringComparer.Ordinal);
            var held = _map.Components.GroupBy(StepGrid.CategoryOf)
                .ToDictionary(g => g.Key, g => g.OrderBy(m => m.Index).ToList(), StringComparer.Ordinal);
            bool Holds(string g) => held.ContainsKey(g) || StepGrid.Catalogue.Subtree(g).Any(held.ContainsKey);
            int Depth(string g) => ChildrenOf(g).Where(Holds).Select(c => 1 + Depth(c)).DefaultIfEmpty(0).Max();

            // the group's box from its top: its title, its components, its inner boxes; the bottom of its box
            double Lay(string group, double x, double top)
            {
                double y = top + TitleHeight, bottom = y;
                if (held.TryGetValue(group, out var own))
                    foreach (var m in own)
                    {
                        place[m.Name] = new Point(x, y);
                        bottom = y + NodeHeight;
                        y = bottom + RowGap;
                    }
                foreach (var child in ChildrenOf(group).Where(Holds))
                {
                    bottom = Lay(child, x + Pad, y);
                    y = bottom + CaseGap;
                }
                return bottom + Pad;
            }

            var columns = new List<Column>();
            foreach (var top in Tops().Where(Holds))
            {
                place.Clear();
                double bottom = Lay(top, Pad, 0);
                var column = new Column { Width = NodeWidth + 2 * Pad * (Depth(top) + 1), Height = bottom };
                foreach (var (name, at) in place) column.At[name] = at;
                columns.Add(column);
            }
            var packed = Pack(columns, PrimaryGap, 50);
            foreach (var m in _map.Components.Where(m => !packed.ContainsKey(m.Name)))
                packed[m.Name] = new Point(Left, Top);
            return packed;
        }

        /// <summary>Each group's box around what it holds now — its components, its inner boxes, or its block when folded —, drawn under the rest.</summary>
        private void Boxes()
        {
            foreach (var box in _boxes) _world.Children.Remove(box);
            _boxes.Clear();
            _rects = new Dictionary<string, Rect>(StringComparer.Ordinal);
            if (!_byPlan || _map == null) return;

            var held = _map.Components.Where(m => Shown(m.Name)).GroupBy(StepGrid.CategoryOf)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
            var visiting = new HashSet<string>(StringComparer.Ordinal);

            Rect RectOf(string group)
            {
                if (_rects.TryGetValue(group, out var known)) return known;
                if (!visiting.Add(group)) return Rect.Empty;
                var rect = Rect.Empty;
                if (_blocks.ContainsKey(group))
                    rect = new Rect(_blockAt[group], new Size(NodeWidth, NodeHeight));
                else
                {
                    if (held.TryGetValue(group, out var own))
                        foreach (var m in own) rect.Union(new Rect(_positions[m.Name], new Size(NodeWidth, NodeHeight)));
                    foreach (var child in ChildrenOf(group))
                        if (RectOf(child) is { IsEmpty: false } inner) rect.Union(inner);
                    if (!rect.IsEmpty)
                        rect = new Rect(rect.X - Pad, rect.Y - TitleHeight, rect.Width + 2 * Pad, rect.Height + TitleHeight + Pad);
                }
                _rects[group] = rect;
                return rect;
            }

            var depth = new Dictionary<string, int>(StringComparer.Ordinal);
            void Walk(string group, int level)
            {
                RectOf(group);
                depth[group] = level;
                if (_blocks.ContainsKey(group)) return;
                foreach (var child in ChildrenOf(group)) Walk(child, level + 1);
            }
            foreach (var top in Tops()) Walk(top, 0);

            int at = 0;
            foreach (var (group, level) in depth.OrderBy(d => d.Value))
            {
                var rect = _rects[group];
                if (rect.IsEmpty || _blocks.ContainsKey(group)) continue;
                var colour = StepGrid.ColourOf(group);
                var frame = new Border
                {
                    Width = rect.Width, Height = rect.Height, CornerRadius = new CornerRadius(level == 0 ? 8 : 5),
                    Background = new SolidColorBrush(Color.FromArgb(level == 0 ? (byte)0x1C : (byte)0x30, colour.R, colour.G, colour.B)),
                    BorderBrush = new SolidColorBrush(colour), BorderThickness = new Thickness(level == 0 ? 1.5 : 1),
                    IsHitTestVisible = false,
                };
                Canvas.SetLeft(frame, rect.X);
                Canvas.SetTop(frame, rect.Y);
                var title = new TextBlock
                {
                    Text = "▾ " + group, FontSize = level == 0 ? 13 : 12, Foreground = Ink, Background = Brushes.Transparent,
                    FontWeight = level == 0 ? FontWeights.SemiBold : FontWeights.Normal, Cursor = Cursors.Hand,
                    Tag = new GroupHandle(group), MaxWidth = rect.Width - 12, TextTrimming = TextTrimming.CharacterEllipsis,
                    ToolTip = (StepGrid.Catalogue.Find(group)?.Description is { Length: > 0 } said ? said + "\n" : "")
                              + "Click: fold it",
                };
                Canvas.SetLeft(title, rect.X + 8);
                Canvas.SetTop(title, rect.Y + 4);
                _world.Children.Insert(at++, frame);
                _boxes.Add(frame);
                _world.Children.Add(title);
                _boxes.Add(title);
            }
        }

        /// <summary>A folded group: one block, its name and how many of the step's components it holds.</summary>
        private Border Block(string group)
        {
            var colour = StepGrid.ColourOf(group);
            int count = _map.Components.Count(m => HiddenIn(m.Name) == group);
            return new Border
            {
                Width = NodeWidth, Height = NodeHeight, Padding = new Thickness(8, 5, 8, 5), CornerRadius = new CornerRadius(5),
                Background = new SolidColorBrush(Color.FromArgb(0x55, colour.R, colour.G, colour.B)),
                BorderBrush = new SolidColorBrush(colour), BorderThickness = new Thickness(1.5), Cursor = Cursors.Hand,
                Tag = new GroupHandle(group), ToolTip = "Click: unfold it",
                Child = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = "▸ " + group, FontWeight = FontWeights.SemiBold, Foreground = Ink, TextTrimming = TextTrimming.CharacterEllipsis },
                        new TextBlock { Text = count + (count > 1 ? " components" : " component"), FontSize = 11, Foreground = Faint },
                    },
                },
            };
        }

        /// <summary>The folded groups chosen in the schema: their links lit, as a component's are.</summary>
        private readonly HashSet<string> _chosenBlocks = new(StringComparer.Ordinal);

        /// <summary>A group chosen: the step's components it holds selected, its folded blocks too — what it exchanges, lit.</summary>
        private void ChooseGroup(string group)
        {
            var subtree = StepGrid.Catalogue.Subtree(group);
            _selection.Clear();
            _chosenBlocks.Clear();
            foreach (var m in _map?.Components ?? Array.Empty<Component>())
                if (subtree.Contains(StepGrid.CategoryOf(m)))
                {
                    if (Shown(m.Name)) _selection.Add(m.Name);
                    else _chosenBlocks.Add(HiddenIn(m.Name));
                }
            Restyle();
        }

        /// <summary>A group folded into its block, or unfolded.</summary>
        private void Fold(string group)
        {
            if (_collapsed.Remove(group))
                _blockAt.Remove(group);
            else
            {
                _collapsed.Add(group);
                if (_rects.TryGetValue(group, out var rect) && !rect.IsEmpty) _blockAt[group] = rect.TopLeft;
            }
            Rebuild();
        }

        private bool IsSimulation(object source)
        {
            for (var element = source as DependencyObject; element != null && element != _surface;
                 element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element))
                if (element is FrameworkElement { Tag: SimulationHandle }) return true;
            return false;
        }

        /// <summary>The group whose title or block is under the pointer, or null.</summary>
        private string GroupAt(object source)
        {
            for (var element = source as DependencyObject; element != null && element != _surface;
                 element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element))
                if (element is FrameworkElement { Tag: GroupHandle handle }) return handle.Name;
            return null;
        }

        // ------------------------------------------------------------------ pieces

        /// <summary>A finding's tag on a block's corner: “loop”, “2 writers”, “no source”, and how many more.</summary>
        private static Border StateTag(OrderFinding found, int count)
        {
            bool fix = found.Severity == OrderSeverity.Fix;
            return new Border
            {
                Background = fix ? CardLook.RedFill : CardLook.AmberFill,
                BorderBrush = fix ? WrongLine : CheckLine,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(6, 0, 6, 1),
                IsHitTestVisible = false,
                Child = new TextBlock
                {
                    Text = count > 1 ? $"{found.Tag} +{count - 1}" : found.Tag,
                    FontSize = 10.5,
                    Foreground = fix ? CardLook.RedInk : CardLook.AmberInk,
                },
            };
        }

        /// <summary>The summary line: green when the order is valid, red when something is to fix, amber when only to check.</summary>
        private void ShowSummary()
        {
            if (_map == null || _map.Components.Count == 0 || _byPlan)
            {
                _summary.Visibility = Visibility.Collapsed;
                return;
            }
            _summary.Visibility = Visibility.Visible;
            _summaryText.Text = _check.Summary;
            _summaryText.Foreground = _check.ToFix > 0 ? CardLook.RedInk : Ink;
            _summaryDot.Fill = _check.ToFix > 0 ? WrongLine : _check.NoSource.Count > 0 ? CheckLine : ValidDot;
            _summary.ToolTip = _check.SummaryDetail;
            _summary.Cursor = _check.Flagged.Count > 0 ? Cursors.Hand : null;
        }

        /// <summary>The next component the check concerns, the ones to fix first: chosen, and the view on it.</summary>
        private void NextFlagged()
        {
            var flagged = _check.Flagged.OrderBy(m => _check.StateOf(m)).ThenBy(m => m.Index).ToList();
            if (flagged.Count == 0) return;
            var m = flagged[_nextFlagged++ % flagged.Count];
            _selection.Clear();
            _chosenBlocks.Clear();
            _selection.Add(m.Name);
            Restyle();
            if (Shown(m.Name)) Fit(Bounds(new[] { m.Name }), 1.0);
            Pick?.Invoke(m, false);
            Diagnose?.Invoke();
        }

        /// <summary>Red when the first rule is broken — several writers — or the link sits in a loop.</summary>
        private static Family FamilyOf(ComponentLink link) =>
            link.From.Count > 1 || (link.Kind == LinkKind.ThisStep && link.To.InCycle) ? Family.Wrong
            : link.Kind == LinkKind.PreviousStep && link.From.Count == 1 && OrderCheck.KindOf(link.From[0], link.Key) == "flux" ? Family.Lag
            : link.Kind is LinkKind.PreviousStep or LinkKind.Initial ? Family.PreviousStep
            : Family.ThisStep;

        private static Button Tool(object content, string tip, Action click)
        {
            var button = new Button
            {
                Content = content,
                ToolTip = tip,
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(1, 0, 1, 0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Focusable = false,
            };
            button.Click += (_, _) => click();
            return button;
        }

        private static Border Floating(HorizontalAlignment horizontal, VerticalAlignment vertical, params UIElement[] items)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var item in items) row.Children.Add(item);

            return new Border
            {
                HorizontalAlignment = horizontal,
                VerticalAlignment = vertical,
                Margin = new Thickness(10),
                Padding = new Thickness(4),
                CornerRadius = new CornerRadius(8),
                Background = Rgb(0xFF, 0xFF, 0xFF),
                // a border, not a drop shadow: an effect renders the whole panel through a bitmap, and
                // its text comes out blurred
                BorderBrush = Rgb(0xCF, 0xCF, 0xD8),
                BorderThickness = new Thickness(1),
                Child = row,
            };
        }

        private static SolidColorBrush Rgb(byte r, byte g, byte b) => Argb(0xFF, r, g, b);

        private static SolidColorBrush Argb(byte a, byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            brush.Freeze();
            return brush;
        }
    }
}
