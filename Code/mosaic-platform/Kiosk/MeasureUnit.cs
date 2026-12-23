using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Mosaic.Kiosk
{
    /// <summary>
    /// A unit as the packages write it (“g/m2”, “g m-2 d-1”, “mg grain-1”), read so that a value can be converted:
    /// what it measures, and how much of the base unit it is. A word the table does not know (leaf, grain, shoot) is a
    /// thing counted: it only goes with itself, so “mg grain-1” times “grain m-2” is “mg m-2”.
    /// </summary>
    public sealed class MeasureUnit
    {
        public static readonly MeasureUnit None = new(1m, new Dictionary<string, int>(), new List<(string, int)>());

        /// <summary>A day, the step of the models of today.</summary>
        public static MeasureUnit Day => Read("d");

        /// <summary>The symbols a number can be followed by in a file: “50 mm”, “2.45 MJ/kg”.</summary>
        public static IEnumerable<string> Symbols => Known.Keys;

        private readonly decimal _factor;
        private readonly Dictionary<string, int> _measures;
        private readonly List<(string Symbol, int Power)> _symbols;

        private MeasureUnit(decimal factor, Dictionary<string, int> measures, List<(string, int)> symbols) =>
            (_factor, _measures, _symbols) = (factor, measures, symbols);

        private static (string, int)[] Of(params (string, int)[] measures) => measures;

        // each symbol in base units: g, m, h, J, Pa, degC, mol
        private static readonly Dictionary<string, (decimal Factor, (string Measure, int Power)[] Of)> Known = new(StringComparer.Ordinal)
        {
            ["ug"] = (0.000001m, Of(("g", 1))), ["mg"] = (0.001m, Of(("g", 1))), ["g"] = (1m, Of(("g", 1))),
            ["kg"] = (1000m, Of(("g", 1))), ["t"] = (1000000m, Of(("g", 1))),
            ["mm"] = (0.001m, Of(("m", 1))), ["cm"] = (0.01m, Of(("m", 1))), ["m"] = (1m, Of(("m", 1))),
            ["km"] = (1000m, Of(("m", 1))), ["ha"] = (10000m, Of(("m", 2))),
            ["s"] = (1m / 3600m, Of(("h", 1))), ["min"] = (1m / 60m, Of(("h", 1))), ["h"] = (1m, Of(("h", 1))), ["d"] = (24m, Of(("h", 1))),
            ["J"] = (1m, Of(("J", 1))), ["kJ"] = (1000m, Of(("J", 1))), ["MJ"] = (1000000m, Of(("J", 1))),
            ["W"] = (3600m, Of(("J", 1), ("h", -1))),
            ["Pa"] = (1m, Of(("Pa", 1))), ["hPa"] = (100m, Of(("Pa", 1))), ["kPa"] = (1000m, Of(("Pa", 1))), ["MPa"] = (1000000m, Of(("Pa", 1))),
            ["degC"] = (1m, Of(("degC", 1))),
            ["mol"] = (1m, Of(("mol", 1))), ["umol"] = (0.000001m, Of(("mol", 1))),
            ["%"] = (0.01m, Of()), ["ppm"] = (0.000001m, Of()), ["rad"] = (1m, Of()),
        };

        // what is weighed, not a unit: “g N m-2”, “kg DM/ha”
        private static readonly HashSet<string> Substances = new(StringComparer.Ordinal) { "N", "C", "DM", "CO2", "H2O" };

        /// <summary>The unit that text writes; false when it cannot be read.</summary>
        public static bool TryParse(string text, out MeasureUnit unit)
        {
            unit = None;
            var s = Regex.Replace(text ?? "", @"°\s*Cd\b", "degC d", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"degrees? celsius|°\s*C", "degC", RegexOptions.IgnoreCase)
                         .Replace("²", "2").Replace("³", "3").Replace("^", "").Replace("·", " ").Trim();
            if (s.Length == 0 || s is "dimensionless" or "unitless" or "-") return true;
            foreach (Match token in Regex.Matches(s, @"(?<over>/\s*)?(?<word>[^\s/]+)|(?<bad>/)"))
            {
                if (token.Groups["bad"].Success) return false;
                var word = token.Groups["word"].Value;
                if (word == "1" || Substances.Contains(word)) continue;
                var read = Regex.Match(word, @"^(?<symbol>[A-Za-z%]+)(?<power>-?\d+)?$");
                if (!read.Success) return false;
                int power = read.Groups["power"].Success ? int.Parse(read.Groups["power"].Value, CultureInfo.InvariantCulture) : 1;
                unit = unit.Times(One(read.Groups["symbol"].Value), token.Groups["over"].Success ? -power : power);
            }
            return true;
        }

        private static MeasureUnit One(string symbol)
        {
            var (factor, of) = Known.TryGetValue(symbol, out var known) ? known : (1m, Of((symbol, 1)));
            return new MeasureUnit(factor, of.ToDictionary(m => m.Item1, m => m.Item2), new List<(string, int)> { (symbol, 1) });
        }

        private static MeasureUnit Read(string text) => TryParse(text, out var unit) ? unit : throw new FormatException(text);

        /// <summary>Nothing said: a ratio, or a value whose unit nobody gives.</summary>
        public bool IsNone => _symbols.Count == 0;

        /// <summary>What a rate adds up to over a day; a unit that is not a rate stays itself.</summary>
        public MeasureUnit OverADay() => _measures.GetValueOrDefault("h") == -1 ? Times(Day) : this;

        /// <summary>This unit times another raised to a power: 1 for a product, -1 for a quotient.</summary>
        public MeasureUnit Times(MeasureUnit other, int power = 1)
        {
            var measures = new Dictionary<string, int>(_measures);
            foreach (var (measure, p) in other._measures)
                if ((measures[measure] = measures.GetValueOrDefault(measure) + p * power) == 0) measures.Remove(measure);

            var symbols = _symbols.ToList();
            foreach (var (symbol, p) in other._symbols)
            {
                int at = symbols.FindIndex(x => x.Symbol == symbol);
                if (at < 0) symbols.Add((symbol, p * power));
                else if (symbols[at].Power + p * power == 0) symbols.RemoveAt(at);
                else symbols[at] = (symbol, symbols[at].Power + p * power);
            }

            decimal factor = _factor;
            for (int i = 0; i < Math.Abs(power); i++) factor = power > 0 ? factor * other._factor : factor / other._factor;
            return new MeasureUnit(factor, measures, symbols);
        }

        /// <summary>
        /// What a value in this unit is multiplied by to be in the other; null when they do not measure the same thing.
        /// A mass of water and the room it takes are the same thing: 1000 g/m2 is 1 mm, and 1 g in a cm3 of soil is 1 cm3/cm3.
        /// </summary>
        public double? To(MeasureUnit other)
        {
            if (Same(_measures, other._measures)) return (double)(_factor / other._factor);
            var ratio = Times(other, -1)._measures;
            if (Same(ratio, Density)) return (double)(_factor / (other._factor * WaterDensity));
            if (Same(ratio, Room)) return (double)(_factor * WaterDensity / other._factor);
            return null;
        }

        private const decimal WaterDensity = 1000000m;   // g m-3
        private static readonly Dictionary<string, int> Density = new() { ["g"] = 1, ["m"] = -3 }, Room = new() { ["g"] = -1, ["m"] = 3 };

        private static bool Same(Dictionary<string, int> a, Dictionary<string, int> b) =>
            a.Count == b.Count && a.All(m => b.TryGetValue(m.Key, out var power) && power == m.Value);

        public override string ToString() =>
            string.Join(" ", _symbols.Select(s => (s.Symbol == "degC" ? "°C" : s.Symbol) + (s.Power == 1 ? "" : s.Power.ToString(CultureInfo.InvariantCulture))));
    }
}
