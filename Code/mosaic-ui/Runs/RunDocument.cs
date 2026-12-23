using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;

using Mosaic.Orchestration;
using Mosaic.Project;
using Mosaic.Runs;

namespace Mosaic.Ui
{
    /// <summary>What a run's screen needs from the window: launching, saying something changed, showing results.</summary>
    public sealed record RunContext(
        Func<RunItem, Task> Launch,
        Action Changed,
        Action<string> ShowResults,
        string ProjectComponents)
    {
        /// <summary>An item of a project file opened where it is edited — what « ↗ » and a double-click ask for.</summary>
        public Action<string, string> Open { get; init; }
    }

    /// <summary>
    /// One run of the project: its treatments, where its outputs go, and the button that runs it with its journal below.
    ///
    /// <para>A treatment says everything it runs with; only its model and its stage calendar can be left empty — the
    /// project's model, the species' calendar.</para>
    /// </summary>
    public sealed class RunDocument : Grid
    {
        private static readonly Brush Faint = new SolidColorBrush(Color.FromRgb(0x6B, 0x6B, 0x76));
        private static readonly Brush Warning = new SolidColorBrush(Color.FromRgb(0xB9, 0x1C, 0x1C));
        private static readonly Brush Rule = new SolidColorBrush(Color.FromRgb(0xE3, 0xE3, 0xE8));

        /// <summary>
        /// A field of a treatment. <see cref="Files"/> are the project's sections its values come from; none is free
        /// text; <see cref="ComponentsFiles"/> is the .model.xml beside the project.
        /// </summary>
        private sealed record Field(string Property, string Label, string[] Files, string Empty = null);

        private static readonly string[] ComponentsFiles = { "*" + ComponentSelection.Extension };

        /// <summary>The stage calendars of the model (<c>registry/calendars.txt</c>): a list of its own, as the .model.xml is.</summary>
        private static readonly string[] CalendarFiles = { StageCalendarRegistry.FileName };

        /// <summary>A field whose values are no item of the project's files: the .model.xml, the stage calendar.</summary>
        private static bool OwnList(Field field) => field.Files == ComponentsFiles || field.Files == CalendarFiles;

        private static readonly Field[] Fields =
        {
            new("ManagementItem", "Management", new[] { FileContainer.ManagementID }),
            new("VarietyItem", "Variety", new[] { FileContainer.VarietyID }),
            new("ParameterItem", "Species parameters", new[] { FileContainer.NonVarietyID }),
            new("SiteItem", "Site", new[] { FileContainer.SiteID }),
            new("SoilItem", "Soil", new[] { FileContainer.SoilID }),
            new("EnvirotypingItem", "Envirotyping", new[] { FileContainer.EnvirotypingID }),
            new("ModelItem", "Model (.model.xml)", ComponentsFiles, "Empty: the project's"),
            new("StageCalendar", "Stage calendar", CalendarFiles, "Empty: the species'"),
            new("ExperimentItem", "Observations", new[] { FileContainer.ObservationID }),
            new("RunIDAgMip", "Treatment ID (AgMIP)", null),
        };

        private readonly RunItem _run;
        private readonly RunEngine _engine;
        private readonly RunContext _context;
        private readonly Dictionary<string, List<string>> _choices = new();

        private readonly Button _start = ButtonLook.Primary(new Button { Content = ButtonLook.Labelled(ButtonLook.Play, "Run"), Padding = new Thickness(16, 4, 16, 4) });
        private readonly Button _stop = new() { Content = "■  Stop", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(6, 0, 0, 0) };
        private readonly Button _results = new() { Content = "See the results", Padding = new Thickness(12, 4, 12, 4) };
        private readonly ProgressBar _progress = new() { Width = 220, Height = 8, Margin = new Thickness(14, 0, 10, 0), Maximum = 100 };
        private readonly TextBlock _state = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly StackPanel _treatments = new();
        private Button _removeTreatments;
        private readonly TextBlock _count = new() { Foreground = Faint, TextWrapping = TextWrapping.Wrap };
        private readonly DataGrid _grid = new();
        private readonly ObservableCollection<TreatmentRow> _rows = new();
        private readonly TextBox _directory = Box(), _pattern = Box(), _dailyPattern = Box();
        private readonly TextBox _folder = new()
        {
            IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            FontFamily = new FontFamily("Consolas"), TextWrapping = TextWrapping.Wrap, Foreground = Faint,
        };
        private readonly TextBox _log = new()
        {
            IsReadOnly = true, FontFamily = new FontFamily("Consolas"), FontSize = 12, BorderThickness = new Thickness(0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(12, 4, 12, 4),
        };
        private readonly ScrollViewer _body = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        private string _lastState = "";
        private string _name;

        public RunDocument(RunItem run, RunEngine engine, RunContext context)
        {
            _run = run;
            _engine = engine;
            _context = context;
            _name = run.Name;

            foreach (var field in Fields.Where(f => f.Files != null)) _choices[field.Property] = Choices(field);

            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(170) });

