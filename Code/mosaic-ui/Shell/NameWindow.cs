using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Mosaic.Ui
{
    /// <summary>
    /// A name asked for — a new variety's, a renamed species' — with why it is refused while it is: empty, or taken.
    /// </summary>
    public sealed class NameWindow : Window
    {
        private readonly TextBox _name = new() { Padding = new Thickness(4, 3, 4, 3) };
        private readonly TextBlock _why = new() { Foreground = new SolidColorBrush(Color.FromRgb(0xB9, 0x1C, 0x1C)), Margin = new Thickness(0, 4, 0, 0), MinHeight = 16 };
        private readonly Button _ok = new() { Content = "OK", Padding = new Thickness(18, 3, 18, 3), IsDefault = true };

        private NameWindow(string title, string label, string initial, Func<string, string> refused)
        {
            Title = title;
            Width = 420;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            var root = new StackPanel { Margin = new Thickness(16) };
            root.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 4) });
            root.Children.Add(_name);
            root.Children.Add(_why);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            var cancel = new Button { Content = "Cancel", Padding = new Thickness(14, 3, 14, 3), Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
            _ok.Click += (_, _) => DialogResult = true;
            buttons.Children.Add(_ok);
            buttons.Children.Add(cancel);
            root.Children.Add(buttons);
            Content = root;

            _name.TextChanged += (_, _) =>
            {
                var why = refused(_name.Text.Trim()) ?? "";
                _why.Text = why;
                _ok.IsEnabled = why.Length == 0;
            };
            _name.Text = initial;
            Loaded += (_, _) => { _name.Focus(); _name.SelectAll(); };
        }

        /// <summary>The name typed, trimmed; null when cancelled. <paramref name="refused"/> says why a name is not one.</summary>
        public static string Ask(Window owner, string title, string label, string initial, Func<string, string> refused)
        {
            var window = new NameWindow(title, label, initial, refused) { Owner = owner };
            return window.ShowDialog() == true ? window._name.Text.Trim() : null;
        }
    }
}
