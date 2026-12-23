using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

using Mosaic.Orchestration;
using Mosaic.Project;

namespace Mosaic.Ui
{
    /// <summary>
    /// What opens first, as Visual Studio's start window does: the projects opened lately, a search
    /// over them, and the three ways in — open a project, start a new one, or go on without one.
    ///
    /// <para><see cref="ChosenPath"/> is the project to open when the dialog says yes; null when the
    /// person goes on without one.</para>
    /// </summary>
    public sealed class StartWindow : Window
    {
        private static readonly Brush Ink = Rgb(0x1F, 0x1F, 0x24);
        private static readonly Brush Faint = Rgb(0x6B, 0x6B, 0x76);
        private static readonly Brush Line = Rgb(0xDD, 0xDD, 0xE3);
        private static readonly Brush Accent = Rgb(0x25, 0x63, 0xEB);
        private static readonly Brush Hover = Rgb(0xF1, 0xF4, 0xFB);

        private readonly TextBox _search = new() { Padding = new Thickness(6, 4, 6, 4), FontSize = 13 };
        private readonly ListBox _recent = NewList();
        private readonly ListBox _repository = NewList();
        private readonly TextBlock _empty = new()
        {
            Text = "No recently opened project.",
            Foreground = Faint,
            Margin = new Thickness(4, 10, 0, 0),
        };

        public string ChosenPath { get; private set; }

        /// <summary>The user chose to make the project from an ICASA workbook: the import screen opens.</summary>
        public bool ImportChosen { get; private set; }

        public StartWindow()
        {
            Title = "MOSAIC";
            Width = 940;
            Height = 600;
            MinWidth = 760;
            MinHeight = 480;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Background = Brushes.White;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            var root = new Grid { Margin = new Thickness(36, 28, 36, 28) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });

            var title = new StackPanel { Margin = new Thickness(0, 0, 0, 22) };
            title.Children.Add(new TextBlock { Text = "MOSAIC", FontSize = 26, FontWeight = FontWeights.Light, Foreground = Ink });
            Grid.SetColumnSpan(title, 3);
            root.Children.Add(title);

            var left = Recent();
            Grid.SetRow(left, 1);
            root.Children.Add(left);

            var right = Actions();
            Grid.SetRow(right, 1);
            Grid.SetColumn(right, 2);
            root.Children.Add(right);

            Content = root;

