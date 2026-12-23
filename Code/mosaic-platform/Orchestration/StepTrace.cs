using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Mosaic.Kiosk;

namespace Mosaic.Orchestration
{
    /// <summary>
    /// The step of a simulation, as it ran: <c>Steps/&lt;treatment&gt;.steps.txt</c> beside the other pages. One row a step; the
    /// columns follow the step's order, component by component — the component's state (<c>ran</c>, or the condition that held it
    /// back: <c>waits for phenology.emergence_reached</c>, <c>past phenology.anthesis_reached</c>), then every variable it
    /// writes, as the step left it.
    ///
    /// <para><b>One file for what three told in pieces</b>: the order the plan derives (written once, on one line, at the
    /// head), the components' values (what <c>output-modules.csv</c> held) and which of them fired (what <c>output-calls</c>
    /// held). The order is the same every step; what changes is which components fire, and what they write.</para>
    ///
    /// <para>Step zero, frozen before any component ran, has no row. Lines starting with <c>#</c> are the file's head, which
    /// a table reader skips.</para>
    /// </summary>
    public static class StepTrace
    {
        public const string Extension = ".steps.txt", FolderName = "Steps";

        /// <summary>What a component that ran says.</summary>
        public const string Ran = "ran";

        private const string OrderPrefix = "# order: ";

        private static StreamWriter _writer;
        private static bool _opened;
        private static List<(string Name, string[] Calls, string[] Keys)> _components;

        /// <summary>A run starts: its first step opens a new file.</summary>
        public static void NewRun()
        {
            EndRun();
            _opened = false;
            _components = null;
        }

        /// <summary>A run ends, or stops on an error: its file is written out and closed.</summary>
        public static void EndRun()
        {
            try { _writer?.Dispose(); }
            catch (Exception) { }
            _writer = null;
        }

        /// <summary>The file a treatment's step goes to, in the run's output directory.</summary>
        public static string PathOf(string directory, string treatment) =>
            Path.Combine(directory, FolderName, DeclaredStep.FileNameOf(treatment) + Extension);

        /// <summary>The step just run, as one row. Nothing for step zero, nor for a run with no output directory.</summary>
        public static void Record(IReadOnlyList<ComponentCall> calls, IReadOnlyList<string> thisStep, DictionaryKiosk kiosk)
        {
            var directory = Mosaic.Outputs.OutputTree.PlanDirectory;
            if (string.IsNullOrEmpty(directory) || calls == null || thisStep == null) return;

            try
            {
                if (!_opened)
                {
                    _opened = true;
                    _components = Components(calls);
                    var label = string.IsNullOrWhiteSpace(DeclaredStep.RunLabel) ? "simulation" : DeclaredStep.RunLabel.Trim();
                    var path = PathOf(directory, label);
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    var head = new StringBuilder()
                        .Append("# MOSAIC · the steps of ").Append(label)
                        .Append(": one row a step; the components in the step's order, each its state, then what it wrote").Append(Environment.NewLine)
                        .Append(OrderPrefix).Append(string.Join(" > ", _components.Select(m => m.Name))).Append(Environment.NewLine)
                        .Append("date");
                    foreach (var (name, _, keys) in _components)
                    {
                        head.Append('\t').Append(name);
                        foreach (var key in keys) head.Append('\t').Append(key);
                    }
                    _writer = DeclaredStep.Open(path, head.Append(Environment.NewLine).ToString());
                }
                if (_writer == null) return;

                var why = calls.Select((c, i) => (c.Component.ComponentId, Why: i < thisStep.Count ? thisStep[i] : null))
                    .GroupBy(c => c.ComponentId, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.First().Why, StringComparer.Ordinal);

                var row = new StringBuilder();
                row.Append(kiosk.TryGet<DateTime>(SimulationVariables.Time.CurrentDate, out var step)
                    ? step.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    : "");
                foreach (var (_, unitCalls, keys) in _components)
                {
                    // a composition ran when one of its units did; it waited on its first unit's reason otherwise
                    var reasons = unitCalls.Select(c => why.TryGetValue(c, out var w) ? w : null).ToList();
                    row.Append('\t').Append(reasons.Any(r => r == null) ? Ran : reasons.First());
                    foreach (var key in keys)
                    {
                        row.Append('\t');
                        if (kiosk.TryGet<object>(key, out var value)) DeclaredStep.Cell(row, value, "G10");
                    }
                }
                _writer.Write(row.Append(Environment.NewLine));
            }
            catch (Exception e)
            {
                // the step's file must not be what takes a run down; it says why it stopped instead
                try { File.WriteAllText(Path.Combine(directory, "output-day-error.txt"), e.ToString()); }
                catch (Exception) { }
            }
        }

