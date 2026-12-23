using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using System.Xml.Serialization;

using Mosaic.Project;

namespace Mosaic.Ui
{
    /// <summary>What an item screen needs from the window.</summary>
    public sealed record ItemHost(
        Action Changed,
        Action<string, string, string> Renamed,
        Func<string, string, IReadOnlyList<string>> UsedBy,
        Action<string> OpenTable)
    {
        /// <summary>The form read again from its item — what a custom section asks for after changing it.</summary>
        public Action Refresh { get; init; }
    }

    /// <summary>
    /// A project file of items — managements, sites, soils… — on the left, the form of the chosen one
    /// on the right, drawn from a <see cref="FormSpec"/>.
    ///
    /// <para><b>The model objects are edited in place</b>, as the former application edits them: they mark their file
    /// modified, a run launched now reads them as they are, and “Save” writes the file.</para>
    ///
    /// <para><b>A rename follows into the runs</b> that name the item; a deletion says which runs still
    /// do.</para>
    /// </summary>
    public sealed class ItemDocument : DockPanel
    {
        private static readonly Brush Faint = new SolidColorBrush(Color.FromRgb(0x6B, 0x6B, 0x76));
        private static readonly Brush Rule = new SolidColorBrush(Color.FromRgb(0xE3, 0xE3, 0xE8));
        private static readonly Brush Card = new SolidColorBrush(Color.FromRgb(0xFA, 0xFA, 0xFC));
        /// <summary>Numbers typed with a point or a comma, shown as the files write them — for the other screens too.</summary>
        internal static readonly IValueConverter Numbers = new NumberConverter();

        private readonly FormSpec _spec;
        private readonly ItemHost _host;
        private readonly SideList _side = new(250);
        private ListBox _items => _side.List;
        private readonly ScrollViewer _form = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        private readonly TextBlock _fileText = new() { Foreground = Faint, FontFamily = new FontFamily("Consolas"), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly DockPanel _actions = new() { Margin = new Thickness(0, 8, 0, 0), LastChildFill = false };
        private readonly List<(FrameworkElement Element, Func<object, bool> When)> _conditional = new();
        private readonly List<(DataGridColumn Column, ColumnSpec Spec)> _columns = new();
        private readonly List<DataGrid> _grids = new();
        private readonly List<(ContentControl Holder, CustomSpec Spec)> _customs = new();

        private IProjectDataFile _file;
        private object _item;
        private string _name;
        private bool _reacting;

        /// <summary>
        /// The form alone — no list of items, no file line, no name —, narrow: a card that edits a few fields of an item
        /// chosen elsewhere (<see cref="ShowItem"/>), as the simulation's card edits the treatment's start, sowing and end.
        /// </summary>
        private readonly bool _formOnly;

        /// <summary>In the form-only mode, narrow: the label and the field side by side in a side panel's width.</summary>
        private readonly bool _compact;

        public ItemDocument(FormSpec spec, ItemHost host, bool formOnly = false, bool compact = true)
        {
            _spec = spec;
            _host = host;
            _formOnly = formOnly;
            _compact = formOnly && compact;
            _items.DisplayMemberPath = "Name";
            if (formOnly)
            {
                _file = File(spec.FileId);
                _form.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
                // a form inside a page: the wheel scrolls the page, which its own viewer would otherwise swallow
                _form.PreviewMouseWheel += (_, e) =>
                {
                    if (e.Handled) return;
                    e.Handled = true;
                    RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
                    {
                        RoutedEvent = MouseWheelEvent, Source = this,
                    });
                };
                Children.Add(_form);
                return;
            }
            Background = FormLook.Page;

            var head = new StackPanel { Margin = new Thickness(18, 12, 18, 10) };
            head.Children.Add(new TextBlock { Text = spec.Title, FontSize = 18, FontWeight = FontWeights.SemiBold });
            head.Children.Add(_fileText);
            if (spec.Intro.Length > 0)
                head.Children.Add(new TextBlock { Text = spec.Intro, Foreground = Faint, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
            SetDock(head, Dock.Top);
            Children.Add(head);

            var side = _side;
            var actions = _actions;
            // New, in words; what acts on the chosen item, as icons on the right and on its right click
            var add = ButtonLook.Command(ButtonLook.Add, "New", AddItem);
            DockPanel.SetDock(add, Dock.Left);
            actions.Children.Add(add);
            var onChosen = new[]
            {
                ButtonLook.Icon(ButtonLook.Delete, "Delete the chosen item", RemoveItem),
                ButtonLook.Icon(ButtonLook.Copy, "Duplicate the chosen item", DuplicateItem),
            };
            foreach (var icon in onChosen)
            {
                DockPanel.SetDock(icon, Dock.Right);
                actions.Children.Add(icon);
            }
            // what acts on the chosen item, only with an item chosen
            void Applies() { foreach (var icon in onChosen) icon.IsEnabled = _items.SelectedItem != null; }
            _items.SelectionChanged += (_, _) => Applies();
            Applies();
            _items.ContextMenu = new ContextMenu
            {
                Items = { ButtonLook.Item("Duplicate", DuplicateItem), ButtonLook.Item("Delete", RemoveItem) },
            };
            side.SetActions(actions);
            SetDock(side, Dock.Left);
            Children.Add(side);

            Children.Add(_form);


            _items.SelectionChanged += (_, _) =>
            {
                // a rename sorts the list again, which can drop the selection: the form stays on its item
                if (_items.SelectedItem == null && _item != null && Items(_file)?.Contains(_item) == true)
                {
                    _items.SelectedItem = _item;
                    return;
                }

                if (!ReferenceEquals(_items.SelectedItem, _item)) Show(_items.SelectedItem);
            };
            Reload();
        }

        public string FileId => _spec.FileId;

        /// <summary>In the form-only mode: the item whose fields are shown — null for none.</summary>
        public void ShowItem(object item)
        {
            _file = File(_spec.FileId);
            Show(item);
        }

        /// <summary>The item of a project file called so; null when the project has no such file or item.</summary>
        internal static object Find(string fileId, string name) =>
            string.IsNullOrEmpty(name) ? null : Items(File(fileId))?.Cast<object>().FirstOrDefault(i => NameOf(i) == name);

        /// <summary>The host a custom section gets: the window's, and the form to read again after it changes the item.</summary>
        private ItemHost CustomHost => _host with { Refresh = () => Dispatcher.BeginInvoke(new Action(Refresh)) };

        /// <summary>The project was read again: its file and items are new objects.</summary>
        public void Reload()
        {
            var chosen = _name;
            _file = File(_spec.FileId);
            _fileText.Text = ProjectFile.This?.Path ?? "";
            _side.SetItems(Items(_file), _spec.GroupBy, NameOf);
            Select(chosen);
        }

        public void Select(string name)
        {
            var items = Items(_file)?.Cast<object>().ToList() ?? new List<object>();
            _items.SelectedItem = items.FirstOrDefault(i => NameOf(i) == name) ?? items.FirstOrDefault();
            if (_items.SelectedItem == null) Show(null);
        }

        // ------------------------------------------------------------------ the items

        private static IProjectDataFile File(string id)
        {
            try { return ProjectFile.This?.FileContainer?[id]; }
            catch (Exception) { return null; }
        }

        private static IList Items(IProjectDataFile file) =>
            file?.GetType().GetProperty("Items")?.GetValue(file) as IList;

        private static Type ItemType(IProjectDataFile file)
        {
            for (var type = file?.GetType(); type != null; type = type.BaseType)
                if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ProjectDataFile<>))
                    return type.GetGenericArguments()[0];
            return null;
        }

