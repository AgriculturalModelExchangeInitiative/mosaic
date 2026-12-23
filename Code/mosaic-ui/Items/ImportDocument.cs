using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Mosaic.Import.Icasa;

namespace Mosaic.Ui
{
    /// <summary>
    /// An ICASA workbook made into a MOSAIC project, read as it is delivered — no macro, no Python, no JSON
    /// (<see cref="IcasaImporter"/>).
    ///
    /// <para><b>Analyse, then create.</b> The analysis writes nothing: it reports every value the model needs — read,
    /// with its cell; computed; the model's default; missing — and every sheet read or left out. The project is created
    /// only from an analysis without error, and the report is written beside it.</para>
    ///
    /// <para><b>The parameters are not the workbook's.</b> The values of the model chosen (<see cref="ModelParameters"/>), the
    /// user's own files first when he gives some; each cultivar a variety of its own name, its parameters, the reference
    /// variety's or the model's.</para>
    /// </summary>
    public sealed class ImportDocument : ScrollViewer
    {
        private static readonly Brush Faint = new SolidColorBrush(Color.FromRgb(0x6B, 0x6B, 0x76));
        private static readonly Brush Warning = new SolidColorBrush(Color.FromRgb(0xB9, 0x1C, 0x1C));

        private readonly Action<string> _openProject;
        private readonly Func<bool> _busy;

