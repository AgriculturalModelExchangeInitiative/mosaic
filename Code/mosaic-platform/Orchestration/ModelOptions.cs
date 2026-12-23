using System;
using System.Collections.Generic;
using System.Linq;
using Mosaic.Components;
using Mosaic.Registry;

namespace Mosaic.Orchestration
{
    /// <summary>
    /// The options of a model: those its packages declare (<see cref="OptionDeclaration"/>), each with the packages that
    /// declare it. Nothing here knows an option by its name: a model has the options of its packages, and no other.
    /// </summary>
    public sealed class ModelOptions
    {
        public static readonly ModelOptions None = new(new Dictionary<string, List<(string, OptionDeclaration)>>());

        // by option: the components that declare it, and how
        private readonly Dictionary<string, List<(string Component, OptionDeclaration Option)>> _declarers;

        private ModelOptions(Dictionary<string, List<(string, OptionDeclaration)>> declarers) => _declarers = declarers;

        /// <summary>The options, by name, as their first package declares them.</summary>
        public IReadOnlyDictionary<string, OptionDeclaration> Declared =>
            _declarers.ToDictionary(d => d.Key, d => d.Value[0].Option, StringComparer.Ordinal);

        /// <summary>The components that declare the option.</summary>
        public IEnumerable<string> DeclaredBy(string name) =>
            _declarers.TryGetValue(name ?? "", out var all) ? all.Select(d => d.Component) : Enumerable.Empty<string>();

        /// <summary>
        /// The options the components declare, and what is wrong: an option said wrong, two packages that disagree on one,
        /// a parameter that reads an option its package does not declare.
        /// </summary>
        public static ModelOptions Of(IEnumerable<ComponentDeclaration> components, List<string> refused)
        {
            var all = components.Concat(components.SelectMany(c => c.Units)).Distinct().ToList();
            var declarers = new Dictionary<string, List<(string, OptionDeclaration)>>(StringComparer.Ordinal);
            var packages = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var component in all)
            {
                refused.AddRange(component.OptionProblems);
                foreach (var option in component.Options)
                {
                    if (!declarers.TryGetValue(option.Name, out var list)) declarers[option.Name] = list = new();
                    // a composite's units carry their package's declarations: the package declares once
                    if (list.Any(d => d.Item1 == component.Name || ReferenceEquals(d.Item2.Element, option.Element)
                                      || (component.PackageComponent.Length > 0 && packages[d.Item1] == component.PackageComponent))) continue;
                    packages[component.Name] = component.PackageComponent;
                    if (list.Count > 0 && !list[0].Item2.AgreesWith(option))
                        refused.Add($"The option “{option.Name}” is declared by {list[0].Item1} ({list[0].Item2.Type.ToString().ToLowerInvariant()}, "
                                    + $"default “{list[0].Item2.Default}”) and by {component.Name} ({option.Type.ToString().ToLowerInvariant()}, "
                                    + $"default “{option.Default}”): they must agree.");
                    list.Add((component.Name, option));
                }
            }
            foreach (var component in all)
                foreach (var parameter in component.Parameters.Where(p => p.Source == ParameterSource.Project
                                                                          && (p.Reference ?? "").StartsWith(OptionDeclaration.Prefix, StringComparison.Ordinal)))
                {
                    var name = parameter.Reference.Substring(OptionDeclaration.Prefix.Length);
                    if (!component.Options.Any(o => o.Name == name))
                        refused.Add($"{component.Name}: the parameter “{parameter.Name}” reads the option “{name}”, which its package does not declare "
                                    + $"(<option name=\"{name}\" type=\"…\" default=\"…\" />).");
                }
            return new ModelOptions(declarers);
        }

        /// <summary>Why the text cannot be the option's: no package declares it, or one does not accept it; null when it can.</summary>
        public string Refusal(string name, string text)
        {
            if (!_declarers.TryGetValue(name ?? "", out var all))
                return $"The option “{name}” is declared by no package of the model.";
            foreach (var (component, option) in all)
                if (option.Refusal(text) is { } why) return $"{why} ({component})";
            return null;
        }

        /// <summary>
        /// The value of every option: what <paramref name="said"/> says of it (null: nothing), else its default — typed
        /// (bool, double, string). A value a package does not accept is refused.
        /// </summary>
        public IReadOnlyDictionary<string, object> Values(Func<string, string> said)
        {
            var values = new Dictionary<string, object>(StringComparer.Ordinal);
            var refused = new List<string>();
            foreach (var (name, all) in _declarers)
            {
                var text = said(name) ?? all[0].Option.Default;
                if (Refusal(name, text) is { } why) refused.Add(why);
                else values[name] = all[0].Option.Parse(text);
            }
            if (refused.Count > 0) throw new InvalidOperationException("The model's options are refused: " + string.Join(" ", refused));
            return values;
        }
    }
}
