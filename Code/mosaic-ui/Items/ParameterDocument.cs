using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

using Mosaic.Orchestration;
using Mosaic.Project;
using Mosaic.Registry;
using Mosaic.Runs;

namespace Mosaic.Ui
{
    /// <summary>A filter of the table: a process of the catalogue, a component of the step, or one of the lists that are neither.</summary>
    public sealed class ParameterSection
    {
        public string Title { get; init; } = "";
        public string Detail { get; set; } = "";
        public string Note { get; init; } = "";

        /// <summary>The component, or null for the lists that are not one.</summary>
        public ComponentDeclaration Component { get; init; }

        public bool IsAll { get; init; }

        /// <summary>The options of the model the active components read.</summary>
        public bool IsOptions { get; init; }

        /// <summary>A process of the catalogue, when the filters are by process rather than by component.</summary>
        public string Process { get; init; }
        public bool IsSeparated { get; init; }

        public override string ToString() => Title;
    }

    /// <summary>
    /// An entry of the library: a variety, or a set of its species' parameters — its species (the registry's), its name,
    /// how many treatments use it; a variety ticked when compared.
    /// </summary>
    public sealed class VarietyEntry : INotifyPropertyChanged
    {
        public string Crop { get; init; } = "";

        /// <summary>A set of the species' parameters rather than a variety.</summary>
        public bool IsSpecies { get; init; }

        public string What => IsSpecies ? "species parameters" : "variety";
        public string Caption => IsSpecies ? "species parameters, shared by all its varieties" : "";
        public Visibility CaptionVisibility => IsSpecies ? Visibility.Visible : Visibility.Collapsed;
        public string FileId { get; init; } = "";
        public string Name { get; init; } = "";
        public int Used { get; init; }

        public string UsedText => Used == 0 ? "" : Used.ToString();
        public string UsedTip => Used == 0 ? "No treatment of the runs uses it" : Used == 1 ? "Used by 1 treatment of the runs" : $"Used by {Used} treatments of the runs";
        public Visibility UsedVisibility => Used == 0 ? Visibility.Collapsed : Visibility.Visible;

        private bool _comparing, _compared;

        /// <summary>The page compares varieties: each shows its box.</summary>
        public bool Comparing
        {
            get => _comparing;
            set { _comparing = value; Changed(nameof(Comparing)); Changed(nameof(BoxVisibility)); }
        }

        public Visibility BoxVisibility => _comparing && !IsSpecies ? Visibility.Visible : Visibility.Collapsed;

        public bool Compared
        {
            get => _compared;
            set { if (_compared == value) return; _compared = value; Changed(nameof(Compared)); ComparedChanged?.Invoke(); }
        }

        internal event Action ComparedChanged;

        public ParameterItemChoice Choice => new(FileId, Name, Name);

        public event PropertyChangedEventHandler PropertyChanged;
        private void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>One parameter across the varieties compared: its value in each, and whether they differ.</summary>
    public sealed class CompareRow
    {
        public string Key { get; init; } = "";
        public string[] Values { get; init; } = Array.Empty<string>();
        public bool Differs { get; init; }
    }

    /// <summary>
    /// The project's species and varieties, and their parameters — laid out as a library, as the apps of 2026 lay out
    /// what they hold.
    ///
    /// <para><b>On the left, the library.</b> The species as groups, their varieties under them, a search above, how many
    /// treatments use each beside it. « + » on a species makes a variety from one that exists; a right click — or F2 and
    /// Delete — renames, duplicates, deletes, a deletion warned of while treatments still use the variety.</para>
    ///
    /// <para><b>On the right, the chosen variety's parameters with its species'.</b> A run reads a species item and a
    /// variety item as one set: the table is that set, its « From » column saying where each value lives. The components
    /// or the processes are filters above it, beside the search and « Modified only ». Its description is written under
    /// its name.</para>
    ///
    /// <para><b>Compare.</b> Several varieties ticked, one column each, the parameters where they differ lit first.</para>
    ///
    /// <para>The files are the plumbing: named in tooltips only.</para>
    /// </summary>
    public sealed class ParameterDocument : DockPanel
    {
        private static readonly Brush Faint = new SolidColorBrush(Color.FromRgb(0x6B, 0x6B, 0x76));
        private static readonly Brush Rule = new SolidColorBrush(Color.FromRgb(0xE3, 0xE3, 0xE8));

        // ------------------------------------------------------------------ the library
        private readonly SideList _library = new(270);
        private ListBox _varieties => _library.List;
        private List<VarietyEntry> _entries = new();
        private bool _comparing;

