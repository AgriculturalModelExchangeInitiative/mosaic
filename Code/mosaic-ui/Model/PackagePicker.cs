using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Mosaic.Ui
{
    /// <summary>
    /// A CROP2ML package picked from a short list: a search box over the names, Enter or a double-click to take one,
    /// Esc to leave. What a case of the plan is given by “Add a component here…”.
    /// </summary>
    public static class PackagePicker
    {
        /// <summary>The name picked, or null when the window is left.</summary>
        public static string Pick(Window owner, IReadOnlyList<string> names, string title)
        {
            var search = new TextBox { Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 0, 0, 8) };
            var list = new ListBox { ItemsSource = names, BorderThickness = new Thickness(0) };
            var take = new Button { Content = "Add", Padding = new Thickness(14, 3, 14, 3), IsDefault = true, Margin = new Thickness(8, 0, 0, 0) };
            var leave = new Button { Content = "Cancel", Padding = new Thickness(14, 3, 14, 3), IsCancel = true };
            if (Application.Current?.TryFindResource("Primary") is Style primary) take.Style = primary;

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            buttons.Children.Add(leave);
            buttons.Children.Add(take);
            var body = new DockPanel { Margin = new Thickness(14) };
            DockPanel.SetDock(search, Dock.Top);
            DockPanel.SetDock(buttons, Dock.Bottom);
            body.Children.Add(search);
            body.Children.Add(buttons);
            body.Children.Add(new Border
            {
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xE4, 0xE4, 0xE7)), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4), Child = list,
            });

            var window = new Window
            {
                Title = title, Owner = owner, Content = body, Width = 420, Height = 480, ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.CanResizeWithGrip,
            };
            string picked = null;
            void Take()
            {
                if (list.SelectedItem is not string name) return;
                picked = name;
                window.DialogResult = true;
            }

            // the list narrows as one types: every word must be in the name; the first that fits is chosen
            search.TextChanged += (_, _) =>
            {
                var words = search.Text.Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
                list.ItemsSource = names.Where(n => words.All(w => n.Contains(w, System.StringComparison.OrdinalIgnoreCase))).ToList();
                if (list.Items.Count > 0) list.SelectedIndex = 0;
            };
            search.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Down && list.Items.Count > 0)
                {
                    list.SelectedIndex = System.Math.Min(list.SelectedIndex + 1, list.Items.Count - 1);
                    list.ScrollIntoView(list.SelectedItem);
                    e.Handled = true;
                }
                else if (e.Key == Key.Up && list.SelectedIndex > 0)
                {
                    list.SelectedIndex--;
                    list.ScrollIntoView(list.SelectedItem);
                    e.Handled = true;
                }
            };
            list.MouseDoubleClick += (_, _) => Take();
            take.Click += (_, _) => Take();
            window.Loaded += (_, _) => search.Focus();
            return window.ShowDialog() == true ? picked : null;
        }
    }
}
