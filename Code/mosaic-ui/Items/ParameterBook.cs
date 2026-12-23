using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;

using Mosaic.Components;
using Mosaic.Orchestration;
using Mosaic.Project;
using Mosaic.Registry;

namespace Mosaic.Ui
{
    /// <summary>Where a parameter's value is.</summary>
    public enum ParameterHome { Variety, Species, Both, Nowhere, Project, Constant }

    /// <summary>An item of a parameter file, as the pickers offer it.</summary>
    public sealed record ParameterItemChoice(string FileId, string Name, string Label)
    {
        public override string ToString() => Label;
    }

    /// <summary>
    /// The two parameter items a run reads — a parameter set (the species') and a variety,
    /// both of a crop library (.crop.json) — read and written as one set.
    ///
    /// <para><b>One set, two items.</b> The run merges them with a Union of their pairs: a name in both
    /// with the same value counts once, with two values the run stops on a duplicate key. So a parameter
    /// lives in one of the two, and is written where it lives; one that is in both is written in both,
    /// which is the only way it can be edited without breaking the run.</para>
    ///
    /// <para><b>A parameter in neither</b> goes where the project's model (<see cref="ModelParameters"/>) says it
    /// lives for the species, else where its package's category puts it, with the default shown beside it; a key no component
    /// reads, in the species.</para>
    /// </summary>
    public sealed class ParameterBook
    {
        /// <summary>Where the project's parameter sets are, and its varieties.</summary>
        public static readonly IReadOnlyList<string> SpeciesFiles = new[] { FileContainer.NonVarietyID };
        public static readonly IReadOnlyList<string> VarietyFiles = new[] { FileContainer.VarietyID };

        /// <summary>
        /// The species an item is read for — it does not say it itself: the one the treatments naming it sow, the most of
        /// them; the model's first when none does.
        /// </summary>
        public static SpeciesRegistry.Crop CropOf(string fileId, string name)
        {
            var registry = ComponentBench.Species;
            var files = ProjectFile.This?.FileContainer;
            if (files == null || string.IsNullOrEmpty(name)) return registry.First;
            bool variety = VarietyFiles.Contains(fileId);
            return files.RunFile.Items.SelectMany(r => r.Multi.MultiRuns)
                .Where(t => (variety ? t.VarietyItem : t.ParameterItem) == name)
                .Select(t => files.ManagementFile.Items.FirstOrDefault(m => m.Name == t.ManagementItem)?.Species)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => registry.Of(s)).Where(c => c != null)
                .GroupBy(c => c.Name).OrderByDescending(g => g.Count()).Select(g => g.First()).FirstOrDefault() ?? registry.First;
        }

        private readonly IReadOnlyList<PackageSurface> _surfaces;

        public ParameterBook(IReadOnlyList<PackageSurface> surfaces, string sourceRoot = null)
        {
            _surfaces = surfaces ?? Array.Empty<PackageSurface>();
            _sourceRoot = sourceRoot;
        }

        private readonly string _sourceRoot;
        private readonly Dictionary<(string, string), PackageShape> _shapes = new();

        /// <summary>A parameter as the package's source declares it: its header, where the compiled assembly says nothing.</summary>
        private ShapeParameter Declared(ComponentDeclaration component, ComponentParameter parameter)
        {
            if (component == null || parameter == null || _sourceRoot == null) return null;
            var key = (component.PackageComponent, component.MethodOrDefault);
            if (!_shapes.TryGetValue(key, out var shape))
                _shapes[key] = shape = PackageShape.Read(_sourceRoot, component.PackageComponent, component.MethodOrDefault);
            var own = shape.Parameters.FirstOrDefault(p => string.Equals(p.Name, parameter.Name, StringComparison.OrdinalIgnoreCase));
            if (own != null && own.Unit.Trim().Length > 0 && own.Range.Length > 0) return own;

            // a wrapper hands its parameters to the package it wraps: its declaration is there
            if (!_around.TryGetValue(component.PackageComponent, out var around))
                _around[component.PackageComponent] = around = PackageShape.ParametersAround(_sourceRoot, component.PackageComponent);
            var wrapped = around.FirstOrDefault(p => string.Equals(p.Name, parameter.Name, StringComparison.OrdinalIgnoreCase));
            if (own == null) return wrapped;
            if (wrapped == null) return own;
            return own with
            {
                Unit = own.Unit.Trim().Length > 0 ? own.Unit : wrapped.Unit,
                Range = own.Range.Length > 0 ? own.Range : wrapped.Range,
                Description = own.Description.Trim().Length > 0 ? own.Description : wrapped.Description,
            };
        }

