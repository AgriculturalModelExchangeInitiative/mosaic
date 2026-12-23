using System;
using System.Collections.Generic;
using System.Linq;
using Mosaic.Components;
using Mosaic.Registry;
using Mosaic.Simulation;

namespace Mosaic.Kiosk
{
    /// <summary>Who defines a kiosk key: the package that writes it, or the host.</summary>
    public enum KeyDefiner
    {
        /// <summary>The package of the component that writes it: its CROP2ML output's unit and description, else its sheet's.</summary>
        PackageComponent,
        /// <summary>The simulation puts it on the board (its components' sheets, SimulationVariables).</summary>
        Host,
        /// <summary>Nobody says what it is.</summary>
        None,
    }

    /// <summary>One key of the kiosk of a model, as its definer says it.</summary>
    public sealed record KeyDefinition(string Key, string Unit, string Description, KeyDefiner Definer, string By)
    {
        /// <summary>“package Wheat_DM”, “host”, “nobody”.</summary>
        public string DefinedBy => Definer switch
        {
            KeyDefiner.PackageComponent => "package " + By,
            KeyDefiner.Host => "host",
            _ => "nobody",
        };
    }

    /// <summary>
    /// The kiosk catalogue of a model, derived from its components (« le composant définit », 26 nov. 2026): a key exists because
    /// a component writes it (<c>&lt;out key var&gt;</c>), and its definition is the output of that component's CROP2ML package, else of its sheet —
    /// PCSE's <c>register_variable</c> by the owner, APSIM's attributes of the property. The simulation defines its
    /// own the same way (SimulationComponents, SimulationVariables). There is no central catalogue of keys.
    /// </summary>
    public static class KioskDefinitions
    {
        /// <summary>
        /// The keys the components read or write, each defined; <paramref name="components"/> first (the model's), then
        /// <paramref name="others"/> (the rest of the registry), whose writers define the keys the model's do not write.
        /// </summary>
        public static IReadOnlyDictionary<string, KeyDefinition> Of(IEnumerable<ComponentDeclaration> components, IEnumerable<ComponentDeclaration> others = null)
        {
            var found = new Dictionary<string, KeyDefinition>(StringComparer.Ordinal);
            var layouts = new Dictionary<string, PackageLayout>(StringComparer.Ordinal);
            var all = (components ?? Enumerable.Empty<ComponentDeclaration>()).Concat(others ?? Enumerable.Empty<ComponentDeclaration>())
                .Concat(SimulationComponents.Declarations()).ToList();

            foreach (var unit in all.SelectMany(m => m.Called))
                foreach (var key in unit.Outputs.Where(k => !string.IsNullOrWhiteSpace(k)))
                {
                    if (found.TryGetValue(key, out var had) && had.Definer == KeyDefiner.PackageComponent) continue;
                    var defined = FromPackage(unit, key, layouts);
                    // the simulation's own components (weather, management) are the host, as their sheet says them
                    if (defined != null) found[key] = SimulationComponents.Contains(unit.Name) ? defined with { Definer = KeyDefiner.Host, By = "" } : defined;
                    else if (had == null) found[key] = new KeyDefinition(key, "", "", KeyDefiner.None, unit.PackageComponent?.Trim() ?? "");
                }

            foreach (var key in all.SelectMany(m => m.Called).SelectMany(m => m.Inputs).Where(i => !i.IsConstant).Select(i => i.Key)
                                   .Concat(KnownVariables.All.Keys))
                if (!string.IsNullOrWhiteSpace(key) && !found.ContainsKey(key))
                    found[key] = FromHost(key);

            return found;
        }

        /// <summary>
        /// The variables a model leaves on the kiosk, each defined: what its components write, and what the simulation does. What
        /// an output may name.
        /// </summary>
        public static IReadOnlyDictionary<string, KeyDefinition> WrittenBy(IReadOnlyCollection<ComponentDeclaration> components)
        {
            var written = components.Concat(SimulationComponents.Declarations()).SelectMany(m => m.Called).SelectMany(m => m.Outputs)
                .Concat(KnownVariables.OfSimulation.Where(v => v.Description.Length > 0).Select(v => v.Key))
                .ToHashSet(StringComparer.Ordinal);
            return Of(components).Where(d => written.Contains(d.Key)).ToDictionary(d => d.Key, d => d.Value, StringComparer.Ordinal);
        }

