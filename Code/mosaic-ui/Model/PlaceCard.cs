using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Mosaic.Orchestration;

namespace Mosaic.Ui
{
    /// <summary>
    /// Where a component stands in the order, beside its definition: its number among its neighbours in the order, the components it
    /// waits for and those it feeds, this step and tomorrow — what tells whether it sits where it was meant to. Redrawn with the
    /// map, so that an input changed on the left moves it here at once.
    /// </summary>
    public sealed class PlaceCard : ScrollViewer
    {
        private const int Around = 3;

        private static readonly Brush Here = Frozen(0xEE, 0xF3, 0xFF);

        private readonly StackPanel _content = new() { Margin = new Thickness(2, 2, 10, 14) };

        /// <summary>A component named here, clicked: chosen.</summary>
        public event Action<string> Navigate;

        public PlaceCard()
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            Content = _content;
        }

        public void Show(ComponentMap map, Component component)
        {
            _content.Children.Clear();
            if (map == null || component == null)
            {
                _content.Children.Add(new TextBlock
                {
                    Text = "The project does not run this component: it has no place in the step.", TextWrapping = TextWrapping.Wrap,
                    Foreground = CardLook.Faint, FontSize = 13.5, Margin = new Thickness(0, 20, 0, 0),
                });
                return;
            }
            var check = OrderCheck.Of(map);

            _content.Children.Add(new TextBlock
            {
                Text = component.InCycle ? "No place yet" : $"#{component.Index + 1} of {map.Components.Count}",
                FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = component.InCycle ? CardLook.RedInk : CardLook.Ink,
                Margin = new Thickness(0, 0, 0, 2),
            });
            var why = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13.5, LineHeight = 19, Margin = new Thickness(0, 0, 0, 6) };
            CardLook.Prose(why.Inlines, check.WhyHere(component), check.Keys);
            _content.Children.Add(why);

            // its neighbours in the order, itself lit; a component holding it there marked
            _content.Children.Add(CardLook.Section("Neighbours"));
            var held = check.HeldBy(component)?.From;
            var waits = ThisStep(component).Select(x => x.Component).ToHashSet();
            var feeds = Readers(map, component).Where(x => !x.Tomorrow).Select(x => x.Component).ToHashSet();
            int from = Math.Max(0, component.Index - Around), to = Math.Min(map.Components.Count - 1, component.Index + Around);
            if (from > 0) Ellipsis();
            for (int i = from; i <= to; i++)
            {
                var m = map.Components[i];
                var note = m == component ? null : m == held ? "holds it here" : waits.Contains(m) ? "it reads this one" : feeds.Contains(m) ? "reads it" : null;
                Neighbour(m, m == component, note);
            }
            if (to < map.Components.Count - 1) Ellipsis();

            // what it waits for this step, and what reads it — this step, or tomorrow from the previous step
            var thisStep = ThisStep(component).ToList();
            _content.Children.Add(CardLook.Section("Waits for", thisStep.Count));
            if (thisStep.Count == 0) Faint("Nothing written earlier this step: it could run first.");
            foreach (var (m, keys) in thisStep) Link(m, keys, null);

            var previousStep = component.Inputs.Where(l => l.Kind == LinkKind.PreviousStep)
                .SelectMany(l => l.From.Select(f => (Component: f, l.Key))).GroupBy(x => x.Component)
                .Select(g => (Component: g.Key, Keys: g.Select(x => x.Key).Distinct().ToList())).OrderBy(x => x.Component.Index).ToList();
            if (previousStep.Count > 0)
            {
                _content.Children.Add(CardLook.Section("Reads from the previous step", previousStep.Count));
                foreach (var (m, keys) in previousStep) Link(m, keys, "yesterday");
            }