        /// <summary>
        /// The step's components as the plan shows them — a composition as one component, its units' calls under it —, in the
        /// order they run, each with the variables it writes.
        /// </summary>
        private static List<(string, string[], string[])> Components(IReadOnlyList<ComponentCall> calls)
        {
            var map = DeclaredStep.Running?.Map;
            if (map != null)
                return map.Components
                    .Select(m => (m.Name,
                                  m.Declaration.Called.Select(d => d.Name).ToArray(),
                                  m.Declaration.Outputs.Where(k => !string.IsNullOrWhiteSpace(k)).Distinct().ToArray()))
                    .ToList();
            return calls.Select(c => (c.Component.ComponentId, new[] { c.Component.ComponentId }, c.Writes.Select(v => v.Key).ToArray())).ToList();
        }

        // ------------------------------------------------------------------ reading it back

        /// <summary>A component of the step, as the file lays it out: its state column, then its variables'.</summary>
        public sealed record StepComponent(string Name, int StateColumn, IReadOnlyList<(string Key, int Column)> Variables);

        /// <summary>A step file read back: the components in their order, and the steps, cell by cell.</summary>
        public sealed record StepFile(string Path, IReadOnlyList<StepComponent> Components, IReadOnlyList<string[]> Steps)
        {
            public string DateOf(int step) => Steps[step].ElementAtOrDefault(0) ?? "";

            /// <summary>Why the component waited that step; null when it ran.</summary>
            public string WhyNot(int step, StepComponent component)
            {
                var state = Steps[step].ElementAtOrDefault(component.StateColumn) ?? "";
                return state == Ran || state.Length == 0 ? null : state;
            }

            public string Value(int step, int column) => Steps[step].ElementAtOrDefault(column) ?? "";
        }

        /// <summary>A step file, read; null when it is not one.</summary>
        public static StepFile Read(string path)
        {
            try
            {
                var lines = File.ReadAllLines(path);
                var order = lines.FirstOrDefault(l => l.StartsWith(OrderPrefix, StringComparison.Ordinal));
                var header = lines.FirstOrDefault(l => !l.StartsWith("#", StringComparison.Ordinal));
                if (order == null || header == null) return null;
                var names = new HashSet<string>(order.Substring(OrderPrefix.Length).Split(" > "), StringComparer.Ordinal);
                var cells = header.Split('\t');

                var components = new List<StepComponent>();
                string current = null;
                int state = -1;
                var variables = new List<(string, int)>();
                void Close()
                {
                    if (current != null) components.Add(new StepComponent(current, state, variables.ToList()));
                    variables.Clear();
                }
                for (int i = 1; i < cells.Length; i++)
                {
                    if (names.Contains(cells[i]))
                    {
                        Close();
                        current = cells[i];
                        state = i;
                    }
                    else variables.Add((cells[i], i));
                }
                Close();

                var steps = lines.SkipWhile(l => l != header).Skip(1).Where(l => l.Length > 0).Select(l => l.Split('\t')).ToList();
                return new StepFile(path, components, steps);
            }
            catch (Exception) { return null; }
        }
    }
}
