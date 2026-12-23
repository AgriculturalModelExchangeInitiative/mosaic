using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Mosaic.Components
{
    /// <summary>One thing a package exposes, as the package itself describes it.</summary>
    public sealed record SurfaceVariable(
        string Owner, string Name, string Type, string Units, string Description, string Range);

    /// <summary>A method the step could call on a package.</summary>
    public sealed record EntryPoint(string Owner, string Name, string Takes);

    /// <summary>
    /// What a package exposes, read off the compiled assembly.
    ///
    /// <para><b>Nothing here is written by us.</b> A BioMA or CROP2ML package declares every one of
    /// its variables with a name, a description, a unit, a type and bounds, in a generated
    /// <c>…VarInfo</c> class — and those declarations are filled by a STATIC CONSTRUCTOR, so reading
    /// one property is enough to populate them. Nothing has to be called, and no package has to be
    /// modified to be read.</para>
    ///
    /// <para><b>That is what makes a correspondence a correspondence and not a translation.</b> The
    /// package describes its side, a role declares its own, and what remains between the two is a
    /// mapping of names — which a screen can hold, and which the units on both sides can even
    /// pre-fill. Without this reader the mapping would have to be typed from memory against a
    /// package's source.</para>
    ///
    /// <para><b>A package is an assembly.</b> That is how they arrive: one project per package,
    /// nine of them for soil temperature alone. A DLL that holds no declaration is not a package
    /// and is skipped silently.</para>
    /// </summary>
    public sealed class PackageSurface
    {
        private static IReadOnlyList<PackageSurface> _installed;

        public static IReadOnlyList<PackageSurface> Installed => _installed ??= ReadAll();

        public string Name { get; private init; }
        public IReadOnlyList<SurfaceVariable> Variables { get; private init; }
        public IReadOnlyList<EntryPoint> EntryPoints { get; private init; }

        /// <summary>
        /// Every assembly beside this one that declares variables.
        ///
        /// <para>Loading is attempted on each file and failures are dropped: the output directory
        /// holds framework assemblies, native wrappers and the odd unloadable file, and none of them
        /// is a package. A single bad DLL must not empty the screen.</para>
        /// </summary>
        private static IReadOnlyList<PackageSurface> ReadAll()
        {
            var found = new List<PackageSurface>();

            foreach (var file in Directory.GetFiles(AppContext.BaseDirectory, "*.dll"))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                if (Skip(name)) continue;

                Assembly assembly;
                try { assembly = Assembly.LoadFrom(file); }
                catch (Exception) { continue; }

                var variables = Describe(assembly);
                if (variables.Count == 0) continue;

                found.Add(new PackageSurface
                {
                    Name = name,
                    Variables = variables,
                    EntryPoints = Methods(assembly),
                });
            }

            return found.OrderBy(c => c.Name, StringComparer.Ordinal).ToList();
        }

        private static bool Skip(string name) =>
            name.StartsWith("System.", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.", StringComparison.Ordinal)
            || name.StartsWith("netstandard", StringComparison.Ordinal)
            || name.StartsWith("WindowsBase", StringComparison.Ordinal)
            || name.StartsWith("Presentation", StringComparison.Ordinal);

        /// <summary>
        /// The variables a generated <c>…VarInfo</c> class declares.
        ///
        /// <para>Read without a reference to CRA.ModelLayer: the properties are fetched by name off
        /// whatever object comes back. A compile-time reference would buy nothing and would tie this
        /// reader to one package framework — a package that describes itself some other way can
        /// be added here without the model gaining a dependency.</para>
        /// </summary>
        private static IReadOnlyList<SurfaceVariable> Describe(Assembly assembly)
        {
            var variables = new List<SurfaceVariable>();

            foreach (var type in Types(assembly).Where(t => t.Name.EndsWith("VarInfo", StringComparison.Ordinal)))
            {
                foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Static))
                {
                    if (!property.PropertyType.Name.EndsWith("VarInfo", StringComparison.Ordinal)) continue;

                    object declaration;
                    try { declaration = property.GetValue(null); }
                    catch (Exception) { continue; }
                    if (declaration is null) continue;

                    var name = Text(declaration, "Name");
                    if (string.IsNullOrEmpty(name)) continue;

                    variables.Add(new SurfaceVariable(
                        Owner: type.Name,
                        Name: name,
                        Type: Text(declaration, "ValueType"),
                        Units: Text(declaration, "Units"),
                        Description: Text(declaration, "Description"),
                        Range: Bounds(declaration)));
                }
            }

            return variables.OrderBy(v => v.Owner, StringComparer.Ordinal)
                            .ThenBy(v => v.Name, StringComparer.Ordinal)
                            .ToList();
        }

        /// <summary>
        /// The methods the step could call: public, returning nothing, and taking only the
        /// package's own classes — which is the shape of <c>Init</c> and <c>CalculateModel</c>, and
        /// excludes everything a package does for itself.
        /// </summary>
        private static IReadOnlyList<EntryPoint> Methods(Assembly assembly)
        {
            var points = new List<EntryPoint>();

            foreach (var type in Types(assembly))
            {
                if (type.Name.EndsWith("VarInfo", StringComparison.Ordinal)) continue;

                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance
                                                       | BindingFlags.DeclaredOnly))
                {
                    if (method.IsSpecialName || method.ReturnType != typeof(void)) continue;

                    var parameters = method.GetParameters();
                    if (parameters.Length == 0) continue;
                    if (!parameters.All(p => p.ParameterType.Assembly == assembly)) continue;

                    points.Add(new EntryPoint(
                        type.Name, method.Name,
                        string.Join(", ", parameters.Select(p => p.ParameterType.Name))));
                }
            }

            return points.OrderBy(p => p.Owner, StringComparer.Ordinal)
                         .ThenBy(p => p.Name, StringComparer.Ordinal)
                         .ToList();
        }

        /// <summary>An assembly that cannot list all its types still lists most of them.</summary>
        private static IEnumerable<Type> Types(Assembly assembly)
        {
            try { return assembly.GetTypes(); }
            catch (ReflectionTypeLoadException partial) { return partial.Types.Where(t => t != null); }
            catch (Exception) { return Array.Empty<Type>(); }
        }

        private static string Text(object declaration, string property)
        {
            try
            {
                var value = declaration.GetType().GetProperty(property)?.GetValue(declaration);
                if (value is null) return "";

                // ValueType is itself a description rather than a string, and carries its own name.
                var named = value.GetType().GetProperty("Name")?.GetValue(value);
                return (named ?? value).ToString();
            }
            catch (Exception) { return ""; }
        }

        private static string Bounds(object declaration)
        {
            var min = Text(declaration, "MinValue");
            var max = Text(declaration, "MaxValue");
            var fallback = Text(declaration, "DefaultValue");

            if (string.IsNullOrEmpty(min) && string.IsNullOrEmpty(max)) return "";
            return $"{min} … {max}" + (string.IsNullOrEmpty(fallback) ? "" : $"  (default {fallback})");
        }
    }
}
