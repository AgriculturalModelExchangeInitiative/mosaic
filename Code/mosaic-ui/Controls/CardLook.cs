using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Mosaic.Ui
{
    /// <summary>
    /// The pieces the details on the right are made of, one look for the component's, the group's and the simulation's
    /// cards: a readable title, chips for what places it, sections with their count, a variable's key with its domain
    /// faded and its name ahead, small tags, and alerts in boxes rather than red text.
    /// </summary>
    public static class CardLook
    {
        public static readonly Brush Ink = Frozen(0x1F, 0x1F, 0x27);
        public static readonly Brush Soft = Frozen(0x45, 0x45, 0x4E);
        public static readonly Brush Faint = Frozen(0x8A, 0x8A, 0x93);
        public static readonly Brush Link = Frozen(0x25, 0x63, 0xEB);
        public static readonly Brush ChipFill = Frozen(0xF1, 0xF1, 0xF4);
        public static readonly Brush AccentFill = Frozen(0xEE, 0xF3, 0xFF);
        public static readonly Brush AmberFill = Frozen(0xFE, 0xF3, 0xE2);
        public static readonly Brush AmberInk = Frozen(0x92, 0x40, 0x0E);
        public static readonly Brush RedFill = Frozen(0xFD, 0xEC, 0xEC);
        public static readonly Brush RedInk = Frozen(0xB9, 0x1C, 0x1C);
        public static readonly FontFamily Mono = new("Cascadia Mono, Consolas");

        /// <summary>The card's title: the component's or the group's name, large and in the text's face.</summary>
        public static TextBlock Title(string text) => new()
        {
            Text = text, FontSize = 19, FontWeight = FontWeights.SemiBold, Foreground = Ink,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6),
        };

        /// <summary>A row of chips that wraps.</summary>
        public static WrapPanel Chips() => new() { Margin = new Thickness(0, 0, 0, 10) };

        /// <summary>A small rounded label: a package, a group with its colour, a place in the step, a condition.</summary>
        public static Border Chip(string text, bool mono = false, Brush fill = null, Brush ink = null, Color? dot = null, string tip = null)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            if (dot is { } colour)
                row.Children.Add(new System.Windows.Shapes.Ellipse
                {
                    Width = 7, Height = 7, Fill = new SolidColorBrush(colour), Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                });
            var words = new TextBlock
            {
                Text = text, FontSize = 11.5, Foreground = ink ?? Soft, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            if (mono) words.FontFamily = Mono;
            row.Children.Add(words);
            return new Border
            {
                Background = fill ?? ChipFill, CornerRadius = new CornerRadius(5), Padding = new Thickness(7, 2, 8, 3),
                Margin = new Thickness(0, 0, 6, 6), Child = row, ToolTip = tip,
            };
        }

        /// <summary>A section's head: its name, and how many it holds in a pill.</summary>
        public static FrameworkElement Section(string title, int? count = null)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 6) };
            row.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center });
            if (count is { } n)
                row.Children.Add(new Border
                {
                    Background = ChipFill, CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 0, 6, 1), Margin = new Thickness(7, 1, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = n.ToString(), FontSize = 11, Foreground = Soft },
                });
            return row;
        }

        /// <summary>A section's head written « Title  n », as the cards build them, made a head with its count.</summary>
        public static FrameworkElement Section(string titleAndCount)
        {
            var at = titleAndCount.LastIndexOf("  ", System.StringComparison.Ordinal);
            if (at > 0 && int.TryParse(titleAndCount[(at + 2)..].Trim(), out var n))
                return Section(titleAndCount[..at].Trim(), n);
            return Section(titleAndCount, null);
        }

        /// <summary>A variable's key: its domain faded (« weather. »), its name ahead.</summary>
        public static void Key(InlineCollection into, string key, Brush ink = null)
        {
            var dot = key.IndexOf('.');
            if (dot > 0 && dot < key.Length - 1)
            {
                into.Add(new Run(key[..(dot + 1)]) { FontFamily = Mono, Foreground = Faint });
                into.Add(new Run(key[(dot + 1)..]) { FontFamily = Mono, Foreground = ink ?? Ink });
            }
            else into.Add(new Run(key) { FontFamily = Mono, Foreground = ink ?? Ink });
        }

        private static readonly System.Text.RegularExpressions.Regex KeyLike =
            new(@"[“""]?([A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z0-9_]+)+)[”""]?", System.Text.RegularExpressions.RegexOptions.Compiled);

        /// <summary>
        /// A sentence whose variables are set as keys — the code face, the domain faded, the quotes dropped —, the rest as
        /// text: only what <paramref name="keys"/> knows is a key, so a component named « Crop.root » stays a name.
        /// </summary>
        public static void Prose(InlineCollection into, string text, System.Collections.Generic.ISet<string> keys, Brush ink = null)
        {
            int at = 0;
            foreach (System.Text.RegularExpressions.Match match in KeyLike.Matches(text ?? ""))
            {
                if (keys == null || !keys.Contains(match.Groups[1].Value)) continue;
                if (match.Index > at) into.Add(new Run(text[at..match.Index]) { Foreground = ink ?? Soft });
                Key(into, match.Groups[1].Value);
                at = match.Index + match.Length;
            }
            if (at < (text ?? "").Length) into.Add(new Run(text[at..]) { Foreground = ink ?? Soft });
        }

        /// <summary>A small tag after a key: « the previous step », « at Init ».</summary>
        public static InlineUIContainer Tag(string text, bool warm = true) => new(new Border
        {
            Background = warm ? AmberFill : ChipFill, CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 0, 5, 1),
            Margin = new Thickness(6, 0, 0, -2),
            Child = new TextBlock { Text = text, FontSize = 10.5, Foreground = warm ? AmberInk : Soft },
        }) { BaselineAlignment = BaselineAlignment.Center };

        /// <summary>What is wrong, or worth knowing, in a soft box of its colour; and what to do about it, under it.</summary>
        public static Border Alert(string text, bool error, string remedy = null)
        {
            var ink = error ? RedInk : AmberInk;
            var says = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = ink };
            UIElement child = says;
            if (!string.IsNullOrWhiteSpace(remedy))
            {
                var fix = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Soft, Margin = new Thickness(0, 5, 0, 0) };
                fix.Inlines.Add(new Run("What to do  ") { FontWeight = FontWeights.SemiBold, Foreground = ink });
                fix.Inlines.Add(new Run(remedy));
                child = new StackPanel { Children = { says, fix } };
            }
            return new Border
            {
                Background = error ? RedFill : AmberFill, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 7, 10, 8),
                Margin = new Thickness(0, 4, 0, 4), Child = child,
            };
        }

        /// <summary>A line of the card, wrapping.</summary>
        public static TextBlock Line(double indent = 0, double top = 0) => new()
        {
            Margin = new Thickness(indent, top, 0, 2), TextWrapping = TextWrapping.Wrap, FontSize = 12.5, LineHeight = 18,
        };

        private static Brush Frozen(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }
    }
}