        private static string NameOf(object item) => (item as IProjectDataFileItem)?.Name;

        private string Unique(string wanted)
        {
            var names = Items(_file)?.Cast<object>().Select(NameOf).ToHashSet() ?? new HashSet<string>();
            if (!names.Contains(wanted)) return wanted;
            for (int n = 2; ; n++)
                if (!names.Contains($"{wanted} ({n})")) return $"{wanted} ({n})";
        }

        /// <summary>A new item, as “New” makes it — for a host that offers it from elsewhere.</summary>
        public void New()
        {
            if (_file != null) AddItem();
        }

        private void AddItem()
        {
            var type = ItemType(_file);
            if (type == null || Items(_file) is not IList items) return;

            var item = (IProjectDataFileItem)Activator.CreateInstance(type);
            item.Name = Unique(_spec.NewName);
            // a new one goes where the chosen one is: its experiment, for a management
            if (_spec.GroupBy != null && _item != null && type.GetProperty(_spec.GroupBy) is { CanWrite: true } group)
                group.SetValue(item, group.GetValue(_item));
            items.Add(item);
            _file.IsModified = true;
            _items.SelectedItem = item;
            _host.Changed();
        }

        private void DuplicateItem()
        {
            if (_item is not IProjectDataFileItem source || Items(_file) is not IList items) return;

            var copy = (IProjectDataFileItem)CloneHelper.Clone((object)source);
            copy.Name = Unique(source.Name + " (copy)");
            items.Add(copy);
            _file.IsModified = true;
            _items.SelectedItem = copy;
            _host.Changed();
        }

