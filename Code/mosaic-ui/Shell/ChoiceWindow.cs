using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace Mosaic.Ui
{
    /// <summary>One name to choose in a list.</summary>
    public sealed class ChoiceWindow : Window
    {
        private readonly ListBox _list = new() { MinHeight = 90, MaxHeight = 320 };

        private ChoiceWindow(string title, string label, IReadOnlyList<string> choices)
        {
            Title = title;
            Width = 420;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            var ok = ButtonLook.Primary(new Button { Content = "OK", Padding = new Thickness(18, 3, 18, 3), IsDefault = true, IsEnabled = false });
            ok.Click += (_, _) => DialogResult = true;
            var cancel = new Button { Content = "Cancel", Padding = new Thickness(14, 3, 14, 3), Margin = new Thickness(8, 0, 0, 0), IsCancel = true };

            _list.ItemsSource = choices;
            _list.SelectionChanged += (_, _) => ok.IsEnabled = _list.SelectedItem != null;
            _list.MouseDoubleClick += (_, _) => { if (_list.SelectedItem != null) DialogResult = true; };

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);

            var root = new StackPanel { Margin = new Thickness(16) };
            root.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
            root.Children.Add(_list);
            root.Children.Add(buttons);
            Content = root;
        }

        /// <summary>The name chosen; null when cancelled.</summary>
        public static string Ask(Window owner, string title, string label, IReadOnlyList<string> choices)
        {
            var window = new ChoiceWindow(title, label, choices) { Owner = owner };
            return window.ShowDialog() == true ? window._list.SelectedItem as string : null;
        }
    }
}
