using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

using Mosaic.Components;
using Mosaic.Orchestration;
using Mosaic.Project;

namespace Mosaic.Registry
{
    /// <summary>
    /// A category the modeller files packages in: its name, its colour. It holds no variable and orders nothing.
    /// <see cref="Parent"/> is the category it sits in, empty at the top.
    /// </summary>
    public sealed record Category(string Name, string Colour = "", string Description = "", string Parent = "");

    /// <summary>
    /// The modeller's categories, <c>categories.txt</c> in their library (<see cref="ModelLibrary"/>): a tag they give the
    /// packages installed, when they want — at the import or later —, and the tree the tags are drawn in. The platform ships
    /// the tree in its registry (<see cref="Shipped"/>), in the same form; the library's adds to it and wins.
    /// <code>
    /// contract categories 1
    ///
    /// category "Soil" colour #A07E5A "What happens in the soil."
    ///   category "Soil water"
    ///     package SoilWaterBalance implements "Soil water dynamics"
    /// </code>
    /// The registry's form (<c>moments.txt</c>, <c>formats/</c>): one line per entry, what is in a category indented under it,
    /// a name or a text with spaces between quotes, <c>#</c> a comment.
    ///
    /// <para><b>The modeller's configuration of the platform, not the package's nor the model's.</b> A tag: a package says
    /// nothing of it, a model (<c>.model.xml</c>) only says which components it runs. Kept in the library, not beside the
    /// packages, so that the packages folder holds packages only. A run does not read this file: a package without a
    /// category runs as any other.</para>
    ///
    /// <para><b>implements</b> names the component of the crop a package computes: several packages that implement the same
    /// one — the soil temperatures of six platforms — are alternatives, listed under it.</para>
    /// </summary>
    public sealed class PackageCategories
    {
        public const string FileName = "categories.txt";

        /// <summary>
        /// The contract the file follows, said on its first line (<c>contract categories 1</c>); another version is refused.
        /// </summary>
        public const string Contract = "categories 1";

        /// <summary>The simulation's own steps, which no package computes: always there, never written.</summary>
        public static readonly IReadOnlyList<Category> Simulation = new[]
        {
            new Category("Weather", "#9FB8C8", "The weather file, read before any component."),
            new Category("Management", "#C9A26B", "Fertilisation, scheduled and automatic irrigation."),
        };

        /// <summary>Whether a category is the simulation's: neither renamed, removed, nor given a package.</summary>
        public static bool IsSimulation(string category) => Simulation.Any(s => s.Name == category);

        /// <summary>The library's categories; null without a library.</summary>
        public static string Location => ModelLibrary.FileOf(FileName);

        /// <summary>The platform's categories, shipped in its registry: the tree, read under the library's.</summary>
        public static string Shipped => Path.Combine(RegistryText.Folder, FileName);

        /// <summary>
        /// The categories the modeller sees: the library's, then those of the platform's registry it does not have — the
        /// library's word wins, on a category as on a package. What is saved goes to the library only.
        /// </summary>
        public static PackageCategories LoadAll()
        {
            var categories = Load(Location);
            if (File.Exists(Shipped)) categories.ReadFile(Shipped);
            return categories;
        }

        /// <summary>The categories, in the order they are drawn.</summary>
        public List<Category> Categories { get; } = new();

        // the packages, in the order of the file
        private readonly List<(string Package, string Category, string Implements)> _packages = new();

        /// <summary>The registry of that file; empty when there is none yet.</summary>
        public static PackageCategories Load(string path)
        {
            var registry = new PackageCategories();
            if (path != null && File.Exists(path)) registry.ReadFile(path);
            return registry;
        }

