using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Mosaic.Kiosk;

namespace Mosaic.Outputs.Declared
{
    /// <summary>What is wrong with an output, in words for whoever wrote it.</summary>
    public sealed class OutputException : Exception
    {
        public OutputException(string message) : base(message) { }
    }

    /// <summary>Where a value is asked for: a step of the run, and a band of soil when the table has one row per layer.</summary>
    public readonly record struct OutputPlace(int Step, ReportingBand Band = null);

    /// <summary>
    /// What stands on the right of a column: a variable of the kiosk, or a calculation on some. Its value is a number, the
    /// list a variable holds, a date — or null: not written yet, a moment the crop never reached.
    /// </summary>
    public abstract class OutputExpression
    {
        public MeasureUnit Unit { get; protected init; } = MeasureUnit.None;

        /// <summary>The same whatever the step it is asked at: a value at a moment, or between two.</summary>
        public bool Timeless { get; protected init; }

        /// <summary>Read off the end of one step alone: no moment, no step before.</summary>
        public virtual bool InOneStep => false;

        /// <summary>What a cell holds: a number, a date or a text.</summary>
        public virtual Type Holds => typeof(double);

        public object Value(OutputRun run, OutputPlace at) =>
            Timeless && at.Band == null ? run.Once(this, () => Compute(run, at)) : Compute(run, at);

        protected abstract object Compute(OutputRun run, OutputPlace at);

        /// <summary>The value when it is one number, null when there is none; a list is refused, with what to write instead.</summary>
        /// <summary>What the right value is multiplied by to be in the unit of the left one, and the unit of both together.</summary>
        internal static double Together(OutputExpression left, OutputExpression right, string verb, out MeasureUnit unit)
        {
            // a number written without a unit is in the unit of what it is put beside
            unit = left is Constant { Unit.IsNone: true } ? right.Unit : left.Unit;
            if (left is Constant { Unit.IsNone: true } || right is Constant { Unit.IsNone: true }) return 1.0;
            return right.Unit.To(left.Unit) ?? throw new OutputException(
                $"“{left}” is in {Said(left.Unit)} and “{right}” in {Said(right.Unit)}: they cannot be {verb}");
        }

        private static string Said(MeasureUnit unit) => unit.ToString() is { Length: > 0 } text ? text : "no unit";

        internal double? Number(OutputRun run, OutputPlace at, string instead) => Value(run, at) switch
        {
            null => null,
            double number => number,
            double[] => throw new OutputException($"“{this}” is a list: write “{instead}”"),
            var other => throw new OutputException($"“{this}” is not a number but {other}"),
        };
    }

    /// <summary>A variable of the kiosk, as its component leaves it at the end of the step.</summary>
    public sealed class KioskValue : OutputExpression
    {
        private readonly string _key;

        public KioskValue(string key, MeasureUnit unit) => (_key, Unit) = (key, unit);

        public override bool InOneStep => true;

        protected override object Compute(OutputRun run, OutputPlace at) => run.Read(at.Step, _key);

        public override string ToString() => _key;
    }

    public sealed class Constant : OutputExpression
    {
        private readonly double _value;

        public Constant(double value, MeasureUnit unit = null) => (_value, Unit, Timeless) = (value, unit ?? MeasureUnit.None, true);

        public double Amount => _value;

        public override bool InOneStep => true;

        protected override object Compute(OutputRun run, OutputPlace at) => _value;

        public override string ToString() => (_value.ToString(CultureInfo.InvariantCulture) + " " + Unit).TrimEnd();
    }

    /// <summary>What the run was given: <c>run.site</c>, <c>run.cultivar</c>, <c>run.sowing_density</c> (<see cref="RunFacts"/>).</summary>
    public sealed class RunFact : OutputExpression
    {
        private readonly string _name;

        public RunFact(string name, MeasureUnit unit, Type holds) => (_name, Unit, Holds, Timeless) = (name, unit, holds, true);

        public override Type Holds { get; }
        public override bool InOneStep => true;

        protected override object Compute(OutputRun run, OutputPlace at) => run.Fact(_name);

        public override string ToString() => _name;
    }

    /// <summary>Two values and + - * /. Units multiply and divide with the values; added ones have to measure the same thing.</summary>
    public sealed class Operation : OutputExpression
    {
        private readonly OutputExpression _left, _right;
        private readonly char _sign;
        private readonly double _rightInLeft = 1.0;