        /// <summary>What the writer's package says of the variable it publishes under the key; null when it says nothing.</summary>
        public static KeyDefinition FromPackage(ComponentDeclaration writer, string key, Dictionary<string, PackageLayout> layouts = null)
        {
            var sheet = writer.OutputDefinitions.TryGetValue(key, out var written) ? written : ("", "");
            if (!writer.OutputVariables.TryGetValue(key, out var var)) var = "";
            var packageComponent = writer.PackageComponent?.Trim() ?? "";
            PackageLayout layout;
            if (layouts == null) layout = PackageUnits.Of(packageComponent);
            else if (!layouts.TryGetValue(packageComponent, out layout)) layouts[packageComponent] = layout = PackageUnits.Of(packageComponent);
            var name = PackageUnits.CompositeVariable(var);
            string unit = "", description = "";
            if (layout.Definitions.TryGetValue(name, out var said)) (unit, description) = (said.Unit, said.Description);
            if (unit.Length == 0) unit = sheet.Item1;
            if (description.Length == 0) description = sheet.Item2;
            return unit.Length == 0 && description.Length == 0 ? null : new KeyDefinition(key, unit, description, KeyDefiner.PackageComponent, packageComponent);
        }

        /// <summary>The unit the reader's package expects of the variable it takes the key under; empty when it says none.</summary>
        public static string ExpectedUnit(ComponentDeclaration reader, ComponentInput input)
        {
            if (reader == null || input == null || string.IsNullOrWhiteSpace(input.Var)) return "";
            var owner = reader.Called.FirstOrDefault(u => u.Inputs.Contains(input)) ?? reader;
            return PackageUnits.Of(owner.PackageComponent?.Trim() ?? "").InputUnits.TryGetValue(PackageUnits.CompositeVariable(input.Var), out var unit) ? unit : "";
        }

        /// <summary>The unit the writer's package gives the key; empty when it says none.</summary>
        public static string GivenUnit(ComponentDeclaration writer, string key)
        {
            if (writer == null) return "";
            foreach (var unit in writer.Called.Where(u => u.Outputs.Contains(key)))
                if (FromPackage(unit, key) is { Unit.Length: > 0 } defined) return defined.Unit;
            return "";
        }

        /// <summary>
        /// Two writings of the same unit: “g/m2” and “g m-2”, “°C d” and “degC d”, spaces and case aside. Units written
        /// differently are not converted: a mismatch is reported, its reading left to the modeller.
        /// </summary>
        public static bool SameUnit(string a, string b)
        {
            static string Canon(string u)
            {
                var s = (u ?? "").Trim().ToLowerInvariant().Replace("°c", "degc").Replace("degree celsius", "degc").Replace("celsius", "degc");
                s = System.Text.RegularExpressions.Regex.Replace(s, @"/\s*([a-z0-9]+?)(\d*)\b", m => $" {m.Groups[1].Value}-{(m.Groups[2].Value.Length == 0 ? "1" : m.Groups[2].Value)}");
                s = System.Text.RegularExpressions.Regex.Replace(s, @"\^", "");
                return string.Join(" ", s.Split(new[] { ' ', '.', '*', '·' }, StringSplitOptions.RemoveEmptyEntries).OrderBy(x => x, StringComparer.Ordinal));
            }
            return Canon(a) == Canon(b);
        }

        private static KeyDefinition FromHost(string key) =>
            KnownVariables.Describe(key) is { } description
                ? new KeyDefinition(key, KnownVariables.UnitOf(key), description, KeyDefiner.Host, "")
                : new KeyDefinition(key, "", "", KeyDefiner.None, "");
    }
}