            // ------------------------------------------------------------ head: the run, and running it
            var head = new StackPanel { Margin = new Thickness(18, 12, 18, 10) };
            // the name is edited where it is read; the list and the tab follow
            var name = new TextBox
            {
                FontSize = 18, FontWeight = FontWeights.SemiBold, BorderThickness = new Thickness(0, 0, 0, 1),
                Background = Brushes.Transparent, MinWidth = 300, HorizontalAlignment = HorizontalAlignment.Left,
                ToolTip = "The run's name",
            };
            name.SetBinding(TextBox.TextProperty, new Binding("Name") { Source = run, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus });
            head.Children.Add(name);
            head.Children.Add(new TextBlock
            {
                Text = ProjectFile.This.FileContainer.RunFile.AbsoluteFileName,
                Foreground = Faint, FontFamily = new FontFamily("Consolas"), FontSize = 11, Margin = new Thickness(0, 2, 0, 10),
            });

            var bar = new DockPanel();
            DockPanel.SetDock(_results, Dock.Right);
            bar.Children.Add(_results);
            bar.Children.Add(_start);
            bar.Children.Add(_stop);
            bar.Children.Add(_progress);
            bar.Children.Add(_state);
            head.Children.Add(bar);
            SetRow(head, 0);
            Children.Add(head);

            _start.Click += async (_, _) => await Start();
            _stop.Click += (_, _) => _engine.Stop();
            _results.Click += (_, _) => _context.ShowResults(RunEngine.OutputFolder(_run));

            // ------------------------------------------------------------ body
            var body = new StackPanel { Margin = new Thickness(18, 4, 18, 18), MaxWidth = 1400, HorizontalAlignment = HorizontalAlignment.Left };

            _treatments.Children.Add(Heading("Treatments"));
            _treatments.Children.Add(_count);
            _treatments.Children.Add(TreatmentBar());
            _treatments.Children.Add(Years());
            BuildGrid();
            _treatments.Children.Add(_grid);
            body.Children.Add(_treatments);

            body.Children.Add(Spaced(Heading("Where the outputs go"), 22));
            body.Children.Add(Outputs());

            // last, it does not change what runs
            body.Children.Add(Spaced(Heading("Description"), 22));
            body.Children.Add(Description());

            _body.Content = body;
            SetRow(_body, 1);
            Children.Add(_body);

            // ------------------------------------------------------------ the journal
            var splitter = new GridSplitter { Height = 4, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Rule, ResizeBehavior = GridResizeBehavior.PreviousAndNext };
            SetRow(splitter, 2);
            Children.Add(splitter);

            var journal = new DockPanel { Background = Brushes.White };
            var journalHead = new DockPanel { Margin = new Thickness(12, 4, 12, 2) };
            var clear = new Button { Content = "Clear", Padding = new Thickness(8, 0, 8, 0), FontSize = 11, Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
            clear.Click += (_, _) => _log.Clear();
            DockPanel.SetDock(clear, Dock.Right);
            journalHead.Children.Add(clear);
            journalHead.Children.Add(new TextBlock { Text = "LOG", FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Faint, VerticalAlignment = VerticalAlignment.Center });
            DockPanel.SetDock(journalHead, Dock.Top);
            journal.Children.Add(journalHead);
            journal.Children.Add(_log);
            SetRow(journal, 3);
            Children.Add(journal);

            // ------------------------------------------------------------ what follows what
            if (run.Multi is INotifyPropertyChanged multi) multi.PropertyChanged += (_, _) => Later(Refresh);
            run.PropertyChanged += (_, changed) =>
            {
                if (changed.PropertyName != "Name" || _run.Name == _name) return;
                // the calibrations name their run: they follow
                RunReferences.RenameRun(_name, _run.Name);
                _name = _run.Name;
            };
            _engine.PropertyChanged += (_, _) => ShowEngine();
            _engine.Line += (r, line) => { if (r == _run) Append(line); };
            _engine.Ended += (r, _) =>
            {
                if (r != _run) return;
                _lastState = _engine.State;
                ShowEngine();
            };

            Bind(_directory, "OutputDirectory");
            Bind(_pattern, "OutputPattern");
            Bind(_dailyPattern, "DailyOutputPattern");
            FillRows();
            Refresh();
            ShowEngine();
        }

        /// <summary>The run, as the side panel lists it.</summary>
        public RunItem Run => _run;

        /// <summary>The run's comments, written in its outputs' metadata.</summary>
        private UIElement Description()
        {
            var comments = new TextBox
            {
                AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 48, MaxHeight = 140,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(2, 1, 2, 1),
            };
            comments.SetBinding(TextBox.TextProperty, new Binding("Comments") { Source = _run, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus });
            comments.LostFocus += (_, _) => Edited();
            return Labelled("Comments", comments, "");
        }

        // ------------------------------------------------------------------ what a field offers