        public Operation(OutputExpression left, char sign, OutputExpression right)
        {
            (_left, _sign, _right, Timeless) = (left, sign, right, left.Timeless && right.Timeless);
            if (sign is '*' or '/') Unit = left.Unit.Times(right.Unit, sign == '*' ? 1 : -1);
            else
            {
                _rightInLeft = Together(left, right, sign == '+' ? "added" : "subtracted", out var unit);
                Unit = unit;
            }
        }

        public override bool InOneStep => _left.InOneStep && _right.InOneStep;

        protected override object Compute(OutputRun run, OutputPlace at)
        {
            object left = Numbers(_left, run, at), right = Numbers(_right, run, at);
            if (left is null || right is null) return null;
            if (left is double a && right is double b) return Of(a, b);

            double[] la = left as double[], lb = right as double[];
            if (la != null && lb != null && la.Length != lb.Length)
                throw new OutputException($"“{_left}” has {la.Length} values and “{_right}” {lb.Length}");
            return Enumerable.Range(0, (la ?? lb).Length)
                .Select(i => Of(la != null ? la[i] : (double)left, lb != null ? lb[i] : (double)right) ?? double.NaN).ToArray();
        }

        private static object Numbers(OutputExpression part, OutputRun run, OutputPlace at)
        {
            var value = part.Value(run, at);
            return value is null or double or double[] ? value : throw new OutputException($"“{part}” is not a number but {value}");
        }

        private double? Of(double a, double b)
        {
            double value = _sign switch { '+' => a + b * _rightInLeft, '-' => a - b * _rightInLeft, '*' => a * b, _ => a / b };
            return double.IsFinite(value) ? value : null;
        }

        public override string ToString() => $"({_left} {_sign} {_right})";
    }

    public enum Aggregation { Sum, Mean, Min, Max }

    /// <summary>
    /// <c>sum of</c>, <c>mean of</c>, <c>min of</c>, <c>max of</c>. Over a <see cref="Window"/> of steps: “from A to B”, the steps
    /// after A up to and including B, so that sowing to anthesis and anthesis to maturity make sowing to maturity; “between A and
    /// B”, both included. Without a window, over the list the variable holds: the whole of it, or the part inside the row's soil
    /// layer. With the first moment alone, over the steps since, up to the row's: what has fallen since sowing.
    /// </summary>
    public sealed class Aggregate : OutputExpression
    {
        private readonly Aggregation _how;
        private readonly OutputExpression _of;
        private readonly Window _over;

        public Aggregate(Aggregation how, OutputExpression of, Window over = null)
        {
            (_how, _of, _over) = (how, of, over);
            // what is gained per day, added up over the steps, is a quantity; how far past a threshold, the degree-days
            Unit = over == null || how != Aggregation.Sum ? of.Unit : of is Excess ? of.Unit.Times(MeasureUnit.Day) : of.Unit.OverADay();
            Timeless = over is { Closed: true } || (over == null && of.Timeless);
        }

        public override bool InOneStep => _over == null && _of.InOneStep;

        protected override object Compute(OutputRun run, OutputPlace at) => _over == null ? OverList(run, at) : OverSteps(run, at);

        private object OverSteps(OutputRun run, OutputPlace at)
        {
            if (_over.Steps(run, at) is not var (first, last)) return null;
            // from the very step it starts from: nothing has been added yet
            if (_how == Aggregation.Sum && last < first) return 0.0;
            var values = new List<(double, double)>();
            for (int step = first; step <= last; step++)
                if (_of.Number(run, at with { Step = step }, $"{Word} of (sum of {_of}) {_over}") is { } value)
                    values.Add((value, 1.0));
            return Of(values);
        }

        private object OverList(OutputRun run, OutputPlace at)
        {
            switch (_of.Value(run, at))
            {
                case null: return null;
                // no leaf yet: the leaves weigh nothing, but have no mean
                case double[] { Length: 0 } when _how == Aggregation.Sum: return 0.0;
                case double[] list when at.Band == null: return Of(list.Select(v => (v, 1.0)).ToList());
                case double[] list:
                    if (list.Length != run.SoilLayers) throw new OutputException($"“{_of}” has {list.Length} values, the soil {run.SoilLayers} layers");
                    return Of(Enumerable.Range(at.Band.FirstSubLayer, at.Band.LastSubLayer - at.Band.FirstSubLayer + 1)
                                        .Select(i => (list[i], at.Band.WeightOf(i))).ToList());
                default: throw new OutputException($"“{_of}” is one value a step: say between which moments, “{Word} of {_of} from … to …”");
            }
        }

