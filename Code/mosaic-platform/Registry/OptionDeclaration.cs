using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;

namespace Mosaic.Registry
{
    /// <summary>
    /// A choice a package leaves to whoever runs it, declared by the package that reads it, in its branchement:
    /// <code>
    /// &lt;option name="UseTAir" type="bool" default="false" description="…" /&gt;
    /// &lt;option name="PhyllochronOptions" type="text" default="Default" description="…"&gt;
    ///   &lt;value name="Default" was="Original" /&gt;
    ///   &lt;value name="PTQ" /&gt;
    /// &lt;/option&gt;
    /// </code>
    /// A parameter of the package reads it by <c>project="configuration.UseTAir"</c>. The model sets a value of its own in
    /// its .model.xml (<c>&lt;option name value /&gt;</c>), a project over the model's; the default is the package's.
    ///
    /// <para><b>Values.</b> Listed, they are the only ones the package accepts — a package that does not read an option may
    /// still declare it, to say the one value it can follow (a light with ellipsoidal leaves only:
    /// <c>&lt;value name="false" /&gt;</c>). <c>was</c>: the name an older file gives the same value.</para>
    ///
    /// <para>Two packages that declare the same option agree on its type and its default, or the model is refused.</para>
    /// </summary>
    public sealed class OptionDeclaration
    {
        public const string Prefix = "configuration.";

        public enum Kind { Bool, Number, Text }

        /// <summary>An accepted value, and the name an older file gave it.</summary>
        public sealed record Value(string Name, string Was);

        private OptionDeclaration(XElement element, string name, Kind type, string fallback, string description, IReadOnlyList<Value> values)
        {
            Element = element;
            Name = name;
            Type = type;
            Default = fallback;
            Description = description;
            Values = values;
        }

        public string Name { get; }
        public Kind Type { get; }

        /// <summary>The value when nobody sets one, as text.</summary>
        public string Default { get; }

        public string Description { get; }

        /// <summary>The values the package accepts; empty: any value of its type.</summary>
        public IReadOnlyList<Value> Values { get; }

        /// <summary>The element as the branchement wrote it: written back as it was.</summary>
        public XElement Element { get; }

        /// <summary>The option an element declares, and what is wrong with it (null when nothing).</summary>
        public static (OptionDeclaration Option, string Problem) Read(XElement element)
        {
            var name = ((string)element.Attribute("name") ?? "").Trim();
            var typeText = ((string)element.Attribute("type") ?? "").Trim();
            var fallback = ((string)element.Attribute("default") ?? "").Trim();
            var description = ((string)element.Attribute("description") ?? "").Trim();
            var values = element.Elements("value")
                .Select(v => new Value(((string)v.Attribute("name") ?? "").Trim(), ((string)v.Attribute("was") ?? "").Trim()))
                .ToList();
            Kind? type = typeText switch { "bool" => Kind.Bool, "number" => Kind.Number, "text" => Kind.Text, _ => null };
            if (name.Length == 0) return (null, "an <option> without a name.");
            if (type == null) return (null, $"the option “{name}” says no type it can have (type=\"bool\", \"number\" or \"text\").");

            var option = new OptionDeclaration(new XElement(element), name, type.Value, fallback, description, values);
            if (values.Any(v => v.Name.Length == 0 && type != Kind.Text)) return (option, $"the option “{name}” lists a value without a name.");
            var wrong = values.FirstOrDefault(v => option.Parse(v.Name, listed: false) == null);
            if (wrong != null) return (option, $"the option “{name}” lists “{wrong.Name}”, which is no {typeText}.");
            if (option.Parse(fallback, listed: false) == null) return (option, $"the default of the option “{name}”, “{fallback}”, is no {typeText}.");
            return (option, null);
        }

        /// <summary>The text an older file gives, said as this option says it: <c>was</c> → <c>name</c>.</summary>
        public string Current(string text)
        {
            var t = (text ?? "").Trim();
            return Values.FirstOrDefault(v => v.Was.Length > 0 && string.Equals(v.Was, t, StringComparison.Ordinal))?.Name ?? t;
        }

        /// <summary>The text as a value of the option — bool, double or string —; null when it is none, or one the package does not list.</summary>
        public object Parse(string text) => Parse(text, listed: true);

        private object Parse(string text, bool listed)
        {
            var t = Current(text);
            object value = Type switch
            {
                Kind.Bool => bool.TryParse(t, out var b) ? b : null,
                Kind.Number => double.TryParse(t.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null,
                _ => t,
            };
            if (value == null || !listed || Values.Count == 0) return value;
            return Values.Any(v => Equals(Parse(v.Name, listed: false), value)) ? value : null;
        }

        /// <summary>A value as the files write it: <c>true</c>, <c>20</c>, <c>PTQ</c>.</summary>
        public static string Text(object value) => value switch
        {
            null => "",
            bool b => b ? "true" : "false",
            double d => d.ToString(CultureInfo.InvariantCulture),
            _ => value.ToString(),
        };

        /// <summary>The values to offer: those listed, else true and false.</summary>
        public IReadOnlyList<string> Choices =>
            Values.Count > 0 ? Values.Select(v => v.Name).ToList()
            : Type == Kind.Bool ? new[] { "true", "false" } : Array.Empty<string>();

        /// <summary>Why the text cannot be this option's; null when it can.</summary>
        public string Refusal(string text) =>
            Parse(text) != null ? null
            : Parse(text, listed: false) == null ? $"“{(text ?? "").Trim()}” is no value of the option “{Name}” ({Type.ToString().ToLowerInvariant()})."
            : $"“{(text ?? "").Trim()}” is not among the values the package accepts for “{Name}”: {string.Join(", ", Values.Select(v => v.Name.Length == 0 ? "empty" : v.Name))}.";

        /// <summary>Whether two declarations of one option agree: same type, same default.</summary>
        public bool AgreesWith(OptionDeclaration other) =>
            other.Type == Type && Equals(other.Parse(other.Default, listed: false), Parse(Default, listed: false));
    }
}