        // a file read over what is there: what is already there stays
        private void ReadFile(string path)
        {
            var open = new List<(int Indent, string Category)>();   // the categories the next lines may sit in
            foreach (var line in RegistryText.Read(path, Contract))
            {
                while (open.Count > 0 && open[^1].Indent >= line.Indent) open.RemoveAt(open.Count - 1);
                var parent = open.Count > 0 ? open[^1].Category : "";
                var name = line.Name;
                if (name.Length == 0) throw new InvalidDataException($"{line.Where}: a {line.Keyword} without a name.");
                switch (line.Keyword)
                {
                    case "category":
                        if (Find(name) == null) Categories.Add(new Category(name, line.Value("colour"), line.Text("colour"), parent));
                        open.Add((line.Indent, name));
                        break;
                    case "package":
                        if (parent.Length == 0) throw new InvalidDataException($"{line.Where}: the package {name} is in no category.");
                        if (_packages.All(p => p.Package != name)) _packages.Add((name, parent, line.Value("implements")));
                        break;
                    default:
                        throw new InvalidDataException($"{line.Where}: “{line.Keyword}” is neither a category nor a package.");
                }
            }
        }

        // ------------------------------------------------------------------ the packages

        /// <summary>The category of a package; the empty string when it has none.</summary>
        public string Of(string package) => _packages.FirstOrDefault(p => p.Package == Key(package)).Category ?? "";

        /// <summary>The component of the crop a package implements; the empty string when it says none.</summary>
        public string ImplementedBy(string package) => _packages.FirstOrDefault(p => p.Package == Key(package)).Implements ?? "";

        /// <summary>
        /// A package put in a category — made at the top when there is none of that name —, last in it unless it was there
        /// already; out of any for an empty one.
        /// </summary>
        public void Put(string package, string category, string implements = "")
        {
            package = Key(package);
            category = (category ?? "").Trim();
            if (package.Length == 0) return;
            if (category.Length > 0 && Find(category) == null) Categories.Add(new Category(category));
            int at = _packages.FindIndex(p => p.Package == package);
            var filed = (package, category, (implements ?? "").Trim());
            if (at >= 0 && _packages[at].Category == category) { _packages[at] = filed; return; }
            if (at >= 0) _packages.RemoveAt(at);
            if (category.Length > 0) _packages.Add(filed);
        }

        /// <summary>A package put before another of its category; last when that one is null.</summary>
        public void Place(string package, string before)
        {
            package = Key(package);
            before = Key(before);
            int at = _packages.FindIndex(p => p.Package == package);
            if (at < 0 || package == before) return;
            var moved = _packages[at];
            _packages.RemoveAt(at);
            int to = _packages.FindIndex(p => p.Package == before);
            _packages.Insert(to < 0 ? _packages.Count : to, moved);
        }

        /// <summary>The packages filed directly in a category, in their order.</summary>
        public IReadOnlyList<string> Holds(string category) =>
            _packages.Where(p => p.Category == (category ?? "")).Select(p => p.Package).ToList();

        /// <summary>
        /// The components whose package stands directly in a category — "" for those of no category —, in the order of the
        /// packages, then of the components.
        /// </summary>
        public List<string> Holds(string category, ComponentRegistry components)
        {
            var order = Holds(category).ToList();
            return components.Components.Where(c => (c.Category ?? "") == (category ?? ""))
                .Select((c, i) => (c.Name, Rank: order.IndexOf(Key(c.PackageComponent)), Index: i))
                .OrderBy(x => x.Rank < 0 ? int.MaxValue : x.Rank).ThenBy(x => x.Index)
                .Select(x => x.Name).ToList();
        }

        /// <summary>Each component told the category of its package, and what it implements; the simulation's own steps keep theirs.</summary>
        public void ApplyTo(ComponentRegistry components)
        {
            foreach (var component in components.Components.Where(c => !IsSimulation(c.Category)))
            {
                component.Category = Of(component.PackageComponent);
                component.Implements = ImplementedBy(component.PackageComponent);
            }
        }

        private static string Key(string package) => (package ?? "").Trim();

        /// <summary>A component's category; the empty string when it has none.</summary>
        public static string CategoryOf(Component component) => CategoryOf(component.Declaration);

        /// <summary>A declaration's category; the empty string when it has none.</summary>
        public static string CategoryOf(ComponentDeclaration component) => (component.Category ?? "").Trim();

        // ------------------------------------------------------------------ the categories

        public int IndexOf(string name) => Categories.FindIndex(c => c.Name == name);

        /// <summary>The category of that name, the simulation's included; null when there is none.</summary>
        public Category Find(string name) => Categories.Concat(Simulation).FirstOrDefault(c => c.Name == name);