        private object Of(List<(double Value, double Weight)> values)
        {
            values.RemoveAll(v => double.IsNaN(v.Value) || v.Weight == 0);
            if (values.Count == 0) return null;
            return _how switch
            {
                Aggregation.Sum => values.Sum(v => v.Value * v.Weight),
                Aggregation.Mean => values.Sum(v => v.Value * v.Weight) / values.Sum(v => v.Weight),
                Aggregation.Min => values.Min(v => v.Value),
                _ => values.Max(v => v.Value),
            };
        }

        private string Word => _how.ToString().ToLowerInvariant();

        public override string ToString() => $"{Word} of {_of}" + (_over == null ? "" : $" {_over}");
    }

    /// <summary>
    /// One end of a <see cref="Window"/>: a moment of the stage calendar, or a moment shifted by so many days or so much of the
    /// window's clock (<c>300 °C d before Anthesis</c>, <c>10 days after Anthesis</c>).
    /// </summary>
    public sealed class Bound
    {
        private readonly Constant _shift;
        private readonly bool _days, _before;
        private double _by;          // the shift, signed, in days or in the clock's unit
        private bool _inDays;

        public Bound(string moment) => Moment = moment;

        public Bound(string moment, Constant shift, bool days, bool before) => (Moment, _shift, _days, _before) = (moment, shift, days, before);

        public string Moment { get; }

        public bool Shifted => _shift != null;

        /// <summary>What the shift is counted in: days, or the window's clock.</summary>
        internal void CountedOn(OutputExpression clock)
        {
            if (_shift == null) return;
            double sign = _before ? -1 : 1;
            if (_days)
            {
                if (!_shift.Unit.IsNone) throw new OutputException($"“{this}”: a number of days has no other unit");
                (_by, _inDays) = (sign * _shift.Amount, true);
            }
            else if (_shift.Unit.IsNone) throw new OutputException($"“{this}”: say the unit of {_shift}, “days” or the unit of the clock (“°C d”)");
            else if (_shift.Unit.To(MeasureUnit.Day) is { } inDays) (_by, _inDays) = (sign * _shift.Amount * inDays, true);
            else if (clock == null)
                throw new OutputException($"“{this}”: say which variable counts the {_shift.Unit}, “… on development_time”");
            else _by = sign * _shift.Amount * (_shift.Unit.To(clock.Unit) ?? throw new OutputException(
                $"“{this}”: {_shift} is not in the unit of {clock} ({(clock.Unit.IsNone ? "no unit" : clock.Unit.ToString())})"));
        }

        /// <summary>
        /// The step of this end, null when the run never got there. The first end of a window is the first step the clock
        /// reaches; the last end, the last step before the clock passes it, once the clock has passed it: a window the run
        /// ends inside is not a window.
        /// </summary>
        internal int? Step(OutputRun run, bool first, OutputExpression clock)
        {
            if (run.StepOf(Moment) is not { } anchor) return null;
            if (_shift == null) return anchor;
            if (_inDays) return run.DateOf(Moment) is { } date ? run.StepOn(date.Date.AddDays(_by)) : null;

            double? Clock(int step) => clock.Number(run, new OutputPlace(step), $"{clock} (a number each step)");
            if (Clock(anchor) is not { } origin) return null;
            var target = origin + _by;
            int? last = null;
            for (int step = 0; step < run.Steps; step++)
            {
                if (Clock(step) is not { } now) continue;
                if (first)
                {
                    // the clock already past it when the run starts: the window began before the run
                    if (last == null && now > target) return null;
                    if (now >= target) return step;
                    last = step;
                }
                else if (now <= target) last = step;
                else return last;
            }
            return null;
        }

        public override string ToString() => _shift == null ? Moment : $"{_shift}{(_days ? " days" : "")} {(_before ? "before" : "after")} {Moment}";
    }

