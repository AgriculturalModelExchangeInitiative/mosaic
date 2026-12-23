using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Mosaic.Kiosk;

namespace Mosaic.Outputs.Declared
{
    /// <summary>
    /// Reads what stands on the right of the equal sign of an outputs file (<see cref="OutputsFile"/>). From the loosest to the
    /// tightest: “or”; “+ -”; “* /”; “at a moment”, “with unlimited …”; then “sum of”, “change of” and the like, which take the
    /// one value that follows them.
    /// </summary>
    internal sealed class OutputWords
    {
        private readonly IReadOnlyDictionary<string, OutputExpression> _names;
        private readonly Func<string, string> _unitOf;
        private readonly Func<string, bool> _isMoment;
        private readonly IReadOnlyList<string> _stresses;
        private readonly List<Relaxed> _relaxed = new();
        private readonly Dictionary<string, Window> _windows = new(StringComparer.Ordinal);
        private List<string> _words;
        private int _at;

        /// <param name="stresses">The stresses the model can lift (its <c>&lt;lifts&gt;</c>), in its order: all that “with unlimited …” may name.</param>
        public OutputWords(IReadOnlyDictionary<string, OutputExpression> names, Func<string, string> unitOf, Func<string, bool> isMoment,
                           IReadOnlyList<string> stresses = null) =>
            (_names, _unitOf, _isMoment, _stresses) = (names, unitOf, isMoment, stresses ?? Array.Empty<string>());

        /// <summary>Every value asked for without a stress, in the order of the file: the envirotyping has to work them out.</summary>
        public IReadOnlyList<Relaxed> Relaxed => _relaxed;

        // degree-days, as biologists write them (before Words, which reads them)
        private static readonly string[] DegreeDays = { "°C d", "°Cd" };

        // a number, and its unit when a unit follows it; a name; anything else
        private static readonly Regex Words = new(
            @"\d+(?:\.\d+)?(?:[eE][-+]?\d+)?(?:\s+(?:" + string.Join("|", MeasureUnit.Symbols.Append("°C").Concat(DegreeDays).Select(Regex.Escape).OrderByDescending(s => s.Length))
            + @")-?\d*(?:/[A-Za-z°]+\d*)*(?![\w.]))?|[A-Za-z_]\w*(?:\.\w+)*|\S", RegexOptions.Compiled);

        public static string NoMoment(string moment) => $"no stage calendar has the moment “{moment}”";

        public OutputExpression Read(string text)
        {
            _words = Words.Matches(text).Select(m => m.Value).ToList();
            _at = 0;
            var read = Choice();
            if (_at < _words.Count) throw new OutputException($"“{_words[_at]}” is not expected after “{string.Join(" ", _words.Take(_at))}”");
            return read;
        }

        private string Next => _at < _words.Count ? _words[_at] : "";

        private bool Take(string word)
        {
            if (Next != word) return false;
            _at++;
            return true;
        }

        private void Need(string word, string after)
        {
            if (!Take(word)) throw new OutputException($"“{word}” is missing after “{after}”");
        }

        private OutputExpression Choice()
        {
            var first = Sum();
            while (Take("or")) first = new Either(first, Sum());
            return first;
        }

        private OutputExpression Sum()
        {
            var left = Product();
            while (Next is "+" or "-") left = new Operation(left, _words[_at++][0], Product());
            return left;
        }

        private OutputExpression Product()
        {
            var left = Part();
            while (Next is "*" or "/") left = new Operation(left, _words[_at++][0], Part());
            return left;
        }

        // a value, and the moment it is taken at
        private OutputExpression Part()
        {
            if (Take("-")) return new Operation(new Constant(0), '-', Part());
            var value = Value();
            if (Take("with")) value = WithUnlimited(value);
            return Take("at") ? new AtMoment(value, Moment("at")) : value;
        }

