using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

using Mosaic.Orchestration;
using Mosaic.Registry;

namespace Mosaic.Ui
{
    /// <summary>
    /// The step as a grid: its ranks down — how many of this step's links stand before a component —, the categories across —
    /// an organ, the soil, the climate —, each component in the cell of its rank and its category, with its place in the
    /// step. The workflow is derived from the components selected; the grid only shows it, cut by category.
    ///
    /// <para>A click selects a component, a double-click opens its sheet.</para>
    /// </summary>
    public sealed class StepGrid : ScrollViewer
    {
        /// <summary>The categories in the order they are drawn; any other after them, then the components of none.</summary>
        public static IReadOnlyList<string> Categories => Order;

        /// <summary>The registry's categories, then the simulation's own.</summary>
        private static IReadOnlyList<Category> _declared = Array.Empty<Category>();

        private static string[] Order => _declared.Select(g => g.Name).ToArray();

        private static Dictionary<string, string> _implements = new(StringComparer.Ordinal);

        /// <summary>The categories to draw and what each component implements: the bench's, whenever they change.</summary>
        public static void Use(PackageCategories categories, IEnumerable<ComponentDeclaration> components)
        {
            _declared = categories.Categories.Concat(PackageCategories.Simulation).ToList();
            _implements = components.Where(c => c.Implements.Length > 0).GroupBy(c => c.Name)
                                    .ToDictionary(g => g.Key, g => g.First().Implements, StringComparer.Ordinal);
            Catalogue = categories;
        }

        /// <summary>The component of the crop a component's package implements: the model's view names its blocks by it; "" when it says none.</summary>
        public static string ImplementedBy(string component) => component != null && _implements.TryGetValue(component, out var name) ? name : "";

        /// <summary>The categories themselves: their parents, and what is in each.</summary>
        public static PackageCategories Catalogue { get; private set; } = new();

        /// <summary>A category's top — the primary component it belongs to —, itself when it has no parent.</summary>
        public static string TopOf(string group) => Catalogue.TopOf(group);

        /// <summary>A colour of the palette no category uses yet, for a new one.</summary>
        public static string FreeColour()
        {
            var used = _declared.Select(g => g.Colour.ToUpperInvariant()).ToHashSet();
            var free = Palette.Select(c => $"#{c.R:X2}{c.G:X2}{c.B:X2}").FirstOrDefault(c => !used.Contains(c));
            return free ?? $"#{Palette[_declared.Count % Palette.Length].R:X2}{Palette[_declared.Count % Palette.Length].G:X2}{Palette[_declared.Count % Palette.Length].B:X2}";
        }

        /// <summary>The column of the components that name no category.</summary>
        public const string None = "Other";

        private static readonly Brush Ink = Rgb(0x22, 0x22, 0x22);
        private static readonly Brush Faint = Rgb(0x6B, 0x6B, 0x76);
        private static readonly Brush Rule = Rgb(0xDD, 0xDD, 0xE3);
        private static readonly Brush HeaderFill = Rgb(0xF4, 0xF4, 0xF7);
        private static readonly Brush NodeFill = Rgb(0xF6, 0xF6, 0xF6);
        private static readonly Brush NodeBorder = Rgb(0xBB, 0xBB, 0xBB);
        private static readonly Brush Picked = Rgb(0x25, 0x63, 0xEB);

        private ComponentMap _map;
        private string _focus;

        public StepGrid()
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            Background = Brushes.White;
        }

        /// <summary>A component chosen: open its sheet when the second argument says so.</summary>
        public Action<Component, bool> Pick { get; set; }

        /// <summary>A category's column double-clicked: its page asked for.</summary>
        public Action<string> OpenCategory { get; set; }

        public void Show(ComponentMap map, Component focus)
        {
            _map = map;
            _focus = focus?.Name;
            Rebuild();
        }

        private void Rebuild()
        {
            if (_map == null || _map.Components.Count == 0)
            {
                Content = new TextBlock { Text = "No component selected.", Foreground = Faint, Margin = new Thickness(12) };
                return;
            }

            var byName = _map.Components.ToDictionary(m => m.Name, StringComparer.Ordinal);
            var rows = Rows(byName);
            var place = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var component in rows.SelectMany(r => r.Components))
                place.TryAdd(component.Name, place.Count + 1);

            var columns = Ordered(rows.SelectMany(r => r.Components).Select(CategoryOf));

