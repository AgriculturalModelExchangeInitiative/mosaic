using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Mosaic.Components
{
    /// <summary>
    /// What a link does to the value it carries, and nothing more: one element of a table, then
    /// <c>factor × value + offset</c>. A change of representation, not a computation — whatever
    /// computes belongs to a unit of a package.
    ///
    /// <para><b>On the link, as SSP has it.</b> The FMI companion standard puts the same two things on
    /// a connection: <c>startIndices</c>/<c>endIndices</c> to take part of an array, and a
    /// <c>LinearTransformation</c> (target = factor × source + offset), applied after the element is
    /// taken. CROP2ML's links carry none of it; APSIM makes each one a function node. Here a link is
    /// derived from the keys, so its transformation is written where the link arrives — on the input
    /// of the component that reads, or on the source of a parameter — and shown on the link.</para>
    ///
    /// <para>The factor is explicit because nothing declares units on both ends yet: the packages do,
    /// the kiosk and the parameter files do not. When they do, a conversion between declared units is
    /// what this would compute by itself.</para>
    ///
    /// <para><b>The step's 24 values made one.</b> A component working by the hour hands on a step of 24 values; one working
    /// by the step reads one. The rule that turns the first into the second — their sum, their mean, their min, their max
    /// — is the link's, as PlantSimEngine puts it on the mapping between two cadences: <c>aggregate="mean"</c>, applied
    /// after the element and before the linear part.</para>
    ///
    /// <para><b>A field, taken first.</b> A table of records (the canopy's layers) reaches a package
    /// as one of its columns: <c>field="State"</c> makes the list of layers the list of their states.
    /// The same change of representation as the element: the record is not a datatype CROP2ML knows,
    /// its columns are.</para>
    /// </summary>
    public sealed record LinkTransform(int? Item = null, double? Factor = null, double? Offset = null, string Field = null,
                                       double? Divisor = null, string Aggregate = null)
    {
        public static LinkTransform None { get; } = new();

        /// <summary>The ways a step's values are made one.</summary>
        public static IReadOnlyList<string> Aggregates { get; } = new[] { "sum", "mean", "min", "max" };

        public bool IsNone => Item == null && Factor == null && Offset == null && Field == null && Divisor == null && Aggregate == null;

        private bool IsLinear => Factor != null || Offset != null || Divisor != null;

        /// <summary>The value as the link delivers it: the element, then the linear part.</summary>
        public object Apply(object value)
        {
            if (Field != null) value = Column(value, Field);
            if (Item is int item) value = Element(value, item);
            if (Aggregate != null) value = Reduce(value, Aggregate);
            if (!IsLinear || value == null) return value;

            double factor = Factor ?? 1.0, offset = Offset ?? 0.0;
            // a divisor is applied as written, after the factor: π × degrees / 180 is not
            // degrees × (π / 180) to the last bit
            double Linear(double x) => Divisor is double divisor ? factor * x / divisor + offset : factor * x + offset;
            return value switch
            {
                double[] table => table.Select(Linear).ToArray(),
                List<double> list => list.Select(Linear).ToList(),
                // a switch is 1 or 0: “× −1 + 1” turns “daily” into “hourly”
                bool on => Linear(on ? 1.0 : 0.0),
                IConvertible scalar when value is not string && value is not bool
                    => Linear(scalar.ToDouble(CultureInfo.InvariantCulture)),
                _ => throw new InvalidCastException(
                    $"a linear transformation applies only to a number or a table of numbers, not to a {value.GetType().Name}"),
            };
        }

        /// <summary>In words: “item 0 · × 0,0175 · + 273,15”.</summary>
        public string Describe() => string.Join(" · ", Parts(compact: false));

        /// <summary>On the link itself: “[0] ×0,0175”.</summary>
        public string Badge() => string.Join(" ", Parts(compact: true));

        private IEnumerable<string> Parts(bool compact)
        {
            if (Field != null) yield return compact ? $".{Field}" : $"field {Field}";
            if (Item is int item) yield return compact ? $"[{item}]" : $"item {item}";
            if (Aggregate != null) yield return compact ? "h→d " + (Aggregate == "sum" ? "Σ" : Aggregate) : $"daily {Aggregate} of the 24 hourly values";
            if (Factor is double factor) yield return compact ? $"×{Number(factor)}" : $"× {Number(factor)}";
            if (Divisor is double divisor) yield return compact ? $"÷{Number(divisor)}" : $"÷ {Number(divisor)}";
            if (Offset is double offset)
                yield return compact
                    ? (offset < 0 ? $"−{Number(-offset)}" : $"+{Number(offset)}")
                    : (offset < 0 ? $"− {Number(-offset)}" : $"+ {Number(offset)}");
        }

        private static string Number(double x) => x.ToString("0.######", CultureInfo.CurrentCulture);

        /// <summary>The 24 hourly values of a step made one daily value: their sum, their mean, their min or their max — all 24 hours, not the daylight ones.</summary>
        private static object Reduce(object value, string how)
        {
            if (value == null) return null;
            if (value is IDictionary byHour) value = byHour.Values;
            if (value is not IEnumerable values || value is string)
                throw new InvalidCastException($"the daily {how} of hourly values applies to a table of numbers, not to a {value.GetType().Name}");
            // each hour a table of layers (irradiance.absorbed_total_par: hour, then layer): the sum of each layer over the
            // hours, in the hours' order, as the original model's CalculateShootDMLUE adds them (layerParInt[i] += [ih][i])
            var hours = values.Cast<object>().ToList();
            if (hours.Count > 0 && hours.All(h => h is IDictionary || (h is IEnumerable && h is not string)))
            {
                if (how != "sum") throw new InvalidCastException($"the daily {how} of a table of layers by hour: only their sum");
                var layers = new List<double>();
                foreach (var hour in hours)
                {
                    if (hour is IDictionary layerOf)
                        foreach (DictionaryEntry e in layerOf)
                        {
                            int i = Convert.ToInt32(e.Key, CultureInfo.InvariantCulture);
                            while (layers.Count <= i) layers.Add(0.0);
                            layers[i] += Convert.ToDouble(e.Value, CultureInfo.InvariantCulture);
                        }
                    else
                    {
                        int i = 0;
                        foreach (var v in (IEnumerable)hour)
                        {
                            while (layers.Count <= i) layers.Add(0.0);
                            layers[i] += Convert.ToDouble(v, CultureInfo.InvariantCulture);
                            i++;
                        }
                    }
                }
                return layers;
            }
            var numbers = hours.Select(v => Convert.ToDouble(v, CultureInfo.InvariantCulture)).ToList();
            if (numbers.Count == 0) throw new InvalidCastException($"the daily {how} of no hourly value");
            return how switch
            {
                "sum" => numbers.Sum(),
                "mean" => numbers.Average(),
                "min" => numbers.Min(),
                "max" => numbers.Max(),
                _ => throw new InvalidCastException($"“{how}” is not a way to make hourly values daily"),
            };
        }

        /// <summary>The field of a record, or the column of a table of records.</summary>
        private static object Column(object value, string field)
        {
            if (value == null) return null;
            if (value is IEnumerable rows and not string)
                return rows.Cast<object>().Select(row => Property(row, field)).ToList();
            return Property(value, field);
        }

        private static object Property(object record, string field) =>
            // a record of the project read as its experiment document names it (the soil's layers)
            record is IReadOnlyDictionary<string, object> named
                ? named.TryGetValue(field, out var value) ? value : throw new InvalidCastException($"the record has no field {field}")
                : (record.GetType().GetProperty(field)
             ?? throw new InvalidCastException($"{record.GetType().Name} has no field {field}")).GetValue(record);

        private static object Element(object value, int index) => value switch
        {
            Array array => array.GetValue(index),
            IList list => list[index],
            _ => throw new InvalidCastException($"{value?.GetType().Name ?? "null"} is not a table: no item {index}"),
        };

        /// <summary>
        /// The transformation three texts describe — blank for each part it does not have; null when a
        /// text is not a number, with the reason.
        /// </summary>
        public static LinkTransform Parse(string item, string factor, string offset, out string problem)
        {
            problem = null;
            int? i = null;
            double? f = null, o = null;

            if (!string.IsNullOrWhiteSpace(item))
            {
                if (int.TryParse(item.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed >= 0) i = parsed;
                else problem = $"“{item}” is not an index";
            }
            if (!string.IsNullOrWhiteSpace(factor))
            {
                if (TryNumber(factor, out var parsed)) f = parsed;
                else problem = $"“{factor}” is not a factor";
            }
            if (!string.IsNullOrWhiteSpace(offset))
            {
                if (TryNumber(offset, out var parsed)) o = parsed;
                else problem = $"“{offset}” is not an offset";
            }

            return problem == null ? new LinkTransform(i, f, o) : null;
        }

        /// <summary>A number typed with a point or a comma.</summary>
        public static bool TryNumber(string text, out double value) =>
            double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

        /// <summary>A number as it is typed back into a field: invariant, round-trippable.</summary>
        public static string Text(double? value) =>
            value?.ToString("R", CultureInfo.InvariantCulture) ?? "";

        public static string Text(int? value) =>
            value?.ToString(CultureInfo.InvariantCulture) ?? "";
    }
}
