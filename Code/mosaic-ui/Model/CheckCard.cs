using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Mosaic.Checks;
using Mosaic.Orchestration;

namespace Mosaic.Ui
{
    /// <summary>
    /// The order check, as a view of its own in the right panel: for the chosen component, every check the order makes and
    /// what it found — passed ones included, as dbt's and Dagster's node pages list theirs —, its state the worst of them,
    /// and what to do where one fails; with no component chosen, the same for the whole step. Read off <see cref="OrderCheck"/>,
    /// recomputed with the map on every edit.
    /// </summary>
    public sealed class CheckCard : ScrollViewer
    {
        private static readonly Brush Green = Frozen(0x16, 0xA3, 0x4A);
        private static readonly Brush GreenFill = Frozen(0xE9, 0xF7, 0xEE);
        private static readonly Brush GreyFill = Frozen(0xF1, 0xF1, 0xF4);
        private static readonly Brush Amber = Frozen(0xD9, 0x77, 0x06);
        private static readonly Brush Red = Frozen(0xB9, 0x1C, 0x1C);

        private enum Mark { Pass, Check, Fix, Info }

        private readonly StackPanel _content = new() { Margin = new Thickness(2, 2, 10, 14) };

        /// <summary>The step's variables: in a sentence, set as keys.</summary>
        private ISet<string> _keys;

        /// <summary>A component named in the check, clicked: chosen.</summary>
        public event Action<string> Navigate;

        public CheckCard()
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            Content = _content;
        }

        /// <summary>
        /// The check of a component, or of the whole step when none is chosen. <paramref name="ofComponent"/>: beside a component's definition, where no component means one the step does not run.
        /// </summary>
        public void Show(ComponentMap map, Component component, bool ofComponent = false)
        {
            _content.Children.Clear();
            if (ofComponent && component == null)
            {
                _content.Children.Add(new TextBlock
                {
                    Text = "The project does not run this component: tick it in the plan to see where it lands and what the order says of it.",
                    TextWrapping = TextWrapping.Wrap, Foreground = CardLook.Faint, FontSize = 13.5, Margin = new Thickness(0, 20, 0, 0),
                });
                return;
            }
            if (map == null || map.Components.Count == 0)
            {
                _content.Children.Add(new TextBlock { Text = "No component in the step", Foreground = CardLook.Faint, FontSize = 14, Margin = new Thickness(0, 30, 0, 0), HorizontalAlignment = HorizontalAlignment.Center });
                return;
            }
            var check = OrderCheck.Of(map);
            _keys = check.Keys;
            if (component == null) Step(map, check);
            else Component(map, check, component);
        }

        // ------------------------------------------------------------------ one component

        private void Component(ComponentMap map, OrderCheck check, Component component)
        {
            var found = check.For(component);
            Head($"#{component.Index + 1}  {component.Name}", check.StateOf(component));

            // its place
            var loop = found.FirstOrDefault(f => f.Tag is "loop" or "after a loop");
            if (loop != null) Item(Mark.Fix, "Place in the order", loop.Tag == "loop" ? "In a loop" : "Waits for a loop", loop.Says, loop.Remedy);
            else Item(Mark.Pass, "Place in the order", $"#{component.Index + 1} of {map.Components.Count}", null, null);

            // why there
            var why = Item(Mark.Info, "Why here", null, check.WhyHere(component), null);
            var chain = check.Chain(component);
            if (chain.Count > 2) why.Children.Add(Chain(chain, component));

            // its inputs
            var inputs = component.Inputs.Where(l => l.Kind != LinkKind.Own).GroupBy(l => l.Key).Select(g => g.First()).ToList();
            var fromComponents = inputs.Count(l => l.Kind is LinkKind.ThisStep or LinkKind.PreviousStep or LinkKind.Initial);
            var previousStep = inputs.Count(l => l.Kind == LinkKind.PreviousStep);
            var bySimulation = inputs.Count(l => l.Kind == LinkKind.Simulation);
            var parts = new List<string>();
            if (fromComponents > 0) parts.Add($"{fromComponents} from processes" + (previousStep > 0 ? $" ({previousStep} previous step)" : ""));
            if (bySimulation > 0) parts.Add($"{bySimulation} from the simulation");
            var noSource = found.FirstOrDefault(f => f.Tag == "no source");
            if (noSource != null)
            {
                var keys = component.Inputs.Where(l => l.Kind == LinkKind.Exogenous).Select(l => l.Key).Distinct().ToList();
                var item = Item(Mark.Check, "Inputs", $"{keys.Count} of {inputs.Count} with no source", null, null);
                item.Children.Add(Keys(keys));
                item.Children.Add(Remedy(noSource.Remedy, Mark.Check));
            }
            else Item(Mark.Pass, "Inputs",
                      inputs.Count == 0 ? "None" : $"{inputs.Count} input{S(inputs.Count)}: " + string.Join(", ", parts), null, null);

            // its outputs: one writer each
            var twice = component.Outputs.Where(o => o.AlsoWrittenBy.Count > 0).ToList();
            if (twice.Count > 0)
            {
                var item = Item(Mark.Fix, "Outputs", $"{twice.Count} also computed elsewhere", null, null);
                foreach (var output in twice)
                {
                    var line = Line(12, 13);
                    CardLook.Key(line.Inlines, output.Key);
                    line.Inlines.Add(new Run("   also by ") { Foreground = CardLook.Faint });
                    Names(line, output.AlsoWrittenBy.Select(m => m.Name));
                    item.Children.Add(line);
                }
                item.Children.Add(Remedy(found.First(f => f.Tag == "2 writers").Remedy, Mark.Fix));
            }
            else Item(Mark.Pass, "Outputs",
                      component.Outputs.Count == 0 ? "None" : $"{component.Outputs.Count}, computed here only", null, null);

            // read by the step: only worth knowing — the output pages may show what no component reads
            var unread = component.Outputs.Where(o => o.ReadBy.Count == 0).Select(o => o.Key).ToList();
            if (component.Outputs.Count > 0)
            {
                var item = Item(Mark.Info, "Used",
                    unread.Count == 0 ? "All outputs read" : $"{component.Outputs.Count - unread.Count} of {component.Outputs.Count} outputs read",
                    unread.Count == 0 ? null : "The others go to the output pages only.", null);
                if (unread.Count > 0) item.Children.Add(Keys(unread));
            }
        }