    /// <summary>
    /// Which steps a calculation is over: <c>from A to B</c> (after A, up to and including B), <c>from A</c> (after A, up to
    /// the row's step), <c>between A and B</c> (both included); measured <c>on</c> a clock when an end is shifted in its unit.
    /// The same window, named once (<c>window flowering = …</c>), is <c>over flowering</c>.
    /// </summary>
    public sealed class Window
    {
        private readonly Bound _from, _to;
        private readonly bool _between;
        private readonly OutputExpression _clock;

        public Window(Bound from, Bound to, bool between, OutputExpression clock)
        {
            (_from, _to, _between, _clock) = (from, to, between, clock);
            if (clock != null && !from.Shifted && to is not { Shifted: true })
                throw new OutputException($"“on {clock}” measures a shift, “300 °C d before …”: no end of “{this}” is shifted");
            from.CountedOn(clock);
            to?.CountedOn(clock);
        }

        private Window(Window of, string name) => (_from, _to, _between, _clock, Name) = (of._from, of._to, of._between, of._clock, name);

        public Window Named(string name) => new(this, name);

        public string Name { get; }

        /// <summary>Both ends are moments: the same whatever the row.</summary>
        public bool Closed => _to != null;

        /// <summary>The first and last steps, both included; null when an end was never reached.</summary>
        public (int First, int Last)? Steps(OutputRun run, OutputPlace at)
        {
            if (_from.Step(run, first: true, _clock) is not { } first) return null;
            int last;
            if (_to == null) last = at.Step;
            else if (_to.Step(run, first: false, _clock) is { } end) last = end;
            else return null;
            return (_between ? first : first + 1, last);
        }

        public override string ToString() => Name != null ? $"over {Name}"
            : (_between ? $"between {_from} and {_to}" : $"from {_from}" + (_to == null ? "" : $" to {_to}")) + (_clock == null ? "" : $" on {_clock}");
    }

    /// <summary><c>x above 30 °C</c>, <c>below</c>, <c>at least</c>, <c>at most</c>: whether a step's value passes a threshold.</summary>
    public sealed class Condition
    {
        private readonly OutputExpression _of, _threshold;
        private readonly string _how;
        private readonly double _thresholdInOf;

        public Condition(OutputExpression of, string how, OutputExpression threshold)
        {
            (_of, _how, _threshold) = (of, how, threshold);
            _thresholdInOf = Threshold.InUnitOf(of, threshold);
        }

        public bool? Holds(OutputRun run, int step)
        {
            var at = new OutputPlace(step);
            if (_of.Number(run, at, $"min of {_of}") is not { } x || _threshold.Number(run, at, $"{_threshold}") is not { } v) return null;
            v *= _thresholdInOf;
            return _how switch { "above" => x > v, "below" => x < v, "at least" => x >= v, _ => x <= v };
        }

        public override string ToString() => $"{_of} {_how} {_threshold}";
    }

    internal static class Threshold
    {
        /// <summary>
        /// What a threshold is multiplied by to be in the unit of what it is compared with. A rate is compared by what it makes in a
        /// day: “rain above 2 mm” reads a rain in mm/d as so many mm that day.
        /// </summary>
        public static double InUnitOf(OutputExpression of, OutputExpression threshold)
        {
            if (threshold.Unit.IsNone) return 1.0;
            return threshold.Unit.To(of.Unit) ?? threshold.Unit.To(of.Unit.OverADay()) ?? throw new OutputException(
                $"“{of}” is in {(of.Unit.IsNone ? "no unit" : of.Unit.ToString())} and the threshold {threshold} cannot be put in it");
        }
    }

    /// <summary>
    /// <c>excess of x above 30 °C</c>: how far a step's value goes past the threshold, 0 when it does not; <c>shortfall of x below
    /// 0 °C</c>, how far under. Added up over a window, the degree-days above a threshold.
    /// </summary>
    public sealed class Excess : OutputExpression
    {
        private readonly OutputExpression _of, _threshold;
        private readonly bool _above;
        private readonly double _thresholdInOf;

        public Excess(OutputExpression of, bool above, OutputExpression threshold)
        {
            (_of, _above, _threshold, Unit, Timeless) = (of, above, threshold, of.Unit, of.Timeless && threshold.Timeless);
            _thresholdInOf = Threshold.InUnitOf(of, threshold);
        }

        public override bool InOneStep => _of.InOneStep && _threshold.InOneStep;

