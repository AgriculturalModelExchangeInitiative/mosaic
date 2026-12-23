using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Mosaic.Orchestration;

namespace Mosaic.Ui
{
    /// <summary>
    /// A category as the model's definition shows it beside the schema, to look at, not to edit: where it stands in the
    /// plan and the step's components filed in it — a category files, it holds no variable. Its page opens over the page.
    /// </summary>
    public sealed class CategoryCard : ScrollViewer
    {
        private static readonly Brush Ink = Frozen(0x22, 0x22, 0x22);
        private static readonly Brush Faint = Frozen(0x6B, 0x6B, 0x76);
        private static readonly Brush Link = Frozen(0x25, 0x63, 0xEB);
        private static readonly FontFamily Mono = new("Consolas");

        private readonly StackPanel _content = new() { Margin = new Thickness(4, 0, 8, 12) };

        /// <summary>“Define the category…”: its page, over the page.</summary>
        public event Action Define;

        /// <summary>A component named on the card, clicked: chosen.</summary>
        public event Action<string> Navigate;

        public CategoryCard()
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            Content = _content;
        }

        public void Show(ComponentMap map, string group)
        {
            _content.Children.Clear();
            if (string.IsNullOrEmpty(group))
            {
                _content.Children.Add(new TextBlock
                {
                    Text = "Select a component or a category", Foreground = Faint, FontSize = 14,
                    HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 60, 0, 0),
                });
                return;
            }
            var catalogue = StepGrid.Catalogue;

            var title = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            var dot = new System.Windows.Shapes.Ellipse
            {
                Width = 10, Height = 10, Margin = new Thickness(0, 0, 9, 4),
                Fill = new SolidColorBrush(StepGrid.ColourOf(group)), VerticalAlignment = VerticalAlignment.Center,
            };
            DockPanel.SetDock(dot, Dock.Left);
            title.Children.Add(dot);
            title.Children.Add(CardLook.Title(group));
            _content.Children.Add(title);

            // its line in the plan, from the primary down
            var line = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var g = (catalogue.Find(group)?.Parent ?? "").Trim(); g.Length > 0 && seen.Add(g); g = (catalogue.Find(g)?.Parent ?? "").Trim())
                line.Insert(0, g);
            var said = catalogue.Find(group)?.Description;
            if (line.Count > 0)
                _content.Children.Add(new TextBlock { Text = string.Join(" › ", line), Foreground = Faint, TextWrapping = TextWrapping.Wrap });
            if (!string.IsNullOrWhiteSpace(said))
                _content.Children.Add(new TextBlock { Text = said, Foreground = Faint, TextWrapping = TextWrapping.Wrap });

            if (map == null) return;

            var subtree = catalogue.Subtree(group);
            bool Inside(Component m) => subtree.Contains(StepGrid.CategoryOf(m));
            var members = map.Components.Where(Inside).OrderBy(m => m.Index).ToList();

            Section($"Components  {members.Count}");
            if (members.Count == 0) Note("no component of the step");
            foreach (var m in members)
            {
                var row = Row(0);
                row.Inlines.Add(new Run($"{m.Index + 1}  ") { Foreground = Faint });
                row.Inlines.Add(Named(m.Name));
                row.Inlines.Add(new Run("  " + m.PackageComponent) { Foreground = Faint, FontSize = 11 });
            }
        }

        private void Section(string title) => _content.Children.Add(CardLook.Section(title));

        private void Note(string text) =>
            _content.Children.Add(new TextBlock { Text = text, Foreground = Faint, FontStyle = FontStyles.Italic, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });

        private TextBlock Row(double indent, double top = 0)
        {
            var row = CardLook.Line(indent, top);
            _content.Children.Add(row);
            return row;
        }

        private TextBlock KeyRow(string key, double indent)
        {
            var row = Row(indent);
            CardLook.Key(row.Inlines, key);
            return row;
        }

        private Inline Named(string name)
        {
            var run = new Run(name) { Foreground = Link, Cursor = Cursors.Hand, FontWeight = FontWeights.SemiBold };
            run.MouseLeftButtonDown += (_, e) =>
            {
                Navigate?.Invoke(name);
                e.Handled = true;
            };
            return run;
        }

        private static Brush Frozen(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }
    }
}