        // ------------------------------------------------------------------ the chosen variety
        private readonly TextBlock _title = new() { FontSize = 19, FontWeight = FontWeights.SemiBold, Foreground = CardLook.Ink, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly WrapPanel _facts = new() { Margin = new Thickness(0, 4, 0, 0) };
        private readonly TextBox _description = Prose(14, CardLook.Soft);
        private readonly TextBlock _descriptionHint = Hint("Add a description…", 14);
        private readonly ComboBox _species = new() { MinWidth = 200, Margin = new Thickness(8, 0, 4, 0) };
        private readonly TextBox _speciesDescription = Prose(12.5, CardLook.Faint);
        private readonly TextBlock _speciesDescriptionHint = Hint("Describe the species parameters…", 12.5);
        private readonly Button _compare;
        private readonly DockPanel _speciesRow = new() { Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };

        // ------------------------------------------------------------------ the filters
        private readonly SearchBox _search = new("Search the parameters") { Width = 260 };
        private readonly RadioButton _byProcess = new() { Content = "By process", GroupName = "ParameterSort" };
        private readonly RadioButton _byComponent = new() { Content = "By component", GroupName = "ParameterSort" };
        private readonly CheckBox _modifiedOnly = new() { Content = "Modified only", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
        private readonly CheckBox _differencesOnly = new() { Content = "Differences only", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0), IsChecked = true, Visibility = Visibility.Collapsed };
        private readonly ComboBox _filter = new() { MinWidth = 260, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };

        // ------------------------------------------------------------------ the tables
        private readonly DataGrid _grid = new();
        private readonly DataGrid _compareGrid = new();
        private readonly DataGridColumn _componentsColumn;
        private readonly TextBlock _empty = new()
        {
            Foreground = Faint, Margin = new Thickness(18), TextWrapping = TextWrapping.Wrap, IsHitTestVisible = false, Visibility = Visibility.Collapsed,
        };

        private ComponentBench _bench;
        private Action _changed;
        private Action<string, string, string> _renamed;
        private ParameterBook _book;
        private List<ParameterRow> _rows = new();
        private List<ParameterSection> _sections = new();
        private ParameterSection _section;
        private bool _filling, _stale = true, _processChosen;

        public ParameterDocument()
        {
            Background = FormLook.Page;

            // ------------------------------------------------------------ the library, on the left
            _varieties.GroupStyle.Clear();
            _varieties.GroupStyle.Add(new GroupStyle
            {
                HeaderTemplate = (DataTemplate)XamlReader.Parse(
                    "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>"
                    + "<DockPanel Margin='8,12,2,4'>"
                    + "<Button DockPanel.Dock='Right' Tag='new' Content='+' FontSize='15' Padding='7,0,7,2' Foreground='#45454E'"
                    + " Background='Transparent' BorderThickness='0' Cursor='Hand' ToolTip='New variety, or new species parameters'/>"
                    + "<TextBlock Text='{Binding Name}' FontSize='12' FontWeight='SemiBold' Foreground='#45454E' VerticalAlignment='Center'/>"
                    + "</DockPanel></DataTemplate>"),
            });
            _varieties.ItemTemplate = (DataTemplate)XamlReader.Parse(
                "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>"
                + "<DockPanel>"
                + "<Border DockPanel.Dock='Right' Background='#ECECF1' CornerRadius='8' Padding='6,0,6,1' VerticalAlignment='Center'"
                + " Visibility='{Binding UsedVisibility}' ToolTip='{Binding UsedTip}'>"
                + "<TextBlock Text='{Binding UsedText}' FontSize='11' FontWeight='Normal' Foreground='#45454E'/></Border>"
                + "<CheckBox DockPanel.Dock='Left' IsChecked='{Binding Compared}' Visibility='{Binding BoxVisibility}' Margin='0,0,8,0'"
                + " VerticalAlignment='Center'/>"
                + "<StackPanel VerticalAlignment='Center'>"
                + "<TextBlock Text='{Binding Name}' TextTrimming='CharacterEllipsis'/>"
                + "<TextBlock Text='{Binding Caption}' Visibility='{Binding CaptionVisibility}' FontSize='11' FontWeight='Normal' Foreground='#8A8A93'/>"
                + "</StackPanel></DockPanel></DataTemplate>");
            _varieties.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, e) =>
            {
                if (e.OriginalSource is Button { Tag: "new" } plus && plus.DataContext is CollectionViewGroup group)
                {
                    var crop = ComponentBench.Species.Crops.FirstOrDefault(k => k.Label == group.Name as string);
                    var menu = new ContextMenu { PlacementTarget = plus, Placement = PlacementMode.Bottom };
                    var variety = new MenuItem { Header = "New variety…" };
                    variety.Click += (_, _) => NewVariety(crop?.Label);
                    var species = new MenuItem
                    {
                        Header = "New species parameters…", IsEnabled = crop != null,
                        ToolTip = $"Another set of {crop?.Label ?? "the species"}'s parameters — a calibration, say. The species itself is the registry's.",
                    };
                    species.Click += (_, _) =>
                    {
                        var from = _entries.FirstOrDefault(x => x.IsSpecies && x.Crop == crop.Label) ?? _entries.FirstOrDefault(x => x.IsSpecies);
                        New(FileContainer.NonVarietyID, "species parameters", from?.Choice, crop);
                    };
                    menu.Items.Add(variety);
                    menu.Items.Add(species);
                    menu.IsOpen = true;
                    e.Handled = true;
                }
            }));
            _varieties.SelectionChanged += (_, _) => { if (!_filling) Chosen(); };
            _varieties.ContextMenu = new ContextMenu();
            _varieties.ContextMenuOpening += (_, e) => e.Handled = !VarietyMenu();
            _varieties.PreviewKeyDown += (_, e) =>
            {
                if (_varieties.SelectedItem is not VarietyEntry entry) return;
                if (e.Key == Key.F2) { Rename(entry.Choice, entry.What); e.Handled = true; }
                else if (e.Key == Key.Delete) { Remove(entry.Choice, entry.What); e.Handled = true; }
            };
            var add = ButtonLook.Command(ButtonLook.Add, "New variety", () => NewVariety(null), "A variety from one that exists");
            _library.SetActions(add);
            SetDock(_library, Dock.Left);
            Children.Add(_library);

            // ------------------------------------------------------------ the chosen variety, on the right
            var main = new DockPanel { Margin = new Thickness(4, 12, 18, 12) };
            var head = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };

            _compare = ButtonLook.Command("", "Compare", ToggleCompare, "Tick varieties in the library: one column each, where they differ first");
            var titleRow = new DockPanel();
            DockPanel.SetDock(_compare, Dock.Right);
            titleRow.Children.Add(_compare);
            titleRow.Children.Add(_title);
            head.Children.Add(titleRow);
            head.Children.Add(_facts);
            head.Children.Add(WithHint(_description, _descriptionHint, new Thickness(0, 6, 0, 0)));

