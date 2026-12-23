using System;
using System.Collections.Generic;
using System.Linq;
using Mosaic.Checks;
using Mosaic.Registry;

namespace Mosaic.Components
{
    /// <summary>One thing wrong with how a component plugs a CROP2ML package in: a short tag, what, and the remedy.</summary>
    public sealed record IntegrationFinding(bool Blocks, string Tag, string Says, string Remedy);

    /// <summary>
    /// The branchement of a CROP2ML package checked against the package, before any run: what otherwise fails at the first
    /// call (a variable the package does not have) or never (a the previous step neither carried nor read, which stays at its
    /// default every morning: 9 Dec. 2026, the ears that never grew past one step's gain), and the type a link hands
    /// against the one the unit declares. The same rule as Code/Crop2mlCheck/crop2ml_check.py for the yesterdays.
    /// </summary>
    public static class PackageIntegration
    {
        public static List<IntegrationFinding> Check(ComponentDeclaration component)
        {
            var found = new List<IntegrationFinding>();
            if (component == null || component.IsComposite || string.IsNullOrWhiteSpace(component.PackageComponent)) return found;
            var layout = PackageUnits.Of(component.PackageComponent);
            if (layout.Units.Count == 0) return found;

            // the variables it can name: those of the composite, or of the one unit it calls
            var units = component.Unit != null ? layout.Units.Where(u => u.Name == component.Unit).ToList() : layout.Units.ToList();
            var known = new HashSet<string>(layout.Datatypes.Keys, StringComparer.Ordinal);
            known.UnionWith(layout.Parameters.Keys);
            known.UnionWith(units.SelectMany(u => u.Reads.Concat(u.Writes).Concat(u.Inputs)));

            bool Knows(string var)
            {
                var v = PackageUnits.CompositeVariable(var);
                return v.Length == 0 || known.Contains(v) || v.EndsWith("_t1", StringComparison.Ordinal) && known.Contains(v[..^3]);
            }

            var unknown = component.Inputs.Where(i => !string.IsNullOrEmpty(i.Var) && !i.Condition).Select(i => i.Var)
                .Concat(component.OutputVariables.Values)
                .Concat(component.Parameters.Select(p => p.Name))
                .Concat(component.Carries.Select(c => c.Var))
                .Where(v => !string.IsNullOrWhiteSpace(v) && !Knows(v))
                .Distinct(StringComparer.Ordinal).OrderBy(v => v, StringComparer.Ordinal).ToList();
            if (unknown.Count > 0)
                found.Add(new IntegrationFinding(true, "variable",
                    (unknown.Count == 1 ? $"Names “{unknown[0]}”, which " : $"Names {unknown.Count} variables that ")
                    + $"{component.PackageComponent} does not declare{(component.Unit != null ? $" in its unit {component.Unit}" : "")}: the run would stop at its first call."
                    + (unknown.Count == 1 ? "" : "\n" + string.Join("\n", unknown.Select(v => "· " + v))),
                    "Correct the name to the package's (crop2ml/), or remove the line."));

            // each the previous step its units' algorithms read: carried by the host, or read from the board
            var carried = component.Carries.Select(c => c.Var).ToHashSet(StringComparer.Ordinal);
            var read = component.Inputs.Where(i => i.PreviousStep && !string.IsNullOrEmpty(i.Var))
                             .Select(i => i.Var.StartsWith("s1.", StringComparison.Ordinal) ? i.Var[3..] : i.Var)
                             .ToHashSet(StringComparer.Ordinal);
            var alone = units.SelectMany(u => layout.PreviousSteps.TryGetValue(u.Name, out var y) ? y : Array.Empty<string>())
                .Distinct(StringComparer.Ordinal)
                .Where(n => !carried.Contains(n[..^3]) && !read.Contains(n) && !read.Contains(n[..^3]))
                .OrderBy(n => n, StringComparer.Ordinal).ToList();
            if (alone.Count > 0)
                found.Add(new IntegrationFinding(true, "carry",
                    (alone.Count == 1 ? $"Its package reads “{alone[0]}”, the previous step's value, which " : $"Its package reads {alone.Count} of the previous step's values that ")
                    + "it neither carries nor reads from the previous step: each morning "
                    + (alone.Count == 1 ? "it is" : "they are") + " back to the default, with no error."
                    + (alone.Count == 1 ? "" : "\n" + string.Join("\n", alone.Select(n => "· " + n))),
                    "Carry its own state (Carry: this step's value becomes the previous step's each morning), or read it from the component that "
                    + "writes it, as the previous step's input."));
            return found;
        }

        /// <summary>The datatype the unit declares for the variable a component's input or output names; empty when none.</summary>
        public static string TypeOf(ComponentDeclaration component, string var)
        {
            if (component == null || string.IsNullOrEmpty(var) || string.IsNullOrWhiteSpace(component.PackageComponent)) return "";
            var types = PackageUnits.Of(component.PackageComponent).Datatypes;
            var v = PackageUnits.CompositeVariable(var);
            // an element of a list is of the list's element type
            bool element = var.Contains('[');
            if (!types.TryGetValue(v, out var type)) return "";
            return element && type.EndsWith("LIST", StringComparison.Ordinal) ? type[..^4] : type;
        }

        /// <summary>
        /// Two declared types a link can join: the same, or a number into a number — an INT read as a DOUBLE. A list into a
        /// value, a value into a list, a flag into a number are not.
        /// </summary>
        public static bool Joins(string given, string expected)
        {
            if (given.Length == 0 || expected.Length == 0 || given == expected) return true;
            return given == "INT" && expected == "DOUBLE" || given == "INTLIST" && expected == "DOUBLELIST";
        }
    }
}