        /// <summary>
        /// What a field offers for a treatment: a management of the experiment its observations are of (all of them when it
        /// names none, or none of the project's has it), a set of parameters or a variety, an item of its section.
        /// </summary>
        private List<string> Filtered(Field field, string experiment)
        {
            var all = _choices[field.Property];
            var files = ProjectFile.This?.FileContainer;
            if (files == null) return all;

            if (field.Property == "ManagementItem" && !string.IsNullOrWhiteSpace(experiment))
            {
                var mine = files.ManagementFile.Items.Where(m => string.Equals(m.ExperimentName, experiment.Trim(), StringComparison.OrdinalIgnoreCase))
                                .Select(m => m.Name).ToList();
                if (mine.Count > 0) return mine;
            }

            return all;
        }

        /// <summary>The item a field names, opened.</summary>
        private void Open(Field field, string name)
        {
            if (string.IsNullOrWhiteSpace(name) || field.Files == null || OwnList(field) || _context.Open == null) return;
            _context.Open(field.Files[0], name.Trim());
        }

        /// <summary>The names a field can take: the items of its section, or the .model.xml beside the project.</summary>
        private static List<string> Choices(Field field)
        {
            if (field.Files == CalendarFiles)
            {
                try { return StageCalendarRegistry.Model.Calendars.Select(c => c.Name).ToList(); }
                catch (Exception) { return new List<string>(); }
            }

            if (field.Files == ComponentsFiles)
            {
                var folder = Path.GetDirectoryName(ProjectFile.This.Path);
                return folder == null || !Directory.Exists(folder)
                    ? new List<string>()
                    : Directory.GetFiles(folder, "*" + ComponentSelection.Extension).Select(Path.GetFileName).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            }

            var names = new List<string>();
            foreach (var id in field.Files)
            {
                try
                {
                    var file = ProjectFile.This.FileContainer[id];
                    names.AddRange(ProjectExplorer.Items(file));
                }
                catch (Exception)
                {
                    // a section that does not read
                }
            }

            return names.Distinct(StringComparer.Ordinal).ToList();
        }

        // ------------------------------------------------------------------ the treatments

