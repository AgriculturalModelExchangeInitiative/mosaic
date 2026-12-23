using System;
using System.Collections.Generic;
using System.Linq;

using Mosaic.Components;
using Mosaic.Registry;

namespace Mosaic.Ui
{
    /// <summary>
    /// A package as the Packages page lists it: every package a component of the registry calls, and every one installed that
    /// no component calls yet. Its category is the one its modeller gave it (<see cref="PackageCategories"/>). What it
    /// declares is read off the assembly when it describes itself (BioMA's VarInfo),
    /// otherwise off its sources' header (<see cref="PackageShape"/>), only once it is shown.
    /// </summary>
    public sealed class PackageRow
    {
        public const string NoCategory = "No category";

        private readonly PackageSurface _surface;
        private readonly string _sourceRoot;
        private IReadOnlyList<SurfaceVariable> _variables;
        private IReadOnlyList<EntryPoint> _entryPoints;

        public PackageRow(string name, IReadOnlyList<ComponentDeclaration> components, PackageSurface surface, string sourceRoot,
                          string category, string implements, (string Version, bool Settable) version = default)
        {
            Version = version.Version ?? "";
            VersionSettable = version.Settable;
            Name = name;
            Components = components;
            _surface = surface;
            _sourceRoot = sourceRoot;
            Category = category.Length > 0 ? category : NoCategory;
            Implements = implements;
        }

        public string Name { get; }

        /// <summary>Its version: its CROP2ML metadata.xml's, else its branchement's; empty when it says none.</summary>
        public string Version { get; }

        /// <summary>Whether MOSAIC may change its version: not when its metadata.xml says it.</summary>
        public bool VersionSettable { get; }

        /// <summary>The components of the registry that call it.</summary>
        public IReadOnlyList<ComponentDeclaration> Components { get; }

        /// <summary>The category the modeller filed it in.</summary>
        public string Category { get; }

        /// <summary>The component of the crop it implements; empty when it says none.</summary>
        public string Implements { get; }

        public string Line =>
            Category + (Version.Length == 0 ? "" : " · " + Version) + " · " + (Components.Count == 0 ? "called by no component" : Components.Count == 1 ? "1 component" : $"{Components.Count} components");

        public IReadOnlyList<SurfaceVariable> Variables
        {
            get
            {
                if (_variables != null) return _variables;
                if (_surface != null) return _variables = _surface.Variables;

                var found = new List<SurfaceVariable>();
                var seen = new HashSet<(string, string)>();
                var methods = Components.Select(m => m.MethodOrDefault).Distinct(StringComparer.Ordinal).DefaultIfEmpty(null);
                foreach (var method in methods)
                {
                    var shape = PackageShape.Read(_sourceRoot, Name, method);
                    if (shape.IsHost)
                    {
                        // a package of the host: what its components say it reads, publishes and is given
                        foreach (var component in Components.Where(m => m.MethodOrDefault == (method ?? m.MethodOrDefault)))
                        {
                            foreach (var input in component.Inputs.Where(i => !string.IsNullOrWhiteSpace(i.Key) && !i.Condition))
                                Add(input.PreviousStep ? "input (the previous step)" : "input", input.Var ?? input.Key, "", "", input.Key, "");
                            foreach (var key in component.Outputs)
                                Add("output", component.OutputVariables.TryGetValue(key, out var v) ? v : key, "", "", key, "");
                            foreach (var p in component.Parameters)
                                Add("parameter", p.Name, p.Source.ToString(), "", p.Reference ?? "", "");
                        }
                        continue;
                    }
                    foreach (var v in shape.Inputs)
                        Add(v.PreviousStep ? "input (the previous step)" : "input", v.Name, v.Category, v.Unit, v.Description, "");
                    foreach (var v in shape.Outputs)
                        Add("output", v.Name, v.Category, v.Unit, v.Description, "");
                    foreach (var p in shape.Parameters)
                        Add("parameter", p.Name, p.Category, p.Unit, p.Description, p.Range);
                }
                return _variables = found;

                void Add(string role, string name, string type, string unit, string description, string range)
                {
                    if (seen.Add((role, name))) found.Add(new SurfaceVariable(role, name, type, unit, description, range));
                }
            }
        }

        public IReadOnlyList<EntryPoint> EntryPoints
        {
            get
            {
                if (_entryPoints != null) return _entryPoints;
                if (_surface != null) return _entryPoints = _surface.EntryPoints;
                var shape = PackageShape.Read(_sourceRoot, Name, null);
                return _entryPoints = shape.Methods.Select(m => new EntryPoint(Name, m, "")).ToList();
            }
        }
    }
}