        private readonly TextBox _workbook = Box(), _folder = Box(), _name = Box(), _library = Box();
        private readonly ComboBox _model = Combo(), _parameterSet = Combo(), _reference = Combo();
        private readonly Button _analyse = new() { Content = "Analyse", Padding = new Thickness(18, 4, 18, 4) };
        private readonly Button _create = ButtonLook.Primary(new Button { Content = "Create project", Padding = new Thickness(18, 4, 18, 4), Margin = new Thickness(10, 0, 0, 0), IsEnabled = false });
        private readonly Button _open = new() { Content = "Open project", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(10, 0, 0, 0), Visibility = Visibility.Collapsed };
        private readonly TextBlock _state = new() { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock _counts = new() { Margin = new Thickness(0, 12, 0, 4), FontWeight = FontWeights.SemiBold };
        private readonly StackPanel _filters = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        private readonly DataGrid _lines = new()
        {
            AutoGenerateColumns = false, IsReadOnly = true, HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, MaxHeight = 520, CanUserAddRows = false,
        };

        private ImportPlan _plan;
        private string _created;
        private int _version;
        private bool _folderEdited, _settingFolder;
        private readonly HashSet<Severity> _shown = new() { Severity.Error, Severity.Warning, Severity.Default, Severity.Information };

        public ImportDocument(Action<string> openProject, Func<bool> busy)
        {
            _openProject = openProject;
            _busy = busy;
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;

            var page = new StackPanel { Margin = new Thickness(18, 12, 18, 18), MaxWidth = 1300, HorizontalAlignment = HorizontalAlignment.Left };
            page.Children.Add(new TextBlock { Text = "Import an ICASA workbook", FontSize = 18, FontWeight = FontWeights.SemiBold });

            page.Children.Add(Heading("The workbook and the project"));
            page.Children.Add(Row("ICASA workbook (.xlsx)", Pick(_workbook, file: true, "ICASA workbook (*.xlsx)|*.xlsx")));
            page.Children.Add(Row("Location", Pick(_folder, file: false, null)));
            page.Children.Add(Row("Project name", _name));
            page.Children.Add(Row("Model", _model));
            _model.ItemsSource = Mosaic.Orchestration.DeclaredStep.Models();

            // the parameters are the registry's defaults; the user's own library, when given, comes first
            var own = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            own.Children.Add(Row("My parameters (.crop.json)", Pick(_library, file: true, "Crop library (*.crop.json)|*.crop.json")));
            own.Children.Add(Row("Parameter set", _parameterSet));
            own.Children.Add(Row("Reference variety", _reference));
            page.Children.Add(new Expander
            {
                Header = new TextBlock { Text = "Use my own parameters (.crop.json)", FontWeight = FontWeights.SemiBold, FontSize = 14 },
                Margin = new Thickness(0, 14, 0, 0),
                IsExpanded = false,
                Content = own,
            });

            var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
            bar.Children.Add(_analyse);
            bar.Children.Add(_create);
            bar.Children.Add(_open);
            bar.Children.Add(_state);
            page.Children.Add(bar);

            page.Children.Add(_counts);
            page.Children.Add(_filters);
            page.Children.Add(_lines);
            Content = page;

            Columns();
            ParametersChanged();

            _library.TextChanged += (_, _) => ParametersChanged();
            foreach (var box in new[] { _workbook, _folder, _name, _library }) box.TextChanged += (_, _) => Stale();
            foreach (var combo in new[] { _model, _parameterSet, _reference }) combo.SelectionChanged += (_, _) => Stale();
            _folder.TextChanged += (_, _) => { if (!_settingFolder) _folderEdited = _folder.Text.Trim().Length > 0; };
            _workbook.TextChanged += (_, _) => SuggestFolder();
            _analyse.Click += async (_, _) => await Analyse();
            _create.Click += (_, _) => Create();
            _open.Click += (_, _) => { if (_created != null) _openProject(_created); };
        }

        // ------------------------------------------------------------------ the form

        private static string PathOf(TextBox box) => box.Text.Trim().Trim('"').Trim();

        /// <summary>The parameter set and the reference variety are items of the user's library.</summary>
        private void ParametersChanged()
        {
            var (sets, varieties) = IcasaImporter.Names(PathOf(_library));
            Fill(_parameterSet, sets, _parameterSet.SelectedItem as string);
            Fill(_reference, varieties, _reference.SelectedItem as string);
        }

        /// <summary>The location is the projects folder or, without one, the workbook's, until the user writes one of his own; the project gets its own folder there.</summary>
        private void SuggestFolder()
        {
            if (_folderEdited) return;
            var workbook = PathOf(_workbook);
            var folder = ProjectFiles.Folder() is { Length: > 0 } projects ? projects : Path.GetDirectoryName(workbook);
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
            _settingFolder = true;
            _folder.Text = folder;
            _settingFolder = false;
        }

        private ImportOptions Options() => new()
        {
            Workbook = PathOf(_workbook),
            Folder = PathOf(_folder),
            Name = _name.Text.Trim(),
            Model = _model.SelectedItem as string ?? "",
            CropLibrary = PathOf(_library),
            ParameterSet = _parameterSet.SelectedItem as string ?? "",
            ReferenceVariety = _reference.SelectedItem as string ?? "",
        };

        // ------------------------------------------------------------------ the two steps

        private async Task Analyse()
        {
            var options = Options();
            if (options.Folder.Length == 0) { Show("Choose where to create the project.", Warning); return; }
            if (options.Model.Length == 0) { Show("Choose the project's model.", Warning); return; }

            int version = ++_version;
            _analyse.IsEnabled = false;
            _create.IsEnabled = false;
            _open.Visibility = Visibility.Collapsed;
            _plan = null;
            Show("analysing the workbook…", Brushes.Black);
            try
            {
                var plan = await Task.Run(() => IcasaImporter.Analyse(options));
                if (version != _version)
                {
                    Show("The choices changed during the analysis: analyse again.", Faint);
                    return;
                }

                _plan = plan;
                ShowReport();
                if (plan.CanWrite)
                {
                    _create.IsEnabled = true;
                    Show($"{plan.Name} (folder {plan.ProjectFolder}): {plan.Runs.Count} treatments, {plan.Managements.Count} managements, {plan.Sites.Count} sites, {plan.Soils.Count} soils, " +
                         $"{plan.Varieties.Count} varieties, {plan.Varieties.Count(v => v.ToCalibrate)} of them to calibrate, " +
                         $"{plan.SummaryObservations.Rows.Count + plan.DailyObservations.Rows.Count + plan.SoilLayerObservations.Rows.Count} observation rows.", Brushes.Black);
                }
                else Show(plan.Report.HasErrors ? "The workbook cannot be imported as it is: correct the errors." : "No treatment to create.", Warning);
            }
            catch (Exception e)
            {
                Show("The analysis failed: " + e.Message, Warning);
            }
            finally
            {
                _analyse.IsEnabled = true;
            }
        }

        private void Create()
        {
            if (_plan == null || !_plan.CanWrite) return;
            if (_busy()) { Show("A run is running: create the project once it ends.", Warning); return; }

            var document = ProjectWriter.DocumentOf(_plan);
            var open = Mosaic.Project.ProjectFile.This?.Path;
            if (open != null && string.Equals(Path.GetFullPath(open), Path.GetFullPath(document), StringComparison.OrdinalIgnoreCase))
            {
                Show("This project is open: close it before replacing it.", Warning);
                return;
            }

            if (File.Exists(document) && MessageBox.Show(Window.GetWindow(this), $"{document} already exists. Replace it?", "Import an ICASA workbook",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

            try
            {
                _created = ProjectWriter.Write(_plan, replace: true);
                _create.IsEnabled = false;
                _open.Visibility = Visibility.Visible;
                Show($"Project created: {_created}", Brushes.Black);
            }
            catch (Exception e)
            {
                Show("The project was not written: " + e.Message, Warning);
            }
        }

        /// <summary>A change after or during the analysis makes it stale: analyse again before creating.</summary>
        private void Stale()
        {
            _version++;
            if (_plan == null) return;
            _plan = null;
            _create.IsEnabled = false;
            Show("The choices changed: analyse again.", Faint);
        }

        // ------------------------------------------------------------------ the report

        private void Columns()
        {
            DataGridTextColumn Text(string header, string path, double width, bool wrap = false)
            {
                var column = new DataGridTextColumn { Header = header, Binding = new Binding(path), Width = new DataGridLength(width, width > 2 ? DataGridLengthUnitType.Pixel : DataGridLengthUnitType.Star) };
                if (wrap) column.ElementStyle = new Style(typeof(TextBlock)) { Setters = { new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap) } };
                return column;
            }

            _lines.Columns.Add(Text("Severity", nameof(ReportLine.SeverityText), 95));
            _lines.Columns.Add(Text("Domain", nameof(ReportLine.Domain), 95));
            _lines.Columns.Add(Text("Subject", nameof(ReportLine.Subject), 260, wrap: true));
            _lines.Columns.Add(Text("Message", nameof(ReportLine.Message), 1, wrap: true));
            _lines.Columns.Add(Text("Source", nameof(ReportLine.Source), 220, wrap: true));

            var rowStyle = new Style(typeof(DataGridRow));
            foreach (var (severity, colour) in new[] { ("error", Color.FromRgb(0xFD, 0xE2, 0xE2)), ("warning", Color.FromRgb(0xFE, 0xF3, 0xC7)), ("default", Color.FromRgb(0xE0, 0xF2, 0xFE)) })
            {
                var trigger = new DataTrigger { Binding = new Binding(nameof(ReportLine.SeverityText)), Value = severity };
                trigger.Setters.Add(new Setter(DataGridRow.BackgroundProperty, new SolidColorBrush(colour)));
                rowStyle.Triggers.Add(trigger);
            }

            _lines.RowStyle = rowStyle;
        }

        private void ShowReport()
        {
            var r = _plan.Report;
            _counts.Text = $"{r.Count(Severity.Error)} errors · {r.Count(Severity.Warning)} warnings · {r.Count(Severity.Default)} default values · {r.Count(Severity.Information)} information";
            _filters.Children.Clear();
            foreach (var severity in new[] { Severity.Error, Severity.Warning, Severity.Default, Severity.Information })
            {
                var box = new CheckBox
                {
                    Content = severity switch { Severity.Error => "errors", Severity.Warning => "warnings", Severity.Default => "defaults", _ => "information" },
                    IsChecked = _shown.Contains(severity), Margin = new Thickness(0, 0, 14, 0),
                };
                box.Checked += (_, _) => { _shown.Add(severity); Refill(); };
                box.Unchecked += (_, _) => { _shown.Remove(severity); Refill(); };
                _filters.Children.Add(box);
            }

            Refill();
        }

        private void Refill() => _lines.ItemsSource = _plan?.Report.Lines.Where(l => _shown.Contains(l.Severity)).ToList();

        // ------------------------------------------------------------------ small pieces

        private void Show(string text, Brush colour)
        {
            _state.Text = text;
            _state.Foreground = colour;
        }

        private static void Fill(ComboBox combo, IEnumerable<string> items, string keep)
        {
            var list = items.ToList();
            combo.ItemsSource = list;
            combo.SelectedItem = keep != null && list.Contains(keep) ? keep : list.FirstOrDefault();
        }

        private static TextBox Box() => new() { Padding = new Thickness(2, 1, 2, 1) };
        private static ComboBox Combo() => new() { MinWidth = 220, HorizontalAlignment = HorizontalAlignment.Left };

        private static TextBlock Heading(string text) =>
            new() { Text = text, FontWeight = FontWeights.SemiBold, FontSize = 14, Margin = new Thickness(0, 14, 0, 6) };

        private static FrameworkElement Row(string label, FrameworkElement editor)
        {
            var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(560) });
            grid.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(editor, 1);
            grid.Children.Add(editor);
            return grid;
        }

        /// <summary>A path box and the button that looks for it — a file, or a folder.</summary>
        private FrameworkElement Pick(TextBox box, bool file, string filter)
        {
            var button = new Button { Content = "…", Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(4, 0, 0, 0) };
            button.Click += (_, _) =>
            {
                if (file)
                {
                    var dialog = new Microsoft.Win32.OpenFileDialog { Filter = filter + "|All files|*.*" };
                    if (dialog.ShowDialog(Window.GetWindow(this)) == true) box.Text = dialog.FileName;
                }
                else
                {
                    var dialog = new Microsoft.Win32.OpenFolderDialog();
                    if (dialog.ShowDialog(Window.GetWindow(this)) == true) box.Text = dialog.FolderName;
                }
            };

            var line = new DockPanel();
            DockPanel.SetDock(button, Dock.Right);
            line.Children.Add(button);
            line.Children.Add(box);
            return line;
        }
    }
}