        /// <summary>A category renamed: those in it and its packages follow.</summary>
        public void Rename(string from, string to)
        {
            for (int i = 0; i < Categories.Count; i++)
            {
                if (Categories[i].Name == from) Categories[i] = Categories[i] with { Name = to };
                if (Categories[i].Parent == from) Categories[i] = Categories[i] with { Parent = to };
            }
            Move(from, to);
        }

        /// <summary>A category removed: what it held goes up to the one above, or has no category any more.</summary>
        public void Remove(string name)
        {
            int at = IndexOf(name);
            if (at < 0) return;
            var above = Categories[at].Parent;
            Categories.RemoveAt(at);
            for (int i = 0; i < Categories.Count; i++)
                if (Categories[i].Parent == name) Categories[i] = Categories[i] with { Parent = above };
            Move(name, above);
        }

        private void Move(string from, string to)
        {
            for (int i = 0; i < _packages.Count; i++)
                if (_packages[i].Category == from) _packages[i] = (_packages[i].Package, to, _packages[i].Implements);
            _packages.RemoveAll(p => p.Category.Length == 0);
        }

        /// <summary>The category at the top of a category's line: itself when it is in none. A loop stops where it closes.</summary>
        public string TopOf(string name)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var at = name ?? "";
            while (Find(at) is { } category && category.Parent.Length > 0 && seen.Add(at)) at = category.Parent;
            return at;
        }

        /// <summary>The categories in a category, at any depth, itself included.</summary>
        public HashSet<string> Subtree(string name)
        {
            var found = new HashSet<string>(StringComparer.Ordinal) { name };
            for (bool grown = true; grown;)
            {
                grown = false;
                foreach (var category in Categories)
                    if (category.Parent.Length > 0 && found.Contains(category.Parent) && found.Add(category.Name)) grown = true;
            }
            return found;
        }

        // ------------------------------------------------------------------ written

        /// <summary>What <see cref="Save"/> would write, as text: whether there is anything to write at all.</summary>
        public string Fingerprint() => Text(DefaultHeader);

        /// <summary>The file written: the comment it began with kept, the rest as the categories are now.</summary>
        public void Save(string path) => RegistryText.Write(path, RegistryText.Header(path) ?? DefaultHeader, Contract, Body());

        private static readonly string[] DefaultHeader =
        {
            "# The modeller's categories: the tags on the packages installed, and the tree they are drawn in. MOSAIC writes",
            "# this file; a run does not read it. What is in a category is indented under it.",
        };

        private string Text(IReadOnlyList<string> header) => string.Join("", header.Select(l => l + "\n")) + "contract " + Contract + "\n" + Body();

        private string Body()
        {
            var text = new StringBuilder();
            var drawn = new HashSet<string>(StringComparer.Ordinal);   // each category once, a loop of parents included
            void Write(Category c, int depth)
            {
                var indent = new string(' ', 2 * depth);
                if (depth == 0) text.Append('\n');
                text.Append(indent).Append("category ").Append(RegistryText.Quoted(c.Name));
                if (c.Colour.Length > 0) text.Append(" colour ").Append(c.Colour);
                if (c.Description.Length > 0) text.Append(' ').Append(RegistryText.Quoted(c.Description));
                text.Append('\n');
                foreach (var p in _packages.Where(p => p.Category == c.Name))
                {
                    text.Append(indent).Append("  package ").Append(RegistryText.Name(p.Package));
                    if (p.Implements.Length > 0) text.Append(" implements ").Append(RegistryText.Quoted(p.Implements));
                    text.Append('\n');
                }
                foreach (var child in Categories.Where(x => x.Parent == c.Name && drawn.Add(x.Name)).ToList()) Write(child, depth + 1);
            }

            foreach (var top in Categories.Where(c => (c.Parent.Length == 0 || IndexOf(c.Parent) < 0) && drawn.Add(c.Name)).ToList()) Write(top, 0);
            // one of each loop of parents, so that none is lost
            foreach (var category in Categories.Where(c => !drawn.Contains(c.Name)).ToList())
                if (drawn.Add(category.Name)) Write(category with { Parent = "" }, 0);
            return text.ToString();
        }
    }
}
