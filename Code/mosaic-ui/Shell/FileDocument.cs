using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Mosaic.Ui
{
    /// <summary>
    /// A file of the project, opened from the explorer, while its own editor is still to come: where it
    /// is, whether it is there, and the items it holds. It says so, and names the screen of the former application
    /// that edits it meanwhile.
    /// </summary>
    public sealed class FileDocument : ScrollViewer
    {
        private static readonly Brush Faint = new SolidColorBrush(Color.FromRgb(0x6B, 0x6B, 0x76));
        private static readonly Brush Warning = new SolidColorBrush(Color.FromRgb(0xB9, 0x1C, 0x1C));

        public FileDocument(ProjectNode file)
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            Padding = new Thickness(18, 14, 18, 14);

            var panel = new StackPanel { MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left };

            panel.Children.Add(new TextBlock { Text = file.Title, FontSize = 18, FontWeight = FontWeights.SemiBold });

            var path = new TextBox
            {
                Text = file.Path ?? "The project names no file for this.",
                IsReadOnly = true,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Foreground = Faint,
                FontFamily = new FontFamily("Consolas"),
                Margin = new Thickness(0, 4, 0, 0),
                TextWrapping = TextWrapping.Wrap,
            };
            panel.Children.Add(path);

            if (file.Path != null && !File.Exists(file.Path))
                panel.Children.Add(new TextBlock { Text = "This file cannot be found.", Foreground = Warning, Margin = new Thickness(0, 4, 0, 0) });

            if (file.Path != null && Directory.Exists(System.IO.Path.GetDirectoryName(file.Path)))
            {
                var folder = new Button { Content = "Open folder", Padding = new Thickness(10, 2, 10, 2), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
                folder.Click += (_, _) => Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file.Path}\"") { UseShellExecute = true });
                panel.Children.Add(folder);
            }

            var items = file.Children.Select(c => c.Title).ToList();
            panel.Children.Add(new TextBlock
            {
                Text = items.Count == 0 ? "No items." : $"{items.Count} item(s)",
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 18, 0, 6),
            });
            if (items.Count > 0)
            {
                var list = new ListBox { MaxHeight = 420, MinWidth = 360, HorizontalAlignment = HorizontalAlignment.Left };
                foreach (var item in items) list.Items.Add(item);
                panel.Children.Add(list);
            }

            panel.Children.Add(new TextBlock
            {
                Text = "This screen's editor is coming.",
                Foreground = Faint,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 18, 0, 0),
            });

            Content = panel;
        }

    }
}