        // ------------------------------------------------------------------ the whole step

        private void Step(ComponentMap map, OrderCheck check)
        {
            Head("The step", check.ToFix > 0 ? OrderSeverity.Fix : check.NoSource.Count > 0 ? OrderSeverity.Check : null);
            _content.Children.Add(new TextBlock
            {
                Text = $"{map.Components.Count} components · {map.Links.Count} links",
                FontSize = 13, Foreground = CardLook.Faint, Margin = new Thickness(0, -6, 0, 10),
            });

            if (check.Loops.Count == 0)
                Item(Mark.Pass, "Order", "No loop", null, null);
            else
            {
                var item = Item(Mark.Fix, "Order", $"{check.Loops.Count} loop{S(check.Loops.Count)}", null, null);
                foreach (var loop in check.Loops)
                {
                    var line = Line(12, 13);
                    Names(line, loop.Append(loop[0]).Select(m => m.Name), " → ");
                    item.Children.Add(line);
                }
            }

            if (check.WrittenTwice.Count == 0)
                Item(Mark.Pass, "One owner per variable", "Yes", null, null);
            else
            {
                var item = Item(Mark.Fix, "One owner per variable", $"{check.WrittenTwice.Count} computed twice", null, null);
                item.Children.Add(Keys(check.WrittenTwice));
                item.Children.Add(Remedy("Untick one, or let it send an offer or a demand to the owner.", Mark.Fix));
            }

            if (check.NoSource.Count == 0)
                Item(Mark.Pass, "Sources", "Every input has one", null, null);
            else
            {
                var item = Item(Mark.Check, "Sources", $"{check.NoSource.Count} input{S(check.NoSource.Count)} with no source",
                    "Read from the project files.", null);
                item.Children.Add(Keys(check.NoSource));
            }

            // the components concerned, the ones to fix first: each opens its own check
            if (check.Flagged.Count > 0)
            {
                _content.Children.Add(CardLook.Section("Components concerned", check.Flagged.Count));
                foreach (var m in check.Flagged.OrderBy(m => check.StateOf(m)).ThenBy(m => m.Index))
                {
                    var line = Line(0, 13.5);
                    line.Margin = new Thickness(0, 2, 0, 4);
                    var state = check.StateOf(m);
                    line.Inlines.Add(new InlineUIContainer(Dot(state == OrderSeverity.Fix ? Red : Amber, 8)) { BaselineAlignment = BaselineAlignment.Center });
                    line.Inlines.Add(new Run($"  #{m.Index + 1}  ") { Foreground = CardLook.Faint });
                    line.Inlines.Add(Named(m.Name));
                    line.Inlines.Add(new Run("   " + string.Join(", ", check.For(m).Select(f => f.Tag).Distinct())) { Foreground = CardLook.Faint, FontSize = 12 });
                    _content.Children.Add(line);
                }
            }
        }

        // ------------------------------------------------------------------ pieces

