using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace Mosaic.Ui
{
    /// <summary>
    /// The pieces the forms are made of, one look for every page that edits items — the management, the site, the
    /// simulation…: white cards on a soft page, the card's name above its fields, labels in a softer ink, and, for a long
    /// form, the list of its cards at the top to jump to one.
    /// </summary>
    public static class FormLook
    {
        public static readonly Brush Page = Frozen(0xF7, 0xF7, 0xF9);
        public static readonly Brush CardFill = Frozen(0xFF, 0xFF, 0xFF);
        public static readonly Brush CardLine = Frozen(0xE6, 0xE6, 0xEB);

        /// <summary>A card of the form: its name, a note under it when there is one, its fields.</summary>
        public static Border Card(string title, string note, FrameworkElement body)
        {
            var panel = new StackPanel();
            panel.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 14.5, Foreground = CardLook.Ink });
            if (!string.IsNullOrEmpty(note))
                panel.Children.Add(new TextBlock { Text = note, Foreground = CardLook.Faint, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            body.Margin = new Thickness(0, 10, 0, 0);
            panel.Children.Add(body);
            return new Border
            {
                Background = CardFill, BorderBrush = CardLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
                Padding = new Thickness(18, 14, 18, 16), Margin = new Thickness(0, 12, 0, 0), Child = panel,
            };
        }

        /// <summary>A label of a field, in the softer ink.</summary>
        public static TextBlock Label(string text, string tip = null) => new()
        {
            Text = text, Foreground = CardLook.Soft, FontSize = 13, VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap, ToolTip = tip, Margin = new Thickness(0, 0, 12, 0),
        };

        /// <summary>
        /// The cards of a long form as chips at its top: a click brings one into view. A chip follows its card — hidden
        /// with it when the item leaves it out.
        /// </summary>
        public static WrapPanel Index(IEnumerable<(string Title, FrameworkElement Card)> cards)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            foreach (var (title, card) in cards)
            {
                var chip = CardLook.Chip(title);
                chip.Cursor = System.Windows.Input.Cursors.Hand;
                chip.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(UIElement.Visibility)) { Source = card });
                chip.MouseLeftButtonUp += (_, _) => card.BringIntoView(new Rect(0, 0, card.ActualWidth, 40));
                row.Children.Add(chip);
            }
            return row;
        }

        private static Brush Frozen(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }
    }
}