        // “x with unlimited water and nitrogen”: the step run again with those stresses lifted
        private OutputExpression WithUnlimited(OutputExpression value)
        {
            Need("unlimited", value + " with");
            var stresses = new HashSet<string>(StringComparer.Ordinal);
            do
            {
                var stress = Next;
                if (!_stresses.Contains(stress))
                    throw new OutputException(_stresses.Count == 0
                        ? "the model lifts no stress: its .model.xml has no <lifts stress=\"…\" key=\"…\" />"
                        : $"the model does not lift “{(stress.Length == 0 ? "the end" : stress)}”: it lifts {string.Join(", ", _stresses)} (<lifts> of its .model.xml)");
                _at++;
                stresses.Add(stress);
            } while (Take("and"));
            // in the model's order, whatever the line's: the same stresses are the same run
            var relaxed = new Relaxed(value, _stresses.Where(stresses.Contains).ToList());
            if (_relaxed.All(r => r.Key != relaxed.Key)) _relaxed.Add(relaxed);
            return relaxed;
        }

        private OutputExpression Value()
        {
            if (_at >= _words.Count) throw new OutputException("something is missing at the end");
            var word = _words[_at++];
            if (word == "(")
            {
                var inside = Choice();
                Need(")", inside.ToString());
                return inside;
            }
            if (char.IsDigit(word[0])) return Number(word);
            if (Take("of")) return Calculation(word);
            if (word == "days" && Take("from"))
            {
                var first = Moment("from");
                Need("to", "days from " + first);
                return new DaysBetween(first, Moment("to"));
            }
            if (word is "min" or "max" or "exp" && Next == "(") return Function(word);
            if (word is "first" or "last" && Take("day")) return ReadDaysWith(word == "first" ? Declared.DaysWith.Kind.First : Declared.DaysWith.Kind.Last, word + " day");
            if (word == "longest" && Take("spell"))
            {
                Need("of", "longest spell");
                Need("days", "longest spell of");
                return ReadDaysWith(Declared.DaysWith.Kind.LongestSpell, "longest spell of days");
            }
            if (_names.TryGetValue(word, out var named)) return named;
            if (RunFacts.All.TryGetValue(word, out var fact)) return new RunFact(word, fact.Unit, fact.Holds);
            if (word.StartsWith("run.", StringComparison.Ordinal))
                throw new OutputException($"a run does not say its “{word}”: {string.Join(", ", RunFacts.All.Keys)}");
            if (!char.IsLetter(word[0])) throw new OutputException($"“{word}” is not expected here");

            var unit = _unitOf(word) ?? throw new OutputException($"the model has no variable “{word}”");
            // a unit the package writes in a way nobody reads is the package's to put right, not this file's
            return new KioskValue(word, MeasureUnit.TryParse(unit, out var read) ? read : MeasureUnit.None);
        }

        private static OutputExpression Number(string word)
        {
            var parts = word.Split((char[])null, 2, StringSplitOptions.RemoveEmptyEntries);
            var value = double.Parse(parts[0], CultureInfo.InvariantCulture);
            return parts.Length == 1 ? new Constant(value)
                : MeasureUnit.TryParse(parts[1], out var unit) ? new Constant(value, unit) : throw new OutputException($"the unit “{parts[1]}” cannot be read");
        }

        private OutputExpression Function(string name)
        {
            Need("(", name);
            OutputExpression a = Choice(), b = null;
            if (name != "exp")
            {
                Need(",", a.ToString());
                b = Choice();
            }
            Need(")", (b ?? a).ToString());
            return new Function(name, a, b);
        }