        private readonly Dictionary<string, IReadOnlyList<ShapeParameter>> _around = new(StringComparer.Ordinal);

        public ParameterItemChoice Species { get; set; }
        public ParameterItemChoice Variety { get; set; }

        /// <summary>The species whose step reads the items (<see cref="CropOf"/>): the variety's, else the parameter set's.</summary>
        public string SpeciesName =>
            (Variety != null ? CropOf(Variety.FileId, Variety.Name) : CropOf(Species?.FileId, Species?.Name)).Name;

        /// <summary>The values the project's model gives its parameters, species by species.</summary>
        public ModelParameters Model => ModelParameters.OfProject();

        /// <summary>
        /// Who reads each key of the parameter files, among all the components there are: one the step runs first, then one whose
        /// package defines its parameters.
        /// </summary>
        private Dictionary<string, (ComponentDeclaration Component, ComponentParameter Parameter)> Readers()
        {
            var running = Bench?.Map?.Components.SelectMany(m => m.Declaration.Called).ToList() ?? new List<ComponentDeclaration>();
            var names = running.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
            var others = (Bench?.Edits ?? Enumerable.Empty<ComponentEdit>()).Select(e => e.Declaration).Where(c => !names.Contains(c.Name));
            return running.Select(c => (Component: c, Rank: 0)).Concat(others.Select(c => (Component: c, Rank: 2)))
                .SelectMany(x => x.Component.Parameters.Where(p => p.Source == ParameterSource.File)
                    .Select(p => (x.Component, Parameter: p, Rank: x.Rank + (ParameterDefinitions.FromPackage(x.Component, p) == null ? 1 : 0))))
                .GroupBy(x => x.Parameter.FileName, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.OrderBy(x => x.Rank).Select(x => (x.Component, x.Parameter)).First(), StringComparer.Ordinal);
        }

        private ParameterDefinition Definition(string key, string species) =>
            Readers().TryGetValue(key, out var reader) ? ParameterDefinitions.Of(reader.Component, reader.Parameter, Model, species) : null;

        /// <summary>The project's component selection: where the options of the model are set (<see cref="ProjectOptions"/>).</summary>
        public ComponentBench Bench { get; set; }

        /// <summary>A value was written: the key, so that every row showing it follows.</summary>
        public event Action<string> Edited;

        // ------------------------------------------------------------------ the project's items

        public static List<ParameterItemChoice> Choices(IEnumerable<string> fileIds)
        {
            var choices = new List<ParameterItemChoice>();
            foreach (var id in fileIds)
            {
                var file = File(id);
                if (file == null) continue;

                // the first species' items as they are; another's said by its label
                var first = ComponentBench.Species.First;
                foreach (var item in file.Items.Where(i => !string.IsNullOrWhiteSpace(i.Name)))
                {
                    var crop = CropOf(id, item.Name);
                    choices.Add(new ParameterItemChoice(id, item.Name, crop == null || crop.Name == first?.Name ? item.Name : $"{item.Name}  ({crop.Label})"));
                }
            }

            return choices;
        }