            var grid = new Grid { Margin = new Thickness(8) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            foreach (var _ in columns) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 120 });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            foreach (var _ in rows) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            for (int c = 0; c < columns.Count; c++)
            {
                int count = rows.SelectMany(r => r.Components).Count(m => CategoryOf(m) == columns[c]);
                var header = Cell(Header(columns[c], $"{count}"), HeaderFill);
                var group = columns[c];
                if (group != None)
                {
                    header.Cursor = System.Windows.Input.Cursors.Hand;
                    header.ToolTip = "Double-click: the category's page";
                    header.MouseLeftButtonDown += (_, e) =>
                    {
                        if (e.ClickCount < 2) return;
                        OpenCategory?.Invoke(group);
                        e.Handled = true;
                    };
                }
                Place(grid, header, 0, c + 1);
            }

            for (int r = 0; r < rows.Count; r++)
            {
                Place(grid, Cell(Header(rows[r].Title, rows[r].When), HeaderFill), r + 1, 0);
                for (int c = 0; c < columns.Count; c++)
                {
                    var stack = new StackPanel();
                    foreach (var component in rows[r].Components.Where(m => CategoryOf(m) == columns[c]))
                        stack.Children.Add(Node(component, place[component.Name]));
                    Place(grid, Cell(stack, Brushes.White), r + 1, c + 1);
                }
            }

            Content = grid;
        }

        /// <summary>The ranks the order derives, each with its components in the order of the step.</summary>
        private List<(string Title, string When, List<Component> Components)> Rows(Dictionary<string, Component> byName)
        {
            return _map.Components.GroupBy(m => m.Level).OrderBy(g => g.Key)
                .Select(g => ($"level {g.Key}", "", g.ToList()))
                .ToList();
        }

        /// <summary>A component's category, “Other” when it names none.</summary>
        public static string CategoryOf(Component component) =>
            string.IsNullOrWhiteSpace(component.Declaration.Category) ? None : component.Declaration.Category.Trim();

        /// <summary>The categories present, in the order they are drawn.</summary>
        public static List<string> Ordered(IEnumerable<string> present)
        {
            var groups = present.Distinct().ToList();
            return Order.Where(groups.Contains)
                .Concat(groups.Where(g => g != None && !Order.Contains(g)).OrderBy(g => g, StringComparer.CurrentCulture))
                .Concat(groups.Contains(None) ? new[] { None } : Array.Empty<string>())
                .ToList();
        }

        private static readonly Color[] Palette =
        {
            Color.FromRgb(0x7F, 0xB3, 0xD5), Color.FromRgb(0x9B, 0xC5, 0xE0), Color.FromRgb(0xC9, 0xA2, 0x6B),
            Color.FromRgb(0xA0, 0x7E, 0x5A), Color.FromRgb(0xB7, 0x9E, 0xD8), Color.FromRgb(0xD8, 0x9C, 0x7A),
            Color.FromRgb(0x7D, 0xC0, 0x8A), Color.FromRgb(0x5E, 0xA0, 0x6B), Color.FromRgb(0xE0, 0xC2, 0x5C),
            Color.FromRgb(0xD4, 0x7A, 0x8A), Color.FromRgb(0x9A, 0xA6, 0xB2), Color.FromRgb(0xC4, 0xBC, 0xA8),
        };

        /// <summary>A category's colour: the one it declares, else its rank's in the palette; grey for any other.</summary>
        public static Color ColourOf(string group)
        {
            int at = Array.IndexOf(Order, group);
            if (at < 0) return Color.FromRgb(0xC8, 0xC8, 0xCE);
            return TryColour(_declared[at].Colour, out var declared) ? declared : Palette[at % Palette.Length];
        }

        /// <summary>A colour written #RRGGBB.</summary>
        public static bool TryColour(string text, out Color colour)
        {
            colour = default;
            if (string.IsNullOrWhiteSpace(text)) return false;
            try { colour = (Color)ColorConverter.ConvertFromString(text.Trim()); return true; }
            catch (FormatException) { return false; }
        }

        private FrameworkElement Node(Component component, int place)
        {
            bool picked = component.Name == _focus;
            var text = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 260 };
            text.Inlines.Add(new System.Windows.Documents.Run($"{place}  ") { Foreground = Faint });
            text.Inlines.Add(new System.Windows.Documents.Run(component.Name) { Foreground = Ink });
            var node = new Border
            {
                Child = text,
                Background = NodeFill,
                BorderBrush = picked ? Picked : NodeBorder,
                BorderThickness = new Thickness(picked ? 2 : 1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(6, 2, 6, 2),
                Margin = new Thickness(0, 2, 0, 2),
                ToolTip = component.Name,
                Cursor = Cursors.Hand,
            };
            node.MouseLeftButtonDown += (_, e) =>
            {
                _focus = component.Name;
                Pick?.Invoke(component, e.ClickCount > 1);
                e.Handled = true;
            };
            return node;
        }

        private static FrameworkElement Header(string title, string note)
        {
            var panel = new StackPanel();
            panel.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Foreground = Ink });
            if (!string.IsNullOrEmpty(note))
                panel.Children.Add(new TextBlock { Text = note, Foreground = Faint, FontSize = 11 });
            return panel;
        }

        private static Border Cell(UIElement child, Brush fill) => new()
        {
            Child = child,
            Background = fill,
            BorderBrush = Rule,
            BorderThickness = new Thickness(0, 0, 1, 1),
            Padding = new Thickness(6, 4, 6, 4),
        };

        private static void Place(Grid grid, UIElement element, int row, int column)
        {
            Grid.SetRow(element, row);
            Grid.SetColumn(element, column);
            grid.Children.Add(element);
        }

        private static SolidColorBrush Rgb(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }
    }
}
