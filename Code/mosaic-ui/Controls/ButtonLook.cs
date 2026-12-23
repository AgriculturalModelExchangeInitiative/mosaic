using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Mosaic.Ui
{
    /// <summary>
    /// The buttons the screens build in code, in the look of the window's (App.xaml): an icon alone beside what it
    /// acts on, an icon and its words, and the one action a screen is for.
    /// </summary>
    public static class ButtonLook
    {
        public const string Add = "", Copy = "", Delete = "", Sort = "", Play = "", Folder = "";

        private static readonly FontFamily Symbols = new("Segoe MDL2 Assets");

        /// <summary>A glyph of the system's icon font.</summary>
        public static TextBlock Glyph(string glyph, double size = 12) => new()
        {
            Text = glyph, FontFamily = Symbols, FontSize = size, VerticalAlignment = VerticalAlignment.Center,
        };

        /// <summary>An icon and its words, side by side.</summary>
        public static StackPanel Labelled(string glyph, string text)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Glyph(glyph));
            row.Children.Add(new TextBlock { Text = text, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            return row;
        }

        /// <summary>A button of an icon and its words.</summary>
        public static Button Command(string glyph, string text, Action click, string tip = null)
        {
            var button = new Button { Content = Labelled(glyph, text), ToolTip = tip };
            button.Click += (_, _) => click();
            return button;
        }

        /// <summary>An icon alone, its words in the tooltip.</summary>
        public static Button Icon(string glyph, string tip, Action click)
        {
            var button = new Button { Content = Glyph(glyph), ToolTip = tip };
            if (Application.Current?.TryFindResource("Icon") is Style style) button.Style = style;
            button.Click += (_, _) => click();
            return button;
        }

        /// <summary>The button made the screen's one action: the accent, filled.</summary>
        public static T Primary<T>(T button) where T : Button
        {
            if (Application.Current?.TryFindResource("Primary") is Style style) button.Style = style;
            return button;
        }

        /// <summary>A menu item that does one thing.</summary>
        public static MenuItem Item(string header, Action click)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => click();
            return item;
        }
    }
}
