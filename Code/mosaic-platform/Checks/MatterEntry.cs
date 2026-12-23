using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Mosaic.Kiosk;

namespace Mosaic.Checks
{
    /// <summary>What an output is in the books of a matter.</summary>
    public enum MatterRole
    {
        /// <summary>What an organ holds: the nitrogen of the stem.</summary>
        Reserve,

        /// <summary>What comes in from outside during the step: the dry matter the light made, the nitrogen taken from the soil.</summary>
        Gain,

        /// <summary>What goes out during the step, or goes nowhere in the published model.</summary>
        Loss,
    }

    /// <summary>
    /// What a component says of an output in its sheet, for the balance of a matter (<see cref="MassBalance"/>):
    /// <code>
    /// &lt;out key="stem.labile_nitrogen" var="stemNitrogenLabile" reserve="nitrogen" /&gt;
    /// &lt;out key="grain.starch" var="starch" reserve="dry matter" times="grain.number" scale="0.001" /&gt;
    /// </code>
    /// <c>reserve</c>, <c>gain</c> or <c>loss</c> names the matter; <c>times</c> (a key) and <c>scale</c> (a number) bring the
    /// output to the unit of the balance: here mg per grain to g/m2. A list counts as its sum. A composite says the same of
    /// what it publishes (<c>&lt;publishes key gain /&gt;</c>).
    /// </summary>
    public sealed record MatterEntry(MatterRole Role, string Matter, string Times = null, double Scale = 1.0)
    {
        /// <summary>What the element says; null when it takes no part in a balance.</summary>
        public static MatterEntry Read(XElement element)
        {
            var said = Enum.GetValues<MatterRole>()
                .Select(role => (Role: role, Matter: ((string)element.Attribute(Word(role)) ?? "").Trim()))
                .Where(r => r.Matter.Length > 0).ToList();
            if (said.Count == 0) return null;
            if (said.Count > 1)
                throw new InvalidOperationException(
                    $"“{(string)element.Attribute("key")}” is said to be {string.Join(" and ", said.Select(r => $"a {Word(r.Role)} of {r.Matter}"))}: one only.");
            var times = ((string)element.Attribute("times") ?? "").Trim();
            return new MatterEntry(said[0].Role, said[0].Matter, times.Length == 0 ? null : times, (double?)element.Attribute("scale") ?? 1.0);
        }

        /// <summary>The attributes <see cref="Read"/> reads.</summary>
        public IEnumerable<XAttribute> Attributes()
        {
            yield return new XAttribute(Word(Role), Matter);
            if (Times != null) yield return new XAttribute("times", Times);
            if (Scale != 1.0) yield return new XAttribute("scale", Scale.ToString("R", CultureInfo.InvariantCulture));
        }

        /// <summary>The output as the board holds it, in the unit of the balance; 0 while nobody has written it.</summary>
        public double Amount(DictionaryKiosk board, string key)
        {
            double value = board.TryGet<double>(key, out var one) ? one
                         : board.TryGet<IEnumerable<double>>(key, out var many) && many != null ? many.Sum()
                         : 0.0;
            if (Times != null) value *= board.TryGet<double>(Times, out var times) ? times : 0.0;
            return value * Scale;
        }

        /// <summary>The output as written, its lowest value when it is a list; 0 while nobody has written it.</summary>
        public static double Lowest(DictionaryKiosk board, string key) =>
            board.TryGet<double>(key, out var one) ? one
            : board.TryGet<IEnumerable<double>>(key, out var many) && many != null ? many.DefaultIfEmpty(0.0).Min()
            : 0.0;

        private static string Word(MatterRole role) => role.ToString().ToLowerInvariant();
    }
}
