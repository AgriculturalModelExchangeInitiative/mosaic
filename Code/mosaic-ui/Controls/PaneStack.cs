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
    /// Side views stacked side by side, as Claude's side panels: each shown or folded on its own, each as wide as it was
    /// left, its left edge dragged to widen it; none shown, the stack folds and the page takes its room. One stack beside
    /// the model's schema (the plan's list, the details, the order check), another beside a component's definition.
    /// </summary>
    public sealed class PaneStack : Border
    {
        private const double MinPane = 220, MaxPane = 900, Grip = 6;

        private sealed class Pane
        {
            public string Key;
            public Border Box;
            public double Width;
            public TextBlock Title;
        }

        private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal };
        private readonly List<Pane> _panes = new();

        /// <summary>A view shown or folded: the icons that open them are lit again.</summary>
        public event Action Changed;

        public PaneStack()
        {
            Background = new SolidColorBrush(Color.FromRgb(0xFA, 0xFA, 0xFC));
            Child = _row;
            Visibility = Visibility.Collapsed;
        }

        /// <summary>A view of the stack, folded at first: its title and its close button above its content.</summary>
        public void Add(string key, string title, FrameworkElement content, double width, string hideTip)
        {
            var close = new Button
            {
                MinWidth = 26, MinHeight = 24, Padding = new Thickness(0), ToolTip = hideTip,
                Content = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 10 },
            };
            if (Application.Current?.TryFindResource("Icon") is Style icon) close.Style = icon;
            close.Click += (_, _) => Show(key, false);
            DockPanel.SetDock(close, Dock.Right);
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            head.Children.Add(close);
            var heading = new TextBlock
            {
                Text = title, FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush(Color.FromRgb(0x8A, 0x8A, 0x93)),
            };
            head.Children.Add(heading);
            DockPanel.SetDock(head, Dock.Top);

            // its left edge: a thin line, a wider grip — dragged, the view widens or narrows
            var grip = new Thumb { Width = Grip, Cursor = System.Windows.Input.Cursors.SizeWE, Template = GripTemplate() };
            DockPanel.SetDock(grip, Dock.Left);
            var pane = new Pane { Key = key, Width = width, Title = heading };
            grip.DragDelta += (_, e) =>
            {
                pane.Width = Math.Clamp(pane.Width - e.HorizontalChange, MinPane, MaxPane);
                pane.Box.Width = pane.Width;
            };

            var inner = new DockPanel { Margin = new Thickness(10, 6, 8, 8) };
            inner.Children.Add(head);
            inner.Children.Add(content);
            pane.Box = new Border
            {
                Width = width, Visibility = Visibility.Collapsed,
                Child = new DockPanel { Children = { grip, inner } },
            };
            _panes.Add(pane);
            _row.Children.Add(pane.Box);
        }

        /// <summary>A view's title changed: the same view showing something else.</summary>
        public void Retitle(string key, string title)
        {
            if (_panes.FirstOrDefault(p => p.Key == key) is { } pane) pane.Title.Text = title;
        }

        public bool IsOpen(string key) => _panes.FirstOrDefault(p => p.Key == key)?.Box.Visibility == Visibility.Visible;

        public void Toggle(string key) => Show(key, !IsOpen(key));

        public void Show(string key, bool open)
        {
            var pane = _panes.FirstOrDefault(p => p.Key == key);
            if (pane == null || IsOpen(key) == open) return;
            pane.Box.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            Fold();
            Changed?.Invoke();
        }

        private bool _suspended;

        /// <summary>Folded whatever views are open — the page beside it has none to show —, and back as it was when lifted.</summary>
        public bool Suspended
        {
            get => _suspended;
            set
            {
                _suspended = value;
                Fold();
            }
        }

        private void Fold() =>
            Visibility = !_suspended && _panes.Any(p => p.Box.Visibility == Visibility.Visible) ? Visibility.Visible : Visibility.Collapsed;

        private static ControlTemplate GripTemplate()
        {
            var hit = new FrameworkElementFactory(typeof(Border));
            hit.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            var line = new FrameworkElementFactory(typeof(Border));
            line.SetValue(WidthProperty, 1.0);
            line.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Left);
            line.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0xE4, 0xE4, 0xEA)));
            hit.AppendChild(line);
            return new ControlTemplate(typeof(Thumb)) { VisualTree = hit };
        }
    }
}