        // “sum of x”, “sum of x from A to B”, “sum of x from A”, “change of x”, “date of A”, “date of step”
        private OutputExpression Calculation(string word)
        {
            if (word is "date" or "year" && Take("step")) return new DateOfStep(year: word == "year");
            if (word == "date") return new DateOfMoment(Moment("date of"));
            if (word == "year") return new DateOfMoment(Moment("year of"), year: true);
            if (word == "change") return new Change(Value());
            if (word == "previous") return new Previous(Value());
            if (word is "first" or "last") return new EndOfList(Value(), last: word == "last");
            if (word == "count")
            {
                Need("days", "count of");
                return ReadDaysWith(Declared.DaysWith.Kind.Count, "count of days");
            }
            if (word is "excess" or "shortfall")
            {
                var past = Value();
                var above = word == "excess";
                Need(above ? "above" : "below", $"{word} of {past}");
                return new Excess(past, above, Value());
            }
            if (word is not ("sum" or "mean" or "min" or "max"))
                throw new OutputException($"“{word} of” does not exist: sum, mean, min, max, count, excess, shortfall, first, last, change, previous, date or year");
            var how = Enum.Parse<Aggregation>(word, ignoreCase: true);
            var of = Value();
            return new Aggregate(how, of, Over(required: false, $"{word} of {of}"));
        }

        // “… with x above 30 °C between A and B”
        private OutputExpression ReadDaysWith(Declared.DaysWith.Kind kind, string said)
        {
            Need("with", said);
            var of = Value();
            var how = Take("above") ? "above" : Take("below") ? "below" : Take("at") ? (Take("least") ? "at least" : Take("most") ? "at most" : null) : null;
            if (how == null) throw new OutputException($"“above”, “below”, “at least” or “at most” is missing after “{said} with {of}”");
            var when = new Condition(of, how, Value());
            return new Declared.DaysWith(kind, when, Over(required: true, $"{said} with {when}"));
        }

        // “from A to B”, “from A”, “between A and B”, each end a moment or shifted from one; “on clock”; “over name”
        private Window Over(bool required, string after)
        {
            if (Take("over"))
            {
                var name = Next;
                _at++;
                return _windows.TryGetValue(name, out var named) ? named
                    : throw new OutputException(_windows.Count == 0 ? $"no window is named “{name}”: write “window {name} = between … and …” above"
                        : $"no window is named “{name}”: {string.Join(", ", _windows.Keys)}");
            }
            var between = Take("between");
            if (!between && !Take("from"))
                return required ? throw new OutputException($"say over which steps: “{after} between … and …”") : null;
            var from = ReadBound(between ? "between" : "from");
            Bound to = null;
            if (between)
            {
                Need("and", $"between {from}");
                to = ReadBound("and");
            }
            else if (Take("to")) to = ReadBound("to");
            var clock = Take("on") ? Value() : null;
            return new Window(from, to, between, clock);
        }

        // “Anthesis”, “300 °C d before Anthesis”, “10 days after Anthesis”
        private Bound ReadBound(string after)
        {
            if (Next.Length == 0 || !char.IsDigit(Next[0])) return new Bound(Moment(after));
            var shift = Number(_words[_at++]) as Constant;
            var days = Take("days") || Take("day");
            var before = Take("before");
            if (!before && !Take("after")) throw new OutputException($"“before” or “after” is missing after “{after} {shift}{(days ? " days" : "")}”");
            return new Bound(Moment(before ? "before" : "after"), shift, days, before);
        }

        /// <summary><c>window flowering = between 300 °C d before Anthesis and 100 °C d after Anthesis on development_time</c>.</summary>
        public void DefineWindow(string name, string text)
        {
            if (_windows.ContainsKey(name)) throw new OutputException($"the window “{name}” is said twice");
            _words = Words.Matches(text).Select(m => m.Value).ToList();
            _at = 0;
            var window = Over(required: true, $"window {name} =");
            if (_at < _words.Count) throw new OutputException($"“{_words[_at]}” is not expected after “{string.Join(" ", _words.Take(_at))}”");
            _windows[name] = window.Named(name);
        }

        private string Moment(string after)
        {
            var moment = Next;
            if (moment.Length == 0 || !char.IsLetter(moment[0])) throw new OutputException($"a moment is missing after “{after}”");
            _at++;
            return _isMoment(moment) ? moment : throw new OutputException(NoMoment(moment));
        }
    }
}
