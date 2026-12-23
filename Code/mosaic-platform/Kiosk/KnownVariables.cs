using System;
using System.Collections.Generic;
using System.Linq;

namespace Mosaic.Kiosk
{
    /// <summary>
    /// Every variable the simulation declares, by key (<see cref="SimulationVariables"/>) — so a screen can describe a key
    /// a component names, and say when a key is declared nowhere. The keys of a model are defined by the packages that
    /// write them (<see cref="KioskDefinitions"/>), not here.
    /// </summary>
    public static class KnownVariables
    {
        private static IReadOnlyDictionary<string, VariableInfo> _all;

        public static IReadOnlyDictionary<string, VariableInfo> All => _all ??= Read();

        /// <summary>
        /// The variable a key names: the catalogue's own when it declares the key, so that it equals the
        /// one the adapters use; otherwise a new one, the same for every component that names the key.
        /// </summary>
        public static VariableInfo Of(string key) =>
            All.TryGetValue(key, out var known) ? known : new VariableInfo(key, "");

        /// <summary>The key's unit, or the empty string when the catalogue gives none.</summary>
        public static string UnitOf(string key) =>
            key == null ? ""
            : All.TryGetValue(key, out var variable) && variable.Unit.Length > 0 ? variable.Unit
            : "";

        /// <summary>The key's description, or null when the catalogue says nothing of it: its writer does.</summary>
        public static string Describe(string key) =>
            key != null && All.TryGetValue(key, out var variable) && variable.Description.Length > 0 ? variable.Description : null;

        /// <summary>The variables the platform names (<see cref="SimulationVariables"/>): those it describes are the simulation's own.</summary>
        public static IReadOnlyList<VariableInfo> OfSimulation { get; } = Named(typeof(SimulationVariables)).ToList();

        // the platform's own first: it describes them
        private static IReadOnlyDictionary<string, VariableInfo> Read() =>
            OfSimulation
                .GroupBy(v => v.Key, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        private static IEnumerable<VariableInfo> Named(Type type) =>
            type.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                .Where(f => f.FieldType == typeof(VariableInfo))
                .Select(f => (VariableInfo)f.GetValue(null))
                .Where(v => v != null)
                .Concat(type.GetNestedTypes().SelectMany(Named));
    }
}
