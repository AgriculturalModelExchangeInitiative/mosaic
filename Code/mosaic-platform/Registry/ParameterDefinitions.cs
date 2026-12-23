using System;
using System.Collections.Generic;
using System.Linq;
using Mosaic.Components;

namespace Mosaic.Registry
{
    /// <summary>Who defines a parameter: the CROP2ML unit that reads it, the sheet of a package without one, or no one.</summary>
    public enum ParameterDefiner { Unit, Sheet, None }

    /// <summary>
    /// A parameter as it is defined: what it is (unit, description, category, bounds) comes from the package that reads it —
    /// its CROP2ML unit, or its sheet (<c>&lt;Package&gt;.component.xml</c>) when it has none —; its value for a species, and bounds
    /// narrower than the package's, from the model (<see cref="ModelParameters"/>).
    /// </summary>
    public sealed record ParameterDefinition(string Key, string Unit, string Description, string Category,
                                             double? Min, double? Max, double? Default, string DefaultSource,
                                             ParameterDefiner Definer, string By)
    {
        /// <summary>Who defines it, said: “Crop.lue (unit Lue)”, “SoilWaterBalance”.</summary>
        public string DefinedBy => Definer == ParameterDefiner.None ? "" : By;

        public string Range => Min is double min && Max is double max ? $"{Format(min)} … {Format(max)}" : "";

        private static string Format(double value) => value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
    }

    public static class ParameterDefinitions
    {
        /// <summary>
        /// The parameter a component reads from the parameter files, for that species: what its package says it is, and the value
        /// the model gives it.
        /// </summary>
        public static ParameterDefinition Of(ComponentDeclaration component, ComponentParameter parameter, ModelParameters model, string species)
        {
            if (component == null || parameter == null) return null;
            var key = parameter.FileName;
            var own = model?.Of(key, species);
            var declared = FromPackage(component, parameter);

            // the species' calibrated value first; the package's generic one when the model gives none
            double? value = own?.Default ?? declared?.Default;
            string source = own?.Default != null ? (own.Source.Length > 0 ? own.Source : "model") : declared?.Default != null ? declared.DeclaredBy : "";

            if (declared == null)
                return new ParameterDefinition(key, parameter.Unit, parameter.Description,
                    own == null ? "" : own.InVariety ? "genotypic" : "species",
                    own?.Min, own?.Max, value, source,
                    parameter.Unit.Length + parameter.Description.Length > 0 ? ParameterDefiner.Sheet : ParameterDefiner.None, component.PackageComponent);

            // CROP2ML leaves the unit empty for a quantity that has none
            return new ParameterDefinition(key, declared.Unit.Length > 0 ? declared.Unit : "dimensionless", declared.Description, declared.Category,
                // the species may narrow the package's bounds, never widen them
                Narrow(declared.Min, own?.Min, Math.Max), Narrow(declared.Max, own?.Max, Math.Min),
                value, source, ParameterDefiner.Unit, $"{component.PackageComponent} (unit {declared.DeclaredBy})");
        }

        /// <summary>
        /// Whether a parameter lives in the variety's file rather than the species': as the model says it, else by the category
        /// its package gives it.
        /// </summary>
        public static bool InVariety(ParameterDefinition defined, ModelParameters model, string species) =>
            defined != null && (model?.Of(defined.Key, species)?.InVariety ?? defined.Category == "genotypic");

        /// <summary>The parameter as the CROP2ML unit of the component's package declares it; null for a package without one.</summary>
        public static PackageParameter FromPackage(ComponentDeclaration component, ComponentParameter parameter)
        {
            if (component == null || parameter == null || string.IsNullOrWhiteSpace(component.PackageComponent)) return null;
            var layout = PackageUnits.Of(component.PackageComponent);
            return layout.Parameters.TryGetValue(parameter.Name, out var declared) ? declared : null;
        }

        private static double? Narrow(double? package, double? species, Func<double, double, double> pick) =>
            package is double c && species is double s ? pick(c, s) : package ?? species;
    }
}