            _search.TextChanged += (_, _) => Fill();
            Loaded += (_, _) =>
            {
                Fill();
                if (_recent.Items.Count > 0) _recent.SelectedIndex = 0;
                _search.Focus();
            };
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) { DialogResult = false; e.Handled = true; }
                else if (e.Key == Key.Down && _search.IsKeyboardFocused && _recent.Items.Count > 0)
                {
                    _recent.SelectedIndex = Math.Max(0, _recent.SelectedIndex);
                    (_recent.ItemContainerGenerator.ContainerFromIndex(_recent.SelectedIndex) as ListBoxItem)?.Focus();
                    e.Handled = true;
                }
                else if (e.Key == Key.Enter && _search.IsKeyboardFocused && _recent.SelectedItem is ListBoxItem { Tag: RecentProject first })
                {
                    Choose(first.Path);
                    e.Handled = true;
                }
            };
        }

        // ------------------------------------------------------------------ the two columns

        private FrameworkElement Recent()
        {
            var panel = new DockPanel();

            var header = new TextBlock { Text = "Open a recent project", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Ink };
            DockPanel.SetDock(header, Dock.Top);
            panel.Children.Add(header);

            var search = new Grid { Margin = new Thickness(0, 10, 0, 8) };
            var hint = new TextBlock
            {
                Text = "Search recent projects",
                Foreground = Faint,
                Margin = new Thickness(9, 5, 0, 0),
                IsHitTestVisible = false,
            };
            _search.TextChanged += (_, _) => hint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            search.Children.Add(_search);
            search.Children.Add(hint);
            DockPanel.SetDock(search, Dock.Top);
            panel.Children.Add(search);

            var repositoryProjects = RepositoryProjects();
            if (repositoryProjects.Count > 0)
            {
                var below = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
                below.Children.Add(new TextBlock { Text = "Repository projects", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Ink, Margin = new Thickness(0, 0, 0, 4) });
                _repository.MaxHeight = 120;
                foreach (var path in repositoryProjects) _repository.Items.Add(Item(new RecentProject(path, default), recent: false));
                below.Children.Add(_repository);
                DockPanel.SetDock(below, Dock.Bottom);
                panel.Children.Add(below);
            }

            DockPanel.SetDock(_empty, Dock.Top);
            panel.Children.Add(_empty);
            panel.Children.Add(_recent);

            _recent.MouseDoubleClick += (_, _) => ChooseSelected(_recent);
            _repository.MouseDoubleClick += (_, _) => ChooseSelected(_repository);
            _recent.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) { ChooseSelected(_recent); e.Handled = true; }
                else if (e.Key == Key.Delete && _recent.SelectedItem is ListBoxItem { Tag: RecentProject gone })
                {
                    RecentProjects.Remove(gone.Path);
                    Fill();
                    e.Handled = true;
                }
            };
            _repository.KeyDown += (_, e) => { if (e.Key == Key.Enter) { ChooseSelected(_repository); e.Handled = true; } };

            return panel;
        }

        private FrameworkElement Actions()
        {
            var panel = new StackPanel();
            panel.Children.Add(new TextBlock { Text = "Get started", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Ink, Margin = new Thickness(0, 0, 0, 12) });

            panel.Children.Add(Tile("Open a project…", $"An existing project (*{ExperimentDocument.Extension}).", OpenExisting));
            panel.Children.Add(Tile("New project…", "An empty project and its model, in the chosen folder.", CreateNew));
            panel.Children.Add(Tile("Import from ICASA…", "Translate an ICASA workbook (.xlsx) into a new project: inputs and observations.",
                () => { ImportChosen = true; DialogResult = true; }));

            var without = new Button
            {
                Content = "Continue without a project →",
                Foreground = Accent,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 14, 0, 0),
                Padding = new Thickness(2),
            };
            without.Click += (_, _) => DialogResult = false;
            panel.Children.Add(without);
            return panel;
        }

        // ------------------------------------------------------------------ the lists

        private void Fill()
        {
            var filter = _search.Text.Trim();
            var recent = RecentProjects.All()
                .Where(p => filter.Length == 0
                            || p.Path.Contains(filter, StringComparison.OrdinalIgnoreCase))
                .ToList();

            _recent.Items.Clear();
            foreach (var project in recent) _recent.Items.Add(Item(project, recent: true));
            if (_recent.Items.Count > 0) _recent.SelectedIndex = 0;

            _empty.Text = filter.Length == 0 ? "No recently opened project." : "No recent project matches.";
            _empty.Visibility = recent.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private ListBoxItem Item(RecentProject project, bool recent)
        {
            var grid = new Grid { Margin = new Thickness(6, 6, 6, 6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var text = new StackPanel();
            text.Children.Add(new TextBlock
            {
                Text = project.Name + (project.Exists ? "" : "   (not found)"),
                FontWeight = FontWeights.SemiBold,
                FontSize = 13,
                Foreground = Ink,
            });
            text.Children.Add(new TextBlock
            {
                Text = project.Folder,
                FontSize = 11,
                Foreground = Faint,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            grid.Children.Add(text);

            if (recent)
            {
                var when = new TextBlock
                {
                    Text = When(project.Opened),
                    FontSize = 11,
                    Foreground = Faint,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(12, 2, 0, 0),
                };
                Grid.SetColumn(when, 1);
                grid.Children.Add(when);
            }

            var item = new ListBoxItem
            {
                Content = grid,
                Tag = project,
                ToolTip = project.Path,
                Opacity = project.Exists ? 1.0 : 0.55,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
            };

            var menu = new ContextMenu();
            var folder = new MenuItem { Header = "Open folder" };
            folder.Click += (_, _) =>
            {
                if (Directory.Exists(project.Folder))
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{project.Folder}\"") { UseShellExecute = true });
            };
            menu.Items.Add(folder);
            if (recent)
            {
                var remove = new MenuItem { Header = "Remove from the list" };
                remove.Click += (_, _) => { RecentProjects.Remove(project.Path); Fill(); };
                menu.Items.Add(remove);
            }
            item.ContextMenu = menu;
            return item;
        }

        private static string When(DateTime opened)
        {
            var days = (DateTime.Today - opened.Date).Days;
            return days switch
            {
                0 => "today " + opened.ToString("HH:mm"),
                1 => "yesterday",
                < 7 => $"{days} days ago",
                _ => opened.ToString("d MMM yyyy"),
            };
        }

        /// <summary>The projects under the repository's References, found walking up from the executable.</summary>
        private static List<string> RepositoryProjects()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                var references = Path.Combine(dir.FullName, "References");
                if (!Directory.Exists(references) || !File.Exists(Path.Combine(dir.FullName, "Code", "Mosaic.sln"))) continue;
                try
                {
                    return Directory.EnumerateFiles(references, "*" + ExperimentDocument.Extension, SearchOption.AllDirectories)
                        .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                        .Take(30)
                        .ToList();
                }
                catch (Exception)
                {
                    return new List<string>();
                }
            }
            return new List<string>();
        }

        // ------------------------------------------------------------------ the ways in

        private void ChooseSelected(ListBox list)
        {
            if (list.SelectedItem is ListBoxItem { Tag: RecentProject project }) Choose(project.Path);
        }

        private void Choose(string path)
        {
            if (!File.Exists(path))
            {
                var answer = MessageBox.Show(this,
                    $"{path}\n\nThis project is no longer at this location. Remove it from the list?",
                    "Project not found", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (answer == MessageBoxResult.Yes) { RecentProjects.Remove(path); Fill(); }
                return;
            }

            ChosenPath = path;
            DialogResult = true;
        }

        private void OpenExisting()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Open a project",
                InitialDirectory = ProjectFiles.Folder(),
                Filter = ProjectFiles.Filter,
            };
            if (dialog.ShowDialog(this) == true) Choose(dialog.FileName);
        }

        private void CreateNew()
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "New project",
                InitialDirectory = ProjectFiles.Folder(),
                Filter = ProjectFiles.Filter,
                FileName = "project" + ExperimentDocument.Extension,
                OverwritePrompt = false,
            };
            if (dialog.ShowDialog(this) != true) return;

            // a new project is empty: written over an existing one, it would leave nothing of it
            if (File.Exists(dialog.FileName))
            {
                MessageBox.Show(this, $"“{Path.GetFileName(dialog.FileName)}” already exists: a new project does not replace it. "
                                      + "Choose another name, or open it.", "New project",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                NewProject.Create(dialog.FileName);
                Choose(dialog.FileName);
            }
            catch (Exception e)
            {
                MessageBox.Show(this, "The project could not be created: " + e.Message, "New project",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ------------------------------------------------------------------ pieces

        private static ListBox NewList() => new()
        {
            BorderBrush = Line,
            BorderThickness = new Thickness(1),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };

        private static Button Tile(string title, string description, Action click)
        {
            var content = new StackPanel { Margin = new Thickness(4) };
            content.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Ink });
            content.Children.Add(new TextBlock { Text = description, FontSize = 11, Foreground = Faint, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });

            var button = new Button
            {
                Content = content,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 8),
                Background = Brushes.White,
                BorderBrush = Line,
                Cursor = Cursors.Hand,
            };
            button.MouseEnter += (_, _) => button.Background = Hover;
            button.MouseLeave += (_, _) => button.Background = Brushes.White;
            button.Click += (_, _) => click();
            return button;
        }

        private static SolidColorBrush Rgb(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }
    }

    /// <summary>
    /// A new project: an experiment document that holds nothing yet but the name of its model, that model, empty, and an
    /// empty crop library. What it runs is what its components will be; the rest is added in the app.
    /// </summary>
    public static class NewProject
    {
        public static void Create(string path)
        {
            if (!ExperimentDocument.Is(path)) throw new InvalidOperationException($"a project is named *{ExperimentDocument.Extension}.");
            var stem = Path.Combine(Path.GetDirectoryName(path) ?? "", ExperimentDocument.Stem(path));
            var crop = stem + CropLibrary.Extension;
            if (File.Exists(crop)) throw new IOException($"{Path.GetFileName(crop)} already exists there: choose another project name.");
            var componentsPath = stem + ComponentSelection.Extension;

            var files = new FileContainer { Name = ExperimentDocument.Stem(path), ModelFileName = Path.GetFileName(componentsPath) };
            ExperimentDocument.Write(path, crop, files);

            if (!File.Exists(componentsPath))
                File.WriteAllText(componentsPath, @"<?xml version=""1.0"" encoding=""utf-8""?>
<model>
  <!-- The components this project runs, by the name their package gives them. The order of the step is not written: it is derived. -->
</model>", new System.Text.UTF8Encoding(true));
        }
    }
}