        protected override object Compute(OutputRun run, OutputPlace at)
        {
            if (_threshold.Number(run, at, $"{_threshold}") is not { } v) return null;
            v *= _thresholdInOf;
            double Past(double x) => Math.Max(0, _above ? x - v : v - x);
            return _of.Value(run, at) switch
            {
                null => null,
                double x => Past(x),
                double[] list => list.Select(Past).ToArray(),
                var other => throw new OutputException($"“{_of}” is not a number but {other}"),
            };
        }

        public override string ToString() => _above ? $"excess of {_of} above {_threshold}" : $"shortfall of {_of} below {_threshold}";
    }

    /// <summary>
    /// The days of a window a condition holds on: <c>count of days with …</c>, <c>longest spell of days with …</c>,
    /// <c>first day with …</c>, <c>last day with …</c>. A window never reached is empty; a window with no such day counts 0 and
    /// has no first day. Days, not steps: refused on a run whose steps are not days.
    /// </summary>
    public sealed class DaysWith : OutputExpression
    {
        public enum Kind { Count, LongestSpell, First, Last }

        private readonly Kind _kind;
        private readonly Condition _when;
        private readonly Window _over;

        public DaysWith(Kind kind, Condition when, Window over)
        {
            (_kind, _when, _over, Timeless) = (kind, when, over, over.Closed);
            if (kind is Kind.Count or Kind.LongestSpell) Unit = MeasureUnit.Day;
        }

        public override Type Holds => _kind is Kind.First or Kind.Last ? typeof(DateTime) : typeof(double);

        protected override object Compute(OutputRun run, OutputPlace at)
        {
            if (_over.Steps(run, at) is not var (first, last)) return null;
            int count = 0, spell = 0, longest = 0;
            DateTime? firstDay = null, lastDay = null;
            for (int step = first; step <= last; step++)
            {
                if (step > first && run.On(step - 1) is { } before && run.On(step) is { } now && (now.Date - before.Date).TotalDays != 1)
                    throw new OutputException($"“{this}” counts days, and the steps of this run are not days");
                if (_when.Holds(run, step) == true)
                {
                    count++;
                    longest = Math.Max(longest, ++spell);
                    firstDay ??= run.On(step)?.Date;
                    lastDay = run.On(step)?.Date;
                }
                else spell = 0;
            }
            return _kind switch
            {
                Kind.Count => (double)count,
                Kind.LongestSpell => (double)longest,
                Kind.First => firstDay,
                _ => lastDay,
            };
        }

        public override string ToString() => _kind switch
        {
            Kind.Count => "count of days",
            Kind.LongestSpell => "longest spell of days",
            Kind.First => "first day",
            _ => "last day",
        } + $" with {_when} {_over}";
    }

    /// <summary><c>x at Maturity</c>: the value at the end of the step the crop reached that moment.</summary>
    public sealed class AtMoment : OutputExpression
    {
        private readonly OutputExpression _of;
        private readonly string _moment;

        public AtMoment(OutputExpression of, string moment) => (_of, _moment, Unit, Timeless) = (of, moment, of.Unit, true);

        public override Type Holds => _of.Holds;

        protected override object Compute(OutputRun run, OutputPlace at) =>
            run.StepOf(_moment) is { } step ? _of.Value(run, at with { Step = step }) : null;

        public override string ToString() => $"{_of} at {_moment}";
    }

    /// <summary><c>date of Anthesis</c>, <c>year of Anthesis</c>.</summary>
    public sealed class DateOfMoment : OutputExpression
    {
        private readonly string _moment;
        private readonly bool _year;

        public DateOfMoment(string moment, bool year = false) => (_moment, _year, Timeless) = (moment, year, true);

        public override Type Holds => _year ? typeof(double) : typeof(DateTime);

        protected override object Compute(OutputRun run, OutputPlace at) =>
            run.DateOf(_moment) is { } date ? _year ? (double)date.Year : date : null;

        public override string ToString() => $"{(_year ? "year" : "date")} of {_moment}";
    }

    /// <summary><c>date of step</c>, <c>year of step</c>: the step the row is about.</summary>
    public sealed class DateOfStep : OutputExpression
    {
        private readonly bool _year;

        public DateOfStep(bool year = false) => _year = year;

        public override bool InOneStep => true;

        public override Type Holds => _year ? typeof(double) : typeof(DateTime);

        protected override object Compute(OutputRun run, OutputPlace at) =>
            run.On(at.Step) is { } date ? _year ? (double)date.Year : date.Date : null;

