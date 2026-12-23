using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

using Mosaic.Components;
using Mosaic.Orchestration;

namespace Mosaic.Ui
{
    /// <summary>One variable a link carries, as the link table shows and edits it.</summary>
    public sealed class LinkRow
    {
        internal LinkRow(ComponentLink link)
        {
            Link = link;
            Key = link.Key;
            Variable = link.Declared?.Var ?? "";
            Kind = LinkLabels.Of(link.Kind) + (link.Activation ? ", stage window" : "");
            Item = LinkTransform.Text(link.Transform.Item);
            Aggregate = link.Transform.Aggregate ?? "";
            Factor = LinkTransform.Text(link.Transform.Factor);
            Offset = LinkTransform.Text(link.Transform.Offset);
        }

        internal ComponentLink Link { get; }

        public string Key { get; }
        public string Variable { get; }
        public string Kind { get; }

        public string Item { get; set; }

        /// <summary>How the 24 hourly values of a step become one daily value: sum, mean, min, max; empty for as they are.</summary>
        public string Aggregate { get; set; }
        public string Factor { get; set; }
        public string Offset { get; set; }
    }

    /// <summary>
    /// The links between two components, as a table: what each variable is on the kiosk, which variable of
    /// the reading component it feeds, the kind of link, and what the link does to the value — an
    /// element of a table, then factor × value + offset. A drawer along the bottom of the graph, as wide
    /// as the graph and as tall as its rows; opened by a click on a link, closed by its cross, Esc or a
    /// click outside.
    /// </summary>
    public sealed class LinkTable : Border
    {
        private readonly TextBlock _title = new()
        {
            FontWeight = FontWeights.SemiBold, FontSize = 12, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        private readonly TextBlock _problem = new()
        {
            Foreground = Brushes.Firebrick, FontSize = 11, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 4), Visibility = Visibility.Collapsed,
        };
        private readonly DataGrid _grid;
        private readonly ObservableCollection<LinkRow> _rows = new();

        /// <summary>A link's transformation was edited; false when it could not be written.</summary>
        public Func<ComponentLink, LinkTransform, bool> EditLink { get; set; }

        public LinkTable()
        {
            Visibility = Visibility.Collapsed;
            HorizontalAlignment = HorizontalAlignment.Stretch;
            VerticalAlignment = VerticalAlignment.Bottom;
            Margin = new Thickness(8, 0, 8, 52);
            Padding = new Thickness(10, 6, 10, 8);
            CornerRadius = new CornerRadius(8);
            Background = Brushes.White;
            // a border, not a drop shadow: an effect renders the whole table through a bitmap
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xCF, 0xCF, 0xD8));
            BorderThickness = new Thickness(1);