        private void RemoveItem()
        {
            if (_item is not IProjectDataFileItem item || Items(_file) is not IList items) return;

            var users = _host.UsedBy(_spec.FileId, item.Name);
            var message = $"Delete “{item.Name}”?"
                          + (users.Count == 0 ? "" : $"\n\nThese runs still name it and will no longer find anything:\n    {string.Join("\n    ", users)}");
            if (MessageBox.Show(Window.GetWindow(this), message, _spec.Title, MessageBoxButton.YesNo,
                                users.Count == 0 ? MessageBoxImage.Question : MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;

            items.Remove(item);
            _file.IsModified = true;
            _items.SelectedItem = items.Cast<object>().FirstOrDefault();
            _host.Changed();
        }

        // ------------------------------------------------------------------ the form

        private void Show(object item)
        {
            if (_item is INotifyPropertyChanged before) before.PropertyChanged -= ItemChanged;
            _item = item;
            _name = NameOf(item);
            _conditional.Clear();
            _columns.Clear();
            _grids.Clear();
            _customs.Clear();

            if (item == null)
            {
                _form.Content = new TextBlock
                {
                    Text = _file == null ? "No file."
                         : "No items: “New” creates one.",
                    Foreground = Faint, Margin = new Thickness(6),
                };
                return;
            }

            var page = _formOnly
                ? new StackPanel()
                : new StackPanel { Margin = new Thickness(0, 0, 18, 24), MaxWidth = 1000, HorizontalAlignment = HorizontalAlignment.Left };

            if (!_formOnly)
            {
                var name = new TextBox { FontSize = 16, FontWeight = FontWeights.SemiBold, MinWidth = 360, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(4, 2, 4, 2) };
                name.SetBinding(TextBox.TextProperty, new Binding("Name") { Source = item, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus });
                page.Children.Add(name);

                if (item.GetType().GetProperty("Comments") != null)
                {
                    var comments = new TextBox
                    {
                        AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 44, MaxHeight = 140,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 6, 0, 0),
                        Foreground = Faint, ToolTip = "Comments",
                    };
                    comments.SetBinding(TextBox.TextProperty, new Binding("Comments") { Source = item, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus });
                    page.Children.Add(comments);
                }
            }

            int indexAt = page.Children.Count;
            var cards = new List<(string, FrameworkElement)>();
            foreach (var section in _spec.Sections)
            {
                var body = section switch
                {
                    GroupSpec group => Group(item, group.Fields),
                    TableSpec table => Table(item, table),
                    CustomSpec custom => Custom(item, custom),
                    _ => null,
                };
                if (body == null) continue;
                var card = Section(section.Title, section.Note, body);
                if (section.When != null) _conditional.Add((card, section.When));
                page.Children.Add(card);
                cards.Add((section.Title, card));
            }
            // a long form: its cards at the top, to jump to one
            if (!_formOnly && cards.Count >= 4) page.Children.Insert(indexAt, FormLook.Index(cards));

            var others = _formOnly ? new List<FieldSpec>() : Others(item);
            if (others.Count > 0)
            {
                var expander = new Expander
                {
                    Header = $"Other fields ({others.Count})",
                    Margin = new Thickness(0, 16, 0, 0),
                    Content = Group(item, others.ToArray()),
                };
                page.Children.Add(expander);
            }

            _form.Content = page;
            _form.ScrollToTop();
            if (item is INotifyPropertyChanged now) now.PropertyChanged += ItemChanged;
            Conditions();
        }

        /// <summary>The item drawn again where the form was scrolled to.</summary>
        private void Redraw(object item)
        {
            if (!ReferenceEquals(item, _item)) return;
            var offset = _form.VerticalOffset;
            Show(item);
            _form.UpdateLayout();
            _form.ScrollToVerticalOffset(offset);
        }

        /// <summary>
        /// What the item now holds, shown without drawing the form again — the focus stays where it is: the
        /// fields and the tables read their values again, the custom sections are rebuilt.
        /// </summary>
        private void Refresh()
        {
            foreach (var grid in _grids)
            {
                grid.CommitEdit(DataGridEditingUnit.Row, true);
                try { grid.Items.Refresh(); }
                catch (InvalidOperationException) { }   // a cell its validation keeps in edit: it shows its own value
            }
            foreach (var (holder, custom) in _customs) holder.Content = custom.Build(_item, CustomHost);
            UpdateTargets(_form.Content as DependencyObject);
            Conditions();
        }

        private static readonly DependencyProperty[] Bound =
            { TextBox.TextProperty, ComboBox.TextProperty, ComboBox.SelectedItemProperty, CheckBox.IsCheckedProperty, DatePicker.SelectedDateProperty };

        private static void UpdateTargets(DependencyObject element)
        {
            if (element == null) return;
            foreach (var property in Bound) BindingOperations.GetBindingExpression(element, property)?.UpdateTarget();
            foreach (var child in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>()) UpdateTargets(child);
        }

        private FrameworkElement Custom(object item, CustomSpec custom)
        {
            if (custom.Build(item, CustomHost) is not { } built) return null;
            var holder = new ContentControl { Content = built };
            _customs.Add((holder, custom));
            return holder;
        }

        private void ItemChanged(object sender, PropertyChangedEventArgs e)
        {
            if (!Dispatcher.CheckAccess()) return;

            if (e.PropertyName == "Name" && NameOf(_item) is { } renamed && renamed != _name)
            {
                var old = _name;
                _name = renamed;
                if (!string.IsNullOrEmpty(old)) _host.Renamed(_spec.FileId, old, renamed);
            }

            // the field's own reaction, once — not for the changes it makes itself
            if (!_reacting && _spec.Sections.OfType<GroupSpec>().SelectMany(g => g.Fields)
                    .FirstOrDefault(f => f.Property == e.PropertyName && f.AfterChange != null) is { } field)
            {
                bool redraw;
                _reacting = true;
                try { redraw = field.AfterChange(_item); }
                finally { _reacting = false; }

                var item = _item;
                if (redraw) Dispatcher.BeginInvoke(new Action(() => Redraw(item)));
                else Dispatcher.BeginInvoke(new Action(() => { if (ReferenceEquals(item, _item)) Refresh(); }));
            }

            Conditions();
            _host.Changed();
        }

        private void Conditions()
        {
            foreach (var (element, when) in _conditional)
            {
                bool shown;
                try { shown = when(_item); }
                catch (Exception) { shown = true; }
                element.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
            }

            // the tables' columns follow the item too: shown or not, typed or computed, their unit
            foreach (var (column, spec) in _columns)
            {
                bool Ask(Func<object, bool> rule, bool otherwise)
                {
                    if (rule == null) return otherwise;
                    try { return rule(_item); }
                    catch (Exception) { return otherwise; }
                }

                column.Visibility = Ask(spec.When, true) ? Visibility.Visible : Visibility.Collapsed;
                bool computed = Ask(spec.ComputedWhen, false);
                column.IsReadOnly = spec.ReadOnly || computed;
                string unit = spec.Unit;
                if (spec.UnitOf != null)
                {
                    try { unit = spec.UnitOf(_item) ?? spec.Unit; }
                    catch (Exception) { }
                }
                column.Header = new TextBlock
                {
                    Text = (unit.Length > 0 ? $"{spec.Label} ({unit})" : spec.Label) + (computed ? " ·calc." : ""),
                    ToolTip = computed ? "Computed from the soil's other values and its strategy: what would be typed here would be recomputed." : null,
                };
                if (spec.ReadOnlyWhen == null)
                {
                    var style = new Style(typeof(DataGridCell));
                    if (computed) style.Setters.Add(new Setter(Control.ForegroundProperty, Faint));
                    column.CellStyle = style;
                }
            }
        }

        /// <summary>The writable simple properties of the item that no section names.</summary>
        private List<FieldSpec> Others(object item)
        {
            var named = _spec.Named.Concat(_spec.Hidden).Concat(new[] { "Name", "Comments" }).ToHashSet(StringComparer.Ordinal);
            return item.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanRead && p.SetMethod?.IsPublic == true && p.GetIndexParameters().Length == 0)
                .Where(p => p.GetCustomAttribute<XmlIgnoreAttribute>() == null)
                .Where(p => Simple(p.PropertyType) && !named.Contains(p.Name))
                .Select(p => new FieldSpec(p.Name, p.Name))
                .ToList();
        }