            // a variety is read with a set of its species' parameters: which one, when the species has several
            var speciesLabel = new TextBlock { Text = "With the species parameters", Foreground = CardLook.Faint, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(speciesLabel, Dock.Left);
            DockPanel.SetDock(_species, Dock.Left);
            _speciesRow.Children.Add(speciesLabel);
            _speciesRow.Children.Add(_species);
            _speciesRow.Children.Add(new Border());
            head.Children.Add(_speciesRow);

            // the filters: the search, by process or by component, modified only — then the processes or the components as chips
            var filters = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
            filters.Children.Add(_search);
            var sort = new Border { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            if (Application.Current?.TryFindResource("Segments") is Style segments) sort.Style = segments;
            if (Application.Current?.TryFindResource("Segment") is Style segment) { _byProcess.Style = segment; _byComponent.Style = segment; }
            sort.Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _byProcess, _byComponent } };
            filters.Children.Add(sort);
            _filter.ItemTemplate = (DataTemplate)XamlReader.Parse(
                "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>"
                + "<TextBlock><Run Text='{Binding Title, Mode=OneWay}'/><Run Text='   '/>"
                + "<Run Text='{Binding Detail, Mode=OneWay}' Foreground='#8A8A93' FontSize='11.5'/></TextBlock></DataTemplate>");
            _filter.SelectionChanged += (_, _) =>
            {
                if (_filling || _filter.SelectedItem is not ParameterSection section) return;
                _section = section;
                ShowSection();
            };
            filters.Children.Add(_filter);
            if (Application.Current?.TryFindResource("Switch") is Style switchLook) { _modifiedOnly.Style = switchLook; _differencesOnly.Style = switchLook; }
            filters.Children.Add(_modifiedOnly);
            filters.Children.Add(_differencesOnly);
            head.Children.Add(filters);
            SetDock(head, Dock.Top);
            main.Children.Add(head);

            // ------------------------------------------------------------ the parameters
            _grid.AutoGenerateColumns = false;
            _grid.CanUserAddRows = false;
            _grid.CanUserDeleteRows = false;
            _grid.HeadersVisibility = DataGridHeadersVisibility.Column;
            _grid.GridLinesVisibility = DataGridGridLinesVisibility.Horizontal;
            _grid.HorizontalGridLinesBrush = Rule;
            _grid.EnableRowVirtualization = true;
            _grid.RowStyle = ProblemRows();
            VirtualizingPanel.SetIsVirtualizingWhenGrouping(_grid, true);
            _grid.GroupStyle.Add(new GroupStyle
            {
                HeaderTemplate = (DataTemplate)XamlReader.Parse(
                    "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>"
                    + "<TextBlock Margin='8,14,0,6' FontSize='13.5' FontWeight='SemiBold' Foreground='#1F1F27'>"
                    + "<Run Text='{Binding Name, Mode=OneWay}'/><Run Text='   '/>"
                    + "<Run Text='{Binding ItemCount, Mode=OneWay}' FontWeight='Normal' Foreground='#8A8A93'/></TextBlock></DataTemplate>"),
            });

