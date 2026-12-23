using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

using Mosaic.Runs;

namespace Mosaic.Ui
{
    /// <summary>
    /// The treatments' RunIDs written from a pattern — the former application's « Edit multi run daily output file pattern » with
    /// « ID » ticked: the same variables (<c>$(ManagementName)</c>…), replaced by what each treatment uses, numbered or
    /// not. What it would write is shown before, with the RunIDs it would give twice.
    /// </summary>
    public sealed class RunIdWindow : Window
    {
        private static readonly Brush Faint = new SolidColorBrush(Color.FromRgb(0x6B, 0x6B, 0x76));
        private static readonly Brush Red = new SolidColorBrush(Color.FromRgb(0xB9, 0x1C, 0x1C));

        /// <summary>The variables a pattern can hold, as the model names them, and what they are.</summary>
        private static readonly (string Variable, string Label)[] Variables =
        {
            (OutputPatternVarDef.VarManagementItem, "Management"),
            (OutputPatternVarDef.VarVarietyItem, "Variety"),
            (OutputPatternVarDef.VarParameterItem, "Species"),
            (OutputPatternVarDef.VarSiteItem, "Site"),
            (OutputPatternVarDef.VarSoilItem, "Soil"),
            (OutputPatternVarDef.VarExperimentItem, "Experiment"),
            (OutputPatternVarDef.VarEnvirotypingItem, "Envirotyping"),
            (OutputPatternVarDef.VarRunItem, "Run"),
        };

        private const string DefaultPattern = "$(ManagementName)-$(VarietyName)";
        private static string _lastPattern = DefaultPattern;

        private readonly RunItem _run;
        private readonly IReadOnlyList<MultiRunItem> _selected;
        private readonly TextBox _pattern = new() { Padding = new Thickness(4, 3, 4, 3), FontFamily = new FontFamily("Consolas") };
        private readonly CheckBox _numbered = new() { Content = "Number them: 1-, 2-, 3-…", Margin = new Thickness(0, 8, 0, 0) };
        private readonly RadioButton _all = new() { Content = "All treatments", IsChecked = true };
        private readonly RadioButton _empty = new() { Content = "Only those without a RunID", Margin = new Thickness(0, 3, 0, 0) };
        private readonly RadioButton _chosen = new() { Margin = new Thickness(0, 3, 0, 0) };
        private readonly ListBox _preview = new() { Height = 170, FontFamily = new FontFamily("Consolas"), FontSize = 12 };
        private readonly TextBlock _verdict = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        private readonly Button _apply = new() { Content = "Apply", Padding = new Thickness(14, 3, 14, 3), IsDefault = true };
        private List<(MultiRunItem Treatment, string Id)> _result;

        private RunIdWindow(RunItem run, IReadOnlyList<MultiRunItem> selected)
        {
            _run = run;
            _selected = selected;
            Title = $"Treatment RunIDs of “{run.Name}”";
            Width = 640;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            var root = new StackPanel { Margin = new Thickness(16) };
            root.Children.Add(new TextBlock { Text = "Pattern", FontWeight = FontWeights.SemiBold });
            root.Children.Add(new TextBlock
            {
                Text = "Each variable takes the treatment's value; the rest is written as it is.",
                Foreground = Faint, Margin = new Thickness(0, 2, 0, 6),
            });
            _pattern.Text = _lastPattern;
            root.Children.Add(_pattern);

            var variables = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            foreach (var (variable, label) in Variables)
            {
                var insert = new Button
                {
                    Content = label, Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(0, 0, 6, 4),
                    ToolTip = $"Inserts {variable}",
                };
                insert.Click += (_, _) =>
                {
                    var at = _pattern.CaretIndex;
                    _pattern.Text = _pattern.Text.Insert(at, variable);
                    _pattern.CaretIndex = at + variable.Length;
                    _pattern.Focus();
                };
                variables.Children.Add(insert);
            }
            root.Children.Add(variables);
            root.Children.Add(_numbered);

            root.Children.Add(new TextBlock { Text = "For", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4) });
            root.Children.Add(_all);
            root.Children.Add(_empty);
            _chosen.Content = selected.Count == 0 ? "The chosen treatments (none: choose some in the table)"
                                                  : $"The {selected.Count} chosen treatment(s)";
            _chosen.IsEnabled = selected.Count > 0;
            if (selected.Count > 1) _chosen.IsChecked = true;
            root.Children.Add(_chosen);