        private UIElement TreatmentBar()
        {
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 6) };
            var add = ButtonLook.Command(ButtonLook.Add, "Add treatment", AddTreatment, "A new treatment, from the one chosen");
            _removeTreatments = ButtonLook.Icon(ButtonLook.Delete, "Delete the chosen treatments", RemoveTreatments);
            _removeTreatments.Margin = new Thickness(4, 0, 0, 0);
            _removeTreatments.IsEnabled = false;
            var more = ButtonLook.Icon("\uE712", "More", () => { });
            more.Margin = new Thickness(2, 0, 0, 0);
            more.ContextMenu = new ContextMenu
            {
                Items =
                {
                    ButtonLook.Item("Write the RunIDs…", GenerateRunIds),
                    ButtonLook.Item("Factorial design…", Factorial),
                    ButtonLook.Item("Paste from Excel", PasteTreatments),
                },
            };
            more.Click += (_, _) =>
            {
                more.ContextMenu.PlacementTarget = more;
                more.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                more.ContextMenu.IsOpen = true;
            };
            bar.Children.Add(add);
            bar.Children.Add(_removeTreatments);
            bar.Children.Add(more);
            return bar;
        }

        /// <summary>The fields a plan crosses: those whose values are listed.</summary>
        private static IEnumerable<Field> Factors => Fields.Where(f => f.Files != null);

        private void Factorial()
        {
            _grid.CommitEdit(DataGridEditingUnit.Row, true);
            var factors = Factors.Select(f => new FactorialWindow.Factor(f.Property, f.Files == ComponentsFiles ? "Model (.model.xml)" : f.Label, _choices[f.Property]))
                                 .Where(f => f.Levels.Count > 0).ToList();
            var answer = FactorialWindow.Ask(Window.GetWindow(this), _run.Name, factors, _run.Multi.MultiRuns.Count, _ => true);
            if (answer is { } chosen) ApplyPlan(chosen.Plan, chosen.Replace);
        }

        /// <summary>A treatment per combination, its RunID its levels; replacing the run's treatments, or after them.</summary>
        private void ApplyPlan(List<Dictionary<string, string>> plan, bool replace)
        {
            if (replace) _run.Multi.MultiRuns.Clear();
            var created = new List<MultiRunItem>();
            foreach (var combination in plan)
            {
                var item = new MultiRunItem();
                foreach (var (property, level) in combination) Write(item, property, level);
                // the RunID says the combination: its levels, in the factors' order
                item.RunIDAgMip = UniqueRunId(string.Join("_", Factors.Where(f => combination.ContainsKey(f.Property))
                                                                       .Select(f => IdPart(combination[f.Property]))));
                _run.Multi.MultiRuns.Add(item);
                created.Add(item);
            }

            FillRows();
            foreach (var row in _rows.Where(r => created.Contains(r.Treatment))) _grid.SelectedItems.Add(row);
            Edited();
        }

        /// <summary>A level as a piece of RunID: no extension, no space.</summary>
        private static string IdPart(string level)
        {
            level = (level ?? "").Trim();
            if (level.EndsWith(ComponentSelection.Extension, StringComparison.OrdinalIgnoreCase)) level = ComponentSelection.NameOf(level);
            return string.Join("-", level.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
        }

        /// <summary>The id itself when no treatment of the run carries it, else the first free « id-2 », « id-3 »…</summary>
        private string UniqueRunId(string id)
        {
            if (id.Length == 0) return "";
            bool Taken(string candidate) => _run.Multi.MultiRuns.Any(t => string.Equals((t.RunIDAgMip ?? "").Trim(), candidate, StringComparison.OrdinalIgnoreCase));
            return Taken(id) ? FreeRunId(id) : id;
        }

        /// <summary>
        /// Treatments pasted from a spreadsheet: a first line of headers — a field's name, as the grid shows it, or its
        /// property — then a treatment per line, added after those there are. A column of no field is refused, not guessed.
        /// </summary>
        private void PasteTreatments()
        {
            _grid.CommitEdit(DataGridEditingUnit.Row, true);
            string text;
            try { text = Clipboard.ContainsText() ? Clipboard.GetText() : ""; }
            catch (Exception) { text = ""; }
            var owner = Window.GetWindow(this);
            const string title = "Paste from Excel";
            string expected = string.Join(", ", Fields.Select(f => f.Label));

            var parsed = ParseTable(text);
            if (parsed.Rows.Count == 0)
            {
                MessageBox.Show(owner, "The clipboard holds no table: copy in Excel a line of headers then one treatment per line.\n\n"
                                       + "Headers recognised: " + expected + ".", title, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (parsed.Unknown.Count > 0)
            {
                MessageBox.Show(owner, "Columns with no matching field: " + string.Join(", ", parsed.Unknown.Select(u => "“" + u + "”"))
                                       + "\n\nHeaders recognised: " + expected + ".\n\nNothing was pasted.", title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var created = new List<MultiRunItem>();
            var strange = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in parsed.Rows)
            {
                var item = new MultiRunItem();
                foreach (var (field, value) in row)
                {
                    Write(item, field.Property, value);
                    if (field.Files != null && !_choices[field.Property].Contains(value)) strange.Add($"{field.Label} “{value}”");
                }
                created.Add(item);
            }

            var message = $"{created.Count} treatment(s) to add to the run's {_run.Multi.MultiRuns.Count}.";
            if (strange.Count > 0)
                message += "\n\nThese values are not in the project's files:\n    " + string.Join("\n    ", strange.Take(15))
                           + (strange.Count > 15 ? $"\n    … and {strange.Count - 15} other(s)" : "");
            if (MessageBox.Show(owner, message + "\n\nAdd?", title, MessageBoxButton.YesNo,
                                strange.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            foreach (var item in created)
            {
                item.RunIDAgMip = UniqueRunId((item.RunIDAgMip ?? "").Trim());
                _run.Multi.MultiRuns.Add(item);
            }
            FillRows();
            foreach (var row in _rows.Where(r => created.Contains(r.Treatment))) _grid.SelectedItems.Add(row);
            Edited();
        }

        /// <summary>
        /// A tab-separated table: its headers matched to the fields — label or property, case and accents aside — its
        /// rows as field → value, the empty cells left out; the headers no field has.
        /// </summary>
        private static (List<List<(Field Field, string Value)>> Rows, List<string> Unknown) ParseTable(string text)
        {
            var lines = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Where(l => l.Trim().Length > 0).ToList();
            var rows = new List<List<(Field, string)>>();
            if (lines.Count < 2) return (rows, new List<string>());

            static string Plain(string s) => new string((s ?? "").Trim().Normalize(System.Text.NormalizationForm.FormD)
                .Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray())
                .ToLowerInvariant();
            static Field Match(string header)
            {
                var h = Plain(header);
                return Fields.FirstOrDefault(f => (Plain(f.Label) == h || Plain(f.Property) == h
                                                      || (f.Files == ComponentsFiles && h is "components" or "model (.model.xml)" or "model")
                                                      || (f.Property == "ExperimentItem" && h is "experiment")
                                                      || (f.Property == "RunIDAgMip" && h is "runid" or "run id" or "agmip identifier" or "treatment id")));
            }

            var headers = lines[0].Split('\t');
            var columns = headers.Select(Match).ToList();
            var unknown = headers.Where((h, i) => columns[i] == null && h.Trim().Length > 0).Select(h => h.Trim()).ToList();
            foreach (var line in lines.Skip(1))
            {
                var cells = line.Split('\t');
                rows.Add(columns.Select((field, i) => (field, i < cells.Length ? cells[i].Trim() : ""))
                                .Where(c => c.field != null && c.Item2.Length > 0).ToList());
            }
            return (rows, unknown);
        }

        private UIElement Years()
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var years = new CheckBox { Content = "Several years, from", VerticalAlignment = VerticalAlignment.Center };
            years.SetBinding(CheckBox.IsCheckedProperty, new Binding("MultiYear") { Source = _run.Multi, Mode = BindingMode.TwoWay });
            var first = new TextBox { Width = 60, Margin = new Thickness(6, 0, 6, 0) };
            first.SetBinding(TextBox.TextProperty, new Binding("FirstYear") { Source = _run.Multi, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus });
            var last = new TextBox { Width = 60, Margin = new Thickness(6, 0, 0, 0) };
            last.SetBinding(TextBox.TextProperty, new Binding("LastYear") { Source = _run.Multi, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus });
            panel.Children.Add(years);
            panel.Children.Add(first);
            panel.Children.Add(new TextBlock { Text = "to", VerticalAlignment = VerticalAlignment.Center });
            panel.Children.Add(last);
            return panel;
        }

        private void BuildGrid()
        {
            _grid.AutoGenerateColumns = false;
            _grid.CanUserAddRows = false;
            _grid.CanUserDeleteRows = false;
            _grid.CanUserSortColumns = false;
            _grid.HeadersVisibility = DataGridHeadersVisibility.Column;
            _grid.GridLinesVisibility = DataGridGridLinesVisibility.Horizontal;
            _grid.HorizontalGridLinesBrush = Rule;
            _grid.SelectionMode = DataGridSelectionMode.Extended;
            _grid.MaxHeight = 460;
            _grid.ItemsSource = _rows;
            _grid.ContextMenu = new ContextMenu
            {
                Items =
                {
                    ButtonLook.Item("Edit…", EditTreatment),
                    ButtonLook.Item("Add a treatment from it…", AddTreatment),
                    ButtonLook.Item("Delete", RemoveTreatments),
                },
            };
            _grid.SelectionChanged += (_, _) => { if (_removeTreatments != null) _removeTreatments.IsEnabled = _grid.SelectedItems.Count > 0; };

            _grid.Columns.Add(new DataGridTextColumn { Header = "#", Binding = new Binding(nameof(TreatmentRow.Number)), IsReadOnly = true, Foreground = Faint });

            // a treatment's lists follow it: its experiment's managements
            _grid.BeginningEdit += (_, e) =>
            {
                int at = _grid.Columns.IndexOf(e.Column) - 1 - _computedColumns;
                if (e.Row.Item is not TreatmentRow row || at < 0 || at >= Fields.Length) return;
                var field = Fields[at];
                if (field.Files == null || OwnList(field)) return;
                _grid.Resources[field.Property] = new List<string> { "" }
                    .Concat(Filtered(field, row.Treatment.ExperimentItem)).ToList();
            };
            // a cell double-clicked opens what it names
            _grid.MouseDoubleClick += (_, e) =>
            {
                if (_grid.CurrentCell.Item is not TreatmentRow row || _grid.CurrentCell.Column is not { } column) return;
                int index = _grid.Columns.IndexOf(column) - 1 - _computedColumns;
                if (index < 0 || index >= Fields.Length || Fields[index].Files == null || OwnList(Fields[index])) return;
                if (_grid.CurrentCell.Column.GetCellContent(row) is FrameworkElement { IsKeyboardFocusWithin: true }) return;   // editing
                var field = Fields[index];
                Open(field, Read(row.Treatment, field.Property));
            };

            // the management's own factors, read-only: what changes from one treatment to the next shows at once
            foreach (var (path, header) in new[]
                     {
                         (nameof(TreatmentRow.Species), "Species"), (nameof(TreatmentRow.Sowing), "Sowing"),
                         (nameof(TreatmentRow.Density), "Density (grains/m²)"), (nameof(TreatmentRow.Nitrogen), "Total N (gN/m²)"),
                         (nameof(TreatmentRow.Irrigation), "Irrigation (mm)"),
                     })
                _grid.Columns.Add(new DataGridTextColumn
                {
                    Header = header, Binding = new Binding(path) { Mode = BindingMode.OneWay }, IsReadOnly = true, Foreground = Faint,
                    SortMemberPath = path,
                });
            _computedColumns = _grid.Columns.Count - 1;

            foreach (var field in Fields)
            {
                if (field.Files != null)
                    _grid.Resources[field.Property] = new List<string> { "" }.Concat(_choices[field.Property]).ToList();

                _grid.Columns.Add(new DataGridTemplateColumn
                {
                    Header = field.Files == ComponentsFiles ? "Model (.model.xml)" : field.Label,
                    CellTemplate = Template(Shown(field)),
                    CellEditingTemplate = Template(field.Files == null ? TextEditor(field.Property) : ListEditor(field.Property)),
                    MinWidth = 90,
                });
            }
        }

        private static string Shown(Field field) =>
            $"<TextBlock Text='{{Binding [{field.Property}]}}' Padding='4,1'/>";

        private static string ListEditor(string property) =>
            $"<ComboBox IsEditable='True' ItemsSource='{{DynamicResource {property}}}' "
            + $"Text='{{Binding [{property}], UpdateSourceTrigger=LostFocus}}' "
            + "FocusManager.FocusedElement='{Binding RelativeSource={RelativeSource Self}}'/>";

        private static string TextEditor(string property) =>
            $"<TextBox Text='{{Binding [{property}], UpdateSourceTrigger=LostFocus}}' "
            + "FocusManager.FocusedElement='{Binding RelativeSource={RelativeSource Self}}'/>";

        private static DataTemplate Template(string content) =>
            (DataTemplate)XamlReader.Parse(
                "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' "
                + "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>" + content + "</DataTemplate>");

        private void FillRows()
        {
            _rows.Clear();
            int number = 1;
            foreach (var item in _run.Multi.MultiRuns) _rows.Add(new TreatmentRow(item, number++, Edited));
            MarkVarying();

            _count.Text = _rows.Count == 0 ? "No treatment." : _rows.Count == 1 ? "1 treatment" : $"{_rows.Count} treatments";
        }

        private int _computedColumns;

        /// <summary>The columns whose value is not the same for every treatment: the factors of the experiment, in bold.</summary>
        private void MarkVarying()
        {
            foreach (var column in _grid.Columns.Skip(1))
            {
                string Value(TreatmentRow row) => column switch
                {
                    DataGridBoundColumn { Binding: Binding b } => row.GetType().GetProperty(b.Path.Path)?.GetValue(row)?.ToString() ?? "",
                    _ when _grid.Columns.IndexOf(column) - 1 - _computedColumns is var f && f >= 0 && f < Fields.Length
                        => row[Fields[f].Property] ?? "",
                    _ => "",
                };
                bool varies = _rows.Select(Value).Distinct().Count() > 1;
                var text = column.Header switch { TextBlock t => t.Text, string s => s, _ => column.Header?.ToString() ?? "" };
                column.Header = new TextBlock
                {
                    Text = text, FontWeight = varies ? FontWeights.SemiBold : FontWeights.Normal,
                    ToolTip = varies ? "Varies from one treatment to another" : null,
                };
            }
        }

        private void AddTreatment()
        {
            _grid.CommitEdit(DataGridEditingUnit.Row, true);

            var source = (_grid.SelectedItem as TreatmentRow)?.Treatment;
            var item = new MultiRunItem();
            if (source != null)
            {
                foreach (var field in Fields) Write(item, field.Property, Read(source, field.Property));
                // a copy is another treatment: its RunID is its own, numbered after the source's
                item.RunIDAgMip = FreeRunId(source.RunIDAgMip);
            }
            if (!TreatmentForm(item, "New treatment", "Add")) return;

            var at = source == null ? _run.Multi.MultiRuns.Count : _run.Multi.MultiRuns.IndexOf(source) + 1;
            _run.Multi.MultiRuns.Insert(at, item);
            FillRows();
            _grid.SelectedItem = _rows.FirstOrDefault(r => r.Treatment == item);
            Edited();
        }

        /// <summary>The chosen treatment, in the form.</summary>
        private void EditTreatment()
        {
            _grid.CommitEdit(DataGridEditingUnit.Row, true);
            if ((_grid.SelectedItem as TreatmentRow)?.Treatment is not { } item) return;
            if (!TreatmentForm(item, "Treatment", "Save")) return;
            FillRows();
            _grid.SelectedItem = _rows.FirstOrDefault(r => r.Treatment == item);
            Edited();
        }

        /// <summary>
        /// A treatment's fields in a window: the management's list follows the observations chosen. Written to the treatment only on the button.
        /// </summary>
        private bool TreatmentForm(MultiRunItem item, string title, string action)
        {
            var shown = Fields;
            var values = shown.ToDictionary(f => f.Property, f => Read(item, f.Property) ?? "");

            var grid = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < shown.Length; i++)
            {
                var field = shown[i];
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var label = new TextBlock { Text = field.Label, VerticalAlignment = VerticalAlignment.Center };
                SetRow(label, i);
                grid.Children.Add(label);

                var tip = field.Empty;
                FrameworkElement editor;
                if (field.Files == null)
                {
                    var box = new TextBox { Text = values[field.Property], Padding = new Thickness(3, 2, 3, 2), ToolTip = tip };
                    box.TextChanged += (_, _) => values[field.Property] = box.Text;
                    editor = box;
                }
                else
                {
                    var combo = new ComboBox { IsEditable = true, Text = values[field.Property], ToolTip = tip };
                    combo.DropDownOpened += (_, _) =>
                        combo.ItemsSource = new List<string> { "" }.Concat(Filtered(field, values["ExperimentItem"])).ToList();
                    combo.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => values[field.Property] = combo.Text));
                    combo.SelectionChanged += (_, _) => { if (combo.SelectedItem is string chosen) values[field.Property] = chosen; };
                    editor = combo;
                }
                editor.Margin = new Thickness(0, 3, 0, 3);
                SetRow(editor, i);
                SetColumn(editor, 1);
                grid.Children.Add(editor);
            }

            var window = new Window
            {
                Title = title, Owner = Window.GetWindow(this), WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Width = 560, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
                Background = Brushes.White,
            };
            var ok = ButtonLook.Primary(new Button { Content = action, IsDefault = true, MinWidth = 90 });
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) };
            ok.Click += (_, _) => window.DialogResult = true;
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);

            var body = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };
            body.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold });
            body.Children.Add(grid);
            body.Children.Add(buttons);
            window.Content = body;

            if (window.ShowDialog() != true) return false;
            foreach (var field in shown) Write(item, field.Property, values[field.Property].Trim());
            return true;
        }

        private void GenerateRunIds()
        {
            _grid.CommitEdit(DataGridEditingUnit.Row, true);
            var selected = _grid.SelectedItems.OfType<TreatmentRow>().Select(r => r.Treatment).ToList();
            var ids = RunIdWindow.Ask(Window.GetWindow(this), _run, selected);
            if (ids == null) return;

            foreach (var (treatment, id) in ids) treatment.RunIDAgMip = id;
            FillRows();
            Edited();
        }

        /// <summary>« X » → « X-2 », « X-2 » → « X-3 »… the first no treatment of the run carries; empty stays empty.</summary>
        private string FreeRunId(string from)
        {
            from = (from ?? "").Trim();
            if (from.Length == 0) return "";
            var taken = new HashSet<string>(_run.Multi.MultiRuns.Select(t => (t.RunIDAgMip ?? "").Trim()), StringComparer.OrdinalIgnoreCase);
            var dash = from.LastIndexOf('-');
            var stem = dash > 0 && int.TryParse(from.Substring(dash + 1), out _) ? from.Substring(0, dash) : from;
            for (int n = 2; ; n++)
                if (!taken.Contains($"{stem}-{n}")) return $"{stem}-{n}";
        }

        private void RemoveTreatments()
        {
            _grid.CommitEdit(DataGridEditingUnit.Row, true);

            var chosen = _grid.SelectedItems.OfType<TreatmentRow>().Select(r => r.Treatment).ToList();
            if (chosen.Count == 0) return;
            foreach (var item in chosen) _run.Multi.MultiRuns.Remove(item);
            FillRows();
            Edited();
        }

        // ------------------------------------------------------------------ the outputs

        private UIElement Outputs()
        {
            var panel = new StackPanel();

            var browse = new Button { Content = "Browse…", Padding = new Thickness(10, 1, 10, 1), Margin = new Thickness(8, 0, 0, 0) };
            browse.Click += (_, _) => Browse();
            var directory = new DockPanel();
            DockPanel.SetDock(browse, Dock.Right);
            directory.Children.Add(browse);
            directory.Children.Add(_directory);

            panel.Children.Add(Labelled("Folder", directory, ""));
            panel.Children.Add(Labelled("Name", Insertable(_pattern), "$(RunName), $(ManagementName), $(VarietyName)…"));
            panel.Children.Add(Labelled("Step files", Insertable(_dailyPattern), "the name of each treatment; $(ManagementName), $(MultiYear?SowingYear)…"));

            var open = new Button { Content = "Open the folder", Padding = new Thickness(10, 1, 10, 1), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(170, 4, 0, 0) };
            open.Click += (_, _) =>
            {
                var folder = RunEngine.OutputFolder(_run);
                if (!Directory.Exists(folder)) folder = Path.GetDirectoryName(folder ?? "");
                if (Directory.Exists(folder)) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
            };
            panel.Children.Add(Labelled("Written to", _folder, ""));
            panel.Children.Add(open);
            return panel;
        }

        /// <summary>Every variable an output name can hold, as the model replaces it, and what it becomes.</summary>
        private static readonly (string Variable, string Meaning)[] PatternVariables =
        {
            ("$(RunName)", "the run's name"),
            ("$(ManagementName)", "the management"),
            ("$(VarietyName)", "the variety"),
            ("$(NonVarietalParametersName)", "the species parameters"),
            ("$(SiteName)", "the site"),
            ("$(SoilName)", "the soil"),
            ("$(ExperimentName)", "the experiment"),
            ("$(EnvirotypingName)", "the envirotyping"),
            ("$(RunIDAgMip)", "the treatment's AgMIP identifier"),
            ("$(MultiYear?SowingYear)", "the sowing year, in multi-year runs (empty otherwise)"),
            ("$(vVer_)", "“Daily_”, the daily files' prefix"),
        };

        /// <summary>A name's box, with a button listing the variables it can hold: one clicked goes in at the caret.</summary>
        private static FrameworkElement Insertable(TextBox box)
        {
            var add = new Button { Content = "$(…)", Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(4, 0, 0, 0), ToolTip = "Insert a variable" };
            add.Click += (_, _) =>
            {
                var menu = new ContextMenu { PlacementTarget = add };
                foreach (var (variable, meaning) in PatternVariables)
                {
                    var item = new MenuItem { Header = $"{variable}  —  {meaning}" };
                    item.Click += (_, _) =>
                    {
                        var at = box.CaretIndex;
                        box.Text = (box.Text ?? "").Insert(Math.Min(at, (box.Text ?? "").Length), variable);
                        box.CaretIndex = at + variable.Length;
                        box.Focus();
                        box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                    };
                    menu.Items.Add(item);
                }
                menu.IsOpen = true;
            };
            var line = new DockPanel();
            DockPanel.SetDock(add, Dock.Right);
            line.Children.Add(add);
            line.Children.Add(box);
            return line;
        }

        private void Browse()
        {
            var current = Path.GetDirectoryName(RunEngine.OutputFolder(_run) ?? "");
            var dialog = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "The outputs folder",
                InitialDirectory = Directory.Exists(current) ? current : Path.GetDirectoryName(ProjectFile.This.Path),
            };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

            _run.Multi.AbsoluteOutputDirectory = dialog.FolderName;
            Refresh();
            Edited();
        }

        // ------------------------------------------------------------------ refresh, running

        private void Bind(TextBox box, string property) =>
            box.SetBinding(TextBox.TextProperty, new Binding(property)
            {
                Source = _run.Multi, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus,
            });

        private void Refresh()
        {
            foreach (var row in _rows) row.Refresh();

            _folder.Text = RunEngine.OutputFolder(_run) ?? "?  the outputs' name or folder cannot be read";

            _results.IsEnabled = Directory.Exists(_folder.Text);
            _context.Changed();
        }

        private void Edited() => _context.Changed();

        /// <summary>The run launched, as its « Run » button does (F5).</summary>
        public async Task Start()
        {
            _grid.CommitEdit(DataGridEditingUnit.Row, true);
            _log.Clear();
            await _context.Launch(_run);
            Refresh();
        }

        private void ShowEngine()
        {
            bool mine = _engine.Running == _run, busy = _engine.IsRunning;

            _start.IsEnabled = !busy;
            _stop.IsEnabled = mine;
            _body.IsEnabled = !mine;
            _progress.Visibility = mine || _lastState.Length > 0 ? Visibility.Visible : Visibility.Hidden;
            if (mine) _progress.Value = _engine.Progress * 100;

            _state.Foreground = !mine && _lastState.StartsWith("failed") ? Warning : Brushes.Black;
            _state.Text = mine ? _engine.State
                : busy ? $"“{_engine.Running.Name}” is running: one run at a time"
                : _lastState;
        }

        private void Append(string line)
        {
            if (_log.Text.Length > 400_000) _log.Text = _log.Text.Substring(_log.Text.Length - 200_000);
            _log.AppendText(line + Environment.NewLine);
            _log.ScrollToEnd();
        }

        /// <summary>A model object can say it changed from the run's thread; the screen follows on its own.</summary>
        private void Later(Action action)
        {
            if (Dispatcher.CheckAccess()) action();
            else Dispatcher.BeginInvoke(action);
        }

        // ------------------------------------------------------------------ small pieces

        private static TextBox Box() => new() { Padding = new Thickness(2, 1, 2, 1) };

        private static TextBlock Heading(string text) =>
            new() { Text = text, FontWeight = FontWeights.SemiBold, FontSize = 14, Margin = new Thickness(0, 0, 0, 4) };

        private static FrameworkElement Spaced(FrameworkElement element, double above)
        {
            element.Margin = new Thickness(0, above, 0, 4);
            return element;
        }

        private static FrameworkElement Labelled(string label, FrameworkElement editor, string hint)
        {
            var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(520) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
            grid.Children.Add(text);
            SetColumn(editor, 1);
            grid.Children.Add(editor);
            var faint = new TextBlock { Text = hint, Foreground = Faint, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            SetColumn(faint, 2);
            grid.Children.Add(faint);
            return grid;
        }

        internal static string Read(object owner, string property) =>
            owner.GetType().GetProperty(property)?.GetValue(owner) as string ?? "";

        internal static void Write(object owner, string property, string value) =>
            owner.GetType().GetProperty(property)?.SetValue(owner, value ?? "");
    }

    /// <summary>
    /// A treatment as the grid shows it. The indexer is its value, by property name.
    /// </summary>
    public sealed class TreatmentRow : INotifyPropertyChanged
    {
        private readonly Action _edited;

        public TreatmentRow(MultiRunItem item, int number, Action edited)
        {
            Treatment = item;
            Number = number;
            _edited = edited;
        }

        public MultiRunItem Treatment { get; }
        public int Number { get; }

        public string this[string property]
        {
            get => RunDocument.Read(Treatment, property);
            set
            {
                if (RunDocument.Read(Treatment, property) == (value ?? "")) return;
                RunDocument.Write(Treatment, property, value?.Trim());
                Refresh();
                _edited();
            }
        }

        public void Refresh()
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(Binding.IndexerName));
            foreach (var name in new[] { nameof(Sowing), nameof(Density), nameof(Nitrogen), nameof(Irrigation), nameof(Species) })
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        // ---- what the treatment's management says, at a glance — the factors an experiment varies

        private ManagementItem Management
        {
            get
            {
                try { return ProjectFile.This?.FileContainer?.ManagementFile?.Items.FirstOrDefault(m => m.Name == Treatment.ManagementItem); }
                catch (Exception) { return null; }
            }
        }

        public string Sowing => Management?.SowingDate.ToString("d", System.Globalization.CultureInfo.CurrentCulture) ?? "";
        public string Density => Management is { } m ? m.SowingDensity.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture) : "";
        public string Nitrogen => Management is { } m ? m.TotalNfertilisation.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture) : "";
        public string Irrigation => Management is { } m ? m.TotalIrrigation.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture) : "";
        public string Species => Management?.Species ?? "";

        public event PropertyChangedEventHandler PropertyChanged;
    }
}
