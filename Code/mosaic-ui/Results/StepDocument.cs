using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Mosaic.Orchestration;

namespace Mosaic.Ui
{
    /// <summary>
    /// A treatment's step file (<see cref="StepTrace"/>, <c>.steps.txt</c>) opened from the results, laid out as the model's
    /// definition is: the components in their order on the left, the step as a flow on one line in the middle — faded where
    /// a component waited —, and on the right the step chosen and what the chosen component wrote, each variable with its curve
    /// over the season and the step marked on it.
    /// </summary>
    public sealed class StepDocument : Grid
    {
        private static readonly Brush Ink = Frozen(0x1F, 0x1F, 0x27);
        private static readonly Brush Faint = Frozen(0x8A, 0x8A, 0x93);
        private static readonly Brush Rule = Frozen(0xE4, 0xE4, 0xEA);
        private static readonly Brush Card = Frozen(0xFF, 0xFF, 0xFF);
        private static readonly Brush Board = Frozen(0xF7, 0xF7, 0xF9);
        private static readonly Brush Accent = Frozen(0x25, 0x63, 0xEB);
        private static readonly Brush AccentSoft = Frozen(0xEE, 0xF3, 0xFF);
        private static readonly Brush Ocre = Frozen(0x92, 0x40, 0x0E);
        private static readonly FontFamily Mono = new("Consolas");

