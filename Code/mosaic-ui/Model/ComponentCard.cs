using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Mosaic.Orchestration;
using Mosaic.Registry;

namespace Mosaic.Ui
{
    /// <summary>
    /// A component as the model's definition shows it beside the schema, to look at, not to edit: where it stands and
    /// when it runs, what it reads and from whom, what it writes and for whom, its parameters. Its definition — the
    /// sheet that edits it — opens over the page.
    /// </summary>
    public sealed class ComponentCard : ScrollViewer
    {
        private static readonly Brush Ink = Frozen(0x22, 0x22, 0x22);
        private static readonly Brush Faint = Frozen(0x6B, 0x6B, 0x76);
        private static readonly Brush Red = Frozen(0xB9, 0x1C, 0x1C);
        private static readonly Brush Ocre = Frozen(0x92, 0x40, 0x0E);
        private static readonly Brush Link = Frozen(0x25, 0x63, 0xEB);
        private static readonly FontFamily Mono = new("Consolas");

        private readonly StackPanel _content = new() { Margin = new Thickness(4, 0, 8, 12) };

        /// <summary>“Define the component…”: its sheet, over the page.</summary>
        public event Action Define;

        /// <summary>Another component named on the card, clicked: chosen.</summary>
        public event Action<string> Navigate;

        /// <summary>Its state chip clicked: its order check, on the right.</summary>
        public event Action OpenCheck;

        /// <summary>The project's component selection, which sets the options of the model the component reads.</summary>
        public ComponentBench Bench { get; set; }

        public ComponentCard()
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            Content = _content;
            Empty();
        }