        private static bool Simple(Type type)
        {
            var t = Nullable.GetUnderlyingType(type) ?? type;
            return t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal) || t == typeof(DateTime);
        }

        private FrameworkElement Section(string title, string note, FrameworkElement body)
        {
            if (_formOnly)
            {
                // narrow: the section's name above its fields, no frame
                var light = new StackPanel { Margin = new Thickness(0, _compact ? 10 : 14, 0, 0) };
                light.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = _compact ? 12.5 : 13.5, Foreground = _compact ? Faint : Brushes.Black });
                body.Margin = new Thickness(0, 3, 0, 0);
                light.Children.Add(body);
                return light;
            }
            return FormLook.Card(title, note, body);
        }

        // ------------------------------------------------------------------ fields

        private FrameworkElement Group(object item, FieldSpec[] fields)
        {
            var grid = new Grid();
            if (_compact)
            {
                // narrow: the label and the field share the width, the unit after
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 90 });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            }
            else
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            }

            int row = 0;
            foreach (var field in fields)
            {
                var property = item.GetType().GetProperty(field.Property);
                if (property == null) continue;

                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var label = FormLook.Label(field.Label, field.Property);
                var editor = Editor(item, property, field);
                editor.Margin = new Thickness(0, 4, 0, 4);
                var after = new TextBlock
                {
                    Text = _compact ? field.Unit : string.Join("   ", new[] { field.Unit, field.Hint }.Where(s => !string.IsNullOrEmpty(s))),
                    ToolTip = _compact && !string.IsNullOrEmpty(field.Hint) ? field.Hint : null,
                    Foreground = Faint, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 0, 0, 0),
                };

                Grid.SetRow(label, row);
                Grid.SetRow(editor, row);
                Grid.SetColumn(editor, 1);
                Grid.SetRow(after, row);
                Grid.SetColumn(after, 2);
                grid.Children.Add(label);
                grid.Children.Add(editor);
                grid.Children.Add(after);

                if (field.When != null)
                {
                    _conditional.Add((label, field.When));
                    _conditional.Add((editor, field.When));
                    _conditional.Add((after, field.When));
                }

                row++;
            }

            return grid;
        }

        private FrameworkElement Editor(object item, PropertyInfo property, FieldSpec field)
        {
            var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            bool readOnly = field.ReadOnly || property.SetMethod?.IsPublic != true;
            var binding = new Binding(property.Name)
            {
                Source = item,
                Mode = readOnly ? BindingMode.OneWay : BindingMode.TwoWay,
                UpdateSourceTrigger = UpdateSourceTrigger.LostFocus,
            };

            if (type == typeof(bool))
            {
                var box = new CheckBox { VerticalAlignment = VerticalAlignment.Center, IsEnabled = !readOnly };
                // a yes or no of a form: a switch
                if (Application.Current?.TryFindResource("Switch") is Style switchLook) box.Style = switchLook;
                binding.UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged;
                box.SetBinding(CheckBox.IsCheckedProperty, binding);
                return box;
            }

            if (type == typeof(DateTime))
            {
                var picker = new DatePicker { IsEnabled = !readOnly, SelectedDateFormat = DatePickerFormat.Short };
                binding.UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged;
                picker.SetBinding(DatePicker.SelectedDateProperty, binding);
                return picker;
            }

            if (type.IsEnum)
            {
                var combo = new ComboBox { ItemsSource = field.ChoicesOf?.Invoke(item) ?? Enum.GetValues(type), IsEnabled = !readOnly };
                if (field.Labels != null)
                {
                    // the value in words, its name in the code as a tooltip
                    var worded = new FrameworkElementFactory(typeof(TextBlock));
                    worded.SetBinding(TextBlock.TextProperty, new Binding { Converter = new Worded(field.Labels) });
                    worded.SetBinding(ToolTipProperty, new Binding());
                    combo.ItemTemplate = new DataTemplate { VisualTree = worded };
                }
                binding.UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged;
                combo.SetBinding(ComboBox.SelectedItemProperty, binding);
                return combo;
            }

            if (field.Choices != null && type == typeof(int))
            {
                var combo = new ComboBox { ItemsSource = field.Choices, IsEnabled = !readOnly };
                binding.UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged;
                combo.SetBinding(ComboBox.SelectedIndexProperty, binding);
                return combo;
            }

            if (field.LabelsOf != null && type == typeof(string))
            {
                // chosen from the item's list, in words; a value the list does not have stays, by its name
                var combo = new ComboBox
                {
                    ItemsSource = Named(field.LabelsOf(item), new[] { property.GetValue(item) as string }),
                    DisplayMemberPath = nameof(EnumChoice.Label), SelectedValuePath = nameof(EnumChoice.Value), IsEnabled = !readOnly,
                };
                binding.UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged;
                combo.SetBinding(ComboBox.SelectedValueProperty, binding);
                return combo;
            }

            if (field.Choices != null || field.ChoicesOf != null)
            {
                var combo = new ComboBox { IsEditable = true, ItemsSource = field.ChoicesOf?.Invoke(item) ?? field.Choices, IsEnabled = !readOnly };
                combo.SetBinding(ComboBox.TextProperty, binding);
                return combo;
            }

            if (type != typeof(string)) { binding.Converter = Numbers; binding.ValidatesOnExceptions = true; }
            var text = new TextBox { IsReadOnly = readOnly, Padding = new Thickness(2, 1, 2, 1), Foreground = readOnly ? Faint : Brushes.Black };
            text.SetBinding(TextBox.TextProperty, binding);
            if (!field.IsFile) return text;

            var browse = new Button { Content = "…", Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(4, 0, 0, 0), ToolTip = "Browse for the file" };
            browse.Click += (_, _) =>
            {
                var dialog = new Microsoft.Win32.OpenFileDialog { Title = field.Label };
                // an observation field's unit is its extension: the dialog shows those first
                if (field.Unit.StartsWith("."))
                    dialog.Filter = $"{field.Label} (*{field.Unit})|*{field.Unit}|All files (*.*)|*.*";
                var folder = ProjectFolder();
                if (Directory.Exists(folder)) dialog.InitialDirectory = folder;
                if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
                property.SetValue(item, field.Absolute ? dialog.FileName : Relative(dialog.FileName));
                BindingOperations.GetBindingExpression(text, TextBox.TextProperty)?.UpdateTarget();
            };
            var line = new DockPanel();
            DockPanel.SetDock(browse, Dock.Right);
            line.Children.Add(browse);
            line.Children.Add(text);
            return line;
        }

        /// <summary>
        /// A path chosen on disk, as the model reads it back: relative to the project's document; kept whole on another drive.
        /// </summary>
        private string Relative(string chosen)
        {
            var folder = ProjectFolder();
            if (string.IsNullOrEmpty(folder)) return chosen;
            var relative = Path.GetRelativePath(folder, chosen);
            return Path.IsPathRooted(relative) ? chosen : relative;
        }

        /// <summary>The folder of the project's document, where the model resolves a relative path.</summary>
        private string ProjectFolder() =>
            Path.GetDirectoryName(ProjectFile.This?.Path ?? _file?.AbsoluteFileName ?? "");

        // ------------------------------------------------------------------ tables

        private FrameworkElement Table(object item, TableSpec spec)
        {
            if (item.GetType().GetProperty(spec.ListProperty)?.GetValue(item) is not IList rows) return null;
            var rowType = RowType(rows);

            var grid = new DataGrid
            {
                AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false, CanUserSortColumns = false,
                HeadersVisibility = DataGridHeadersVisibility.Column, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                HorizontalGridLinesBrush = Rule, MaxHeight = 420, SelectionMode = DataGridSelectionMode.Extended,
                ItemsSource = rows, Background = Brushes.White,
            };

            foreach (var column in spec.Columns)
            {
                var property = rowType?.GetProperty(column.Property);
                if (property == null) continue;

                if (column.Shown != null)
                {
                    var shown = new DataGridTextColumn
                    {
                        Header = column.Label, IsReadOnly = true, MinWidth = 70,
                        Binding = new Binding { Converter = new ShownOf(column.Shown), Mode = BindingMode.OneWay },
                        Foreground = Faint,
                    };
                    grid.Columns.Add(shown);
                    _columns.Add((shown, column));
                    continue;
                }

                if (column.ChoicesOf != null)
                {
                    // choices worked out from this item, and worked out again each time a cell is entered:
                    // they follow what the item names — the observations an optimisation aims at, say
                    var key = "choices_" + column.Property;
                    var choicesOf = column.ChoicesOf;
                    List<string> Choices()
                    {
                        try { return choicesOf(item).Distinct().ToList(); }
                        catch (Exception) { return new List<string>(); }
                    }

                    grid.Resources[key] = Choices();
                    var templated = new DataGridTemplateColumn
                    {
                        Header = column.Unit.Length > 0 ? $"{column.Label} ({column.Unit})" : column.Label,
                        MinWidth = 180,
                        CellTemplate = Template($"<TextBlock Text='{{Binding {property.Name}}}' Padding='4,1' FontFamily='Consolas'/>"),
                        CellEditingTemplate = Template(
                            $"<ComboBox IsEditable='True' FontFamily='Consolas' ItemsSource='{{DynamicResource {key}}}' "
                            + $"Text='{{Binding {property.Name}, UpdateSourceTrigger=LostFocus}}' "
                            + "FocusManager.FocusedElement='{Binding RelativeSource={RelativeSource Self}}'/>"),
                    };
                    templated.SortMemberPath = property.Name;
                    grid.Columns.Add(templated);
                    _columns.Add((templated, column));
                    grid.BeginningEdit += (_, e) =>
                    {
                        if (e.Column == templated) grid.Resources[key] = Choices();
                    };
                    continue;
                }

                var built = column.LabelsOf != null && property.PropertyType == typeof(string)
                    ? new DataGridComboBoxColumn
                    {
                        Header = column.Unit.Length > 0 ? $"{column.Label} ({column.Unit})" : column.Label,
                        IsReadOnly = column.ReadOnly || property.SetMethod?.IsPublic != true,
                        ItemsSource = Named(column.LabelsOf(item), rows.Cast<object>().Select(r => property.GetValue(r) as string)),
                        SelectedValuePath = nameof(EnumChoice.Value), DisplayMemberPath = nameof(EnumChoice.Label),
                        SelectedValueBinding = new Binding(property.Name),
                    }
                    : Column(property, column);
                built.SortMemberPath = property.Name;   // the property a column edits, for AfterEdit
                if (column.ReadOnlyWhen != null)
                {
                    var isFixed = column.ReadOnlyWhen;
                    var style = new Style(typeof(DataGridCell));
                    style.Setters.Add(new Setter(Control.ForegroundProperty, new Binding { Converter = new FaintWhen(isFixed) }));
                    built.CellStyle = style;
                    grid.BeginningEdit += (_, e) => { if (e.Column == built && isFixed(e.Row.Item)) e.Cancel = true; };
                }
                grid.Columns.Add(built);
                _columns.Add((built, column));
            }

            // the value a cell had when its edit began: AfterEdit runs on a change, not on a cell left as it was
            (object Row, string Property, object Value) before = default;
            grid.BeginningEdit += (_, e) =>
            {
                var path = e.Column.SortMemberPath;
                before = (e.Row.Item, path, rowType?.GetProperty(path)?.GetValue(e.Row.Item));
            };

            // rows that say nothing when they change — a plain list's — still change the file
            // a column worked out from the row follows the row's edits
            if (spec.Columns.Any(c => c.Shown != null))
                grid.CellEditEnding += (_, _) => grid.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { grid.Items.Refresh(); }
                    catch (InvalidOperationException) { }   // an edit still open: the next one refreshes
                }), System.Windows.Threading.DispatcherPriority.Background);

            grid.CellEditEnding += (_, e) =>
            {
                if (_file != null) _file.IsModified = true;
                Dispatcher.BeginInvoke(new Action(_host.Changed));

                // once the cell is written: what the item works out from it
                if (spec.AfterEdit == null || e.EditAction != DataGridEditAction.Commit) return;
                var (row, path, value) = before;
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                {
                    if (!ReferenceEquals(item, _item) || row == null) return;
                    grid.CommitEdit(DataGridEditingUnit.Row, true);
                    if (Equals(rowType?.GetProperty(path)?.GetValue(row), value)) return;
                    _reacting = true;
                    try { spec.AfterEdit(item, row, path); }
                    finally { _reacting = false; }
                    Refresh();
                }));
            };
            _grids.Add(grid);

            var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            if (spec.FilesInto != null)
            {
                bar.Children.Add(Spaced(ButtonLook.Command(ButtonLook.Add, "Add files…", () => AddFiles(item, rows, rowType, spec, grid))));
                bar.Children.Add(Spaced(ButtonLook.Command(ButtonLook.Folder, "Replace…", () => ReplaceFile(rows, rowType, spec, grid))));
            }
            else
                bar.Children.Add(Spaced(ButtonLook.Command(ButtonLook.Add, "Add", () => AddRow(item, rows, rowType, spec, grid))));
            if (spec.AfterDuplicate != null) bar.Children.Add(ButtonLook.Icon(ButtonLook.Copy, "Duplicate the chosen rows", () => DuplicateRows(item, rows, spec, grid)));
            bar.Children.Add(ButtonLook.Icon(ButtonLook.Delete, "Delete the chosen rows", () => RemoveRows(rows, grid)));
            if (spec.SortMethod != null) bar.Children.Add(ButtonLook.Icon(ButtonLook.Sort, "Sort the rows", () => SortRows(item, spec.SortMethod, rows, grid)));
            var counter = new TextBlock { Text = $"{rows.Count} row(s)", Foreground = Faint, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            _counters[grid] = () => counter.Text = $"{rows.Count} row(s)";
            bar.Children.Add(counter);

            var panel = new DockPanel();
            DockPanel.SetDock(bar, Dock.Top);
            panel.Children.Add(bar);
            panel.Children.Add(grid);
            return panel;
        }

        /// <summary>An enumeration's value in words, from the field's labels.</summary>
        private sealed class Worded : IValueConverter
        {
            private readonly IReadOnlyDictionary<string, string> _labels;
            public Worded(IReadOnlyDictionary<string, string> labels) => _labels = labels;
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
                value != null && _labels.TryGetValue(value.ToString(), out var label) ? label : value?.ToString();
            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
                throw new NotSupportedException();
        }

        /// <summary>An enumeration's value and what it is called on screen.</summary>
        public sealed record EnumChoice(object Value, string Label);

        /// <summary>The values in words, in the order given, then those already written that the words leave out, by their name.</summary>
        private static List<EnumChoice> Named(IReadOnlyList<KeyValuePair<string, string>> labels, IEnumerable<string> written)
        {
            var named = (labels ?? Array.Empty<KeyValuePair<string, string>>()).Select(l => new EnumChoice(l.Key, l.Value)).ToList();
            named.AddRange(written.Where(w => !string.IsNullOrEmpty(w)).Distinct()
                .Where(w => named.All(n => !Equals(n.Value, w))).Select(w => new EnumChoice(w, w)));
            return named;
        }

        /// <summary>A fixed cell's foreground: faint where the row says so, the grid's own elsewhere.</summary>
        private sealed class ShownOf : IValueConverter
        {
            private readonly Func<object, string> _shown;
            public ShownOf(Func<object, string> shown) => _shown = shown;
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            {
                try { return value == null ? "" : _shown(value); }
                catch (Exception) { return ""; }
            }
            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
                throw new NotSupportedException();
        }

        private sealed class FaintWhen : IValueConverter
        {
            private readonly Func<object, bool> _isFixed;
            public FaintWhen(Func<object, bool> isFixed) => _isFixed = isFixed;
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
                value != null && _isFixed(value) ? Faint : DependencyProperty.UnsetValue;
            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
                throw new NotSupportedException();
        }

        private static Type RowType(IList rows)
        {
            for (var type = rows.GetType(); type != null; type = type.BaseType)
                if (type.IsGenericType && type.GetGenericArguments().Length == 1) return type.GetGenericArguments()[0];
            return null;
        }

        private static DataGridColumn Column(PropertyInfo property, ColumnSpec spec)
        {
            var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            var header = spec.Unit.Length > 0 ? $"{spec.Label} ({spec.Unit})" : spec.Label;
            bool readOnly = spec.ReadOnly || property.SetMethod?.IsPublic != true;

            if (type == typeof(bool))
                return new DataGridCheckBoxColumn
                {
                    Header = header, IsReadOnly = readOnly,
                    Binding = new Binding(property.Name) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
                };

            if (type.IsEnum && spec.Labels != null)
            {
                // the values in words, in the order given — a stage's development, say — then any the words leave out
                var named = spec.Labels.Where(l => Enum.IsDefined(type, l.Key))
                    .Select(l => new EnumChoice(Enum.Parse(type, l.Key), l.Value)).ToList();
                named.AddRange(Enum.GetValues(type).Cast<object>().Where(v => named.All(n => !n.Value.Equals(v)))
                    .Select(v => new EnumChoice(v, v.ToString())));
                return new DataGridComboBoxColumn
                {
                    Header = header, IsReadOnly = readOnly, ItemsSource = named,
                    SelectedValuePath = nameof(EnumChoice.Value), DisplayMemberPath = nameof(EnumChoice.Label),
                    SelectedValueBinding = new Binding(property.Name),
                };
            }

            if (type.IsEnum)
                return new DataGridComboBoxColumn
                {
                    Header = header, IsReadOnly = readOnly, ItemsSource = Enum.GetValues(type),
                    SelectedItemBinding = new Binding(property.Name),
                };

            if (type == typeof(DateTime))
                return new DataGridTemplateColumn
                {
                    Header = header, IsReadOnly = readOnly,
                    // shown and read in the machine's own date order: a French post reads 03/05 as the 3rd of May
                    CellTemplate = Template($"<TextBlock Language='{System.Globalization.CultureInfo.CurrentCulture.IetfLanguageTag}' "
                                            + $"Text='{{Binding {property.Name}, StringFormat=d}}' Padding='4,1'/>"),
                    CellEditingTemplate = Template($"<DatePicker SelectedDate='{{Binding {property.Name}, UpdateSourceTrigger=PropertyChanged}}'/>"),
                };

            // the row says what it can take — the envirotyping indices carry their own lists
            if (spec.ChoicesFrom != null)
                return new DataGridTemplateColumn
                {
                    Header = header, IsReadOnly = readOnly,
                    CellTemplate = Template($"<TextBlock Text='{{Binding {property.Name}}}' Padding='4,1'/>"),
                    CellEditingTemplate = Template(
                        $"<ComboBox IsEditable='True' ItemsSource='{{Binding {spec.ChoicesFrom}}}' "
                        + $"Text='{{Binding {property.Name}, UpdateSourceTrigger=LostFocus}}' "
                        + "FocusManager.FocusedElement='{Binding RelativeSource={RelativeSource Self}}'/>"),
                };

            if (spec.Choices != null)
                return new DataGridComboBoxColumn
                {
                    Header = header, IsReadOnly = readOnly, ItemsSource = spec.Choices,
                    SelectedItemBinding = new Binding(property.Name),
                };

            var binding = new Binding(property.Name) { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus };
            if (type != typeof(string)) { binding.Converter = Numbers; binding.ValidatesOnExceptions = true; }
            return new DataGridTextColumn { Header = header, Binding = binding, IsReadOnly = readOnly };
        }

        private static DataTemplate Template(string content) =>
            (DataTemplate)XamlReader.Parse(
                "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' "
                + "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>"
                + content + "</DataTemplate>");

        private void AddRow(object item, IList rows, Type rowType, TableSpec spec, DataGrid grid)
        {
            grid.CommitEdit(DataGridEditingUnit.Row, true);
            var row = spec.NewRow != null ? spec.NewRow(item, grid.SelectedItem) : Activator.CreateInstance(rowType);
            if (row == null) return;

            rows.Add(row);
            Added(rows, grid, row);
        }

        private void AddFiles(object item, IList rows, Type rowType, TableSpec spec, DataGrid grid)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Filter = spec.FileFilter, Title = spec.Title };
            var folder = Path.GetDirectoryName(_file?.AbsoluteFileName ?? "");
            if (Directory.Exists(folder)) dialog.InitialDirectory = folder;
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

            object last = null;
            foreach (var chosen in dialog.FileNames)
            {
                var row = Activator.CreateInstance(rowType);
                rowType.GetProperty(spec.FilesInto)?.SetValue(row, chosen);
                rows.Add(row);
                last = row;
            }

            if (last != null) Added(rows, grid, last);
        }

        /// <summary>The chosen row's file, chosen again on disk — a moved or renamed weather file, say.</summary>
        private void ReplaceFile(IList rows, Type rowType, TableSpec spec, DataGrid grid)
        {
            grid.CommitEdit(DataGridEditingUnit.Row, true);
            var row = grid.SelectedItem;
            if (row == null || !rows.Contains(row))
            {
                MessageBox.Show(Window.GetWindow(this), "First choose the row whose file is to change.", spec.Title,
                                MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = spec.FileFilter, Title = spec.Title };
            var current = rowType.GetProperty("Absolute" + spec.FilesInto)?.GetValue(row) as string;
            var folder = Path.GetDirectoryName(string.IsNullOrEmpty(current) ? _file?.AbsoluteFileName ?? "" : current);
            if (Directory.Exists(folder)) dialog.InitialDirectory = folder;
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

            rowType.GetProperty(spec.FilesInto)?.SetValue(row, dialog.FileName);
            Added(rows, grid, row);
        }

        /// <summary>Each table's « n row(s) », said again when rows come or go.</summary>
        private readonly Dictionary<DataGrid, Action> _counters = new();

        private void Added(IList rows, DataGrid grid, object row)
        {
            if (rows is not IBindingList) grid.Items.Refresh();
            if (_counters.TryGetValue(grid, out var count)) count();
            grid.SelectedItem = row;
            grid.ScrollIntoView(row);
            _file.IsModified = true;
            _host.Changed();
            RedrawCustoms();
        }

        /// <summary>What a custom section draws from the rows — the weather chart from the files — drawn again.</summary>
        private void RedrawCustoms()
        {
            foreach (var (holder, custom) in _customs) holder.Content = custom.Build(_item, CustomHost);
        }

        /// <summary>The chosen rows copied, each just after itself, then set up as the table says.</summary>
        private void DuplicateRows(object item, IList rows, TableSpec spec, DataGrid grid)
        {
            grid.CommitEdit(DataGridEditingUnit.Row, true);
            var chosen = grid.SelectedItems.Cast<object>().Where(rows.Contains).OrderBy(rows.IndexOf).ToList();
            if (chosen.Count == 0) return;

            object last = null;
            foreach (var row in chosen)
            {
                var copy = CloneHelper.Clone(row);
                int at = rows.IndexOf(row) + 1;
                rows.Insert(at, copy);
                spec.AfterDuplicate(item, copy, at);
                last = copy;
            }

            Added(rows, grid, last);
            Refresh();
        }

        private void RemoveRows(IList rows, DataGrid grid)
        {
            grid.CommitEdit(DataGridEditingUnit.Row, true);
            var chosen = grid.SelectedItems.Cast<object>().ToList();
            if (chosen.Count == 0) return;

            foreach (var row in chosen) rows.Remove(row);
            if (rows is not IBindingList) grid.Items.Refresh();
            if (_counters.TryGetValue(grid, out var count)) count();
            _file.IsModified = true;
            _host.Changed();
            RedrawCustoms();
        }

        /// <summary>The item sorts its own list, by the key its children are kept by.</summary>
        private void SortRows(object item, string method, IList rows, DataGrid grid)
        {
            grid.CommitEdit(DataGridEditingUnit.Row, true);
            var path = method.Split('.');
            object owner = item;
            foreach (var step in path.Take(path.Length - 1)) owner = owner?.GetType().GetProperty(step)?.GetValue(owner);
            owner?.GetType().GetMethod(path[^1], Type.EmptyTypes)?.Invoke(owner, null);
            if (rows is not IBindingList) grid.Items.Refresh();
            _file.IsModified = true;
            _host.Changed();
        }

        // ------------------------------------------------------------------ small pieces

        /// <summary>A button with room after it, in a row of buttons.</summary>
        private static Button Spaced(Button button)
        {
            button.Margin = new Thickness(0, 0, 6, 0);
            return button;
        }

        /// <summary>Numbers typed with a point or a comma, shown as the files write them.</summary>
        private sealed class NumberConverter : IValueConverter
        {
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
                value switch
                {
                    double d => d.ToString("R", CultureInfo.InvariantCulture),
                    float f => f.ToString("R", CultureInfo.InvariantCulture),
                    IFormattable n => n.ToString(null, CultureInfo.InvariantCulture),
                    _ => value?.ToString() ?? "",
                };

            /// <remarks>
            /// A number typed « 0,5 », « 0.5 » or « 1 234,5 » is read; an empty box empties a field that may be empty;
            /// anything else is refused aloud — the binding shows it in red, with why, and the value stays as it was.
            /// </remarks>
            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            {
                var text = (value as string ?? "").Trim().Replace(" ", "").Replace("\u00A0", "").Replace("\u202F", "")
                                                 .Replace(',', '.');
                bool nullable = Nullable.GetUnderlyingType(targetType) != null;
                var type = Nullable.GetUnderlyingType(targetType) ?? targetType;
                if (text.Length == 0)
                {
                    if (nullable) return null;
                    throw new FormatException("A value is expected.");
                }

                bool real = type == typeof(double) || type == typeof(float) || type == typeof(decimal);
                // a decimal comma or point, whatever the machine's language (as LinkTransform.TryNumber)
                if (real && double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                    return System.Convert.ChangeType(d, type, CultureInfo.InvariantCulture);
                if (!real && long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l))
                    return System.Convert.ChangeType(l, type, CultureInfo.InvariantCulture);
                throw new FormatException(real ? $"“{value}” is not a number." : $"“{value}” is not a whole number.");
            }
        }
    }
}
