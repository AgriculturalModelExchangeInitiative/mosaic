using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Xml.Linq;
using Mosaic.Orchestration;
using Mosaic.Registry;

namespace Mosaic.Ui
{
    /// <summary>
    /// The species the project's model grows (<c>registry/species.txt</c> and its <c>&lt;grows&gt;</c>; the registry's alone without one), as the item pages are laid out (<see cref="SideList"/>,
    /// <see cref="FormLook"/>): the species on the left, New and Delete at the foot of the list; the chosen one on the
    /// right — its name, its ICASA codes, its step, its stage calendar, whether the ICASA import writes it — and what
    /// uses it: the project's managements, its model.
    ///
    /// <para><b>The model's, not the project's.</b> A change applies to every project, so the page opens read-only and
    /// asks before letting a species be edited, added or deleted. The name of a species is set when it is added and not
    /// changed after: it is the key the managements and the models say the species by.</para>
    /// </summary>
    public sealed class SpeciesDocument : DockPanel
    {
        private readonly SideList _side = new(220, searchable: false);
        private readonly ScrollViewer _page = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 16, 0) };
        private readonly Button _delete;
        private SpeciesRegistry _registry;
        private string _chosen;
        private bool _editing;

        public SpeciesDocument()
        {
            Background = FormLook.Page;
            var head = new TextBlock { Text = "Species", FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(18, 12, 18, 10) };
            SetDock(head, Dock.Top);
            Children.Add(head);

            // New, in words; Delete, an icon on the right and on the right click, as the item pages have them
            var actions = new DockPanel { Margin = new Thickness(0, 8, 0, 0), LastChildFill = false };
            var add = ButtonLook.Command(ButtonLook.Add, "New", AskToAdd, "A species: in the registry, and grown by the project's model");
            DockPanel.SetDock(add, Dock.Left);
            actions.Children.Add(add);
            _delete = ButtonLook.Icon(ButtonLook.Delete, "Delete the chosen species", AskToDelete);
            DockPanel.SetDock(_delete, Dock.Right);
            actions.Children.Add(_delete);
            _side.SetActions(actions);
            _side.List.ContextMenu = new ContextMenu { Items = { ButtonLook.Item("Delete", AskToDelete) } };

            SetDock(_side, Dock.Left);
            Children.Add(_side);
            Children.Add(_page);

            _side.List.SelectionChanged += (_, _) =>
            {
                _delete.IsEnabled = _side.List.SelectedItem != null && _registry?.Crops.Count > 1;
                if (_side.List.SelectedItem is SpeciesRegistry.Crop crop) { _editing = false; Show(crop); }
            };
            // read when shown, and again each time: the file may have been edited elsewhere
            IsVisibleChanged += (_, _) => { if (IsVisible) Reload(); };
        }

        /// <summary>The registry read again, the chosen species kept.</summary>
        public void Reload()
        {
            try { _registry = ComponentBench.Species; }
            catch (Exception e)
            {
                _side.SetItems(null);
                _page.Content = new TextBlock { Text = e.Message, Foreground = CardLook.RedInk, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6) };
                return;
            }
            _editing = false;
            var crops = _registry.Crops.ToList();
            _side.SetItems(crops, textOf: o => o is SpeciesRegistry.Crop c ? c.Name + " " + c.Label : "");
            var chosen = crops.FirstOrDefault(c => c.Name == _chosen) ?? crops.FirstOrDefault();
            if (ReferenceEquals(_side.List.SelectedItem, chosen) && chosen != null) Show(chosen);
            else _side.List.SelectedItem = chosen;
        }

        // ================================================================== a species, shown or edited

        private void Show(SpeciesRegistry.Crop crop)
        {
            _chosen = crop.Name;
            var page = Page();

            var title = new DockPanel { LastChildFill = false };
            title.Children.Add(new TextBlock { Text = crop.Name, FontSize = 16, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            if (crop == _registry.First)
                title.Children.Add(new Border { Margin = new Thickness(10, 0, 0, 0), Child = CardLook.Chip("default", tip: "The species of a project that does not say its own: the first of the registry") });
            page.Children.Add(title);

            var form = new SpeciesForm(crop, Calendars(), isNew: false) { Editable = _editing };
            page.Children.Add(FormLook.Card("Registry", null, form.Grid));

            var actions = Actions();
            if (!_editing)
                actions.Children.Add(ButtonLook.Command("", "Edit", () => AskToEdit(crop)));
            else
            {
                actions.Children.Add(ButtonLook.Primary(ButtonLook.Command("", "Save", () => Save(form.Read(crop), isNew: false))));
                actions.Children.Add(Spaced(ButtonLook.Command("", "Cancel", () => { _editing = false; Show(crop); })));
            }
            page.Children.Add(actions);

            page.Children.Add(FormLook.Card("Used by", null, UsedBy(crop)));
            Present(page);
        }

        /// <summary>A species to add: every field open, its name with them.</summary>
        private void ShowNew()
        {
            var template = _side.List.SelectedItem as SpeciesRegistry.Crop ?? _registry.First;
            var blank = template with { Name = "", Label = "", Icasa = "", Import = false };   // its calendar and window kept
            var page = Page();
            page.Children.Add(new TextBlock { Text = "New species", FontSize = 16, FontWeight = FontWeights.SemiBold });

            var form = new SpeciesForm(blank, Calendars(), isNew: true) { Editable = true };
            page.Children.Add(FormLook.Card("Registry", null, form.Grid));

            var actions = Actions();
            actions.Children.Add(ButtonLook.Primary(ButtonLook.Command(ButtonLook.Add, "Add", () => Save(form.Read(blank), isNew: true))));
            actions.Children.Add(Spaced(ButtonLook.Command("", "Cancel", () =>
            {
                if (_side.List.SelectedItem is SpeciesRegistry.Crop chosen) Show(chosen);
            })));
            page.Children.Add(actions);
            Present(page);
            form.FocusName();
        }

        // ================================================================== asked first: the registry is the model's

        private bool Warned(string action, string what) =>
            MessageBox.Show(Window.GetWindow(this),
                "A species is the registry's (its label, its ICASA codes) and the model's (its calendar, its irrigation "
                + $"window), not the project's: a change applies to every project of the model, and to the ICASA import.\n\n{what}\n\n{action}?",
                action, MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;

        private void AskToEdit(SpeciesRegistry.Crop crop)
        {
            if (!Warned($"Edit {crop.Name}", $"A wrong ICASA code or model changes what the projects growing {crop.Name} run.")) return;
            _editing = true;
            Show(crop);
        }

        private void AskToAdd()
        {
            if (_registry == null) return;
            if (!Warned("Add a species", "The project's model will grow it.")) return;
            ShowNew();
        }

        private void AskToDelete()
        {
            if (_side.List.SelectedItem is not SpeciesRegistry.Crop crop || _registry == null) return;
            if (_registry.Crops.Count <= 1)
            {
                MessageBox.Show(Window.GetWindow(this), "The model needs at least one species.", "Species not deleted",
                                MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var managements = Managements(crop).Count;
            var (species, variety) = Parameters(crop.Name);
            var uses = new List<string>();
            if (managements > 0) uses.Add($"{managements} management(s) of this project grow it: they would name a species the model does not know.");
            if (species + variety > 0) uses.Add($"The project's model gives it {species + variety} parameter value(s): they stay in the model.");
            if (crop == _registry.First) uses.Add($"It is the default species: {_registry.Crops[1].Name} would become it.");
            var what = uses.Count > 0 ? string.Join("\n", uses) : "Nothing in this project grows it.";

            if (!Warned($"Delete {crop.Name}", what)) return;
            try { SpeciesRegistry.Remove(_registry, crop.Name); }
            catch (Exception e)
            {
                MessageBox.Show(Window.GetWindow(this), e.Message, "Species not deleted", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            _chosen = null;
            Reload();
        }

        private void Save(SpeciesRegistry.Crop changed, bool isNew)
        {
            var problem = Problem(changed, isNew);
            if (problem != null)
            {
                MessageBox.Show(Window.GetWindow(this), problem, isNew ? "Species not added" : "Species not saved",
                                MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                if (isNew) SpeciesRegistry.Add(_registry, changed);
                else SpeciesRegistry.Update(_registry, changed);
            }
            catch (Exception e)
            {
                MessageBox.Show(Window.GetWindow(this), e.Message, isNew ? "Species not added" : "Species not saved",
                                MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            _chosen = changed.Name;
            Reload();
        }

        /// <summary>What forbids the species as it stands; null when nothing does.</summary>
        private string Problem(SpeciesRegistry.Crop crop, bool isNew)
        {
            if (isNew)
            {
                if (string.IsNullOrWhiteSpace(crop.Name)) return "The name is empty.";
                if (!Regex.IsMatch(crop.Name, "^[A-Za-z][A-Za-z0-9]*$"))
                    return "The name is a key the managements and the models say: letters and digits, a letter first.";
                if (_registry.Of(crop.Name) != null) return $"The registry already has a species “{crop.Name}”.";
            }
            if (string.IsNullOrWhiteSpace(crop.Label)) return "The label is empty.";
            if (string.IsNullOrWhiteSpace(crop.Icasa)) return "No ICASA crop code: the import could not recognise the species.";

            // an ICASA prefix names one species only
            var mine = crop.Icasa.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var clash = _registry.Crops.Where(c => !string.Equals(c.Name, crop.Name, StringComparison.OrdinalIgnoreCase))
                .SelectMany(c => c.Icasa.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => (c.Name, Prefix: p)))
                .FirstOrDefault(o => mine.Any(p => p.StartsWith(o.Prefix, StringComparison.OrdinalIgnoreCase)
                                                || o.Prefix.StartsWith(p, StringComparison.OrdinalIgnoreCase)));
            return clash.Name != null ? $"The ICASA code “{clash.Prefix}” already names {clash.Name}." : null;
        }

        // ================================================================== what uses it

        /// <summary>The project's managements that grow it, and the parameters the model gives it a value for.</summary>
        private FrameworkElement UsedBy(SpeciesRegistry.Crop crop)
        {
            var panel = new StackPanel();

            var managements = Managements(crop);
            var line = CardLook.Line();
            line.Inlines.Add(new Run($"{managements.Count} management(s) of the project") { Foreground = CardLook.Ink });
            if (managements.Count > 0)
                line.Inlines.Add(new Run("   " + string.Join(", ", managements.Take(8)) + (managements.Count > 8 ? "…" : "")) { Foreground = CardLook.Faint });
            panel.Children.Add(line);

            var (species, variety) = Parameters(crop.Name);
            var parameters = CardLook.Line(top: 4);
            parameters.Inlines.Add(new Run($"{species + variety} parameter value(s) in the project's model") { Foreground = CardLook.Ink });
            parameters.Inlines.Add(new Run($"   {species} of the species, {variety} of its varieties") { Foreground = CardLook.Faint });
            panel.Children.Add(parameters);
            return panel;
        }

        private static List<string> Managements(SpeciesRegistry.Crop crop) =>
            Mosaic.Project.ProjectFile.This?.FileContainer?.ManagementFile?.Items
                .Where(m => string.Equals(m.Species, crop.Name, StringComparison.OrdinalIgnoreCase))
                .Select(m => m.Name).ToList() ?? new List<string>();

        /// <summary>The parameters the project's model gives the species a value for: the species' own, its varieties'.</summary>
        private static (int Species, int Variety) Parameters(string name)
        {
            var values = ModelParameters.OfProject().OfSpecies(name);
            return (values.Count(v => !v.InVariety), values.Count(v => v.InVariety));
        }

        // ================================================================== the page's parts

        /// <summary>The stage calendars beside the registry: the one a simulation of the species uses when it chooses none.</summary>
        private List<StageCalendarRegistry.Calendar> Calendars()
        {
            try { return StageCalendarRegistry.Model.Calendars.ToList(); }
            catch (Exception) { return new List<StageCalendarRegistry.Calendar>(); }
        }

        private static StackPanel Page() => new() { MaxWidth = 820, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 24) };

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

        /// <summary>
        /// The registry's fields of a species, as a grid of labels and fields. The name is
        /// open only on a new species: after, it is a key.
        /// </summary>
        private sealed class SpeciesForm
        {
            private readonly TextBox _name, _label, _icasa;
            private readonly ComboBox _calendar, _irrigationStart, _irrigationEnd;
            private readonly CheckBox _import;
            private readonly bool _isNew;

            public Grid Grid { get; }

            public SpeciesForm(SpeciesRegistry.Crop crop, List<StageCalendarRegistry.Calendar> calendars, bool isNew)
            {
                _calendar = new ComboBox
                {
                    ItemsSource = calendars, DisplayMemberPath = nameof(StageCalendarRegistry.Calendar.Name), MinWidth = 260,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    ToolTip = "The stage calendar of a simulation of this species that does not choose its own (registry/calendars.txt)",
                    SelectedItem = calendars.FirstOrDefault(c => c.Name == crop.Calendar),
                };
                _irrigationStart = new ComboBox { MinWidth = 260, HorizontalAlignment = HorizontalAlignment.Left, DisplayMemberPath = nameof(StageCalendarRegistry.Stage.Label),
                                                  ToolTip = "The stage a new management's automatic irrigation window opens at" };
                _irrigationEnd = new ComboBox { MinWidth = 260, HorizontalAlignment = HorizontalAlignment.Left, DisplayMemberPath = nameof(StageCalendarRegistry.Stage.Label),
                                                ToolTip = "The stage a new management's automatic irrigation window closes at" };
                void Stages(string start, string end)
                {
                    var stages = (_calendar.SelectedItem as StageCalendarRegistry.Calendar)?.Stages ?? Array.Empty<StageCalendarRegistry.Stage>();
                    _irrigationStart.ItemsSource = stages;
                    _irrigationEnd.ItemsSource = stages;
                    _irrigationStart.SelectedItem = stages.FirstOrDefault(s => s.Name == start);
                    _irrigationEnd.SelectedItem = stages.FirstOrDefault(s => s.Name == end);
                }
                Stages(crop.IrrigationStart, crop.IrrigationEnd);
                _calendar.SelectionChanged += (_, _) =>
                    Stages((_irrigationStart.SelectedItem as StageCalendarRegistry.Stage)?.Name, (_irrigationEnd.SelectedItem as StageCalendarRegistry.Stage)?.Name);

                _isNew = isNew;
                _name = Text(crop.Name, mono: true);
                _name.ToolTip = "The key the managements (Species) and the models say the species by: letters and digits";
                _label = Text(crop.Label);
                _icasa = Text(crop.Icasa, mono: true);
                _icasa.ToolTip = "The prefixes of the ICASA crop codes (CRID) that name this species, separated by spaces";
                _import = new CheckBox { IsChecked = crop.Import, Content = "The ICASA import writes projects of this species" };
                if (Application.Current?.TryFindResource("Switch") is Style sw) _import.Style = sw;

                var rows = new List<(string, FrameworkElement)>
                {
                    ("Name", isNew ? _name : Fixed(crop.Name, "The key the managements (Species) and the models say the species by: set when it is added")),
                    ("Label", _label),
                    ("ICASA crop codes", _icasa),
                };
                rows.Add(("Stage calendar", _calendar));
                rows.Add(("Irrigation from", _irrigationStart));
                rows.Add(("Irrigation until", _irrigationEnd));
                rows.Add(("Import", _import));
                Grid = Fields(rows);
            }

            public bool Editable
            {
                set { foreach (var field in new Control[] { _name, _label, _icasa, _calendar, _irrigationStart, _irrigationEnd, _import }) field.IsEnabled = value; }
            }

            public void FocusName() => _name.Dispatcher.BeginInvoke(new Action(() => _name.Focus()));

            /// <summary>The species as the fields say it, from <paramref name="crop"/>.</summary>
            public SpeciesRegistry.Crop Read(SpeciesRegistry.Crop crop)
            {
                return crop with
                {
                    Name = _isNew ? _name.Text.Trim() : crop.Name,
                    Label = _label.Text.Trim(),
                    Icasa = string.Join(" ", _icasa.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant(),
                    Import = _import.IsChecked == true,
                    Calendar = (_calendar.SelectedItem as StageCalendarRegistry.Calendar)?.Name ?? crop.Calendar,
                    IrrigationStart = (_irrigationStart.SelectedItem as StageCalendarRegistry.Stage)?.Name ?? "",
                    IrrigationEnd = (_irrigationEnd.SelectedItem as StageCalendarRegistry.Stage)?.Name ?? "",
                };
            }

            private static TextBox Text(string value, bool mono = false)
            {
                var box = new TextBox { Text = value, MinWidth = 260, HorizontalAlignment = HorizontalAlignment.Left };
                if (mono) box.FontFamily = CardLook.Mono;
                return box;
            }

            private static TextBlock Fixed(string value, string tip) => new()
            {
                Text = value, FontFamily = CardLook.Mono, Foreground = CardLook.Ink, VerticalAlignment = VerticalAlignment.Center, ToolTip = tip,
            };

            private static Grid Fields(List<(string Label, FrameworkElement Field)> rows)
            {
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                int row = 0;
                foreach (var (text, field) in rows)
                {
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    var label = FormLook.Label(text);
                    label.Margin = new Thickness(0, 6, 12, 6);
                    Grid.SetRow(label, row);
                    grid.Children.Add(label);
                    field.Margin = new Thickness(0, 4, 0, 4);
                    Grid.SetRow(field, row);
                    Grid.SetColumn(field, 1);
                    grid.Children.Add(field);
                    row++;
                }
                return grid;
            }
        }
    }
}