            _grid.Columns.Add(Text("Parameter", nameof(ParameterRow.Name), mono: true, bold: true));
            _grid.Columns.Add(new DataGridTextColumn
            {
                Header = "Value",
                Binding = new Binding(nameof(ParameterRow.Value)) { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus },
                FontFamily = new FontFamily("Consolas"),
                MinWidth = 90,
            });
            var mark = Text("", nameof(ParameterRow.Mark));
            ((DataGridTextColumn)mark).Foreground = new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB));
            var tip = new Style(typeof(TextBlock));
            tip.Setters.Add(new Setter(ToolTipProperty, new Binding(nameof(ParameterRow.Opened))));
            ((DataGridTextColumn)mark).ElementStyle = tip;
            _grid.Columns.Add(mark);
            _grid.Columns.Add(Text("Unit", nameof(ParameterRow.Unit), faint: true));
            _grid.Columns.Add(From());
            _grid.Columns.Add(Text("Default", nameof(ParameterRow.Default), mono: true, faint: true));
            _grid.Columns.Add(Text("Bounds", nameof(ParameterRow.Range), faint: true));
            var problem = Text("To check", nameof(ParameterRow.Problem));
            ((DataGridTextColumn)problem).Foreground = new SolidColorBrush(Color.FromRgb(0xB9, 0x1C, 0x1C));
            _grid.Columns.Add(problem);
            _grid.Columns.Add(new DataGridTextColumn
            {
                Header = "Description", Binding = new Binding(nameof(ParameterRow.Description)) { Mode = BindingMode.OneWay },
                IsReadOnly = true, Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 220,
                ElementStyle = Wrapped(),
            });
            _componentsColumn = Text("Read by", nameof(ParameterRow.Component), faint: true);
            _grid.Columns.Add(_componentsColumn);
            // what a modeler looks at: the name in the file, the link, what the package sees
            if (DesignSettings.Modeler)
            {
                _grid.Columns.Add(Text("Name in the file", nameof(ParameterRow.FileKey), mono: true, faint: true));
                _grid.Columns.Add(Text("Defined by", nameof(ParameterRow.DefinedBy), faint: true));
                _grid.Columns.Add(Text("Link", nameof(ParameterRow.Transform), faint: true));
                _grid.Columns.Add(Text("Seen by the package", nameof(ParameterRow.Seen), mono: true));
            }

            _compareGrid.AutoGenerateColumns = false;
            _compareGrid.IsReadOnly = true;
            _compareGrid.HeadersVisibility = DataGridHeadersVisibility.Column;
            _compareGrid.EnableRowVirtualization = true;
            _compareGrid.Visibility = Visibility.Collapsed;
            var differs = new Style(typeof(DataGridRow));
            var lit = new DataTrigger { Binding = new Binding(nameof(CompareRow.Differs)), Value = true };
            lit.Setters.Add(new Setter(Control.BackgroundProperty, CardLook.AmberFill));
            differs.Triggers.Add(lit);
            _compareGrid.RowStyle = differs;

            var body = new Grid();
            body.Children.Add(_grid);
            body.Children.Add(_compareGrid);
            body.Children.Add(_empty);
            main.Children.Add(body);
            Children.Add(main);

            // ------------------------------------------------------------ what follows what
            _species.SelectionChanged += (_, _) => { if (!_filling) SpeciesChosen(); };
            _search.Changed += Filter;
            _byProcess.Checked += (_, _) => { if (!_filling) { _processChosen = true; Sections(); } };
            _byComponent.Checked += (_, _) => { if (!_filling) { _processChosen = true; Sections(); } };
            _modifiedOnly.Checked += (_, _) => Filter();
            _modifiedOnly.Unchecked += (_, _) => Filter();
            _differencesOnly.Checked += (_, _) => FillCompare();
            _differencesOnly.Unchecked += (_, _) => FillCompare();
            _grid.SelectionMode = DataGridSelectionMode.Extended;
            _grid.ContextMenuOpening += (_, e) => e.Handled = !RowMenu();
            _grid.ContextMenu = new ContextMenu();
            _description.LostFocus += (_, _) => DescriptionEdited(_description, variety: !ShowsSpecies);
            _grid.BeginningEdit += (_, e) => e.Cancel = e.Row.Item is ParameterRow { IsReadOnly: true };
            IsVisibleChanged += (_, _) => { if (IsVisible && _stale) RebuildSoon(); };
        }

        /// <param name="renamed">An item renamed, added or removed: its file, and its names before and after (empty when added or removed).</param>
        public void Attach(ComponentBench bench, Action changed, Action<string, string, string> renamed = null)
        {
            _bench = bench;
            _changed = changed;
            _renamed = renamed;
            _book = new ParameterBook(bench.Surfaces, bench.SourceRoot) { Bench = bench };
            _book.Edited += Edited;
        }

        /// <summary>The project or its components changed: rebuilt now when shown, else when next shown.</summary>
        public void Invalidate()
        {
            // an option written from this page changes the step: its rows follow it without the page being rebuilt
            if (_book?.SettingOption == true) { _stale = true; return; }
            _stale = true;
            if (IsVisible) RebuildSoon();
        }

        /// <summary>Shows an item of a parameter file — what the explorer and the runs ask for.</summary>
        public void Choose(string fileId, string itemName)
        {
            RebuildSoon(() =>
            {
                _varieties.SelectedItem = _entries.FirstOrDefault(v => v.FileId == fileId && v.Name == itemName) ?? _varieties.SelectedItem;
            });
        }

        private bool _scheduled;
        private Action _afterRebuild;

        /// <summary>
        /// The page rebuilt just after it shows, not before: its tab answers the click at once and the table fills a
        /// moment later. Several asks before it runs make one rebuild; what was asked after it runs then.
        /// </summary>
        private void RebuildSoon(Action after = null)
        {
            if (after != null) _afterRebuild += after;
            if (_scheduled) return;
            _scheduled = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _scheduled = false;
                Rebuild();
                var then = _afterRebuild;
                _afterRebuild = null;
                then?.Invoke();
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        // ------------------------------------------------------------------ building

        private void Rebuild()
        {
            _stale = false;
            if (_book == null) return;

            // the values as the project opened, the first time its items are seen: “modified” is measured from them
            _book.Remember();

            var kept = _varieties.SelectedItem as VarietyEntry;
            var compared = _entries.Where(e => e.Compared).Select(e => (e.FileId, e.Name)).ToHashSet();
            _entries = new List<VarietyEntry>();
            // the species' parameters first — a set, rarely several —, then the varieties, species by species
            foreach (var id in ParameterBook.SpeciesFiles.Concat(ParameterBook.VarietyFiles))
                foreach (var item in ParameterBook.File(id)?.Items.Where(i => !string.IsNullOrWhiteSpace(i.Name))
                                     ?? Enumerable.Empty<CropParameterItem>())
                {
                    bool species = ParameterBook.SpeciesFiles.Contains(id);
                    var entry = new VarietyEntry
                    {
                        Crop = ParameterBook.CropOf(id, item.Name)?.Label ?? "", FileId = id, Name = item.Name, IsSpecies = species,
                        Used = RunReferences.UsedBy(id, item.Name).Count,
                        Comparing = _comparing, Compared = !species && compared.Contains((id, item.Name)),
                    };
                    if (!species) entry.ComparedChanged += FillCompare;
                    _entries.Add(entry);
                }
            var order = ComponentBench.Species.Crops.Select(c => c.Label).ToList();
            _entries = _entries.OrderBy(e => order.IndexOf(e.Crop)).ToList();

            _filling = true;
            _library.SetItems(_entries, nameof(VarietyEntry.Crop), o => o is VarietyEntry v ? v.Name + " " + v.Crop : "");
            var first = ProjectFile.This?.FileContainer?.RunFile?.Items.FirstOrDefault()?.Multi.MultiRuns.FirstOrDefault()?.VarietyItem;
            _varieties.SelectedItem = _entries.FirstOrDefault(e => kept != null && e.FileId == kept.FileId && e.Name == kept.Name)
                                      ?? _entries.FirstOrDefault(e => !e.IsSpecies && e.Name == first)
                                      ?? _entries.FirstOrDefault(e => !e.IsSpecies)
                                      ?? _entries.FirstOrDefault();
            _filling = false;

            Chosen();
        }

        /// <summary>A variety chosen: its species' parameters the ones its treatments read with it; the page on the two.</summary>
        private void Chosen()
        {
            if (_book == null) return;
            var entry = _varieties.SelectedItem as VarietyEntry;

            _filling = true;
            var choices = ParameterBook.Choices(ParameterBook.SpeciesFiles);
            var kept = _species.SelectedItem as ParameterItemChoice;
            _species.ItemsSource = choices;
            _speciesRow.Visibility = entry is { IsSpecies: false } && choices.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            var read = entry == null ? null : entry.IsSpecies ? entry.Name : SpeciesReadWith(entry);
            _species.SelectedItem = choices.FirstOrDefault(c => c.Name == read)
                                    ?? choices.FirstOrDefault(c => kept != null && c.FileId == kept.FileId && c.Name == kept.Name)
                                    ?? choices.FirstOrDefault();
            _filling = false;
            SpeciesChosen();
        }

        /// <summary>The species parameters the treatments using a variety read with it, the most of them; null when none uses it.</summary>
        private static string SpeciesReadWith(VarietyEntry entry)
        {
            var named = new List<string>();
            foreach (var run in ProjectFile.This?.FileContainer?.RunFile?.Items ?? Enumerable.Empty<RunItem>())
                named.AddRange(run.Multi.MultiRuns.Where(t => t.VarietyItem == entry.Name).Select(t => t.ParameterItem));
            return named.Where(n => !string.IsNullOrEmpty(n)).GroupBy(n => n).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
        }

        private void SpeciesChosen()
        {
            if (_book == null) return;
            var entry = _varieties.SelectedItem as VarietyEntry;
            _book.Variety = entry is { IsSpecies: false } ? entry.Choice : null;
            _book.Species = entry is { IsSpecies: true } ? entry.Choice : _species.SelectedItem as ParameterItemChoice;

            _title.Text = entry?.Name ?? (_book.Species?.Name ?? "No variety");
            _title.ToolTip = entry == null ? null : $"In {FileName(entry.FileId)}";
            _facts.Children.Clear();
            if (entry != null)
            {
                _facts.Children.Add(CardLook.Chip(entry.Crop, tip: "Its species, from the registry of the species"));
                if (entry.IsSpecies) _facts.Children.Add(CardLook.Chip("species parameters", fill: CardLook.AccentFill, ink: CardLook.Link));
                _facts.Children.Add(CardLook.Chip(entry.Used == 0 ? "used by no treatment" : entry.UsedTip.ToLowerInvariant()));
            }
            _species.ToolTip = SpeciesTip();

            var described = ShowsSpecies ? _book.SpeciesItem : _book.VarietyItem;
            _description.Text = described?.Comments ?? "";
            _description.IsEnabled = described != null;
            _speciesDescription.Text = _book.SpeciesItem?.Comments ?? "";
            _speciesDescription.IsEnabled = _book.SpeciesItem != null;
            Sections();
        }

        /// <summary>The page shows a set of a species' parameters rather than a variety.</summary>
        private bool ShowsSpecies => _varieties.SelectedItem is VarietyEntry { IsSpecies: true };

        /// <summary>The species parameters' description and file, on hover.</summary>
        private string SpeciesTip() =>
            _book?.Species == null ? null
            : string.Join("\n\n", new[] { _book.SpeciesItem?.Comments, $"In {FileName(_book.Species.FileId)}" }.Where(s => !string.IsNullOrWhiteSpace(s)));

        private static string FileName(string fileId)
        {
            var path = ParameterBook.File(fileId)?.AbsoluteFileName;
            return string.IsNullOrWhiteSpace(path) ? "a file the project does not name" : System.IO.Path.GetFileName(path);
        }

        private IReadOnlyList<ComponentDeclaration> Active() =>
            _bench?.Map?.Components.OrderBy(m => m.Index).SelectMany(m => m.Declaration.Called).ToList()
            ?? (IReadOnlyList<ComponentDeclaration>)Array.Empty<ComponentDeclaration>();

        // ------------------------------------------------------------------ the filters

        private void Sections()
        {
            var kept = _section?.Title;
            var sections = new List<ParameterSection> { new() { Title = "All", IsAll = true } };

            // a biologist sorts by process, the modeler by component — until one or the other chooses
            _filling = true;
            if (!_processChosen) { _byProcess.IsChecked = !DesignSettings.Modeler; _byComponent.IsChecked = DesignSettings.Modeler; }
            _filling = false;
            if (_byProcess.IsChecked == true)
                foreach (var process in _book.All(Active()).Select(r => r.Process).Distinct()
                                                           .OrderBy(p => p == "Unclassified" ? 1 : 0).ThenBy(p => p, StringComparer.CurrentCulture))
                    sections.Add(new ParameterSection { Title = process, Process = process, Note = "The parameters the components of this case read." });
            else
                foreach (var component in Active().Where(m => m.Parameters.Count > 0))
                    sections.Add(new ParameterSection { Title = component.Name, Component = component, Note = component.PackageComponent });

            // the options of the model: parameters whose value the project's .model.xml sets, the same for every component reading it
            if (_book.Options(Active()).Count > 0)
                sections.Add(new ParameterSection
                {
                    Title = "Project options", IsOptions = true, Note = "Set in the .model.xml; empty, the default decides.",
                });
            if (_byProcess.IsChecked != true)
                sections.Add(new ParameterSection { Title = "Unattached", IsSeparated = true, Note = "Declared by no active component." });

            foreach (var section in sections) section.Detail = Count(RowsOf(section));
            _sections = sections;
            _section = sections.FirstOrDefault(s => s.Title == kept) ?? sections[0];
            Chips();

            _empty.Text = _book.SpeciesItem == null && _book.VarietyItem == null
                ? "The project has neither species parameters nor varieties — or no project is open."
                : "";
            _empty.Visibility = _empty.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            ShowSection();
        }

        /// <summary>The filters in their list, the one chosen kept; each says its count.</summary>
        private void Chips()
        {
            _filling = true;
            _filter.ItemsSource = null;
            _filter.ItemsSource = _sections;
            _filter.SelectedItem = _section;
            _filling = false;
            _filter.ToolTip = _section?.Note is { Length: > 0 } note ? note : null;
        }

        private List<ParameterRow> RowsOf(ParameterSection section) =>
            section.IsOptions ? _book.Options(Active())
            : section.Process != null ? _book.All(Active()).Where(r => r.Process == section.Process).ToList()
            : section.Component != null ? _book.RowsOf(section.Component)
            : section.IsAll ? _book.All(Active())
            : _book.Unclaimed(Active());

        private static string Count(List<ParameterRow> rows)
        {
            var parts = new List<string> { rows.Count == 1 ? "1 parameter" : $"{rows.Count} parameters" };
            int varietal = rows.Count(r => r.Home == ParameterHome.Variety);
            int problems = rows.Count(r => r.HasProblem);
            if (varietal > 0) parts.Add($"{varietal} of the variety");
            if (problems > 0) parts.Add(problems == 1 ? "1 to check" : $"{problems} to check");
            return string.Join(" · ", parts);
        }

        private void ShowSection()
        {
            if (_section == null)
            {
                _grid.ItemsSource = null;
                return;
            }
            _componentsColumn.Visibility = _section.Component == null ? Visibility.Visible : Visibility.Collapsed;
            _rows = RowsOf(_section);
            if (ShowsSpecies) _rows = _rows.Where(r => r.Home != ParameterHome.Variety && r.Home != ParameterHome.Both).ToList();
            _grid.ItemsSource = _rows;
            var view = CollectionViewSource.GetDefaultView(_rows);
            view.GroupDescriptions.Clear();
            view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ParameterRow.Part)));
            view.SortDescriptions.Clear();
            view.SortDescriptions.Add(new SortDescription(nameof(ParameterRow.PartOrder), ListSortDirection.Ascending));
            view.SortDescriptions.Add(new SortDescription(nameof(ParameterRow.Name), ListSortDirection.Ascending));
            Filter();
        }

        private void Filter()
        {
            if (_comparing) { FillCompare(); return; }
            if (_grid.ItemsSource == null) return;
            bool modified = _modifiedOnly.IsChecked == true;
            CollectionViewSource.GetDefaultView(_grid.ItemsSource).Filter = o =>
                o is ParameterRow row
                && (!modified || row.Modified)
                && (_search.Matches(row.Name) || _search.Matches(row.Key) || _search.Matches(row.Description));
        }

        /// <summary>A value was written: every row of that key follows, and the counts with them.</summary>
        private void Edited(string key)
        {
            // null: several keys at once
            foreach (var row in _rows.Where(r => key == null || r.Key == key)) row.Refresh();
            if (_modifiedOnly.IsChecked == true) Filter();
            foreach (var section in _sections) section.Detail = Count(RowsOf(section));
            Chips();
            if (_comparing) FillCompare();
            _changed?.Invoke();
        }

        // ------------------------------------------------------------------ compare

        private void ToggleCompare()
        {
            _comparing = !_comparing;
            foreach (var entry in _entries) entry.Comparing = _comparing;
            // the variety shown is the first compared
            if (_comparing && _varieties.SelectedItem is VarietyEntry { IsSpecies: false } shown && !_entries.Any(e => e.Compared)) shown.Compared = true;
            _compare.Background = _comparing ? (Brush)FindResource("HoverFill") : Brushes.Transparent;
            _grid.Visibility = _comparing ? Visibility.Collapsed : Visibility.Visible;
            _compareGrid.Visibility = _comparing ? Visibility.Visible : Visibility.Collapsed;
            _filter.Visibility = _comparing ? Visibility.Collapsed : Visibility.Visible;
            _modifiedOnly.Visibility = _comparing ? Visibility.Collapsed : Visibility.Visible;
            _differencesOnly.Visibility = _comparing ? Visibility.Visible : Visibility.Collapsed;
            if (_comparing) FillCompare();
            else Filter();
        }

        /// <summary>The varieties ticked, one column each: their parameters, the ones where they differ first and lit.</summary>
        private void FillCompare()
        {
            if (!_comparing) return;
            var compared = _entries.Where(e => e.Compared).ToList();
            var items = compared.Select(e => ParameterBook.File(e.FileId)?.Items.FirstOrDefault(i => i.Name == e.Name)).ToList();

            _compareGrid.Columns.Clear();
            _compareGrid.Columns.Add(new DataGridTextColumn
            {
                Header = "Parameter", Binding = new Binding(nameof(CompareRow.Key)), FontFamily = new FontFamily("Consolas"), FontWeight = FontWeights.SemiBold,
            });
            for (int i = 0; i < compared.Count; i++)
                _compareGrid.Columns.Add(new DataGridTextColumn
                {
                    Header = compared[i].Name, Binding = new Binding($"{nameof(CompareRow.Values)}[{i}]"),
                    FontFamily = new FontFamily("Consolas"), MinWidth = 90,
                });

            var keys = items.Where(i => i != null).SelectMany(i => i.ParamValue.Keys).Distinct(StringComparer.Ordinal);
            bool differencesOnly = _differencesOnly.IsChecked == true;
            var rows = new List<CompareRow>();
            foreach (var key in keys)
            {
                if (!_search.Matches(key)) continue;
                var values = items.Select(i => i != null && i.ParamValue.TryGetValue(key, out var v) ? ParameterBook.Format(v) : "—").ToArray();
                bool differs = values.Distinct().Count() > 1;
                if (differencesOnly && !differs && compared.Count > 1) continue;
                rows.Add(new CompareRow { Key = key, Values = values, Differs = differs });
            }
            _compareGrid.ItemsSource = rows.OrderByDescending(r => r.Differs).ThenBy(r => r.Key, StringComparer.Ordinal).ToList();

            _empty.Text = compared.Count == 0 ? "Tick the varieties to compare in the library." : "";
            _empty.Visibility = _empty.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        // ------------------------------------------------------------------ back to the opening, or the default

        /// <summary>The right click on rows: their values back as they were at the opening, or to the registry's default.</summary>
        private bool RowMenu()
        {
            var rows = _grid.SelectedItems.OfType<ParameterRow>().Where(r => r.IsFile).ToList();
            var menu = _grid.ContextMenu;
            menu.Items.Clear();
            if (rows.Count == 0) return false;

            var modified = rows.Where(r => r.Modified).ToList();
            var back = new MenuItem
            {
                Header = rows.Count == 1 ? "Back to the value on opening" : $"Back to opening ({modified.Count} modified)",
                IsEnabled = modified.Count > 0,
                ToolTip = rows.Count == 1 ? rows[0].Opened : null,
            };
            back.Click += (_, _) =>
            {
                foreach (var row in modified) _book.Revert(row.Key);
                Edited(null);
            };
            menu.Items.Add(back);

            var withDefault = rows.Where(r => r.Default.Length > 0 && r.Default != r.Value).ToList();
            var reset = new MenuItem
            {
                Header = rows.Count == 1 ? $"Set the default value ({(rows[0].Default.Length > 0 ? rows[0].Default : "none")})"
                                         : $"Set the default value ({withDefault.Count})",
                IsEnabled = withDefault.Count > 0,
            };
            reset.Click += (_, _) =>
            {
                foreach (var row in withDefault) _book.Write(row.Key, row.Default);
                Edited(null);
            };
            menu.Items.Add(reset);
            return true;
        }

        // ------------------------------------------------------------------ the items: new, copied, renamed, removed

        /// <summary>The right click on a variety: rename, duplicate, delete.</summary>
        private bool VarietyMenu()
        {
            var menu = _varieties.ContextMenu;
            menu.Items.Clear();
            if (_varieties.SelectedItem is not VarietyEntry entry) return false;
            void Add(string header, string gesture, Action act)
            {
                var item = new MenuItem { Header = header, InputGestureText = gesture };
                item.Click += (_, _) => act();
                menu.Items.Add(item);
            }
            Add("Rename…", "F2", () => Rename(entry.Choice, entry.What));
            Add("Duplicate…", "", () => New(entry.FileId, entry.What, entry.Choice));
            menu.Items.Add(new Separator());
            Add("Delete…", "Del", () => Remove(entry.Choice, entry.What));
            return true;
        }

        /// <summary>« + » on a species: a variety from the one chosen when it is of that species, else from its first.</summary>
        private void NewVariety(string cropLabel)
        {
            var chosen = _varieties.SelectedItem as VarietyEntry;
            var label = cropLabel ?? chosen?.Crop ?? ComponentBench.Species.First?.Label;
            var crop = ComponentBench.Species.Crops.FirstOrDefault(c => c.Label == label);
            var from = chosen is { IsSpecies: false } && chosen.Crop == label ? chosen
                : _entries.FirstOrDefault(e => !e.IsSpecies && e.Crop == label);
            New(FileContainer.VarietyID, "variety", from?.Choice, crop);
        }

        private static CropParameterItem ItemOf(ParameterItemChoice choice) =>
            choice == null ? null : ParameterBook.File(choice.FileId)?.Items.FirstOrDefault(i => i.Name == choice.Name);

        /// <summary>Why a name cannot be an item's of that file; null when it can.</summary>
        private static string Refused(string fileId, string name, string keeping = null) =>
            name.Length == 0 ? "A name is expected."
            : name != keeping && ParameterBook.File(fileId)?.Items.Any(i => i.Name == name) == true ? "This name is already taken."
            : null;

        /// <summary>
        /// A new item: a copy of <paramref name="source"/>, or — from nothing — the parameters of the file's first item and
        /// those the project's model says live in this file for its species and its step reads, at the
        /// registry's default where it has one.
        /// </summary>
        private void New(string fileId, string what, ParameterItemChoice source, SpeciesRegistry.Crop crop = null)
        {
            var file = ParameterBook.File(fileId);
            if (file == null) return;
            var model = source != null ? ItemOf(source) : file.Items.FirstOrDefault();

            var wanted = source != null ? source.Name + " (copy)" : $"new {what}";
            for (int n = 2; file.Items.Any(i => i.Name == wanted); n++) wanted = (source != null ? source.Name + " (copy" : $"new {what} (") + $"{n})";
            var name = NameWindow.Ask(Window.GetWindow(this), source != null ? $"New {what} from “{source.Name}”" : $"New {what}",
                                      "Name", wanted, n => Refused(fileId, n));
            if (name == null) return;

            CropParameterItem item;
            if (source != null && model != null)
            {
                item = (CropParameterItem)CloneHelper.Clone((object)model);
                item.Name = name;
            }
            else
            {
                item = new CropParameterItem(name);
                var species = (crop ?? ComponentBench.Species.First).Name;
                bool variety = ParameterBook.VarietyFiles.Contains(fileId);
                foreach (var (key, value) in model?.ParamValue ?? new SerializableDictionary<string, double>())
                    item.ParamValue[key] = _book.Model.Of(key, species)?.Default ?? value;
                foreach (var entry in _book.Model.OfSpecies(species))
                    if (entry.InVariety == variety && entry.Default is double d && !item.ParamValue.ContainsKey(entry.Key))
                        item.ParamValue[entry.Key] = d;
            }

            file.Items.Add(item);
            file.IsModified = true;
            _book.Remember(item);
            ItemsChanged(fileId, name);
        }

        private void Rename(ParameterItemChoice chosen, string what)
        {
            var item = ItemOf(chosen);
            if (item == null) return;
            var users = RunReferences.UsedBy(chosen.FileId, chosen.Name);
            var name = NameWindow.Ask(Window.GetWindow(this), $"Rename “{chosen.Name}”",
                                      users.Count == 0 ? "New name" : $"New name — {users.Count} run(s) or treatment(s) will follow",
                                      chosen.Name, n => Refused(chosen.FileId, n, chosen.Name));
            if (name == null || name == chosen.Name) return;

            item.Name = name;
            ParameterBook.File(chosen.FileId).IsModified = true;
            // the runs that named it follow, as for any item renamed in its editor
            _renamed?.Invoke(chosen.FileId, chosen.Name, name);
            ItemsChanged(chosen.FileId, name);
        }

        private void Remove(ParameterItemChoice chosen, string what)
        {
            var file = ParameterBook.File(chosen.FileId);
            var item = ItemOf(chosen);
            if (file == null || item == null) return;

            var users = RunReferences.UsedBy(chosen.FileId, chosen.Name);
            var text = $"Delete the {what} “{chosen.Name}”?"
                       + (users.Count == 0 ? "\n\nNo run uses it."
                          : $"\n\nThese runs use it and will no longer find it:\n    {string.Join("\n    ", users.Take(12))}"
                            + (users.Count > 12 ? $"\n    … and {users.Count - 12} other(s)" : ""));
            if (MessageBox.Show(Window.GetWindow(this), text, "Delete", MessageBoxButton.YesNo,
                                users.Count == 0 ? MessageBoxImage.Question : MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

            file.Items.Remove(item);
            file.IsModified = true;
            ItemsChanged(chosen.FileId, null);
        }

        /// <summary>The library again, with <paramref name="choose"/> chosen; the window told, for the explorer and “Save”.</summary>
        private void ItemsChanged(string fileId, string choose)
        {
            Rebuild();
            if (choose != null)
                _varieties.SelectedItem = _entries.FirstOrDefault(e => e.FileId == fileId && e.Name == choose) ?? _varieties.SelectedItem;
            _renamed?.Invoke(fileId, "", "");
            _changed?.Invoke();
        }

        private void DescriptionEdited(TextBox box, bool variety)
        {
            var item = variety ? _book?.VarietyItem : _book?.SpeciesItem;
            var choice = variety ? _book?.Variety : _book?.Species;
            if (item == null || (item.Comments ?? "") == box.Text) return;
            item.Comments = box.Text;
            ParameterBook.File(choice.FileId).IsModified = true;
            _changed?.Invoke();
        }

        // ------------------------------------------------------------------ small pieces

        /// <summary>A text written in place, as a page's paragraph: no frame until it is being written in.</summary>
        private static TextBox Prose(double size, Brush ink) => new()
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontSize = size, Foreground = ink,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0, 2, 0, 2), MaxHeight = 120,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        private static TextBlock Hint(string text, double size) => new()
        {
            Text = text, FontSize = size, Foreground = CardLook.Faint, IsHitTestVisible = false, Margin = new Thickness(2, 2, 0, 0),
        };

        /// <summary>A text written in place, its invitation shown while it is empty.</summary>
        private static Grid WithHint(TextBox box, TextBlock hint, Thickness margin)
        {
            void Show() => hint.Visibility = box.Text.Length == 0 && !box.IsKeyboardFocused ? Visibility.Visible : Visibility.Collapsed;
            box.TextChanged += (_, _) => Show();
            box.GotKeyboardFocus += (_, _) => Show();
            box.LostKeyboardFocus += (_, _) => Show();
            return new Grid { Margin = margin, Children = { box, hint } };
        }

        /// <summary>Where a value lives: a chip — variety, species, both, the project…</summary>
        private static DataGridColumn From()
        {
            var chip = new FrameworkElementFactory(typeof(Border)) { Name = "Chip" };
            chip.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            chip.SetValue(Border.PaddingProperty, new Thickness(6, 0, 6, 1));
            chip.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0xF1, 0xF1, 0xF4)));
            chip.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Left);
            var words = new FrameworkElementFactory(typeof(TextBlock)) { Name = "Words" };
            words.SetBinding(TextBlock.TextProperty, new Binding(nameof(ParameterRow.Where)) { Mode = BindingMode.OneWay });
            words.SetValue(TextBlock.FontSizeProperty, 11.5);
            words.SetValue(TextBlock.ForegroundProperty, CardLook.Soft);
            chip.AppendChild(words);
            var template = new DataTemplate { VisualTree = chip };
            foreach (var mine in new[] { "variety", "both" })
            {
                var lit = new DataTrigger { Binding = new Binding(nameof(ParameterRow.Where)), Value = mine };
                lit.Setters.Add(new Setter(Border.BackgroundProperty, CardLook.AccentFill, "Chip"));
                lit.Setters.Add(new Setter(TextBlock.ForegroundProperty, CardLook.Link, "Words"));
                template.Triggers.Add(lit);
            }
            return new DataGridTemplateColumn { Header = "From", CellTemplate = template, IsReadOnly = true };
        }

        /// <summary>A long text in its cell: wrapped, not cut.</summary>
        private static Style Wrapped()
        {
            var style = new Style(typeof(TextBlock));
            style.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
            style.Setters.Add(new Setter(TextBlock.ForegroundProperty, CardLook.Soft));
            return style;
        }

        private static DataGridColumn Text(string header, string path, bool mono = false, bool bold = false, bool faint = false)
        {
            var column = new DataGridTextColumn
            {
                Header = header,
                Binding = new Binding(path) { Mode = BindingMode.OneWay },
                IsReadOnly = true,
            };
            if (mono) column.FontFamily = new FontFamily("Consolas");
            if (bold) column.FontWeight = FontWeights.SemiBold;
            if (faint) column.Foreground = Faint;
            return column;
        }

        /// <summary>A row with something to look at is tinted, and says what on hover.</summary>
        private static Style ProblemRows()
        {
            var style = new Style(typeof(DataGridRow));
            var trigger = new DataTrigger { Binding = new Binding(nameof(ParameterRow.HasProblem)), Value = true };
            trigger.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0xFE, 0xF2, 0xF2))));
            trigger.Setters.Add(new Setter(ToolTipProperty, new Binding(nameof(ParameterRow.Problem))));
            style.Triggers.Add(trigger);
            return style;
        }
    }
}