            root.Children.Add(new TextBlock { Text = "Preview", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4) });
            root.Children.Add(_preview);
            root.Children.Add(_verdict);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var cancel = new Button { Content = "Cancel", Padding = new Thickness(14, 3, 14, 3), Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
            _apply.Click += (_, _) =>
            {
                _result = Compute();
                _lastPattern = _pattern.Text;
                DialogResult = true;
            };
            buttons.Children.Add(_apply);
            buttons.Children.Add(cancel);
            root.Children.Add(buttons);
            Content = root;

            _pattern.TextChanged += (_, _) => Show();
            foreach (var box in new ToggleButton[] { _numbered, _all, _empty, _chosen })
            {
                box.Checked += (_, _) => Show();
                box.Unchecked += (_, _) => Show();
            }
            Show();
        }

        /// <summary>The treatments the pattern writes to, each with its new RunID; the others keep theirs.</summary>
        private List<(MultiRunItem Treatment, string Id)> Compute()
        {
            var all = _run.Multi.MultiRuns.ToList();
            var targets = _chosen.IsChecked == true ? _selected.ToList()
                : _empty.IsChecked == true ? all.Where(t => string.IsNullOrWhiteSpace(t.RunIDAgMip)).ToList()
                : all;

            return targets.Select(t =>
            {
                var id = OutputPatternVarDef.OutputPatternValue(_pattern.Text ?? "",
                    t.ManagementItem, t.ParameterItem, _run.Name, t.SiteItem, t.SoilItem,
                    t.VarietyItem, t.ExperimentItem, t.EnvirotypingItem, t.RunIDAgMip).Trim();
                if (_numbered.IsChecked == true) id = id.Length == 0 ? $"{all.IndexOf(t) + 1}" : $"{all.IndexOf(t) + 1}-{id}";
                return (t, id);
            }).ToList();
        }

        private void Show()
        {
            var result = Compute();
            var all = _run.Multi.MultiRuns.ToList();
            _preview.ItemsSource = result.Select(r => $"no. {all.IndexOf(r.Treatment) + 1,-4} {r.Id}").ToList();

            // the RunIDs once written: the new ones, and the ones the others keep
            var written = all.Select(t => result.FirstOrDefault(r => r.Treatment == t) is { Treatment: not null } r ? r.Id : (t.RunIDAgMip ?? "").Trim())
                             .Where(id => id.Length > 0).ToList();
            var twice = written.GroupBy(id => id, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).ToList();
            bool unknown = result.Any(r => r.Id.Contains('?'));

            _verdict.Foreground = twice.Count > 0 || unknown ? Red : Faint;
            _verdict.Text = result.Count == 0 ? "No treatment to rename."
                : twice.Count > 0 ? $"{twice.Count} RunID(s) given to several treatments (e.g. “{twice[0].Key}”): "
                                    + "add a variable, or the numbering."
                : unknown ? "A variable has no value for some treatments (“?”)."
                : $"{result.Count} RunID(s), all different.";
            _apply.IsEnabled = result.Count > 0;
        }

        /// <summary>The new RunIDs, by treatment; null when the window is cancelled.</summary>
        public static List<(MultiRunItem Treatment, string Id)> Ask(Window owner, RunItem run, IReadOnlyList<MultiRunItem> selected)
        {
            var window = new RunIdWindow(run, selected) { Owner = owner };
            return window.ShowDialog() == true ? window._result : null;
        }
    }
}