        /// <summary>Nothing chosen: what to choose.</summary>
        private void Empty() =>
            _content.Children.Add(new TextBlock
            {
                Text = "Select a component or a category", Foreground = Faint, FontSize = 14,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 60, 0, 0),
            });

        /// <summary>The component as the step places it; its edit for what the step cannot say (its problems).</summary>
        public void Show(ComponentMap map, Component component, ComponentEdit edit)
        {
            _content.Children.Clear();
            if (edit == null && component == null)
            {
                Empty();
                return;
            }
            var name = component?.Name ?? edit.Name;

            // who it is: its name, then chips for its package, its category, its place in the step, when it runs
            _content.Children.Add(CardLook.Title(name));
            var chips = CardLook.Chips();
            var packageComponent = component?.PackageComponent ?? edit?.Declaration.PackageComponent ?? "";
            if (packageComponent.Length > 0) chips.Children.Add(CardLook.Chip(packageComponent, mono: true, tip: "The package it calls"));
            var declared = component?.Declaration ?? edit?.Declaration;
            if (!string.IsNullOrWhiteSpace(declared?.Unit)) chips.Children.Add(CardLook.Chip("unit " + declared.Unit, mono: true));
            if (declared?.IsArbitrator == true) chips.Children.Add(CardLook.Chip("arbitrator", fill: CardLook.AccentFill, ink: CardLook.Link));
            var group = component != null ? StepGrid.CategoryOf(component) : (edit?.Declaration.Category ?? "").Trim();
            if (group.Length > 0) chips.Children.Add(CardLook.Chip(group, dot: StepGrid.ColourOf(group), tip: "The category of its package"));
            chips.Children.Add(component != null
                ? CardLook.Chip($"#{component.Index + 1}", tip: component.InCycle
                    ? "Its number in the step: none yet, it waits for a loop"
                    : $"Its number in the step. Level {component.Level}: components of one level do not depend on each other")
                : CardLook.Chip("off the step", ink: CardLook.Faint));
            if (component?.Window != null)
                chips.Children.Add(CardLook.Chip("runs " + component.Window, fill: CardLook.AccentFill, ink: CardLook.Link));
            if ((component?.Declaration ?? edit?.Declaration)?.ByTheHour == true)
                chips.Children.Add(CardLook.Chip("hourly", fill: CardLook.AccentFill, ink: CardLook.Link, tip: "Called once a step, it computes hour by hour, on the step's hourly values"));
            // its state in the order check, the worst of what it found: a click opens the check
            var state = OrderCheck.Of(map).StateOf(component);
            if (component != null)
            {
                var chip = CardLook.Chip(state switch { OrderSeverity.Fix => "To fix", OrderSeverity.Check => "To check", _ => "Valid" },
                    fill: state switch { OrderSeverity.Fix => CardLook.RedFill, OrderSeverity.Check => CardLook.AmberFill, _ => null },
                    ink: state switch { OrderSeverity.Fix => CardLook.RedInk, OrderSeverity.Check => CardLook.AmberInk, _ => null },
                    tip: "Its order check: open it (Ctrl+K)");
                chip.Cursor = Cursors.Hand;
                chip.MouseLeftButtonDown += (_, e) =>
                {
                    OpenCheck?.Invoke();
                    e.Handled = true;
                };
                chips.Children.Add(chip);
            }
            _content.Children.Add(chips);

            var define = ButtonLook.Command("\uE70F", "Define the component", () => Define?.Invoke(), "Its inputs, outputs and parameters, in a tab of their own");
            define.HorizontalAlignment = HorizontalAlignment.Left;
            define.Margin = new Thickness(0, 0, 0, 4);
            _content.Children.Add(define);

            if (component == null) return;

            // what it reads: from the components of the step, this step or the previous step; then what comes from outside
            // the stage flags its window reads are its window, said above: not inputs
            var read = component.Inputs.Where(l => !l.Activation && l.Kind is LinkKind.ThisStep or LinkKind.PreviousStep or LinkKind.Initial && l.From.Count > 0).ToList();
            var outside = component.Inputs.Where(l => l.Kind == LinkKind.Exogenous).Select(l => l.Key).Distinct().ToList();
            var bySimulation = component.Inputs.Where(l => l.Kind == LinkKind.Simulation).Select(l => l.Key).Distinct().ToList();
            var defaulted = component.Declaration.Called.SelectMany(d => d.Inputs.Where(i => i.Defaulted)).ToList();
            Section($"Reads  {read.Select(l => l.Key).Distinct().Count() + outside.Count + bySimulation.Count + defaulted.Count}");
            foreach (var bySource in read.GroupBy(l => l.From[0].Name).OrderBy(g => g.Min(l => l.From[0].Index)))
            {
                Source(bySource.Key, bySource.First().From[0]);
                // component to component: the writer's variable, and under which name this one takes it; the key in the tooltip
                foreach (var link in bySource.OrderBy(l => VarOf(l.From[0], l.Key), StringComparer.Ordinal))
                {
                    var theirs = VarOf(link.From[0], link.Key);
                    var mine = link.Declared?.Var;
                    var line = VarLine(theirs, link.Key, 13);
                    if (!string.IsNullOrWhiteSpace(mine) && mine != theirs)
                        line.Inlines.Add(new Run($"   as {mine}") { Foreground = Faint, FontFamily = Mono, FontSize = 11 });
                    var note = link.Kind == LinkKind.PreviousStep ? "yesterday" : link.Kind == LinkKind.Initial ? "at Init" : null;
                    if (note != null) line.Inlines.Add(CardLook.Tag(note, warm: note == "yesterday"));
                }
            }
            if (bySimulation.Count > 0)
            {
                Source("simulation", null);
                foreach (var key in bySimulation.OrderBy(k => k, StringComparer.Ordinal)) Key(key, null);
            }
            if (outside.Count > 0)
            {
                Source("no source: from outside the step", null);
                foreach (var key in outside.OrderBy(k => k, StringComparer.Ordinal)) Key(key, null);
            }
            if (defaulted.Count > 0)
            {
                Source("no source: the package's default", null);
                foreach (var input in defaulted.OrderBy(i => i.HeldFrom, StringComparer.Ordinal)) Key(input.HeldFrom, "default " + input.Value);
            }

            // what it writes, and who reads it
            Section($"Writes  {component.Outputs.Count}");
            foreach (var output in component.Outputs.OrderBy(o => VarOf(component, o.Key), StringComparer.Ordinal))
            {
                var line = VarLine(VarOf(component, output.Key), output.Key);
                if (output.ReadBy.Count == 0)
                {
                    // read by no component of the step: greyed as a whole, so that the links stand out
                    foreach (var run in line.Inlines.OfType<Run>()) run.Foreground = Faint;
                    line.Inlines.Add(new Run("   no reader") { Foreground = Faint, FontSize = 11 });
                }
                else
                {
                    line.Inlines.Add(new Run("   → ") { Foreground = Faint });
                    bool first = true;
                    foreach (var reader in output.ReadBy.OrderBy(r => r.Index))
                    {
                        if (!first) line.Inlines.Add(new Run(", ") { Foreground = Faint });
                        line.Inlines.Add(Named(reader.Name));
                        first = false;
                    }
                }
                if (output.AlsoWrittenBy.Count > 0)
                    line.Inlines.Add(CardLook.Tag($"written by {output.AlsoWrittenBy.Count + 1} components"));
            }

            // an arbitrator: its rounds, each its rule, its demands by priority and its sources
            if (component.Declaration.IsArbitrator)
            {
                Section($"Allocations  {component.Declaration.Rounds.Count}");
                foreach (var round in component.Declaration.Rounds)
                {
                    var head = CardLook.Line(0, 6);
                    head.Inlines.Add(new Run(round.Name) { Foreground = Ink, FontWeight = FontWeights.SemiBold });
                    head.Inlines.Add(CardLook.Tag(round.Rule, warm: false));
                    _content.Children.Add(head);
                    Ranked("demands", round.Demands);
                    Ranked("sources", round.Sources);
                }
            }


            var parameters = component.Declaration.Parameters;
            var options = parameters.Where(p => p.Source == ParameterSource.Project && ProjectOptions.IsOption(p.Reference)).ToList();
            Section($"Parameters  {parameters.Count}");
            // a package's parameters say their unit before “_”: one row of chips per unit, its name above it
            foreach (var byUnit in parameters.Except(options).GroupBy(p => p.Name.Contains('_') ? p.Name[..p.Name.IndexOf('_')] : ""))
            {
                if (byUnit.Key.Length > 0)
                    _content.Children.Add(new TextBlock { Text = byUnit.Key, FontSize = 11.5, Foreground = Faint, Margin = new Thickness(0, 4, 0, 3) });
                var row = CardLook.Chips();
                row.Margin = new Thickness(0, 0, 0, 2);
                foreach (var parameter in byUnit)
                    row.Children.Add(CardLook.Chip(byUnit.Key.Length > 0 ? parameter.Name[(byUnit.Key.Length + 1)..] : parameter.Name, mono: true, ink: CardLook.Ink));
                _content.Children.Add(row);
            }

            // the options of the model it reads, with what a run of the project gives them: the .model.xml's, else faint
            if (options.Count > 0)
            {
                var row = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 3) };
                row.Inlines.Add(new Run("project options  ") { Foreground = Faint, FontWeight = FontWeights.SemiBold });
                for (int i = 0; i < options.Count; i++)
                {
                    var option = ProjectOptions.NameOf(options[i].Reference);
                    var set = Bench?.OptionOf(option) ?? "";
                    if (i > 0) row.Inlines.Add(new Run(", ") { Foreground = Faint });
                    row.Inlines.Add(new Run($"{option} = {(set.Length > 0 ? set : ProjectOptions.Without(option))}")
                    {
                        FontFamily = Mono, Foreground = set.Length > 0 ? Ink : Faint,
                    });
                }
                row.ToolTip = "Set in the project's .model.xml, otherwise (pale) the default. They are changed on the Parameters page.";
                _content.Children.Add(row);
            }
        }

        private void Section(string title) => _content.Children.Add(CardLook.Section(title));

        /// <summary>A round's keys, in their order: “a &gt; b &gt; c”.</summary>
        private void Ranked(string what, IReadOnlyList<string> keys)
        {
            var line = CardLook.Line(13);
            line.Inlines.Add(new Run(what + "  ") { Foreground = Faint });
            for (int i = 0; i < keys.Count; i++)
            {
                if (i > 0) line.Inlines.Add(new Run("  >  ") { Foreground = Faint });
                CardLook.Key(line.Inlines, keys[i]);
            }
            if (keys.Count == 0) line.Inlines.Add(new Run("none") { Foreground = Faint });
            _content.Children.Add(line);
        }

        /// <summary>Where what follows comes from: a component of the step, which chooses it when clicked, or the simulation, or outside.</summary>
        private void Source(string name, Component component)
        {
            var line = CardLook.Line(0, 6);
            line.FontSize = 12;
            if (component == null) line.Inlines.Add(new Run(name) { Foreground = Faint, FontStyle = FontStyles.Italic });
            else
            {
                line.Inlines.Add(new InlineUIContainer(new System.Windows.Shapes.Ellipse
                {
                    Width = 7, Height = 7, Fill = new SolidColorBrush(StepGrid.ColourOf(StepGrid.CategoryOf(component))), Margin = new Thickness(0, 0, 6, 1),
                }) { BaselineAlignment = BaselineAlignment.Center });
                line.Inlines.Add(Named(name));
            }
            _content.Children.Add(line);
        }

        private void Key(string key, string note)
        {
            var line = KeyLine(key, indent: 13);
            if (note != null) line.Inlines.Add(CardLook.Tag(note, warm: note == "yesterday"));
        }

        /// <summary>
        /// The package's name for a key a component writes — its output's variable (<c>&lt;out key var&gt;</c>), a unit's when
        /// the component is a composition —; the key itself when none says it.
        /// </summary>
        private static string VarOf(Component writer, string key)
        {
            if (writer.Declaration.OutputVariables.TryGetValue(key, out var variable) && !string.IsNullOrWhiteSpace(variable)) return variable;
            foreach (var unit in writer.Declaration.Called)
                if (unit.OutputVariables.TryGetValue(key, out variable) && !string.IsNullOrWhiteSpace(variable)) return variable;
            return key;
        }

        /// <summary>A variable by the package's name; the kiosk key it travels by in the tooltip, out of sight.</summary>
        private TextBlock VarLine(string text, string key, double indent = 0)
        {
            var line = CardLook.Line(indent);
            line.Inlines.Add(new Run(text) { FontFamily = Mono, Foreground = Ink });
            line.ToolTip = "kiosk key: " + key;
            _content.Children.Add(line);
            return line;
        }

        private TextBlock KeyLine(string key, double indent = 0)
        {
            var line = CardLook.Line(indent);
            CardLook.Key(line.Inlines, key);
            _content.Children.Add(line);
            return line;
        }

        /// <summary>A component's name that chooses it when clicked.</summary>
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
