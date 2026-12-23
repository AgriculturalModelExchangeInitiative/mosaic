using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

using Mosaic.Project;

namespace Mosaic.Ui
{
    /// <summary>
    /// What the project's items say is wrong with their values as they are typed or read — the model's own checks
    /// (<see cref="WarningList"/>: a value below zero, a name given twice…), in plain words where the model says it in short.
    /// </summary>
    public static class Warnings
    {
        public static string FileTitle(string fileId) => Mosaic.Checks.InputWarnings.FileTitle(fileId);

        /// <summary>Every warning, as it is now.</summary>
        public static List<WarningItem> All() => WarningList.This.Snapshot();

        public static IEnumerable<WarningItem> Of(string fileId, string itemName) =>
            Mosaic.Checks.InputWarnings.Of(fileId, itemName);

        public static (string FileId, string Item) Owner(WarningItem warning) =>
            Mosaic.Checks.InputWarnings.Owner(warning);

        public static bool OnRow(WarningItem warning) => Mosaic.Checks.InputWarnings.OnRow(warning);

        public static string Text(WarningItem warning) => Mosaic.Checks.InputWarnings.Text(warning);
    }

    /// <summary>A warning, in a row of the panel.</summary>
    public sealed record WarningRow(string File, string FileId, string Item, string Property, string Message);

    /// <summary>
    /// The warnings panel (the former application's « Warnings » window): every warning of the project's items, following the input
    /// as it is typed. A double-click opens the item.
    /// </summary>
    public sealed class WarningDocument : DockPanel
    {
        private static readonly Brush Faint = new SolidColorBrush(Color.FromRgb(0x6B, 0x6B, 0x76));

        private readonly TextBlock _count = new() { Foreground = Faint, Margin = new Thickness(0, 4, 0, 8), TextWrapping = TextWrapping.Wrap };
        private readonly TextBox _search = new() { Padding = new Thickness(4, 3, 4, 3), Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
        private readonly DataGrid _grid = new()
        {
            AutoGenerateColumns = false, IsReadOnly = true, HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, SelectionMode = DataGridSelectionMode.Single,
            CanUserAddRows = false, FontSize = 12, BorderThickness = new Thickness(0),
            HorizontalGridLinesBrush = new SolidColorBrush(Color.FromRgb(0xE3, 0xE3, 0xE8)),
        };

        private Action<string, string> _open;
        private bool _pending;

        /// <summary>How many warnings there are now — for the status bar.</summary>
        public event Action<int> Counted;

        public WarningDocument()
        {
            Background = Brushes.White;
            var head = new StackPanel { Margin = new Thickness(18, 12, 18, 0) };
            head.Children.Add(new TextBlock { Text = "Warnings", FontSize = 18, FontWeight = FontWeights.SemiBold });
            head.Children.Add(_count);
            var search = new Grid();
            search.Children.Add(_search);
            var hint = new TextBlock { Text = "Search", Foreground = Faint, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            _search.TextChanged += (_, _) => hint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            search.Children.Add(hint);
            head.Children.Add(search);
            SetDock(head, Dock.Top);
            Children.Add(head);

            _grid.Margin = new Thickness(18, 8, 18, 18);
            _grid.Columns.Add(new DataGridTextColumn { Header = "File", Binding = new Binding(nameof(WarningRow.File)), Width = 110 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Item", Binding = new Binding(nameof(WarningRow.Item)), Width = 220 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Value", Binding = new Binding(nameof(WarningRow.Property)), Width = 260 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Warning", Binding = new Binding(nameof(WarningRow.Message)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
            _grid.MouseDoubleClick += (_, e) =>
            {
                if (_grid.SelectedItem is WarningRow row && e.OriginalSource is FrameworkElement { DataContext: WarningRow })
                    _open?.Invoke(row.FileId, row.Item);
            };
            _grid.ToolTip = "Double-click: open the item";
            Children.Add(_grid);

            _search.TextChanged += (_, _) => Fill();
            // the model's list changes as values are typed or files read: followed, once per burst
            WarningList.This.ListChanged += (_, _) => Later();
            IsVisibleChanged += (_, _) => { if (IsVisible) Fill(); };
        }

        public void Attach(Action<string, string> open)
        {
            _open = open;
            Later();
        }

        private void Later()
        {
            if (_pending) return;
            _pending = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                _pending = false;
                Fill();
            }));
        }

        private void Fill()
        {
            var all = Warnings.All().Select(w =>
                                    {
                                        var (fileId, item) = Warnings.Owner(w);
                                        var property = Warnings.OnRow(w) ? $"{w.ItemName} · {w.PropertyName}" : w.PropertyName ?? "";
                                        return new WarningRow(Warnings.FileTitle(fileId), fileId, item ?? "", property, Warnings.Text(w));
                                    })
                                    .OrderBy(r => r.File, StringComparer.CurrentCulture).ThenBy(r => r.Item, StringComparer.CurrentCulture)
                                    .ToList();
            Counted?.Invoke(all.Count);
            if (!IsVisible) return;

            var words = _search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var shown = all.Where(r => words.All(w => $"{r.File} {r.Item} {r.Property} {r.Message}".Contains(w, StringComparison.CurrentCultureIgnoreCase)))
                           .ToList();
            _grid.ItemsSource = shown;
            _count.Text = all.Count == 0 ? "No warnings: the project's values pass the model's checks."
                : shown.Count == all.Count ? $"{all.Count} warning(s). Double-click: open the item."
                : $"{shown.Count} of {all.Count}.";
        }
    }
}
