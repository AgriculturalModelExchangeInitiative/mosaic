using System;
using System.Collections.Generic;
using System.Linq;
using Mosaic.Kiosk;
using Mosaic.Orchestration;

namespace Mosaic.Outputs.Declared
{
    /// <summary>A finished run as the outputs read it: the kiosk at the end of each step, and the step the crop reached each moment at.</summary>
    public sealed class OutputRun
    {
        private readonly IReadOnlyList<DictionaryKiosk> _steps;
        private readonly Dictionary<DateTime, int> _stepOn = new();
        private readonly Dictionary<string, DateTime?> _dates = new(StringComparer.Ordinal);
        private readonly Dictionary<OutputExpression, object> _once = new();
        private readonly Mosaic.Simulation.Run _run;

        public OutputRun(string name, IReadOnlyList<DictionaryKiosk> steps, Mosaic.Simulation.Run run = null)
        {
            (Name, _steps, _run) = (name, steps, run);
            for (int step = 0; step < steps.Count; step++)
                if (On(step) is { } date) _stepOn[date.Date] = step;
            SoilLayers = steps.Count > 0 && steps[^1].TryGet<int>(SimulationVariables.Soil.LayerCount, out var count) ? count : 0;
        }

        public string Name { get; }

        /// <summary>The steps kept, the state the run starts from first.</summary>
        public int Steps => _steps.Count;

        public int SoilLayers { get; }

        public DateTime? On(int step) => _steps[step].TryGet<DateTime>(SimulationVariables.Time.CurrentDate, out var date) ? date : null;

        public DateTime? DateOf(string moment) =>
            _dates.TryGetValue(moment, out var known) ? known : _dates[moment] = _steps.Count == 0 ? null : StageDates.Of(_steps[^1], moment);

        public int? StepOf(string moment) => DateOf(moment) is { } date && _stepOn.TryGetValue(date.Date, out var step) ? step : null;

        /// <summary>The step of a date, null when the run did not go through it.</summary>
        public int? StepOn(DateTime date) => _stepOn.TryGetValue(date.Date, out var step) ? step : null;

        /// <summary>A variable at the end of a step: a number, a list of numbers, or what it holds; null while nobody has written it.</summary>
        public object Read(int step, string key) =>
            !_steps[step].TryGet<object>(key, out var value) ? null : value switch
            {
                double number => double.IsFinite(number) ? number : null,
                int whole => (double)whole,
                bool flag => flag ? 1.0 : 0.0,
                IEnumerable<double> list => list as double[] ?? list.ToArray(),
                _ => value,
            };

        /// <summary>What the run was given (<see cref="RunFacts"/>).</summary>
        public object Fact(string name) => _run == null ? null : RunFacts.All[name].Of(_run);

        /// <summary>What does not depend on the step is computed once.</summary>
        public object Once(OutputExpression expression, Func<object> compute) =>
            _once.TryGetValue(expression, out var known) ? known : _once[expression] = compute();
    }
}
