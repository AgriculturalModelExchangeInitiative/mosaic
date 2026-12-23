using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Mosaic.Checks;
using Mosaic.Registry;
using Mosaic.Runs;

namespace Mosaic.Ui
{
    /// <summary>
    /// What the validation before a run found (<see cref="RunValidation"/>, the model's, which the console and the
    /// non-regression run too): corrected first (a double-click opens the item), or run anyway. Shown only when
    /// something was found.
    /// </summary>
    public sealed class RunValidationWindow : Window
    {
        /// <summary>
        /// The validation of a run, with the components this application edits: those it shows are the ones it checks.
        /// </summary>
        public static List<Finding> Findings(RunItem run, ComponentBench bench)
        {
            return RunValidation.Check(run,
                (string modelFile, string species, out string problem) => bench.ComponentsFor(modelFile, out problem),
                WeatherChart.Span);
        }

        private static readonly Brush Faint = new SolidColorBrush(Color.FromRgb(0x6B, 0x6B, 0x76));
        private static readonly Brush Red = new SolidColorBrush(Color.FromRgb(0xB9, 0x1C, 0x1C));
        private static readonly Brush Ocre = new SolidColorBrush(Color.FromRgb(0x92, 0x40, 0x0E));

        private readonly DataGrid _grid = new()
        {
            AutoGenerateColumns = false, IsReadOnly = true, HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, SelectionMode = DataGridSelectionMode.Single,
            CanUserAddRows = false, FontSize = 12, BorderThickness = new Thickness(0, 1, 0, 1),
            HorizontalGridLinesBrush = new SolidColorBrush(Color.FromRgb(0xE3, 0xE3, 0xE8)),
        };

        private readonly Action<string, string> _open;
        private bool _run;

        private RunValidationWindow(string runName, IReadOnlyList<Finding> findings, Action<string, string> open)
        {
            _open = open;
            Title = $"Before running “{runName}”";
            Width = 1050;
            Height = 520;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            int errors = findings.Count(f => f.Severity == Severity.Error);
            int warnings = findings.Count - errors;
            var root = new DockPanel { Margin = new Thickness(16) };

            var head = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
            head.Inlines.Add(new System.Windows.Documents.Run(
                errors == 0 ? "Nothing will stop the simulation" : $"{errors} error(s): the simulation will stop or its outputs will overwrite each other")
            { FontWeight = FontWeights.SemiBold, Foreground = errors == 0 ? Brushes.Black : Red });
            if (warnings > 0) head.Inlines.Add(new System.Windows.Documents.Run($" · {warnings} warning(s)") { Foreground = Ocre });
            head.Inlines.Add(new System.Windows.Documents.Run(".  Double-click: open the item to fix.") { Foreground = Faint });
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var fix = new Button { Content = "Fix", Padding = new Thickness(14, 3, 14, 3), IsDefault = true, ToolTip = "Open the item of the chosen row" };
            var anyway = new Button { Content = "Run anyway", Padding = new Thickness(14, 3, 14, 3), Margin = new Thickness(8, 0, 0, 0) };
            var cancel = new Button { Content = "Cancel", Padding = new Thickness(14, 3, 14, 3), Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
            fix.Click += (_, _) => Fix();
            anyway.Click += (_, _) => { _run = true; Close(); };
            buttons.Children.Add(fix);
            buttons.Children.Add(anyway);
            buttons.Children.Add(cancel);
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);

            var gravity = new DataGridTextColumn { Header = "", Binding = new Binding(nameof(Finding.SeverityText)), Width = 70 };
            var style = new Style(typeof(TextBlock));
            style.Triggers.Add(new DataTrigger { Binding = new Binding(nameof(Finding.Severity)), Value = Severity.Error, Setters = { new Setter(TextBlock.ForegroundProperty, Red) } });
            style.Triggers.Add(new DataTrigger { Binding = new Binding(nameof(Finding.Severity)), Value = Severity.Warning, Setters = { new Setter(TextBlock.ForegroundProperty, Ocre) } });
            gravity.ElementStyle = style;
            var wrap = new Style(typeof(TextBlock));
            wrap.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
            _grid.Columns.Add(gravity);
            _grid.Columns.Add(new DataGridTextColumn { Header = "Treatments", Binding = new Binding(nameof(Finding.Treatments)), Width = 190, ElementStyle = wrap });
            _grid.Columns.Add(new DataGridTextColumn { Header = "What", Binding = new Binding(nameof(Finding.What)), Width = 280, ElementStyle = wrap });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Why", Binding = new Binding(nameof(Finding.Detail)), Width = new DataGridLength(1, DataGridLengthUnitType.Star), ElementStyle = wrap });
            _grid.ItemsSource = findings;
            _grid.SelectedIndex = 0;
            _grid.MouseDoubleClick += (_, e) =>
            {
                if (e.OriginalSource is FrameworkElement { DataContext: Finding }) Fix();
            };
            root.Children.Add(_grid);

            Content = root;
        }

        private void Fix()
        {
            if (_grid.SelectedItem is not Finding { FileId: not null } finding) return;
            Close();
            _open?.Invoke(finding.FileId, finding.Item);
        }

        /// <summary>True when the run goes ahead: nothing found, or “Run anyway”.</summary>
        public static bool Ask(Window owner, string runName, IReadOnlyList<Finding> findings, Action<string, string> open)
        {
            if (findings.Count == 0) return true;
            var window = new RunValidationWindow(runName, findings, open) { Owner = owner };
            window.ShowDialog();
            return window._run;
        }
    }
}