        public static ProjectDataFile<CropParameterItem> File(string id) =>
            SpeciesFiles.Contains(id) || VarietyFiles.Contains(id)
                ? ProjectFile.This?.FileContainer?[id] as ProjectDataFile<CropParameterItem>
                : null;

        private static CropParameterItem Item(ParameterItemChoice choice) =>
            choice == null ? null : File(choice.FileId)?.Items.FirstOrDefault(i => i.Name == choice.Name);

        public CropParameterItem SpeciesItem => Item(Species);
        public CropParameterItem VarietyItem => Item(Variety);

        // ------------------------------------------------------------------ the rows

        /// <summary>A component's parameters, as it declares them.</summary>
        public List<ParameterRow> RowsOf(ComponentDeclaration component) =>
            component.Parameters.Select(p => Row(component, p)).ToList();

        /// <summary>
        /// What the two items hold that no active component declares. Not unused for all that: an adapter
        /// reads its own parameters, and declares them only to describe itself.
        /// </summary>
        public List<ParameterRow> Unclaimed(IEnumerable<ComponentDeclaration> active)
        {
            var claimed = active.SelectMany(m => m.Parameters)
                .Where(p => p.Source == ParameterSource.File)
                .Select(p => p.FileName)
                .ToHashSet(StringComparer.Ordinal);

            var all = Readers();
            return Keys().Where(k => !claimed.Contains(k)).Select(k => Row(null, null, k, null, all)).ToList();
        }

        /// <summary>
        /// The options of the model the active components read — or the .model.xml sets, though none reads it, so that it can be
        /// cleared —, with the components that read each.
        /// </summary>
        public List<ParameterRow> Options(IEnumerable<ComponentDeclaration> active)
        {
            var readers = active
                .SelectMany(m => m.Parameters.Where(p => p.Source == ParameterSource.Project && ProjectOptions.IsOption(p.Reference))
                                             .Select(p => (Name: ProjectOptions.NameOf(p.Reference), Component: m.Name)))
                .GroupBy(x => x.Name, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => string.Join(", ", g.Select(x => x.Component).Distinct()), StringComparer.Ordinal);
            var set = ProjectOptions.Declarations().Declared.Keys.Where(n => (Bench?.OptionOf(n) ?? "").Length > 0);

            return readers.Keys.Concat(set).Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .Select(n => OptionRow(n, readers.TryGetValue(n, out var by) ? by : "—")).ToList();
        }

        /// <summary>An option as a row: <paramref name="package"/> is the package's own name for it, when one component is shown.</summary>
        private ParameterRow OptionRow(string name, string readers, string package = null, string unit = null, string description = null) => new(this)
        {
            Component = readers,
            Name = package ?? name,
            Key = ProjectOptions.Prefix + name,
            Source = ParameterSource.Project,
            Unit = unit ?? "",
            Default = ProjectOptions.Without(name),
            Description = description ?? "",
            Process = "Project options",
        };

        /// <summary>The option of that key set in the project's .model.xml; blank removes it there.</summary>
        public void SetOption(string key, string value)
        {
            if (Bench == null) return;
            var name = ProjectOptions.NameOf(key);
            if ((value ?? "").Trim() == Bench.OptionOf(name)) return;
            // the step is worked out again at once: the page that edits it must not be rebuilt under the hand
            SettingOption = true;
            try { Bench.SetOption(name, (value ?? "").Trim()); }
            finally { SettingOption = false; }
            Edited?.Invoke(key);
        }

        /// <summary>True while an option is being written into the .model.xml.</summary>
        public bool SettingOption { get; private set; }

        /// <summary>What the project's .model.xml sets the option of that key to; empty when it sets nothing.</summary>
        public string OptionOf(string key) => Bench?.OptionOf(ProjectOptions.NameOf(key)) ?? "";