            _grid = new DataGrid
            {
                ItemsSource = _rows,
                AutoGenerateColumns = false,
                CanUserAddRows = false,
                CanUserDeleteRows = false,
                CanUserReorderColumns = false,
                CanUserSortColumns = false,
                HeadersVisibility = DataGridHeadersVisibility.Column,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                HorizontalGridLinesBrush = new SolidColorBrush(Color.FromRgb(0xEE, 0xEE, 0xF2)),
                SelectionUnit = DataGridSelectionUnit.Cell,
                Background = Brushes.White,
                BorderThickness = new Thickness(0),
                RowHeaderWidth = 0,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
            _grid.Columns.Add(Column("Kiosk", nameof(LinkRow.Key), editable: false, width: new DataGridLength(1, DataGridLengthUnitType.Star), min: 120));
            _grid.Columns.Add(Column("Package variable", nameof(LinkRow.Variable), editable: false, width: new DataGridLength(1, DataGridLengthUnitType.Star), min: 100));
            _grid.Columns.Add(Column("Link", nameof(LinkRow.Kind), editable: false, width: DataGridLength.Auto));
            _grid.Columns.Add(Column("Item", nameof(LinkRow.Item), editable: true, width: new DataGridLength(48)));
            _grid.Columns.Add(new DataGridComboBoxColumn
            {
                Header = "Hourly → daily", Width = new DataGridLength(104),
                ItemsSource = new[] { "" }.Concat(LinkTransform.Aggregates).ToList(),
                SelectedItemBinding = new System.Windows.Data.Binding(nameof(LinkRow.Aggregate)) { UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged },
            });
            _grid.Columns.Add(Column("× factor", nameof(LinkRow.Factor), editable: true, width: new DataGridLength(64)));
            _grid.Columns.Add(Column("+ offset", nameof(LinkRow.Offset), editable: true, width: new DataGridLength(64)));

            var close = new Button
            {
                Content = "✕",
                Padding = new Thickness(6, 0, 6, 1),
                Margin = new Thickness(6, 0, 0, 0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                ToolTip = "Close (Esc)",
            };
            close.Click += (_, _) => Hide();

            var apply = new Button
            {
                Content = "Apply", Padding = new Thickness(10, 1, 10, 1),
                ToolTip = "The value taken is the table's item, then factor × value + offset. An empty cell: nothing.",
            };
            apply.Click += (_, _) => Apply();

            // one line on top: the two components, then Apply and the cross
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(close, Dock.Right);
            DockPanel.SetDock(apply, Dock.Right);
            header.Children.Add(close);
            header.Children.Add(apply);
            header.Children.Add(_title);

            var body = new DockPanel();
            DockPanel.SetDock(header, Dock.Top);
            DockPanel.SetDock(_problem, Dock.Top);
            body.Children.Add(header);
            body.Children.Add(_problem);
            body.Children.Add(_grid);
            Child = body;

            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape && !IsEditing()) { Hide(); e.Handled = true; }
            };
        }

        public bool IsOpen => Visibility == Visibility.Visible;

        /// <summary>The links from one component to another, one row per variable.</summary>
        public void Show(Component from, Component to, IEnumerable<ComponentLink> links)
        {
            _title.Text = $"{from.Name}  →  {to.Name}";
            _title.ToolTip = _title.Text;
            Say("");
            _rows.Clear();
            foreach (var link in links) _rows.Add(new LinkRow(link));
            Visibility = Visibility.Visible;
        }

        public void Hide()
        {
            _grid.CancelEdit();
            Visibility = Visibility.Collapsed;
        }

        private void Apply()
        {
            _grid.CommitEdit(DataGridEditingUnit.Row, true);

            var edits = new List<(LinkRow Row, LinkTransform Transform)>();
            foreach (var row in _rows)
            {
                var transform = LinkTransform.Parse(row.Item, row.Factor, row.Offset, out var why);
                if (transform == null)
                {
                    Say($"{row.Key}: {why}.");
                    return;
                }
                // the field is not edited here: a column is the link's shape, not a conversion
                transform = transform with
                {
                    Field = row.Link.Transform.Field, Divisor = row.Link.Transform.Divisor,
                    Aggregate = string.IsNullOrWhiteSpace(row.Aggregate) ? null : row.Aggregate,
                };
                if (!Equals(transform, row.Link.Transform)) edits.Add((row, transform));
            }

            int written = 0;
            foreach (var (row, transform) in edits)
                if (EditLink?.Invoke(row.Link, transform.IsNone ? null : transform) == true) written++;

            Say(edits.Count == 0 ? "Nothing to change."
                : written == edits.Count ? $"{written} link(s) changed — to save."
                : $"{edits.Count - written} link(s) could not be written: the component that reads them is no longer in the registry.");
        }

        /// <summary>A word under the title; no line at all when there is nothing to say.</summary>
        private void Say(string text)
        {
            _problem.Text = text;
            _problem.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        private bool IsEditing() =>
            _grid.CurrentCell.Column != null && _grid.CurrentCell.Column.GetCellContent(_grid.CurrentItem) is TextBox;

        private static DataGridTextColumn Column(string header, string property, bool editable, DataGridLength width, double min = 20) => new()
        {
            Header = header,
            Binding = new Binding(property) { Mode = editable ? BindingMode.TwoWay : BindingMode.OneWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus },
            IsReadOnly = !editable,
            Width = width,
            MinWidth = min,
            FontFamily = new FontFamily("Consolas"),
        };
    }
}