        private readonly StepTrace.StepFile _file;
        private readonly ListBox _order = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
        private readonly StackPanel _flow = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 20, 0) };
        private readonly ScrollViewer _flowScroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        private readonly Slider _step = new() { Minimum = 0, SmallChange = 1, LargeChange = 7, IsSnapToTickEnabled = true, TickFrequency = 1, Margin = new Thickness(6, 0, 6, 0) };
        private readonly TextBlock _date = new() { FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Ink };
        private readonly TextBlock _stepOf = new() { Foreground = Faint, Margin = new Thickness(0, 2, 0, 0) };
        private readonly TextBlock _componentTitle = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Ink, TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock _componentState = new() { FontSize = 12, Margin = new Thickness(0, 2, 0, 8), TextWrapping = TextWrapping.Wrap };
        private readonly StackPanel _values = new();
        private readonly Dictionary<int, double?[]> _series = new();
        private readonly List<(Border Chip, TextBlock State)> _chips = new();
        private readonly List<(TextBlock Value, Canvas Curve, int Column)> _rows = new();
        private StepTrace.StepComponent _chosen;
        private bool _filling;

        private const double CurveWidth = 140, CurveHeight = 26;

        public StepDocument(string path)
        {
            Background = Board;
            _file = StepTrace.Read(path);
            if (_file == null || _file.Steps.Count == 0 || _file.Components.Count == 0)
            {
                Children.Add(new TextBlock
                {
                    Text = "This file holds no step.", Foreground = Faint, FontSize = 14,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                });
                return;
            }

            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 240 });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(460) });

            // ---- the order, on the left
            var left = new DockPanel { Margin = new Thickness(10, 12, 6, 10) };
            var orderTitle = new TextBlock { Text = "Order", FontSize = 12, Foreground = Faint, Margin = new Thickness(10, 0, 0, 6) };
            DockPanel.SetDock(orderTitle, Dock.Top);
            left.Children.Add(orderTitle);
            if (Application.Current.TryFindResource("SideListItem") is Style row) _order.ItemContainerStyle = row;
            ScrollViewer.SetHorizontalScrollBarVisibility(_order, ScrollBarVisibility.Disabled);
            for (int i = 0; i < _file.Components.Count; i++)
            {
                var line = new DockPanel();
                var number = new TextBlock { Text = (i + 1).ToString(CultureInfo.InvariantCulture), Foreground = Faint, Width = 24, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(number, Dock.Left);
                line.Children.Add(number);
                line.Children.Add(new TextBlock { Text = _file.Components[i].Name, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
                _order.Items.Add(new ListBoxItem { Content = line, Tag = _file.Components[i], ToolTip = _file.Components[i].Name });
            }
            _order.SelectionChanged += (_, _) =>
            {
                if (_filling || (_order.SelectedItem as ListBoxItem)?.Tag is not StepTrace.StepComponent component) return;
                Choose(component);
            };
            left.Children.Add(_order);
            SetColumn(left, 0);
            Children.Add(left);

            // ---- the flow, in the middle: the step on one line
            var middle = new Border
            {
                Background = Card, BorderBrush = Rule, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
                Margin = new Thickness(6, 12, 6, 12),
            };
            _flowScroll.Content = _flow;
            middle.Child = _flowScroll;
            SetColumn(middle, 1);
            Children.Add(middle);
            for (int i = 0; i < _file.Components.Count; i++)
            {
                if (i > 0) _flow.Children.Add(new TextBlock { Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 10, Foreground = Faint, Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
                _flow.Children.Add(ChipOf(i, _file.Components[i]));
            }

            // ---- the step and the chosen component, on the right
            var right = new Border
            {
                Background = Card, BorderBrush = Rule, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
                Margin = new Thickness(6, 12, 12, 12), Padding = new Thickness(18, 16, 18, 12),
            };
            var panel = new DockPanel();
            var head = new StackPanel();
            head.Children.Add(_date);
            head.Children.Add(_stepOf);
            var bar = new DockPanel { Margin = new Thickness(0, 10, 0, 14) };
            var back = ButtonLook.Icon("", "The step before (←)", () => Step(-1));
            var next = ButtonLook.Icon("", "The next step (→)", () => Step(1));
            DockPanel.SetDock(back, Dock.Left);
            DockPanel.SetDock(next, Dock.Right);
            bar.Children.Add(back);
            bar.Children.Add(next);
            bar.Children.Add(_step);
            head.Children.Add(bar);
            head.Children.Add(new Border { Height = 1, Background = Rule, Margin = new Thickness(0, 0, 0, 12) });
            head.Children.Add(_componentTitle);
            head.Children.Add(_componentState);
            DockPanel.SetDock(head, Dock.Top);
            panel.Children.Add(head);
            panel.Children.Add(new ScrollViewer { Content = _values, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            right.Child = panel;
            SetColumn(right, 2);
            Children.Add(right);

            _step.Maximum = _file.Steps.Count - 1;
            _step.ValueChanged += (_, _) => ShowStep();

            // ← → move the step wherever the focus is in the screen, unless a list wants them
            Focusable = true;
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Left) { Step(-1); e.Handled = true; }
                else if (e.Key == Key.Right) { Step(1); e.Handled = true; }
            };

            Choose(_file.Components[0]);
        }

        private Border ChipOf(int index, StepTrace.StepComponent component)
        {
            var state = new TextBlock { FontSize = 11, Foreground = Faint, Margin = new Thickness(0, 2, 0, 0) };
            var content = new StackPanel();
            var name = new TextBlock { FontSize = 13, Foreground = Ink };
            name.Inlines.Add(new System.Windows.Documents.Run((index + 1).ToString(CultureInfo.InvariantCulture) + "  ") { Foreground = Faint });
            name.Inlines.Add(new System.Windows.Documents.Run(component.Name));
            content.Children.Add(name);
            content.Children.Add(state);
            var chip = new Border
            {
                Background = Card, BorderBrush = Rule, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 8, 12, 8), Cursor = Cursors.Hand, Tag = component, Child = content,
            };
            chip.MouseLeftButtonUp += (_, _) => Choose(component);
            _chips.Add((chip, state));
            return chip;
        }

        private void Step(int by) => _step.Value = Math.Max(_step.Minimum, Math.Min(_step.Maximum, _step.Value + by));

        /// <summary>A component chosen — in the order, or on the flow —: its variables with their season's curves.</summary>
        private void Choose(StepTrace.StepComponent component)
        {
            _chosen = component;
            _filling = true;
            _order.SelectedItem = _order.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag == component);
            _filling = false;

            _values.Children.Clear();
            _rows.Clear();
            if (component.Variables.Count == 0)
                _values.Children.Add(new TextBlock { Text = "It writes nothing.", Foreground = Faint });
            foreach (var (key, column) in component.Variables)
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CurveWidth + 12) });
                var words = new StackPanel();
                words.Children.Add(new TextBlock { Text = key, FontFamily = Mono, FontSize = 11, Foreground = Faint, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = key });
                var value = new TextBlock { FontFamily = Mono, FontSize = 13, Foreground = Ink, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) };
                words.Children.Add(value);
                row.Children.Add(words);
                var curve = new Canvas { Width = CurveWidth, Height = CurveHeight, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, ClipToBounds = false };
                SetColumn(curve, 1);
                row.Children.Add(curve);
                _values.Children.Add(row);
                _rows.Add((value, curve, column));
            }
            ShowStep();
            BringChipIntoView();
        }

        /// <summary>The step under the slider: the flow lit as it ran, the chosen component's values and the marks on their curves.</summary>
        private void ShowStep()
        {
            if (_chosen == null) return;
            int step = (int)_step.Value;
            int ran = 0;
            foreach (var (chip, state) in _chips)
            {
                var component = (StepTrace.StepComponent)chip.Tag;
                var why = _file.WhyNot(step, component);
                if (why == null) ran++;
                bool chosen = component == _chosen;
                chip.Opacity = why == null ? 1.0 : 0.4;
                chip.BorderBrush = chosen ? Accent : Rule;
                chip.BorderThickness = new Thickness(chosen ? 2 : 1);
                chip.Background = chosen ? AccentSoft : Card;
                state.Text = why == null ? "ran" : why;
                chip.ToolTip = component.Name + (why == null ? ": ran" : ": " + why);
            }
            foreach (var item in _order.Items.OfType<ListBoxItem>())
                item.Opacity = _file.WhyNot(step, (StepTrace.StepComponent)item.Tag) == null ? 1.0 : 0.45;

            _date.Text = _file.DateOf(step);
            _stepOf.Text = $"day {step + 1} of {_file.Steps.Count}  ·  {ran} of {_file.Components.Count} components ran";

            var waiting = _file.WhyNot(step, _chosen);
            _componentTitle.Text = _chosen.Name;
            _componentState.Text = waiting == null ? "ran this step" : waiting + " — its values are those of the last step it ran";
            _componentState.Foreground = waiting == null ? Faint : Ocre;

            foreach (var (value, curve, column) in _rows)
            {
                var text = _file.Value(step, column);
                value.Text = text.Length == 0 ? "—" : text;
                value.ToolTip = text.Length > 40 ? text : null;
                value.Foreground = waiting == null ? Ink : Faint;
                Draw(curve, Series(column), step);
            }
        }

        private void BringChipIntoView()
        {
            var chip = _chips.FirstOrDefault(c => c.Chip.Tag == _chosen).Chip;
            chip?.Dispatcher.BeginInvoke(new Action(() => chip.BringIntoView()), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        // ------------------------------------------------------------------ the curves

        /// <summary>A column over the season, as numbers: a list as its sum, a flag as 0 or 1; null where there is none.</summary>
        private double?[] Series(int column)
        {
            if (_series.TryGetValue(column, out var known)) return known;
            var series = Enumerable.Range(0, _file.Steps.Count).Select(d => Number(_file.Value(d, column))).ToArray();
            _series[column] = series;
            return series;
        }

        private static double? Number(string cell)
        {
            if (string.IsNullOrEmpty(cell)) return null;
            if (cell == "True") return 1;
            if (cell == "False") return 0;
            var text = cell[0] == 'Σ' ? cell.Substring(1) : cell;
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var x)) return double.IsFinite(x) ? x : null;
            if (!text.Contains('|')) return null;
            double sum = 0;
            bool any = false;
            foreach (var part in text.Split('|'))
            {
                var number = part.Contains(':') ? part[(part.LastIndexOf(':') + 1)..] : part;
                if (double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var y) && double.IsFinite(y))
                {
                    sum += y;
                    any = true;
                }
            }
            return any ? sum : null;
        }

        /// <summary>The season's curve, flat when it never moves, the chosen step marked with a dot.</summary>
        private static void Draw(Canvas canvas, double?[] series, int step)
        {
            canvas.Children.Clear();
            var known = series.Select((v, i) => (v, i)).Where(p => p.v != null).ToList();
            if (known.Count < 2) return;
            double min = known.Min(p => p.v.Value), max = known.Max(p => p.v.Value);
            double span = max - min;
            double X(int i) => i * CurveWidth / Math.Max(1, series.Length - 1);
            double Y(double v) => span <= 0 ? CurveHeight / 2 : CurveHeight - (v - min) / span * CurveHeight;

            var points = new PointCollection(known.Select(p => new Point(X(p.i), Y(p.v.Value))));
            canvas.Children.Add(new Polyline { Points = points, Stroke = Faint, StrokeThickness = 1.2, StrokeLineJoin = PenLineJoin.Round });

            var cursor = new Line { X1 = X(step), X2 = X(step), Y1 = -2, Y2 = CurveHeight + 2, Stroke = Rule, StrokeThickness = 1 };
            canvas.Children.Insert(0, cursor);
            if (step < series.Length && series[step] is { } here)
            {
                var dot = new Ellipse { Width = 7, Height = 7, Fill = Accent };
                SetLeft(dot, X(step) - 3.5);
                SetTop(dot, Y(here) - 3.5);
                canvas.Children.Add(dot);
            }
        }

        private static void SetLeft(UIElement element, double x) => Canvas.SetLeft(element, x);
        private static void SetTop(UIElement element, double y) => Canvas.SetTop(element, y);

        private static Brush Frozen(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }
    }
}