        public override string ToString() => $"{(_year ? "year" : "date")} of step";
    }

    /// <summary>A text written as it is: <c>Model = "Wheat"</c>.</summary>
    public sealed class TextValue : OutputExpression
    {
        private readonly string _text;

        public TextValue(string text) => (_text, Timeless) = (text, true);

        public override bool InOneStep => true;

        public override Type Holds => typeof(string);

        protected override object Compute(OutputRun run, OutputPlace at) => _text;

        public override string ToString() => $"\"{_text}\"";
    }

    /// <summary>A column of a norm the model cannot fill (<c>Runoff absent "why"</c>): always empty, never filled with something else.</summary>
    public sealed class Absent : OutputExpression
    {
        public Absent(Type holds, string why, MeasureUnit unit) => (Holds, Why, Unit, Timeless) = (holds, why, unit, true);

        public override Type Holds { get; }

        public string Why { get; }

        public override bool InOneStep => true;

        protected override object Compute(OutputRun run, OutputPlace at) => null;

        public override string ToString() => "absent";
    }

    /// <summary><c>days from Sowing to Emergence</c>.</summary>
    public sealed class DaysBetween : OutputExpression
    {
        private readonly string _from, _to;

        public DaysBetween(string from, string to) => (_from, _to, Unit, Timeless) = (from, to, MeasureUnit.Day, true);

        protected override object Compute(OutputRun run, OutputPlace at) =>
            run.DateOf(_from) is { } first && run.DateOf(_to) is { } last ? (last.Date - first.Date).TotalDays : null;

        public override string ToString() => $"days from {_from} to {_to}";
    }

    /// <summary><c>change of x</c>: what the step added to it.</summary>
    public sealed class Change : OutputExpression
    {
        private readonly OutputExpression _of;

        public Change(OutputExpression of) => (_of, Unit) = (of, of.Unit);

        protected override object Compute(OutputRun run, OutputPlace at)
        {
            var instead = $"change of (sum of {_of})";
            return at.Step > 0 && _of.Number(run, at, instead) is { } now && _of.Number(run, at with { Step = at.Step - 1 }, instead) is { } before
                ? now - before : null;
        }

        public override string ToString() => $"change of {_of}";
    }

    /// <summary><c>previous of x</c>: the value at the end of the step before.</summary>
    public sealed class Previous : OutputExpression
    {
        private readonly OutputExpression _of;

        public Previous(OutputExpression of) => (_of, Unit) = (of, of.Unit);

        protected override object Compute(OutputRun run, OutputPlace at) => at.Step > 0 ? _of.Value(run, at with { Step = at.Step - 1 }) : null;

        public override string ToString() => $"previous of {_of}";
    }

    /// <summary><c>first of x</c>, <c>last of x</c>: one value of the list a variable holds.</summary>
    public sealed class EndOfList : OutputExpression
    {
        private readonly OutputExpression _of;
        private readonly bool _last;

        public EndOfList(OutputExpression of, bool last) => (_of, _last, Unit, Timeless) = (of, last, of.Unit, of.Timeless);

        public override bool InOneStep => _of.InOneStep;

        protected override object Compute(OutputRun run, OutputPlace at) => _of.Value(run, at) switch
        {
            null or double[] { Length: 0 } => null,
            double[] list => list[_last ? ^1 : 0],
            _ => throw new OutputException($"“{_of}” is not a list"),
        };

        public override string ToString() => $"{(_last ? "last" : "first")} of {_of}";
    }

    /// <summary><c>x or y</c>: x, and y where x is empty.</summary>
    public sealed class Either : OutputExpression
    {
        private readonly OutputExpression _first, _second;
        private readonly double _secondInFirst;

        public Either(OutputExpression first, OutputExpression second)
        {
            _secondInFirst = Together(first, second, "in one column", out var unit);
            (_first, _second, Unit, Timeless) = (first, second, unit, first.Timeless && second.Timeless);
        }

        public override bool InOneStep => _first.InOneStep && _second.InOneStep;

        protected override object Compute(OutputRun run, OutputPlace at) => _first.Value(run, at) is { } first and not double[] { Length: 0 } ? first : _second.Value(run, at) switch
        {
            double value => value * _secondInFirst,
            double[] list => list.Select(v => v * _secondInFirst).ToArray(),
            var other => other,
        };