        /// <summary>The check's title and its state, the worst of its items: valid, to check, to fix.</summary>
        private void Head(string title, OrderSeverity? state)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 12), LastChildFill = true };
            var (text, fill, ink) = state switch
            {
                OrderSeverity.Fix => ("To fix", CardLook.RedFill, CardLook.RedInk),
                OrderSeverity.Check => ("To check", CardLook.AmberFill, CardLook.AmberInk),
                _ => ("Valid", GreenFill, Green),
            };
            var pill = new Border
            {
                Background = fill, CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 2, 10, 3),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0),
                Child = new TextBlock { Text = text, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = ink },
            };
            DockPanel.SetDock(pill, Dock.Right);
            row.Children.Add(pill);
            row.Children.Add(new TextBlock
            {
                Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = CardLook.Ink,
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            });
            _content.Children.Add(row);
        }

        /// <summary>One check: its mark, its name and its result on one line; what it found and what to do under it.</summary>
        private StackPanel Item(Mark mark, string name, string result, string says, string remedy)
        {
            var body = new StackPanel();
            var head = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 20 };
            head.Inlines.Add(new Run(name) { FontWeight = FontWeights.SemiBold, Foreground = CardLook.Ink });
            body.Children.Add(head);
            if (result != null)
            {
                var line = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13.5, LineHeight = 19 };
                CardLook.Prose(line.Inlines, result, _keys, mark switch { Mark.Fix => CardLook.RedInk, Mark.Check => CardLook.AmberInk, _ => CardLook.Soft });
                body.Children.Add(line);
            }
            if (!string.IsNullOrWhiteSpace(says))
            {
                var line = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13.5, LineHeight = 19, Margin = new Thickness(0, 3, 0, 0) };
                CardLook.Prose(line.Inlines, says, _keys);
                body.Children.Add(line);
            }
            if (!string.IsNullOrWhiteSpace(remedy)) body.Children.Add(Remedy(remedy, mark));

            var badge = Badge(mark);
            DockPanel.SetDock(badge, Dock.Left);
            var row = new DockPanel { Children = { badge, body } };
            _content.Children.Add(new Border
            {
                Background = mark switch { Mark.Fix => CardLook.RedFill, Mark.Check => CardLook.AmberFill, _ => Brushes.Transparent },
                CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 8, 10, 10), Margin = new Thickness(-8, 0, 0, 6),
                Child = row,
            });
            return body;
        }

        /// <summary>What to do, set apart by a bar of the check's colour.</summary>
        private static FrameworkElement Remedy(string text, Mark mark)
        {
            var words = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13.5, LineHeight = 19, Foreground = CardLook.Ink };
            words.Inlines.Add(new Run("What to do  ") { FontWeight = FontWeights.SemiBold });
            words.Inlines.Add(new Run(text));
            return new Border
            {
                BorderBrush = mark == Mark.Fix ? Red : Amber, BorderThickness = new Thickness(2.5, 0, 0, 0),
                Padding = new Thickness(9, 1, 0, 2), Margin = new Thickness(0, 8, 0, 0), Child = words,
            };
        }

        /// <summary>A check's mark in a round badge: ✓ passed, ! to check, ✕ to fix, i worth knowing.</summary>
        private static FrameworkElement Badge(Mark mark)
        {
            var (glyph, fill, ink) = mark switch
            {
                Mark.Pass => ("", GreenFill, Green),
                Mark.Check => ("", Brushes.White, Amber),
                Mark.Fix => ("", Brushes.White, Red),
                _ => ("", GreyFill, CardLook.Faint),
            };
            return new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = fill, Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock
                {
                    Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 11, Foreground = ink,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
        }

        /// <summary>The chain that places a component, each name clickable, the component itself in bold.</summary>
        private FrameworkElement Chain(IReadOnlyList<Component> chain, Component component)
        {
            var line = Line(6, 13);
            for (int i = 0; i < chain.Count; i++)
            {
                if (i > 0) line.Inlines.Add(new Run("  →  ") { Foreground = CardLook.Faint });
                if (chain[i] == component) line.Inlines.Add(new Run(chain[i].Name) { Foreground = CardLook.Ink, FontWeight = FontWeights.SemiBold });
                else line.Inlines.Add(Named(chain[i].Name));
            }
            line.ToolTip = "Each component holds the next one at its number. The chain is lit on the schema.";
            return line;
        }

        /// <summary>Keys, one per line, their domain faded.</summary>
        private static FrameworkElement Keys(IEnumerable<string> keys)
        {
            var list = new StackPanel { Margin = new Thickness(0, 5, 0, 0) };
            foreach (var key in keys)
            {
                var line = new TextBlock { FontSize = 13, LineHeight = 19 };
                CardLook.Key(line.Inlines, key);
                list.Children.Add(line);
            }
            return list;
        }

        private void Names(TextBlock line, IEnumerable<string> names, string between = ", ")
        {
            bool first = true;
            foreach (var name in names)
            {
                if (!first) line.Inlines.Add(new Run(between) { Foreground = CardLook.Faint });
                line.Inlines.Add(Named(name));
                first = false;
            }
        }

        private static TextBlock Line(double top, double size) =>
            new() { Margin = new Thickness(0, top == 0 ? 0 : 5, 0, 0), TextWrapping = TextWrapping.Wrap, FontSize = size, LineHeight = size + 6 };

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

        private static Ellipse Dot(Brush fill, double size) => new() { Width = size, Height = size, Fill = fill };

        private static string S(int n) => n > 1 ? "s" : "";

        private static Brush Frozen(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }
    }
}