        /// <summary>Everything the two items hold, with the components that read each.</summary>
        public List<ParameterRow> All(IEnumerable<ComponentDeclaration> active)
        {
            var readers = active
                .SelectMany(m => m.Parameters.Where(p => p.Source == ParameterSource.File).Select(p => (p.FileName, m.Name)))
                .GroupBy(x => x.FileName, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => string.Join(", ", g.Select(x => x.Name).Distinct()), StringComparer.Ordinal);

            var all = Readers();
            return Keys().Select(k => Row(null, null, k, readers.TryGetValue(k, out var by) ? by : "", all)).ToList();
        }

        private IEnumerable<string> Keys() =>
            (SpeciesItem?.ParamValue.Keys ?? Enumerable.Empty<string>())
            .Concat(VarietyItem?.ParamValue.Keys ?? Enumerable.Empty<string>())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase);

        private ParameterRow Row(ComponentDeclaration component, ComponentParameter parameter, string key = null, string readers = null,
                                 Dictionary<string, (ComponentDeclaration Component, ComponentParameter Parameter)> all = null)
        {
            key ??= parameter.Source switch
            {
                ParameterSource.File => parameter.FileName,
                _ => parameter.Reference ?? "",
            };

            var surface = component == null
                ? null
                : _surfaces.FirstOrDefault(s => s.Name == component.PackageComponent)?.Variables
                    .FirstOrDefault(v => string.Equals(v.Name, parameter.Name, StringComparison.OrdinalIgnoreCase));

            var declared = Declared(component, parameter);
            // what the package that reads it says it is — shown by its key alone, the package of the component that reads it
            var by = component;
            var read = parameter;
            if (component == null && all != null && all.TryGetValue(key, out var reader)) (by, read) = reader;
            var defined = read?.Source == ParameterSource.File ? ParameterDefinitions.Of(by, read, Model, SpeciesName) : null;
            if (parameter?.Source == ParameterSource.Project && ProjectOptions.IsOption(key))
                return OptionRow(ProjectOptions.NameOf(key), component?.Name ?? readers ?? "", parameter.Name,
                                 First(surface?.Units, declared?.Unit), First(surface?.Description, declared?.Description));
            return new ParameterRow(this)
            {
                Component = component?.Name ?? readers ?? "",
                Name = parameter?.Name ?? key,
                Key = key,
                Source = parameter?.Source ?? ParameterSource.File,
                Link = parameter?.Link ?? LinkTransform.None,
                Unit = First(defined?.Unit, surface?.Units, declared?.Unit),
                Range = defined?.Definer == ParameterDefiner.Unit ? First(defined.Range, surface?.Range, declared?.Range)
                                                                  : First(surface?.Range, declared?.Range, defined?.Range),
                Description = First(defined?.Description, surface?.Description, declared?.Description),
                DefinedBy = defined?.DefinedBy ?? "",
                // the model's value for the species; the package's generic one when the model gives none
                Default = defined?.Default is double fallback ? Format(fallback) : "",
                Process = ProcessOf(by),
            };
        }

        /// <summary>The process a parameter belongs to: where the plan puts the component that reads it.</summary>
        private static string ProcessOf(ComponentDeclaration component)
        {
            if (component == null) return "Unclassified";
            var place = StepGrid.ImplementedBy(component.Name);
            if (place.Length == 0) place = PackageCategories.CategoryOf(component);
            return place.Length == 0 ? "Unclassified" : place;
        }

        private static string First(params string[] candidates) =>
            candidates.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c))?.Trim() ?? "";

        /// <summary>The default for a key, as text: the model's for the step's species, else its package's; empty when no component reads it.</summary>
        public string Default(string key) => Default(key, SpeciesName);

        /// <summary>The default for a key in the files of that species (its name in the registry of the species: “Wheat”, “Maize”).</summary>
        public string Default(string key, string species) =>
            Definition(key, species)?.Default is double value ? Format(value) : "";

        // ------------------------------------------------------------------ reading and writing

        public ParameterHome HomeOf(ParameterRow row)
        {
            if (row.Source == ParameterSource.Project) return ParameterHome.Project;
            if (row.Source == ParameterSource.Constant) return ParameterHome.Constant;

            bool variety = VarietyItem?.ParamValue.ContainsKey(row.Key) == true;
            bool species = SpeciesItem?.ParamValue.ContainsKey(row.Key) == true;
            return variety && species ? ParameterHome.Both
                : variety ? ParameterHome.Variety
                : species ? ParameterHome.Species
                : ParameterHome.Nowhere;
        }

        /// <summary>The value the run will read: the variety's when both have one, as the Union keeps it first.</summary>
        public double? ValueOf(string key)
        {
            if (VarietyItem?.ParamValue.TryGetValue(key, out var v) == true) return v;
            if (SpeciesItem?.ParamValue.TryGetValue(key, out var s) == true) return s;
            return null;
        }

        /// <summary>
        /// Writes a value where it lives — in both items when it is in both — or, when it is in neither,
        /// where the model says it lives for the step's species. False when the text is not a number or there is nowhere
        /// to write.
        /// </summary>
        public bool Write(string key, string text)
        {
            if (!LinkTransform.TryNumber(text ?? "", out var value)) return false;

            var targets = new List<(CropParameterItem Item, ParameterItemChoice Choice)>();
            if (VarietyItem?.ParamValue.ContainsKey(key) == true) targets.Add((VarietyItem, Variety));
            if (SpeciesItem?.ParamValue.ContainsKey(key) == true) targets.Add((SpeciesItem, Species));
            if (targets.Count == 0)
            {
                bool varietal = ParameterDefinitions.InVariety(Definition(key, SpeciesName), Model, SpeciesName);
                var home = varietal && VarietyItem != null ? (VarietyItem, Variety) : (SpeciesItem, Species);
                if (home.Item1 == null) home = (VarietyItem, Variety);
                if (home.Item1 == null) return false;
                targets.Add(home);
            }

            foreach (var (item, choice) in targets)
            {
                if (item.ParamValue.TryGetValue(key, out var old) && old.Equals(value)) continue;
                item.ParamValue[key] = value;
                File(choice.FileId).IsModified = true;
            }

            Edited?.Invoke(key);
            return true;
        }

        // ------------------------------------------------------------------ as opened

        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<CropParameterItem, Dictionary<string, double>> _opened = new();

        /// <summary>
        /// The items as they are now: what “modified” is measured from. An item already pictured
        /// keeps its first picture — the one of the project's opening, or of the item's creation.
        /// </summary>
        public void Remember()
        {
            foreach (var id in SpeciesFiles.Concat(VarietyFiles))
                foreach (var item in File(id)?.Items ?? Enumerable.Empty<CropParameterItem>())
                    Remember(item);
        }

        public void Remember(CropParameterItem item)
        {
            if (item?.ParamValue != null && !_opened.TryGetValue(item, out _))
                _opened.Add(item, new Dictionary<string, double>(item.ParamValue, StringComparer.Ordinal));
        }

        /// <summary>The item the run reads a key from — the variety's when both have it, as <see cref="ValueOf"/>.</summary>
        private CropParameterItem HolderOf(string key) =>
            VarietyItem?.ParamValue.ContainsKey(key) == true ? VarietyItem
            : SpeciesItem?.ParamValue.ContainsKey(key) == true ? SpeciesItem
            : null;

        /// <summary>The value a key had at the opening, in the item that holds it now; null when it had none there.</summary>
        public double? OpenedOf(string key)
        {
            var holder = HolderOf(key) ?? VarietyItem ?? SpeciesItem;
            return holder != null && _opened.TryGetValue(holder, out var then) && then.TryGetValue(key, out var value) ? value : null;
        }

        /// <summary>Whether the value read for a key is not the one of the opening — added, removed or changed.</summary>
        public bool IsModified(string key)
        {
            var pictured = new[] { VarietyItem, SpeciesItem }.Where(i => i != null && _opened.TryGetValue(i, out _)).ToList();
            if (pictured.Count == 0) return false;
            return pictured.Any(i =>
            {
                _opened.TryGetValue(i, out var then);
                bool had = then.TryGetValue(key, out var before), has = i.ParamValue.TryGetValue(key, out var now);
                return had != has || had && !before.Equals(now);
            });
        }

        /// <summary>
        /// A key back to what it was at the opening — removed again where it was not — in each item that held or
        /// holds it. False when there is nothing to go back to.
        /// </summary>
        public bool Revert(string key)
        {
            bool done = false;
            foreach (var (item, choice) in new[] { (VarietyItem, Variety), (SpeciesItem, Species) })
            {
                if (item == null || !_opened.TryGetValue(item, out var then)) continue;
                bool had = then.TryGetValue(key, out var before), has = item.ParamValue.TryGetValue(key, out var now);
                if (had == has && (!had || before.Equals(now))) continue;
                if (had) item.ParamValue[key] = before;
                else item.ParamValue.Remove(key);
                File(choice.FileId).IsModified = true;
                done = true;
            }

            if (done) Edited?.Invoke(key);
            return done;
        }

        /// <summary>What is wrong with a parameter for the run, in a sentence; empty when nothing is.</summary>
        public string ProblemOf(ParameterRow row)
        {
            if (row.IsOption) return ProjectOptions.Refusal(ProjectOptions.NameOf(row.Key), row.Value);
            switch (HomeOf(row))
            {
                case ParameterHome.Nowhere:
                    return "in neither item" + (row.Default.Length > 0 ? $" — default {row.Default}" : "");

                case ParameterHome.Both:
                    var variety = VarietyItem.ParamValue[row.Key];
                    var species = SpeciesItem.ParamValue[row.Key];
                    if (!variety.Equals(species))
                        return $"two values, {Format(species)} for the species and {Format(variety)} for the variety: the run will stop";
                    break;
            }

            if (row.IsFile && ValueOf(row.Key) is double value && Bounds(row.Range) is { } bounds)
            {
                var seen = row.Link.IsNone ? value : Convert.ToDouble(row.Link.Apply(value), CultureInfo.InvariantCulture);
                if (seen < bounds.Min || seen > bounds.Max) return $"outside the package's bounds ({row.Range})";
            }

            return "";
        }

        /// <summary>The bounds a package declares, "min … max  (default d)", when both are numbers.</summary>
        private static (double Min, double Max)? Bounds(string range)
        {
            if (string.IsNullOrWhiteSpace(range)) return null;
            var head = range.Split("  (")[0];
            var parts = head.Split('…');
            if (parts.Length != 2) return null;
            return LinkTransform.TryNumber(parts[0], out var min) && LinkTransform.TryNumber(parts[1], out var max) && min <= max
                ? (min, max)
                : null;
        }

        public static string Format(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    }

    /// <summary>One parameter as the editor shows it; its value is read and written through the book.</summary>
    public sealed class ParameterRow : INotifyPropertyChanged
    {
        private readonly ParameterBook _book;

        internal ParameterRow(ParameterBook book) => _book = book;

        /// <summary>The component that declares it — or, in the full list, the components that read it.</summary>
        public string Component { get; init; } = "";

        /// <summary>Its name for the package.</summary>
        public string Name { get; init; } = "";

        /// <summary>Its name in the files; the definition's path; the constant's value.</summary>
        public string Key { get; init; } = "";

        public ParameterSource Source { get; init; } = ParameterSource.File;
        public LinkTransform Link { get; init; } = LinkTransform.None;
        public string Unit { get; init; } = "";
        public string Range { get; init; } = "";
        public string Description { get; init; } = "";
        public string Default { get; init; } = "";

        /// <summary>Who defines it: the CROP2ML unit that reads it (“Crop.lue (unit Lue)”), or the package whose sheet says it.</summary>
        public string DefinedBy { get; init; } = "";

        /// <summary>The process it belongs to: the place of the component that reads it in the plan — what “by process” sorts by.</summary>
        public string Process { get; init; } = "";

        public bool IsFile => Source == ParameterSource.File;

        /// <summary>An option of the model (<c>configuration.X</c>): set in the project's .model.xml, editable here.</summary>
        public bool IsOption => Source == ParameterSource.Project && ProjectOptions.IsOption(Key);

        public bool IsReadOnly => !IsFile && !IsOption;

        /// <summary>The name in the files — or the option's —, shown only when it is not the package's.</summary>
        public string FileKey =>
            IsFile && Key != Name ? Key
            : IsOption && ProjectOptions.NameOf(Key) != Name ? ProjectOptions.NameOf(Key)
            : "";

        public ParameterHome Home => _book.HomeOf(this);

        /// <summary>The part of the table it falls in: the variety's own first, then the species', then the rest.</summary>
        public string Part => Home switch
        {
            ParameterHome.Variety or ParameterHome.Both => "Variety",
            ParameterHome.Species => "Species",
            ParameterHome.Nowhere => "In neither file",
            ParameterHome.Project => "Project",
            _ => "Constants",
        };

        public int PartOrder => Home switch
        {
            ParameterHome.Variety or ParameterHome.Both => 0,
            ParameterHome.Species => 1,
            ParameterHome.Nowhere => 2,
            ParameterHome.Project => 3,
            _ => 4,
        };

        public string Where => Home switch
        {
            ParameterHome.Variety => "variety",
            ParameterHome.Species => "species",
            ParameterHome.Both => "both",
            ParameterHome.Nowhere => "absent",
            ParameterHome.Project => Key.Split('.')[0] switch
            {
                "management" => "management",
                "site" => "site",
                "soil" => "soil",
                "envirotyping" => "envirotyping",
                "configuration" => "project option",
                _ => "project",
            },
            _ => "constant",
        };

        public string Value
        {
            get => Source switch
            {
                ParameterSource.File => _book.ValueOf(Key) is double v ? ParameterBook.Format(v) : "",
                ParameterSource.Constant => Key,
                // an option: what the .model.xml sets, empty when the default decides (“Default” says which)
                _ when IsOption => _book.OptionOf(Key),
                _ => Key,
            };
            set
            {
                if (IsFile) _book.Write(Key, value);
                else if (IsOption) _book.SetOption(Key, value);
                Refresh();
            }
        }

        /// <summary>The value as the package receives it, when the link transforms it.</summary>
        public string Seen
        {
            get
            {
                if (Link.IsNone || !IsFile || _book.ValueOf(Key) is not double v) return "";
                try { return string.Format(CultureInfo.InvariantCulture, "{0:R}", Link.Apply(v)); }
                catch (Exception) { return "?"; }
            }
        }

        public string Transform => Link.IsNone ? "" : Link.Badge();

        public string Problem => _book.ProblemOf(this);
        public bool HasProblem => Problem.Length > 0;

        /// <summary>Changed since the project was opened.</summary>
        public bool Modified => IsFile && _book.IsModified(Key);
        public string Mark => Modified ? "●" : "";

        /// <summary>What it was at the opening, in words.</summary>
        public string Opened => !Modified ? "" : _book.OpenedOf(Key) is double v ? $"was {ParameterBook.Format(v)} on opening" : "absent on opening";

        public void Refresh()
        {
            foreach (var name in new[] { nameof(Value), nameof(Seen), nameof(Where), nameof(Home), nameof(Problem), nameof(HasProblem),
                                         nameof(Modified), nameof(Mark), nameof(Opened) })
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        public event PropertyChangedEventHandler PropertyChanged;
    }
}