        public override string ToString() => $"{_first} or {_second}";
    }

    /// <summary><c>min(a, b)</c>, <c>max(a, b)</c>, <c>exp(a)</c>.</summary>
    public sealed class Function : OutputExpression
    {
        private readonly string _name;
        private readonly OutputExpression _a, _b;
        private readonly double _bInA = 1.0;

        public Function(string name, OutputExpression a, OutputExpression b)
        {
            (_name, _a, _b, Timeless) = (name, a, b, a.Timeless && b is null or { Timeless: true });
            if (name == "exp")
            {
                if (a.Unit.To(MeasureUnit.None) is null) throw new OutputException($"“{a}” is in {a.Unit}: exp takes a number without unit");
                return;
            }
            _bInA = Together(a, b, "compared", out var unit);
            Unit = unit;
        }

        public override bool InOneStep => _a.InOneStep && _b is null or { InOneStep: true };

        protected override object Compute(OutputRun run, OutputPlace at)
        {
            if (_a.Number(run, at, $"sum of {_a}") is not { } a) return null;
            if (_b == null) return Math.Exp(a);
            return _b.Number(run, at, $"sum of {_b}") is { } b ? _name == "min" ? Math.Min(a, b * _bInA) : Math.Max(a, b * _bInA) : null;
        }

        public override string ToString() => $"{_name}({_a}{(_b == null ? "" : ", " + _b)})";
    }

    /// <summary>
    /// <c>x with unlimited water</c>: the same value had the step been run without that stress, from the state the step before
    /// left. The envirotyping runs that step for real and writes the value on the kiosk; empty when the run does no envirotyping.
    ///
    /// <para><b>A counterfactual of one step, not a season's potential.</b> Every step starts again from the crop as the
    /// stresses left it: what it says is what this step would have made had that stress been lifted for this step alone.
    /// The stresses are those the model declares it can lift (<c>&lt;lifts&gt;</c> of its .model.xml).</para>
    /// </summary>
    public sealed class Relaxed : OutputExpression
    {
        public Relaxed(OutputExpression of, IReadOnlyList<string> stresses)
        {
            if (!of.InOneStep) throw new OutputException($"“{of}” needs other steps: only the step itself is run without the stress");
            (Of, Stresses, Unit) = (of, stresses, of.Unit);
        }

        public OutputExpression Of { get; }

        /// <summary>The stresses lifted, in the model's order.</summary>
        public IReadOnlyList<string> Stresses { get; }

        public bool Lifts(string stress) => Stresses.Contains(stress);

        public string Key => ToString();

        protected override object Compute(OutputRun run, OutputPlace at) => run.Read(at.Step, Key);

        public override string ToString() => $"{Of} with unlimited " + string.Join(" and ", Stresses);
    }

    /// <summary>A name the file gives to a calculation (<c>let</c>): the calculation itself, said by its name.</summary>
    public sealed class Named : OutputExpression
    {
        private readonly string _name;
        private readonly OutputExpression _of;

        public Named(string name, OutputExpression of) => (_name, _of, Unit, Timeless) = (name, of, of.Unit, of.Timeless);

        public override bool InOneStep => _of.InOneStep;
        public override Type Holds => _of.Holds;

        protected override object Compute(OutputRun run, OutputPlace at) => _of.Value(run, at);

        public override string ToString() => _name;
    }

    /// <summary><c>… in kg/ha</c>: the same quantity in the unit asked for.</summary>
    public sealed class Converted : OutputExpression
    {
        private readonly OutputExpression _of;
        private readonly double _factor;

        public Converted(OutputExpression of, string unit)
        {
            (_of, Timeless) = (of, of.Timeless);
            if (!MeasureUnit.TryParse(unit, out var asked)) throw new OutputException($"the unit “{unit}” cannot be read");
            _factor = of.Unit.To(asked) ?? throw new OutputException(
                $"“{of}” {(of.Unit.ToString().Length == 0 ? "has no unit" : "is in " + of.Unit)}: it cannot be written in {unit}");
            Unit = asked;
        }

        public override bool InOneStep => _of.InOneStep;

        protected override object Compute(OutputRun run, OutputPlace at) => _of.Value(run, at) switch
        {
            double value => value * _factor,
            double[] list => list.Select(v => v * _factor).ToArray(),
            var other => other,
        };

        public override string ToString() => _of.ToString();
    }
}
