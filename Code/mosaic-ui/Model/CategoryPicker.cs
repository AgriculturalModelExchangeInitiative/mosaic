using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Mosaic.Ui
{
    /// <summary>
    /// The category of a package, asked for when it is imported or changed: one of the registry's, or a new one by the name
    /// typed. A line down to a component of the crop files the package beside those that implement it already.
    /// </summary>
    public sealed class CategoryPicker : Window
    {
        private readonly TextBox _text = new() { Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 0, 0, 8) };
        private readonly ListBox _list = new() { Height = 320, DisplayMemberPath = nameof(CategoryPlace.Path) };

        private CategoryPicker(string package, IReadOnlyList<CategoryPlace> places, string category, string implements, string leave)
        {
            Title = $"Category of “{package}”";
            Width = 520;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            var ok = ButtonLook.Primary(new Button { Content = "OK", Padding = new Thickness(18, 3, 18, 3), IsDefault = true });
            ok.Click += (_, _) => DialogResult = true;
            var none = new Button { Content = leave, Padding = new Thickness(14, 3, 14, 3), Margin = new Thickness(8, 0, 0, 0), IsCancel = true };

            void Filter()
            {
                var typed = _text.Text.Trim();
                var words = typed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var shown = places.Where(p => words.All(w => p.Path.Contains(w, StringComparison.CurrentCultureIgnoreCase))).ToList();
                if (typed.Length > 0 && places.All(p => !string.Equals(p.Name, typed, StringComparison.CurrentCultureIgnoreCase)))
                    shown.Add(new CategoryPlace(typed, $"New category “{typed}”"));
                _list.ItemsSource = shown;
                _list.SelectedItem = typed.Length > 0
                    ? shown.FirstOrDefault()
                    : shown.FirstOrDefault(p => p.Name == category && p.Implements == implements) ?? shown.FirstOrDefault(p => p.Name == category);
                if (_list.SelectedItem != null) _list.ScrollIntoView(_list.SelectedItem);
            }
            _text.TextChanged += (_, _) => Filter();
            _text.PreviewKeyDown += (_, e) =>
            {
                int by = e.Key == Key.Down ? 1 : e.Key == Key.Up ? -1 : 0;
                if (by == 0 || _list.Items.Count == 0) return;
                _list.SelectedIndex = Math.Clamp(_list.SelectedIndex + by, 0, _list.Items.Count - 1);
                _list.ScrollIntoView(_list.SelectedItem);
                e.Handled = true;
            };
            _list.SelectionChanged += (_, _) => ok.IsEnabled = _list.SelectedItem != null;
            _list.MouseDoubleClick += (_, _) => { if (_list.SelectedItem != null) DialogResult = true; };
            Filter();
            ok.IsEnabled = _list.SelectedItem != null;

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            buttons.Children.Add(ok);
            buttons.Children.Add(none);
            var root = new StackPanel { Margin = new Thickness(16) };
            root.Children.Add(_text);
            root.Children.Add(_list);
            root.Children.Add(buttons);
            Content = root;
            Loaded += (_, _) => _text.Focus();
        }

        /// <summary>The place chosen; null when it was left without one, by the button named <paramref name="leave"/>.</summary>
        public static CategoryPlace Ask(Window owner, string package, IReadOnlyList<CategoryPlace> places, string leave, string category = "", string implements = "")
        {
            var window = new CategoryPicker(package, places, category, implements, leave) { Owner = owner };
            return window.ShowDialog() == true ? window._list.SelectedItem as CategoryPlace : null;
        }
    }
}
