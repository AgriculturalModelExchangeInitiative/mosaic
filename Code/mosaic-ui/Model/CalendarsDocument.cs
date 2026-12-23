using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using Mosaic.Orchestration;

namespace Mosaic.Ui
{
    /// <summary>
    /// The stage calendars of the model (<c>registry/calendars.txt</c>), laid out as the species page is: the calendars on
    /// the left, New and Delete at the foot of the list; the chosen one on the right — its name, its label, its stages in
    /// the order the crop goes through them — and what uses it: the species that default to it, the project's
    /// managements and runs.
    ///
    /// <para><b>The model's, not the project's.</b> A change applies to every project, so the page opens read-only and
    /// asks before letting a calendar be edited, added or deleted. The name of a calendar and of its stages are keys:
    /// the runs and the managements say them. A calendar is neutral: the word a model's phenology reaches each stage on is
    /// the model's, said in its .model.xml (<see cref="PhenologyBridge"/>) — a stage the project's model gives no word is never
    /// reached, and the page says which.</para>
    /// </summary>
    public sealed class CalendarsDocument : DockPanel
    {
        private static readonly Brush Rule = new SolidColorBrush(Color.FromRgb(0xE3, 0xE3, 0xE8));

        private readonly SideList _side = new(220, searchable: false);
        private readonly ScrollViewer _page = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 16, 0) };
        private readonly Button _delete;
        private StageCalendarRegistry _registry;
        private string _chosen;
        private bool _editing;

        public CalendarsDocument()
        {
            Background = FormLook.Page;
            var head = new TextBlock { Text = "Stage calendars", FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(18, 12, 18, 10) };
            SetDock(head, Dock.Top);
            Children.Add(head);

            var actions = new DockPanel { Margin = new Thickness(0, 8, 0, 0), LastChildFill = false };
            var add = ButtonLook.Command(ButtonLook.Add, "New", AskToAdd, "A stage calendar of the model, in registry/calendars.txt: a copy of the chosen one");
            DockPanel.SetDock(add, Dock.Left);
            actions.Children.Add(add);
            _delete = ButtonLook.Icon(ButtonLook.Delete, "Delete the chosen calendar", AskToDelete);
            DockPanel.SetDock(_delete, Dock.Right);
            actions.Children.Add(_delete);
            _side.SetActions(actions);
            _side.List.DisplayMemberPath = nameof(StageCalendarRegistry.Calendar.Name);
            _side.List.ContextMenu = new ContextMenu { Items = { ButtonLook.Item("Delete", AskToDelete) } };

            SetDock(_side, Dock.Left);
            Children.Add(_side);
            Children.Add(_page);

            _side.List.SelectionChanged += (_, _) =>
            {
                _delete.IsEnabled = _side.List.SelectedItem != null && _registry?.Calendars.Count > 1;
                if (_side.List.SelectedItem is StageCalendarRegistry.Calendar calendar) { _editing = false; Show(calendar); }
            };
            // read when shown, and again each time: the file may have been edited elsewhere
            IsVisibleChanged += (_, _) => { if (IsVisible) Reload(); };
        }

        /// <summary>The registry's calendars, as edited here: a model's stages are its own, in its .model.xml.</summary>
        private static StageCalendarRegistry Load() =>
            StageCalendarRegistry.Platform;

        /// <summary>The registry read again, the chosen calendar kept.</summary>
        public void Reload()
        {
            try { _registry = Load(); }
            catch (Exception e)
            {
                _side.SetItems(null);
                _page.Content = new TextBlock { Text = e.Message, Foreground = CardLook.RedInk, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6) };
                return;
            }
            _editing = false;
            var calendars = _registry.Calendars.ToList();
            _side.SetItems(calendars, textOf: o => o is StageCalendarRegistry.Calendar c ? c.Name + " " + c.Label : "");
            var chosen = calendars.FirstOrDefault(c => c.Name == _chosen) ?? calendars.FirstOrDefault();
            if (ReferenceEquals(_side.List.SelectedItem, chosen) && chosen != null) Show(chosen);
            else _side.List.SelectedItem = chosen;
        }

        // ================================================================== a calendar, shown or edited

        private void Show(StageCalendarRegistry.Calendar calendar)
        {
            _chosen = calendar.Name;
            var page = Page();
            page.Children.Add(new TextBlock { Text = calendar.Name, FontSize = 16, FontWeight = FontWeights.SemiBold });

            var form = new CalendarForm(calendar, isNew: false) { Editable = _editing };
            page.Children.Add(FormLook.Card("Registry", null, form.Fields));
            page.Children.Add(FormLook.Card("Stages", "in the order the crop goes through them", form.Stages));

            var actions = Actions();
            if (!_editing)
                actions.Children.Add(ButtonLook.Command("", "Edit", () => AskToEdit(calendar)));
            else
            {
                actions.Children.Add(ButtonLook.Primary(ButtonLook.Command("", "Save", () => Save(form.Read(calendar.Name), isNew: false))));
                actions.Children.Add(Spaced(ButtonLook.Command("", "Cancel", () => { _editing = false; Show(calendar); })));
            }
            page.Children.Add(actions);

            page.Children.Add(FormLook.Card("Used by", null, UsedBy(calendar)));
            Present(page);
        }

        /// <summary>A calendar to add: a copy of the chosen one, every field open, its name with them.</summary>
        private void ShowNew()
        {
            var template = _side.List.SelectedItem as StageCalendarRegistry.Calendar ?? _registry.Calendars.FirstOrDefault();
            var blank = new StageCalendarRegistry.Calendar("", template?.Label ?? "", template?.Stages ?? Array.Empty<StageCalendarRegistry.Stage>())
            {
                Own = template?.Own ?? Array.Empty<StageCalendarRegistry.OwnMoment>(),
            };
            var page = Page();
            page.Children.Add(new TextBlock { Text = "New stage calendar", FontSize = 16, FontWeight = FontWeights.SemiBold });

            var form = new CalendarForm(blank, isNew: true) { Editable = true };
            page.Children.Add(FormLook.Card("Registry", null, form.Fields));
            page.Children.Add(FormLook.Card("Stages", template == null ? null : $"a copy of {template.Name}'s", form.Stages));

            var actions = Actions();
            actions.Children.Add(ButtonLook.Primary(ButtonLook.Command(ButtonLook.Add, "Add", () => Save(form.Read(null), isNew: true))));
            actions.Children.Add(Spaced(ButtonLook.Command("", "Cancel", () =>
            {
                if (_side.List.SelectedItem is StageCalendarRegistry.Calendar chosen) Show(chosen);
            })));
            page.Children.Add(actions);
            Present(page);
            form.FocusName();
        }

        // ================================================================== asked first: the registry is the model's

        private bool Warned(string action, string what) =>
            MessageBox.Show(Window.GetWindow(this),
                "The stage calendar registry is the model's, not the project's: a change applies to every project.\n\n"
                + $"{what}\n\n{action}?",
                action, MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;

        private void AskToEdit(StageCalendarRegistry.Calendar calendar)
        {
            if (!Warned($"Edit {calendar.Name}", "A stage renamed or removed is a stage the managements written in this calendar no longer find, "
                                                 + "nor the models that reach it on a word of their phenology.")) return;
            _editing = true;
            Show(calendar);
        }

        private void AskToAdd()
        {
            if (_registry == null) return;
            if (!Warned("Add a stage calendar", "A new calendar starts as a copy of the chosen one.")) return;
            ShowNew();
        }

        private void AskToDelete()
        {
            if (_side.List.SelectedItem is not StageCalendarRegistry.Calendar calendar || _registry == null) return;
            if (_registry.Calendars.Count <= 1)
            {
                MessageBox.Show(Window.GetWindow(this), "The model needs at least one stage calendar.", "Calendar not deleted",
                                MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var species = Species(calendar);
            if (species.Count > 0)
            {
                MessageBox.Show(Window.GetWindow(this),
                    $"{string.Join(", ", species)} default(s) to it: choose another calendar for the species first.",
                    "Calendar not deleted", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var uses = new List<string>();
            var managements = Managements(calendar).Count;
            var runs = Runs(calendar).Count;
            if (managements > 0) uses.Add($"{managements} management(s) of this project write their stages in it: they would name a calendar the model does not know.");
            if (runs > 0) uses.Add($"{runs} run(s) of this project choose it: they would not run.");
            if (!Warned($"Delete {calendar.Name}", uses.Count > 0 ? string.Join("\n", uses) : "Nothing in this project uses it.")) return;
            try { StageCalendarRegistry.Remove(_registry.Path, calendar.Name); }
            catch (Exception e)
            {
                MessageBox.Show(Window.GetWindow(this), e.Message, "Calendar not deleted", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            _chosen = null;
            Reload();
        }

        private void Save(StageCalendarRegistry.Calendar changed, bool isNew)
        {
            var problem = Problem(changed, isNew);
            if (problem != null)
            {
                MessageBox.Show(Window.GetWindow(this), problem, isNew ? "Calendar not added" : "Calendar not saved",
                                MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            try
            {
                if (isNew) StageCalendarRegistry.Add(_registry.Path, changed);
                else StageCalendarRegistry.Update(_registry.Path, changed);
            }
            catch (Exception e)
            {
                MessageBox.Show(Window.GetWindow(this), e.Message, isNew ? "Calendar not added" : "Calendar not saved",
                                MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            _chosen = changed.Name;
            Reload();
        }

        /// <summary>What forbids the calendar as it stands; null when nothing does.</summary>
        private string Problem(StageCalendarRegistry.Calendar calendar, bool isNew)
        {
            if (isNew)
            {
                if (string.IsNullOrWhiteSpace(calendar.Name)) return "The name is empty.";
                if (!Regex.IsMatch(calendar.Name, "^[A-Za-z][A-Za-z0-9_]*$"))
                    return "The name is a key the runs and the managements say: letters, digits and _, a letter first.";
                if (_registry.Of(calendar.Name) != null) return $"The registry already has a calendar “{calendar.Name}”.";
            }
            if (string.IsNullOrWhiteSpace(calendar.Label)) return "The label is empty.";
            if (calendar.Stages.Count == 0) return "The calendar has no stage.";
            if (calendar.Stages.FirstOrDefault(s => string.IsNullOrWhiteSpace(s.Name)) != null) return "A stage has no name.";
            if (calendar.Stages.FirstOrDefault(s => s.Name == "Unknown") != null)
                return "“Unknown” is what a management says for no stage: it cannot be a stage's name.";

            string Twice(Func<StageCalendarRegistry.Stage, string> of) =>
                calendar.Stages.Select(of).Where(v => !string.IsNullOrEmpty(v))
                        .GroupBy(v => v, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1)?.Key;
            if (Twice(s => s.Name) is { } name) return $"Two stages are named “{name}”.";
            if (Twice(s => s.Moment) is { } moment) return $"Two stages are at the moment “{moment}”: the outputs would not know which.";
            return null;
        }

        // ================================================================== what uses it

        private FrameworkElement UsedBy(StageCalendarRegistry.Calendar calendar)
        {
            var panel = new StackPanel();
            void Line(string what, List<string> names, double top)
            {
                var line = CardLook.Line(top: top);
                line.Inlines.Add(new Run(what) { Foreground = CardLook.Ink });
                if (names.Count > 0)
                    line.Inlines.Add(new Run("   " + string.Join(", ", names.Take(8)) + (names.Count > 8 ? "…" : "")) { Foreground = CardLook.Faint });
                panel.Children.Add(line);
            }
            var species = Species(calendar);
            Line($"{species.Count} species default to it", species, 0);
            var managements = Managements(calendar);
            Line($"{managements.Count} management(s) of the project write their stages in it", managements, 4);
            var runs = Runs(calendar);
            Line($"{runs.Count} run(s) of the project choose it", runs, 4);

            // the stages the project's model reaches: those its .model.xml gives a word of its phenology
            PhenologyBridge.Entry bridge = null;
            try { bridge = DeclaredStep.ForLoadedProject()?.Phenology.Entries.FirstOrDefault(e => string.Equals(e.Calendar, calendar.Name, StringComparison.OrdinalIgnoreCase)); }
            catch (Exception) { }
            var silent = calendar.Stages.Where(s => bridge == null || !bridge.Words.ContainsKey(s.Name)).Select(s => s.Name).ToList();
            if (silent.Count > 0)
                panel.Children.Add(new Border
                {
                    Margin = new Thickness(0, 10, 0, 0),
                    Child = CardLook.Alert(silent.Count == calendar.Stages.Count
                        ? "The project's model reaches no stage of it (no <calendar> for it in its .model.xml): none is ever reached."
                        : $"{silent.Count} stage(s) the project's model gives no word of its phenology, never reached: {string.Join(", ", silent.Take(6))}{(silent.Count > 6 ? "…" : "")}.",
                        error: false),
                });
            return panel;
        }

        private List<string> Species(StageCalendarRegistry.Calendar calendar)
        {
            try
            {
                return ComponentBench.Species.Crops.Where(c => string.Equals(c.Calendar, calendar.Name, StringComparison.OrdinalIgnoreCase))
                                  .Select(c => c.Name).ToList();
            }
            catch (Exception) { return new List<string>(); }
        }

        /// <summary>The project's managements whose stages are in it: by their own choice, or their species'.</summary>
        private List<string> Managements(StageCalendarRegistry.Calendar calendar) =>
            Mosaic.Project.ProjectFile.This?.FileContainer?.ManagementFile?.Items
                .Where(m =>
                {
                    try { return _registry.For(m.StageCalendar, m.Species)?.Name == calendar.Name; }
                    catch (Exception) { return false; }
                })
                .Select(m => m.Name).ToList() ?? new List<string>();

        /// <summary>The project's runs that choose it, for one of their treatments.</summary>
        private static List<string> Runs(StageCalendarRegistry.Calendar calendar) =>
            Mosaic.Project.ProjectFile.This?.FileContainer?.RunFile?.Items
                .Where(r => r.Multi.MultiRuns.Any(t => Same(t.StageCalendar, calendar)))
                .Select(r => r.Name).ToList() ?? new List<string>();

        private static bool Same(string name, StageCalendarRegistry.Calendar calendar) =>
            string.Equals(name?.Trim(), calendar.Name, StringComparison.OrdinalIgnoreCase);

        // ================================================================== the page's parts

        private static StackPanel Page() => new() { MaxWidth = 980, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 24) };

        private static StackPanel Actions() => new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };

        private static Button Spaced(Button button)
        {
            button.Margin = new Thickness(8, 0, 0, 0);
            return button;
        }

        private void Present(StackPanel page)
        {
            _page.Content = page;
            _page.ScrollToTop();
        }

        /// <summary>A stage as the table edits it.</summary>
        public sealed class StageRow
        {
            public string Name { get; set; } = "";
            public string Label { get; set; } = "";
            public string Report { get; set; } = "";
            public string Moment { get; set; } = "";
        }

        /// <summary>
        /// A calendar's fields — its name (open only on a new one: after, it is a key) and its label — and its stages, a
        /// table with a line each, moved up and down, added and removed when editing.
        /// </summary>
        private sealed class CalendarForm
        {
            private readonly TextBox _name, _label;
            private readonly bool _isNew;
            // the moments the calendar adds, kept as they were: a new word typed for a stage is added when it is written
            private readonly IReadOnlyList<StageCalendarRegistry.OwnMoment> _own;
            private readonly ObservableCollection<StageRow> _rows;
            private readonly DataGrid _grid;
            private readonly StackPanel _tools;

            public Grid Fields { get; }
            public FrameworkElement Stages { get; }

            public CalendarForm(StageCalendarRegistry.Calendar calendar, bool isNew)
            {
                _isNew = isNew;
                _own = calendar.Own;
                _name = new TextBox { Text = calendar.Name, MinWidth = 260, HorizontalAlignment = HorizontalAlignment.Left, FontFamily = CardLook.Mono,
                                      ToolTip = "The key the runs, the managements and the species say the calendar by" };
                _label = new TextBox { Text = calendar.Label, MinWidth = 360, HorizontalAlignment = HorizontalAlignment.Left };

                Fields = new Grid();
                Fields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
                Fields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                FrameworkElement name = isNew ? _name : new TextBlock
                {
                    Text = calendar.Name, FontFamily = CardLook.Mono, Foreground = CardLook.Ink, VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = "The key the runs, the managements and the species say the calendar by: set when it is added",
                };
                int row = 0;
                foreach (var (text, field) in new[] { ("Name", name), ("Label", (FrameworkElement)_label) })
                {
                    Fields.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    var label = FormLook.Label(text);
                    label.Margin = new Thickness(0, 6, 12, 6);
                    Grid.SetRow(label, row);
                    Fields.Children.Add(label);
                    field.Margin = new Thickness(0, 4, 0, 4);
                    Grid.SetRow(field, row);
                    Grid.SetColumn(field, 1);
                    Fields.Children.Add(field);
                    row++;
                }

                _rows = new ObservableCollection<StageRow>(calendar.Stages.Select(s => new StageRow
                {
                    Name = s.Name, Label = s.Label, Report = s.Report == s.Name ? "" : s.Report, Moment = s.Moment,
                }));
                _grid = new DataGrid
                {
                    AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false, CanUserSortColumns = false,
                    CanUserReorderColumns = false, HeadersVisibility = DataGridHeadersVisibility.Column,
                    GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, HorizontalGridLinesBrush = Rule,
                    SelectionMode = DataGridSelectionMode.Single, ItemsSource = _rows, Background = Brushes.White, MaxHeight = 560,
                };
                _grid.Columns.Add(Text("Name", nameof(StageRow.Name), mono: true, "What a management says"));
                _grid.Columns.Add(Text("Label", nameof(StageRow.Label), mono: false, "What the interface shows"));
                _grid.Columns.Add(Text("Output word", nameof(StageRow.Report), mono: false, "What the output files write; empty: the name"));
                // the moments the calendars already name, or a new one, typed
                var moments = new List<string> { "" }.Concat(StageCalendarRegistry.Model.Moments).ToList();
                var typed = new Style(typeof(ComboBox));
                typed.Setters.Add(new Setter(ComboBox.IsEditableProperty, true));
                _grid.Columns.Add(new DataGridComboBoxColumn
                {
                    Header = new TextBlock { Text = "Moment", ToolTip = "What the outputs ask for: a moment every calendar shares, or one this calendar adds (a new word typed is added)" },
                    ItemsSource = moments,
                    EditingElementStyle = typed,
                    TextBinding = new Binding(nameof(StageRow.Moment)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
                    MinWidth = 150,
                });

                _tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
                _tools.Children.Add(ButtonLook.Command(ButtonLook.Add, "Stage", AddStage, "A stage after the selected one"));
                _tools.Children.Add(Spaced(ButtonLook.Command("", "Up", () => Move(-1), "The selected stage one place earlier")));
                _tools.Children.Add(Spaced(ButtonLook.Command("", "Down", () => Move(+1), "The selected stage one place later")));
                _tools.Children.Add(Spaced(ButtonLook.Icon(ButtonLook.Delete, "Remove the selected stage", RemoveStage)));

                var stages = new StackPanel();
                stages.Children.Add(_grid);
                stages.Children.Add(_tools);
                Stages = stages;
            }

            private static DataGridTextColumn Text(string header, string path, bool mono, string tip)
            {
                var column = new DataGridTextColumn
                {
                    Header = new TextBlock { Text = header, ToolTip = tip },
                    Binding = new Binding(path) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
                    MinWidth = 110,
                };
                if (mono) column.FontFamily = CardLook.Mono;
                return column;
            }

            public bool Editable
            {
                set
                {
                    _name.IsEnabled = value;
                    _label.IsEnabled = value;
                    _grid.IsReadOnly = !value;
                    _tools.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
                }
            }

            public void FocusName() => _name.Dispatcher.BeginInvoke(new Action(() => _name.Focus()));

            private void AddStage()
            {
                _grid.CommitEdit(DataGridEditingUnit.Row, true);
                var at = _grid.SelectedIndex < 0 ? _rows.Count : _grid.SelectedIndex + 1;
                var row = new StageRow();
                _rows.Insert(at, row);
                _grid.SelectedItem = row;
                _grid.ScrollIntoView(row);
            }

            private void RemoveStage()
            {
                _grid.CommitEdit(DataGridEditingUnit.Row, true);
                if (_grid.SelectedItem is StageRow row) _rows.Remove(row);
            }

            private void Move(int by)
            {
                _grid.CommitEdit(DataGridEditingUnit.Row, true);
                int from = _grid.SelectedIndex, to = from + by;
                if (from < 0 || to < 0 || to >= _rows.Count) return;
                _rows.Move(from, to);
                _grid.SelectedIndex = to;
            }

            /// <summary>The calendar as the fields say it; its name, the one given unless new.</summary>
            public StageCalendarRegistry.Calendar Read(string name)
            {
                _grid.CommitEdit(DataGridEditingUnit.Row, true);
                var stages = _rows.Select(r =>
                {
                    var stageName = (r.Name ?? "").Trim();
                    var report = string.IsNullOrWhiteSpace(r.Report) ? stageName : r.Report.Trim();
                    return new StageCalendarRegistry.Stage(stageName, string.IsNullOrWhiteSpace(r.Label) ? stageName : r.Label.Trim(),
                                                           report, (r.Moment ?? "").Trim(), "");
                }).ToList();
                return new StageCalendarRegistry.Calendar(_isNew ? _name.Text.Trim() : name, _label.Text.Trim(), stages) { Own = _own };
            }
        }
    }
}
