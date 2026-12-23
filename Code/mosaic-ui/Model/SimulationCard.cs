using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Mosaic.Orchestration;
using Mosaic.Simulation;
using Run = System.Windows.Documents.Run;

namespace Mosaic.Ui
{
    /// <summary>
    /// The simulation as the model's definition shows it beside the schema, to read: its clock and its crop calendar, what
    /// each puts on the board and which components read it, what it reads to decide — read off <see cref="SimulationContract"/>,
    /// the same declaration the model runs from. Where each treatment sets it is a page of its own
    /// (<see cref="SimulationDocument"/>), which “Set the simulation” opens.
    /// </summary>
    public sealed class SimulationCard : ScrollViewer
    {
        private static readonly Brush Ink = Frozen(0x22, 0x22, 0x22);
        private static readonly Brush Faint = Frozen(0x6B, 0x6B, 0x76);
        private static readonly Brush Ocre = Frozen(0x92, 0x40, 0x0E);
        private static readonly Brush Link = Frozen(0x25, 0x63, 0xEB);

        private readonly StackPanel _content = new() { Margin = new Thickness(4, 0, 8, 12) };

        /// <summary>The panel the contract's lines go into.</summary>
        private StackPanel _into;

        /// <summary>A component named on the card, clicked: chosen.</summary>
        public event Action<string> Navigate;

        /// <summary>“Set the simulation”: its page, where each treatment's start, sowing and end are edited.</summary>
        public event Action OpenSettings;

        public SimulationCard()
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            Content = _content;
            _into = _content;
        }

        public void Show(ComponentMap map)
        {
            _content.Children.Clear();

            var title = new StackPanel { Orientation = Orientation.Horizontal, ToolTip = SimulationContract.Definition };
            title.Children.Add(new TextBlock
            {
                Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 14, Foreground = Ink,
                Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
            });
            title.Children.Add(CardLook.Title("Simulation"));
            _content.Children.Add(title);

            var set = ButtonLook.Command("", "Set the simulation", () => OpenSettings?.Invoke(),
                "Each treatment's start, sowing and end, in a page of their own");
            set.HorizontalAlignment = HorizontalAlignment.Left;
            set.Margin = new Thickness(0, 2, 0, 4);
            _content.Children.Add(set);

            Contract(map);
        }

        // ------------------------------------------------------------------ the contract

        private void Contract(ComponentMap map)
        {
            // who reads each key it sets: the links the map resolved to the simulation
            var readers = (map?.Links ?? Array.Empty<ComponentLink>())
                .Where(l => l.Kind == LinkKind.Simulation)
                .GroupBy(l => l.Key, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Select(l => l.To).Distinct().OrderBy(m => m.Index).ToList(), StringComparer.Ordinal);

            foreach (var part in new[] { SimulationContract.Clock, SimulationContract.CropCalendar, SimulationContract.StageCalendar })
            {
                Section(part);
                foreach (var phase in SimulationContract.Phases.Where(p => p.Part == part))
                    Phase(phase.Name, phase.Rule);
                foreach (var setting in SimulationContract.Sets.Where(s => s.Part == part))
                    Setting(setting, readers);
            }

            // the simulation's components — the step's weather, what the treatment brings — what each puts on the board, who reads it
            foreach (var part in new[] { SimulationContract.Weather, SimulationContract.Management })
            {
                Section(part);
                foreach (var phase in SimulationContract.Phases.Where(p => p.Part == part))
                    Phase(phase.Name, phase.Rule);
                foreach (var step in (map?.Components ?? Array.Empty<Component>()).Where(m => SimulationComponents.Contains(m.Name)
                                                                                      && m.Declaration.Category == part))
                {
                    var title = Row(0, 6);
                    title.Inlines.Add(new Run(step.Name) { FontWeight = FontWeights.SemiBold, Foreground = Ink });
                    title.Inlines.Add(new Run($"   #{step.Index + 1} in the step") { Foreground = Faint, FontSize = 11 });
                    foreach (var key in step.Declaration.Outputs)
                    {
                        var row = KeyRow(key, 14);
                        var by = (map?.Links ?? Array.Empty<ComponentLink>())
                            .Where(l => l.Key == key && l.From.Contains(step)).Select(l => l.To).Distinct().OrderBy(m => m.Index).ToList();
                        if (by.Count == 0) continue;
                        row.Inlines.Add(new Run("   → ") { Foreground = Faint });
                        for (int i = 0; i < by.Count; i++)
                        {
                            if (i > 0) row.Inlines.Add(new Run(", ") { Foreground = Faint });
                            row.Inlines.Add(Named(by[i].Name));
                        }
                    }
                }
            }

            // what it reads to decide, and who writes it
            Section($"Reads  {SimulationContract.Reads.Count}");
            foreach (var read in SimulationContract.Reads)
            {
                var row = KeyRow(read.Variable.Key, 0);
                var writer = map?.Components.FirstOrDefault(m => m.Declaration.Outputs.Contains(read.Variable.Key, StringComparer.Ordinal));
                row.Inlines.Add(new Run("   ← ") { Foreground = Faint });
                if (writer != null) row.Inlines.Add(Named(writer.Name));
                else row.Inlines.Add(new Run("no component of the step writes it") { Foreground = Ocre, FontSize = 11 });
                Detail(read.Why);
            }
        }

        private void Phase(string name, string rule)
        {
            var row = Row(0, 2);
            row.Inlines.Add(new Run(name) { FontWeight = FontWeights.SemiBold, Foreground = Ink });
            row.Inlines.Add(new Run("  " + rule) { Foreground = Faint });
        }

        private void Setting(SimulationContract.Setting setting, IReadOnlyDictionary<string, List<Component>> readers)
        {
            var row = KeyRow(setting.Variable.Key, 0);
            row.ToolTip = setting.Variable.Description;
            if (setting.StepZeroValue != null)
                row.Inlines.Add(new Run("  initial: " + setting.StepZeroValue) { Foreground = Faint, FontSize = 11 });
            if (readers.TryGetValue(setting.Variable.Key, out var by) && by.Count > 0)
            {
                row.Inlines.Add(new Run("   → ") { Foreground = Faint });
                bool first = true;
                foreach (var reader in by)
                {
                    if (!first) row.Inlines.Add(new Run(", ") { Foreground = Faint });
                    row.Inlines.Add(Named(reader.Name));
                    first = false;
                }
            }
            Detail(setting.Rule);
        }

        private void Section(string title) => _into.Children.Add(CardLook.Section(title));

        private void Detail(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            var row = Row(14);
            row.Inlines.Add(new Run(text) { Foreground = Faint, FontSize = 12 });
        }

        private TextBlock Row(double indent, double top = 0)
        {
            var row = CardLook.Line(indent, top);
            _into.Children.Add(row);
            return row;
        }

        private TextBlock KeyRow(string key, double indent)
        {
            var row = Row(indent, 3);
            CardLook.Key(row.Inlines, key);
            return row;
        }

        private Inline Named(string name)
        {
            var run = new Run(name) { Foreground = Link, Cursor = Cursors.Hand, FontWeight = FontWeights.SemiBold };
            run.MouseLeftButtonDown += (_, e) =>
            {
                Navigate?.Invoke(name);
                e.Handled = true;
            };
            return run;
        }

        private static Brush Frozen(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }
    }
}
