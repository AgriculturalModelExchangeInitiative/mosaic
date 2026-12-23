using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Mosaic.Ui
{
    /// <summary>A search field: a magnifier, the words typed, a faint invitation while it is empty. One look for every list.</summary>
    public sealed class SearchBox : Grid
    {
        private readonly TextBox _box = new() { Padding = new Thickness(26, 4, 6, 4) };
        private readonly TextBlock _hint;

        /// <summary>The words typed changed.</summary>
        public event Action Changed;

        public SearchBox(string invitation = "Search")
        {
            _hint = new TextBlock
            {
                Text = invitation, Foreground = CardLook.Faint, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(28, 0, 0, 1),
            };
            var glass = new TextBlock
            {
                Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 11, Foreground = CardLook.Faint,
                IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 0, 0),
            };
            Children.Add(_box);
            Children.Add(glass);
            Children.Add(_hint);
            _box.TextChanged += (_, _) =>
            {
                _hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                Changed?.Invoke();
            };
        }

        public string Text
        {
            get => _box.Text;
            set => _box.Text = value ?? "";
        }

        /// <summary>Whether a text holds the words typed — all of them, in any case and order.</summary>
        public bool Matches(string text)
        {
            var words = _box.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var word in words)
                if ((text ?? "").IndexOf(word, StringComparison.OrdinalIgnoreCase) < 0) return false;
            return true;
        }
    }
}