            var readers = Readers(map, component).ToList();
            _content.Children.Add(CardLook.Section("Feeds", readers.Select(r => r.Component).Distinct().Count()));
            if (readers.Count == 0) Faint("No component of the step reads what it writes.");
            foreach (var (m, keys, tomorrow) in readers) Link(m, keys, tomorrow ? "tomorrow" : null);
        }

        /// <summary>The components it reads a value of the day from, with what it reads, in the order of the step.</summary>
        private static IEnumerable<(Component Component, List<string> Keys)> ThisStep(Component component) =>
            component.Inputs.Where(l => l.Kind == LinkKind.ThisStep)
                .SelectMany(l => l.From.Where(f => f != component).Select(f => (Component: f, l.Key)))
                .GroupBy(x => x.Component)
                .Select(g => (g.Key, g.Select(x => x.Key).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToList()))
                .OrderBy(x => x.Key.Index);

        /// <summary>The components reading what it writes: this step, or tomorrow when they read the previous step's value.</summary>
        private static IEnumerable<(Component Component, List<string> Keys, bool Tomorrow)> Readers(ComponentMap map, Component component) =>
            map.Links.Where(l => l.From.Contains(component) && l.To != component && l.Kind is LinkKind.ThisStep or LinkKind.PreviousStep)
                .GroupBy(l => (l.To, Tomorrow: l.Kind == LinkKind.PreviousStep))
                .Select(g => (g.Key.To, g.Select(l => l.Key).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToList(), g.Key.Tomorrow))
                .OrderBy(x => x.Item3).ThenBy(x => x.To.Index);

        private void Neighbour(Component m, bool itself, string note)
        {
            var line = new TextBlock { FontSize = 13.5, LineHeight = 20, TextTrimming = TextTrimming.CharacterEllipsis };
            line.Inlines.Add(new InlineUIContainer(new Ellipse
            {
                Width = 7, Height = 7, Fill = new SolidColorBrush(StepGrid.ColourOf(StepGrid.CategoryOf(m))), Margin = new Thickness(0, 0, 7, 1),
            }) { BaselineAlignment = BaselineAlignment.Center });
            line.Inlines.Add(new Run($"#{m.Index + 1}  ") { Foreground = CardLook.Faint });
            if (itself) line.Inlines.Add(new Run(m.Name) { FontWeight = FontWeights.SemiBold, Foreground = CardLook.Ink });
            else line.Inlines.Add(Named(m.Name));
            if (note != null) line.Inlines.Add(new Run("   " + note) { Foreground = CardLook.Faint, FontSize = 12 });
            _content.Children.Add(new Border
            {
                Background = itself ? Here : Brushes.Transparent, CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(-8, 0, 0, 1), Child = line,
            });
        }

        private void Ellipsis() =>
            _content.Children.Add(new TextBlock { Text = "⋮", Foreground = CardLook.Faint, FontSize = 13, Margin = new Thickness(3, 0, 0, 1) });

        private void Link(Component m, List<string> keys, string tag)
        {
            var line = new TextBlock { FontSize = 13.5, LineHeight = 20, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
            line.Inlines.Add(new Run($"#{m.Index + 1}  ") { Foreground = CardLook.Faint });
            line.Inlines.Add(Named(m.Name));
            if (tag != null) line.Inlines.Add(CardLook.Tag(tag, warm: true));
            _content.Children.Add(line);
            var list = new TextBlock { FontSize = 12.5, LineHeight = 18, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 0, 0, 0) };
            for (int i = 0; i < keys.Count; i++)
            {
                if (i > 0) list.Inlines.Add(new Run(",  ") { Foreground = CardLook.Faint });
                CardLook.Key(list.Inlines, keys[i]);
            }
            _content.Children.Add(list);
        }

        private void Faint(string text) =>
            _content.Children.Add(new TextBlock { Text = text, FontSize = 13, Foreground = CardLook.Faint, TextWrapping = TextWrapping.Wrap });

        private Inline Named(string name)
        {
            var run = new Run(name) { Foreground = CardLook.Link, Cursor = Cursors.Hand, FontWeight = FontWeights.SemiBold };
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
