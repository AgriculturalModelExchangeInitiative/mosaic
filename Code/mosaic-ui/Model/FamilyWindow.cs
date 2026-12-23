using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Mosaic.Ui
{
    /// <summary>
    /// The rest of a variant's family, offered after one of its components replaced another: each change a box, ticked
    /// when the renaming says it surely belongs, left for the user to tick otherwise.
    /// </summary>
    public sealed class FamilyWindow : Window
    {
        private static readonly Brush Faint = new SolidColorBrush(Color.FromRgb(0x6B, 0x6B, 0x76));
        private readonly List<(ComponentVariants.Change Change, CheckBox Box)> _rows = new();

        private FamilyWindow(string from, string to, IReadOnlyList<ComponentVariants.Change> changes)
        {
            Title = "The rest of the variant";
            Width = 860;
            SizeToContent = SizeToContent.Height;
            MaxHeight = 640;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;

            var root = new DockPanel { Margin = new Thickness(16) };
            var head = new TextBlock
            {
                Text = $"“{to}” has replaced “{from}”. These components are of the same family: do the same?",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10),
            };
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var ok = new Button { Content = "Apply", Padding = new Thickness(14, 3, 14, 3), IsDefault = true };
            var no = new Button { Content = "Only this component", Padding = new Thickness(14, 3, 14, 3), Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
            ok.Click += (_, _) => DialogResult = true;
            buttons.Children.Add(ok);
            buttons.Children.Add(no);
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);

            var list = new StackPanel();
            foreach (var change in changes)
            {
                var text = change switch
                {
                    { Off: { } off, On: { } on } => $"“{on}” replaces “{off}”",
                    { On: { } on } => $"add “{on}”",
                    { Off: { } off } => $"remove “{off}”",
                    _ => "",
                };
                var line = new TextBlock { TextWrapping = TextWrapping.Wrap };
                line.Inlines.Add(new System.Windows.Documents.Run(text));
                line.Inlines.Add(new System.Windows.Documents.Run("  — " + change.Why) { Foreground = Faint });
                var box = new CheckBox { Content = line, IsChecked = change.Ticked, Margin = new Thickness(0, 2, 0, 2) };
                list.Children.Add(box);
                _rows.Add((change, box));
            }
            root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            Content = root;
        }

        /// <summary>The changes kept; null when only the component itself is wanted.</summary>
        public static List<ComponentVariants.Change> Ask(Window owner, string from, string to, IReadOnlyList<ComponentVariants.Change> changes)
        {
            var window = new FamilyWindow(from, to, changes) { Owner = owner };
            return window.ShowDialog() == true ? window._rows.Where(r => r.Box.IsChecked == true).Select(r => r.Change).ToList() : null;
        }
    }
}
