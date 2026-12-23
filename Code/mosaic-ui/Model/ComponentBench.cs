using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;

using Mosaic.Components;
using Mosaic.Kiosk;
using Mosaic.Orchestration;
using Mosaic.Registry;
using Component = Mosaic.Orchestration.Component;

namespace Mosaic.Ui
{
    /// <summary>
    /// What the three screens share: the component registry, the open project and the components it runs,
    /// and the step those components derive. No structure and no configuration: a project's model is the
    /// list in its .model.xml.
    ///
    /// <para><b>Nothing is written until <see cref="Save"/>.</b> Every edit recomputes the step at once,
    /// so the order and the problems follow the typing; the files change only when asked.</para>
    ///
    /// <para><b>A rename follows into the open project only.</b> Another project's .model.xml names
    /// components too, and is not loaded here.</para>
    /// </summary>
    public sealed class ComponentBench : INotifyPropertyChanged
    {
        private ComponentRegistry _catalogue;
        private readonly Dictionary<string, string> _shapes = new(StringComparer.Ordinal);
        private readonly Dictionary<string, PackageShape> _keyShapes = new(StringComparer.Ordinal);
        private ComponentSelection _selection;
        private ProjectValues _values = ProjectValues.Empty;
        private ComponentEdit _selected;
        private PackageRow _package;
        private int _tab;

        public ComponentBench()
        {
            SourceRoot = SourceRootOnce.Value;
            ShippedFolder = ShippedFolderOf(SourceRoot);
            LoadRegistry();

            // reading the installed packages walks every assembly beside the executable: a second or two
            Surfaces = PackageSurface.Installed;
            ComponentsView = new System.Windows.Data.ListCollectionView(Edits) { Filter = o => ShowsComponent((ComponentEdit)o) };
            RefreshPackages();

            Recompute();
        }

        // ------------------------------------------------------------------ the registry, read

        /// <summary>
        /// Why the registry is not written back — a file that does not read, a git conflict left in it say; null when it
        /// is. MOSAIC still opens, on what it could read, and “Save” leaves the registry as it is on disk.
        /// </summary>
        public string RegistryUnreadable { get; private set; }

        /// <summary>The registry and its categories, as on disk: the components' edits start again from them.</summary>
        private void LoadRegistry()
        {
            RegistryUnreadable = null;
            try
            {
                _catalogue = ComponentRegistry.Load();
            }
            catch (Exception e)
            {
                _catalogue = new ComponentRegistry();
                RegistryUnreadable = $"The components cannot be read: {e.Message}";
            }

            // the categories of their packages
            try
            {
                _categories = PackageCategories.LoadAll();
            }
            catch (Exception e)
            {
                _categories = new PackageCategories();
                RegistryUnreadable = (RegistryUnreadable == null ? "" : RegistryUnreadable + "\n")
                                     + $"the categories ({PackageCategories.FileName}, the library's or the registry's) cannot be read: {e.Message}";
            }
            _categories.ApplyTo(_catalogue);
            StepGrid.Use(_categories, _catalogue.Components);

            // installed, the shipped registry is the application's: what changes of it goes into the modeller's library
            _catalogue.ShippedReadOnly = SourceRoot == null;
            _printsAtLoad.Clear();
            foreach (var component in _catalogue.Components) _printsAtLoad[component.Name] = ComponentRegistry.Print(component);

            Edits.Clear();
            foreach (var component in _catalogue.Components) Edits.Add(new ComponentEdit(this, component));
            _registryPrint = _catalogue.Fingerprint();
            _categoriesPrint = _categories.Fingerprint();
        }

        /// <summary>
        /// Drops what was not saved: the registry, its categories and the project's selection read again from disk — what
        /// “No” to “Save?” means, so that a later “Save” does not write them after all.
        /// </summary>
        public void Revert()
        {
            var selected = SelectedEdit?.Declaration.Name;
            LoadRegistry();
            if (_selection != null)
            {
                try
                {
                    _selection = ComponentSelection.ForProject(ProjectPath, NamedModel);
                    _selectionPrint = _selection.Fingerprint();
                }
                catch (Exception e)
                {
                    _selection = null;
                    Status = "Unreadable project: " + e.Message;
                }
            }

            SelectedEdit = Edits.FirstOrDefault(m => m.Declaration.Name == selected) ?? Edits.FirstOrDefault();
            Dirty = false;
            Recompute();
            foreach (var edit in Edits) edit.Notify();
            ChangedAll();
        }

        // ------------------------------------------------------------------ project

        /// <summary>The repository's Code folder, where the packages' generated sources are read.</summary>
        public string SourceRoot { get; }

        public string ShippedFolder { get; }
        public string ProjectPath { get; private set; } = "no project open";

        /// <summary>What a parameter's reference can be: a name in the project's files, or a definition path.</summary>
        public IReadOnlyList<string> ReferenceChoices { get; private set; } = ProjectValues.DefinitionPaths;

        public IReadOnlyList<string> ParameterSources { get; } = ParameterEdit.Sources;

        internal ProjectValues Values => _values;

        // ------------------------------------------------------------------ components

        public ObservableCollection<ComponentEdit> Edits { get; } = new();

        public ComponentEdit SelectedEdit
        {
            get => _selected;
            set { _selected = value; Changed(nameof(SelectedEdit)); }
        }

        /// <summary>The step the project's components derive.</summary>
        public ComponentMap Map { get; private set; }

        /// <summary>The .model.xml the project names, and the components it runs — for the explorer; null when it names none.</summary>
        public string ComponentsLocation => _selection is { NamedByProject: true } ? _selection.Location : null;

        /// <summary>Whether the open project has a model: there is none by default.</summary>
        public bool HasModel => _selection is { HasModel: true };

        /// <summary>The model the open project's document names.</summary>
        private static string NamedModel => Mosaic.Project.ProjectFile.This.FileContainer.ModelFileName;

        /// <summary>
        /// The model saved, named by the project's document, which is written at once — unless something else of the
        /// project is being edited: it is named in memory then, and written with the rest.
        /// </summary>
        private void NameModel()
        {
            var files = Mosaic.Project.ProjectFile.This.FileContainer;
            var name = Path.GetRelativePath(Path.GetDirectoryName(ProjectPath) ?? "", _selection.Location);
            if (files.ModelFileName == name) return;
            bool editing = files.AllID.Any(id => files[id].IsModified);
            files.ModelFileName = name;
            if (!editing) Mosaic.Project.ProjectFile.Save(ProjectPath);
        }

        /// <summary>The project, which has no model, starts from this one: its .model.xml written, and named by the project at once.</summary>
        public bool StartFrom(string model)
        {
            if (_selection == null) return false;
            try
            {
                _selection.StartFrom(model);
                _selection.Save();
                NameModel();
            }
            catch (Exception e)
            {
                Say("The model could not be chosen: " + e.Message);
                return false;
            }

            _selectionPrint = _selection.Fingerprint();
            Recompute();
            foreach (var edit in Edits) edit.Notify();
            SpeciesFilter = ComponentVariants.ProjectSpecies(ActiveComponents);
            Status = $"The project starts from the model {model}: {_selection.Location}";
            ChangedAll();
            return true;
        }

        /// <summary>The model of the registry the project's components start from, when they start from one; null for a full list.</summary>
        public string BaseModel => _selection?.Base;

        /// <summary>The version of the model the project starts from, as installed; null without one.</summary>
        public string ModelVersion => _selection?.BaseVersionInstalled ?? _selection?.Version;
        public IReadOnlyList<string> ActiveComponents => _selection?.Active ?? (IReadOnlyList<string>)Array.Empty<string>();

        /// <summary>
        /// The components a run's .model.xml names — the project's when it names none — as the registry declares them; with
        /// why, when it cannot say.
        /// </summary>
        public IReadOnlyList<ComponentDeclaration> ComponentsFor(string modelFile, out string problem)
        {
            problem = null;
            var selection = _selection;
            if (!string.IsNullOrWhiteSpace(modelFile) && modelFile.Trim() != "?")
            {
                var path = Mosaic.Project.ProjectFile.This?.GetAbsoluteFileName(modelFile.Trim()) ?? modelFile.Trim();
                if (!File.Exists(path))
                {
                    problem = $"{Path.GetFileName(path)} not found: the run will stop.";
                    return Array.Empty<ComponentDeclaration>();
                }
                try { selection = ComponentSelection.At(path); }
                catch (Exception e)
                {
                    problem = $"{Path.GetFileName(path)} cannot be read: {e.Message}";
                    return Array.Empty<ComponentDeclaration>();
                }
            }
            else if (selection is { NamedByProject: false }) problem = DeclaredStep.NoModel;
            if (selection == null || problem != null) return Array.Empty<ComponentDeclaration>();

            // as the run resolves them: each set by the step, a composition's units called one by one
            var refused = new List<string>();
            var components = DeclaredStep.Resolve(selection, _catalogue, refused).SelectMany(m => m.Called).ToList();
            if (refused.Count > 0) problem = string.Join(" ; ", refused) + " — the run will stop.";
            return components;
        }

        /// <summary>Whether a project's component selection is open — what the options are set on.</summary>
        public bool HasSelection => _selection != null;

        /// <summary>What the project's .model.xml sets an option to; empty when it sets nothing.</summary>
        public string OptionOf(string name) =>
            _selection?.Options.FirstOrDefault(o => o.Key == name).Value ?? "";

        /// <summary>Sets an option of the model in the .model.xml; an empty value removes it.</summary>
        public void SetOption(string name, string value)
        {
            if (_selection == null) return;
            _selection.SetOption(name, value);
            Touch();
        }

        /// <summary>The options the project's components read (<c>configuration.X</c>), and which components.</summary>
        public IReadOnlyDictionary<string, List<string>> OptionReaders()
        {
            const string prefix = "configuration.";
            var readers = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var names = _selection?.Running ?? (IReadOnlyCollection<string>)Array.Empty<string>();
            foreach (var component in _catalogue.Components.Where(m => names.Contains(m.Name)))
            {
                var paths = component.Parameters.Where(p => p.Source == ParameterSource.Project).Select(p => p.Reference)
                    .Concat(component.Inputs.Select(i => i.Project))
                    .Where(p => p != null && p.StartsWith(prefix, StringComparison.Ordinal))
                    .Select(p => p.Substring(prefix.Length))
                    .Distinct();
                foreach (var option in paths)
                {
                    if (!readers.TryGetValue(option, out var list)) readers[option] = list = new List<string>();
                    list.Add(component.Name);
                }
            }
            return readers;
        }

        /// <summary>
        /// The packages the project's components call through the executor and of which no build is found
        /// — all of them at once, where the run would stop on the first. The adapters' packages are
        /// the model's own references, beside the executable.
        /// </summary>
        public IReadOnlyList<string> MissingPackages() =>
            (Map?.Components.SelectMany(m => m.Declaration.Called) ?? Enumerable.Empty<ComponentDeclaration>())
                .Where(m => !string.IsNullOrWhiteSpace(m.PackageComponent))
                .Select(m => m.PackageComponent.Trim())
                .Distinct(StringComparer.Ordinal)
                .Where(c => PackageLibrary.Load(c) == null)
                .ToList();

        /// <summary>The component of that name, its sheet shown.</summary>
        public void Select(string name)
        {
            var edit = Edits.FirstOrDefault(e => e.Name == name);
            if (edit != null) SelectedEdit = edit;
        }

        /// <summary>
        /// Every key the kiosk catalogue declares, and every key a component of the registry declares —
        /// a variable emerges from the component that names it. One collection, added to in place: an
        /// editable picker whose list is REPLACED can lose the text being typed into it.
        /// </summary>
        public ObservableCollection<string> KnownKeys { get; } = new();

        /// <summary>
        /// The stage flags among them (“…_reached”): what a window can end at. A view of the same collection, which
        /// follows it as it grows, for the same reason.
        /// </summary>
        public System.Windows.Data.ListCollectionView StageKeys =>
            _stageKeys ??= new System.Windows.Data.ListCollectionView(KnownKeys)
            {
                Filter = k => k is string key && key.EndsWith("_reached", StringComparison.Ordinal),
            };

        private System.Windows.Data.ListCollectionView _stageKeys;

        /// <summary>The stages of the calendar a component's window can start or end at, in their order: sowing first.</summary>
        public IReadOnlyList<string> Stages => StageWindow.Stages(KnownKeys);

        // ------------------------------------------------------------------ packages

        /// <summary>The packages installed beside the executable that describe themselves (BioMA's VarInfo).</summary>
        public IReadOnlyList<PackageSurface> Surfaces { get; }

        /// <summary>Every package a component calls, and every installed one, in the order of the categories.</summary>
        public IReadOnlyList<PackageRow> Packages { get; private set; }

        /// <summary>The packages, under their category's heading.</summary>
        public ICollectionView PackagesView { get; private set; }

        public IReadOnlyList<string> PackageNames { get; private set; }

        /// <summary>
        /// The packages read again — one brought into the packages folder appears —, that one chosen when named, else
        /// the one chosen before.
        /// </summary>
        public void RefreshPackages(string choose = null)
        {
            var kept = choose ?? _package?.Name;
            Packages = PackageRows();
            PackageNames = Packages.Select(c => c.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
            PackagesView = new System.Windows.Data.ListCollectionView(Packages.ToList()) { Filter = o => ShowsPackage((PackageRow)o) };
            PackageSummary = $"{Packages.Count} packages · {Packages.Count(c => c.Components.Count > 0)} called by the registry";
            _shapes.Clear();
            _keyShapes.Clear();
            foreach (var name in new[] { nameof(Packages), nameof(PackageNames), nameof(PackagesView), nameof(PackageSummary) })
                Changed(name);
            SelectedPackage = Packages.FirstOrDefault(c => c.Name == kept) ?? Packages.FirstOrDefault();
        }

        /// <summary>The folder of the chosen package's project — to change its code —; null when its sources are not here.</summary>
        public string SelectedPackageFolder =>
            _package == null ? null
            : PackageShape.SourceFolder(SourceRoot, _package.Name)
              ?? (PackageLibrary.Root() is { } root && Directory.Exists(Path.Combine(root, _package.Name)) ? Path.Combine(root, _package.Name) : null);

        /// <summary>The chosen package's project, to rebuild it; null when there is none here.</summary>
        public string SelectedPackageProject => PackageWorkshop.ProjectIn(SelectedPackageFolder);

        // ------------------------------------------------------------------ search and filters

        public const string AllCategories = "All categories";

        private string _componentSearch = "", _componentCategory = AllCategories, _packageSearch = "";
        private bool _onlyActive;

        /// <summary>The components the list shows: the search and the filters applied.</summary>
        public ICollectionView ComponentsView { get; }

        /// <summary>What the category filters offer: every category, then the components that name none.</summary>
        public IReadOnlyList<string> CategoryFilters =>
            new[] { AllCategories }.Concat(CategoryNames).Append(PackageRow.NoCategory).ToList();

        public string ComponentSearch
        {
            get => _componentSearch;
            set { _componentSearch = value ?? ""; ComponentsView.Refresh(); }
        }

        public string ComponentCategoryFilter
        {
            get => _componentCategory;
            set { _componentCategory = value ?? AllCategories; ComponentsView.Refresh(); }
        }

        public bool OnlyActive
        {
            get => _onlyActive;
            set { _onlyActive = value; ComponentsView.Refresh(); }
        }

        private string _species = ComponentVariants.AllSpecies;

        public IReadOnlyList<string> SpeciesChoices => ComponentVariants.SpeciesChoices;

        /// <summary>The components of one species only — set to the project's when it opens — and those of both.</summary>
        public string SpeciesFilter
        {
            get => _species;
            set { _species = value ?? ComponentVariants.AllSpecies; ComponentsView.Refresh(); Changed(nameof(SpeciesFilter)); }
        }

        public string PackageSearch
        {
            get => _packageSearch;
            set { _packageSearch = value ?? ""; PackagesView.Refresh(); Changed(nameof(PackageSearch)); }
        }

        /// <summary>
        /// Every word of the search found somewhere in what is shown of a component: its name, its package, its
        /// category — or a kiosk key it reads or writes, so “leaf.nitrogen” finds who touches it.
        /// </summary>
        private bool ShowsComponent(ComponentEdit edit)
        {
            if (_onlyActive && !edit.IsActive) return false;
            if (!ComponentVariants.Fits(edit.Name, _species)) return false;
            var category = string.IsNullOrWhiteSpace(edit.Category) ? PackageRow.NoCategory : edit.Category.Trim();
            if (_componentCategory != AllCategories && category != _componentCategory) return false;
            return Matches(_componentSearch, new[] { edit.Name, edit.PackageComponent, category }
                .Concat(edit.Inputs.Select(i => i.Key)).Concat(edit.Outputs.Select(o => o.Key)));
        }

        private bool ShowsPackage(PackageRow row) => MatchesPackage(row);

        /// <summary>Whether every word of the search is somewhere in what is shown of a package.</summary>
        public bool MatchesPackage(PackageRow row) =>
            Matches(_packageSearch, new[] { row.Name, row.Category, row.Implements }.Concat(row.Components.Select(m => m.Name)));

        private static bool Matches(string search, IEnumerable<string> fields)
        {
            var words = search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return true;
            var all = fields.Where(f => !string.IsNullOrEmpty(f)).ToList();
            return words.All(w => all.Any(f => f.Contains(w, StringComparison.CurrentCultureIgnoreCase)));
        }

        private List<PackageRow> PackageRows()
        {
            var byName = _catalogue.Components.Where(m => !string.IsNullOrWhiteSpace(m.PackageComponent))
                                   .GroupBy(m => m.PackageComponent.Trim(), StringComparer.Ordinal)
                                   .ToDictionary(g => g.Key, g => (IReadOnlyList<ComponentDeclaration>)g.ToList(), StringComparer.Ordinal);
            var surfaces = Surfaces.ToDictionary(s => s.Name, StringComparer.Ordinal);
            // a step of the simulation says its category itself: no package is filed for it
            string CategoryOf(string package) => _categories.Of(package) is { Length: > 0 } filed ? filed
                : byName.TryGetValue(package, out var by) ? by.Select(PackageCategories.CategoryOf).FirstOrDefault(PackageCategories.IsSimulation) ?? "" : "";

            // and every project of the packages folder: one brought in, that no component calls yet
            return byName.Keys.Union(surfaces.Keys, StringComparer.Ordinal)
                .Union(PackageWorkshop.Installed(PackageLibrary.Root()), StringComparer.Ordinal)
                .Select(n => new PackageRow(n, byName.TryGetValue(n, out var m) ? m : Array.Empty<ComponentDeclaration>(),
                                              surfaces.TryGetValue(n, out var s) ? s : null, SourceRoot,
                                              CategoryOf(n), _categories.ImplementedBy(n),
                                              ComponentRegistry.VersionOf(PackageLibrary.Root() is { } root ? Path.Combine(root, n) : null)))
                .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>The modeller's categories, in their order.</summary>
        public IReadOnlyList<string> CategoryNames => _categories.Categories.Select(c => c.Name).ToList();

        /// <summary>Every category with its line from the top, “Soil › Soil water”.</summary>
        public IReadOnlyList<CategoryPlace> CategoryPlaces => Places(implemented: false);

        /// <summary>Where a package can be filed: every category, then in each the components of the crop its packages implement.</summary>
        public IReadOnlyList<CategoryPlace> FilingPlaces => Places(implemented: true);

        private IReadOnlyList<CategoryPlace> Places(bool implemented)
        {
            var places = new List<CategoryPlace>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            void Walk(string parent, string path)
            {
                foreach (var category in _categories.Categories.Where(c => (parent.Length > 0 ? c.Parent == parent : _categories.IndexOf(c.Parent) < 0) && seen.Add(c.Name)))
                {
                    var line = path.Length == 0 ? category.Name : path + "  ›  " + category.Name;
                    var held = !implemented ? new List<string>()
                        : _categories.Holds(category.Name).Select(_categories.ImplementedBy).Where(i => i.Length > 0).Distinct().ToList();
                    // a component of the crop of the category's own name is the category's line
                    places.Add(new CategoryPlace(category.Name, line, held.Contains(category.Name) ? category.Name : ""));
                    places.AddRange(held.Where(i => i != category.Name).Select(i => new CategoryPlace(category.Name, line + "  ›  " + i, i)));
                    Walk(category.Name, line);
                }
            }
            Walk("", "");
            return places;
        }

        // ------------------------------------------------------------------ categories

        private PackageCategories _categories;

        /// <summary>The modeller's categories, in their order.</summary>
        public IReadOnlyList<Category> OwnCategories => _categories.Categories;

        /// <summary>The modeller's categories, then the simulation's own.</summary>
        public IReadOnlyList<Category> Categories => _categories.Categories.Concat(PackageCategories.Simulation).ToList();

        /// <summary>The packages filed directly in a category, in their order.</summary>
        public IReadOnlyList<string> PackagesIn(string category) => _categories.Holds(category);

        /// <summary>A package put in a category — made when there is none of that name —, or out of any; what it implements kept unless said.</summary>
        public void FilePackage(string package, string category, string implements = null)
        {
            Put(package, category, implements ?? _categories.ImplementedBy(package));
            CategoriesChanged();
            Touch();
        }

        private void Put(string package, string category, string implements)
        {
            if (!string.IsNullOrWhiteSpace(category) && _categories.Find(category) == null)
                _categories.Categories.Add(new Category(category, StepGrid.FreeColour()));
            _categories.Put(package, category, implements);
        }

        /// <summary>
        /// An imported package put in the category chosen, written at once as the package itself is: what else is being edited
        /// stays to be saved.
        /// </summary>
        public void FileImported(string package, CategoryPlace place)
        {
            if (PackageCategories.Location is not { } path) return;
            bool dirty = Dirty, untouched = _categories.Fingerprint() == _categoriesPrint;
            FilePackage(package, place.Name, place.Implements);
            var written = PackageCategories.Load(path);
            if (written.Find(place.Name) == null) written.Categories.Add(_categories.Find(place.Name));
            written.Put(package, place.Name, place.Implements);
            written.Save(path);
            if (!untouched) return;
            _categoriesPrint = _categories.Fingerprint();
            Dirty = dirty;
        }

        /// <summary>A new category, last, under a name no other has — in a category, with its colour —; its name.</summary>
        public string AddCategory(string parent = "", string named = null)
        {
            var name = named ?? "New category";
            for (int n = 2; _categories.Find(name) != null; n++) name = $"{named ?? "New category"} {n}";
            int above = _categories.IndexOf(parent ?? "");
            _categories.Categories.Add(new Category(name, above >= 0 ? _categories.Categories[above].Colour : StepGrid.FreeColour(), Parent: above >= 0 ? parent : ""));
            CategoriesChanged();
            Touch();
            return name;
        }

        /// <summary>Why a category cannot take that name, or null; <paramref name="from"/> is its name now, null for a new one.</summary>
        public string CategoryRefused(string from, string to)
        {
            to = (to ?? "").Trim();
            if (to == from) return null;
            if (to.Length == 0) return "A category needs a name.";
            if (to == PackageRow.NoCategory || to == AllCategories) return $"“{to}” is reserved.";
            return _categories.Find(to) != null ? $"The category “{to}” already exists." : null;
        }

        /// <summary>A category renamed, its packages with it; why not, or null.</summary>
        public string RenameCategory(string from, string to)
        {
            to = (to ?? "").Trim();
            if (_categories.IndexOf(from) < 0 || to == from) return null;
            if (CategoryRefused(from, to) is { } refused) return refused;
            _categories.Rename(from, to);
            CategoriesChanged();
            Touch();
            return null;
        }

        /// <summary>A category removed: what it held goes up to the one above, or has none any more.</summary>
        public void RemoveCategory(string name)
        {
            if (_categories.IndexOf(name) < 0) return;
            _categories.Remove(name);
            CategoriesChanged();
            Touch();
        }

        /// <summary>The components that stand directly in a category — "" for none —, in the order of its packages.</summary>
        public List<string> Holds(string category) => _categories.Holds(category, _catalogue);

        /// <summary>A component's package put before another's in its category; last when that one is null.</summary>
        public void Place(string component, string before)
        {
            var from = _categories.Fingerprint();
            _categories.Place(PackageOf(component), before == null ? null : PackageOf(before));
            if (_categories.Fingerprint() == from) return;
            CategoriesChanged();
            Touch();
        }

        private string PackageOf(string component) =>
            _catalogue.Components.FirstOrDefault(m => m.Name == component)?.PackageComponent ?? "";

        /// <summary>A category moved up (−1) or down (+1) among the categories beside it, those of the same parent.</summary>
        public void MoveCategory(string name, int by)
        {
            int at = _categories.IndexOf(name);
            if (at < 0 || by == 0) return;
            var parent = (_categories.Categories[at].Parent ?? "").Trim();
            var siblings = _categories.Categories.Select((g, i) => (g, i)).Where(x => (x.g.Parent ?? "").Trim() == parent).Select(x => x.i).ToList();
            int place = siblings.IndexOf(at) + Math.Sign(by);
            if (place < 0 || place >= siblings.Count) return;
            int to = siblings[place];
            var group = _categories.Categories[at];
            _categories.Categories.RemoveAt(at);
            _categories.Categories.Insert(to, group);
            CategoriesChanged();
            Touch();
        }

        /// <summary>A category's colour (#RRGGBB) and description; why not, or null.</summary>
        public string DescribeCategory(string name, string colour, string description)
        {
            int at = _categories.IndexOf(name);
            if (at < 0) return null;
            colour = (colour ?? "").Trim();
            if (colour.Length > 0 && !StepGrid.TryColour(colour, out _)) return $"“{colour}” is not a colour (#RRGGBB).";
            var updated = _categories.Categories[at] with { Colour = colour, Description = (description ?? "").Trim() };
            if (updated == _categories.Categories[at]) return null;
            _categories.Categories[at] = updated;
            CategoriesChanged();
            Touch();
            return null;
        }

        /// <summary>A category put under another — none for the top —; refused when it would sit under itself.</summary>
        public void SetParent(string name, string parent)
        {
            int at = _categories.IndexOf(name);
            parent = (parent ?? "").Trim();
            if (at < 0 || (parent.Length > 0 && (_categories.IndexOf(parent) < 0 || _categories.Subtree(name).Contains(parent)))) return;
            if ((_categories.Categories[at].Parent ?? "") == parent) return;
            _categories.Categories[at] = _categories.Categories[at] with { Parent = parent };
            CategoriesChanged();
            Touch();
        }

        /// <summary>The component of the crop a component's package implements, said; none when blank.</summary>
        public void SetImplements(string component, string implements)
        {
            var package = PackageOf(component);
            implements = (implements ?? "").Trim();
            if (_categories.Of(package).Length == 0 || _categories.ImplementedBy(package) == implements) return;
            FilePackage(package, _categories.Of(package), implements);
        }

        /// <summary>A component's package put in a category, taken from its own; in none when it is empty.</summary>
        public void AssignCategory(string component, string category)
        {
            var package = PackageOf(component);
            category = (category ?? "").Trim();
            if (package.Length == 0) Say($"“{component}” calls no package yet: the category is its package's.");
            else if (_categories.Of(package) != category) FilePackage(package, category);
        }

        /// <summary>A component told its package's category again: the package it calls changed.</summary>
        internal void PackageChanged(ComponentEdit edit)
        {
            _categories.ApplyTo(_catalogue);
            StepGrid.Use(_categories, _catalogue.Components);
            edit.CategoryRenamed();
        }

        private void CategoriesChanged()
        {
            _categories.ApplyTo(_catalogue);
            foreach (var edit in Edits) edit.CategoryRenamed();
            StepGrid.Use(_categories, _catalogue.Components);
            RefreshPackages();
            Dirty = true;
            Changed(nameof(CategoryNames));
            Changed(nameof(CategoryPlaces));
            Changed(nameof(CategoryFilters));
            Changed(nameof(Categories));
        }
        public string PackageSummary { get; private set; }

        public PackageRow SelectedPackage
        {
            get => _package;
            set
            {
                _package = value;
                Changed(nameof(SelectedPackage));
                Changed(nameof(SelectedPackageUsedBy));
                Changed(nameof(SelectedPackageShape));
                Changed(nameof(SelectedPackageVersion));
                Changed(nameof(SelectedPackageVersionLocked));
                Changed(nameof(SelectedPackageFolder));
                Changed(nameof(SelectedPackageProject));
            }
        }

        /// <summary>What the selected package's source says it reads, writes and needs.</summary>
        public string SelectedPackageShape
        {
            get
            {
                if (_package == null) return "";
                if (_shapes.TryGetValue(_package.Name, out var known)) return known;

                var shape = PackageShape.Read(SourceRoot, _package.Name, null);
                var text = shape.IsHost
                    ? "Host package: written in the host, which passes it what it reads; no CROP2ML package. What it reads and writes is "
                      + "that of its component" + (_package.Components.Count == 0 ? "." : " “" + string.Join(", ", _package.Components.Select(m => m.Name)) + "”.")
                    : shape.Family == null
                    ? shape.Problem
                    : $"Its sources ({shape.Family}) declare, for {shape.Method}: {shape.Inputs.Count} inputs "
                      + $"({shape.Inputs.Count(i => i.PreviousStep)} from the previous step), {shape.Outputs.Count} outputs, "
                      + $"{shape.Parameters.Count} parameters."
                      + (shape.Methods.Count > 1
                          ? " Other passes: " + string.Join(", ", shape.Methods.Where(m => m != shape.Method)) + "."
                          : "")
                      + (shape.Problem == null ? "" : " " + shape.Problem);
                _shapes[_package.Name] = text;
                return text;
            }
        }

        /// <summary>
        /// The selected package's version; changed, written at once on its branchement — refused for a package whose
        /// CROP2ML metadata.xml says it.
        /// </summary>
        public string SelectedPackageVersion
        {
            get => _package?.Version ?? "";
            set
            {
                if (_package == null || (value ?? "").Trim() == _package.Version) return;
                try
                {
                    ComponentRegistry.SetVersion(Path.Combine(PackageLibrary.Root() ?? "", _package.Name), value);
                    Say($"{_package.Name}: version {value.Trim()}");
                    RefreshPackages(_package.Name);
                }
                catch (Exception e)
                {
                    Say($"{_package.Name}: the version could not be written: {e.Message}");
                    Changed(nameof(SelectedPackageVersion));
                }
            }
        }

        /// <summary>Whether the selected package's version is its metadata.xml's, which MOSAIC does not write.</summary>
        public bool SelectedPackageVersionLocked => _package == null || !_package.VersionSettable;

        public string SelectedPackageUsedBy
        {
            get
            {
                if (_package == null) return "";
                var users = _package.Components.Select(m => m.Name).ToList();
                return _package.Category + (_package.Implements.Length == 0 ? "" : " › " + _package.Implements) + " · "
                       + (users.Count == 0 ? "no declared component calls it" : "called by: " + string.Join(", ", users));
            }
        }

        // ------------------------------------------------------------------ what the screens say

        public string Summary { get; private set; } = "";
        public string Problem { get; private set; } = "";

        public string Status { get; private set; } = "";
        public bool Dirty { get; private set; }
        public string DirtyText => Dirty ? "modified, not saved" : "";

        public int Tab
        {
            get => _tab;
            set { _tab = value; Changed(nameof(Tab)); }
        }

        // ------------------------------------------------------------------ actions

        public void Open(string path)
        {
            ProjectPath = path;

            // the project itself: its items, its values, the model it names
            var read = true;
            try
            {
                _values = ProjectValues.Load(path);
            }
            catch (Exception e)
            {
                // nothing of it is kept, so that nothing is written over it
                read = false;
                _values = ProjectValues.Empty;
                _selection = null;
                Status = "Unreadable project: " + e.Message;
            }

            if (read) try
            {
                _selection = ComponentSelection.ForProject(path, NamedModel);
                _selectionPrint = _selection.Fingerprint();
                Status = _selection.NamedByProject
                    ? "Project components: " + _selection.Location
                      + (_selection.Base != null
                          ? $" — what the project changes of the model {_selection.Base} {_selection.BaseVersionInstalled ?? "(no version)"}"
                            + (_selection.Drift != null ? ", written for " + _selection.BaseVersion : "")
                          : "")
                    : "The project names no model.";
            }
            catch (Exception e)
            {
                _selection = null;
                Status = "Unreadable project: " + e.Message;
            }

            ReferenceChoices = _values.Parameters.Keys
                .Concat(ProjectValues.DefinitionPaths)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToList();

            Dirty = false;
            Recompute();
            foreach (var edit in Edits) edit.Notify();
            SpeciesFilter = ComponentVariants.ProjectSpecies(ActiveComponents);
            ChangedAll();
        }

        public bool IsActive(ComponentEdit edit) => _selection != null && _selection.Active.Contains(edit.Declaration.Name);

        public void SetActive(ComponentEdit edit, bool active)
        {
            if (_selection == null) return;

            var names = _selection.Active.ToList();
            names.Remove(edit.Declaration.Name);
            if (active) names.Add(edit.Declaration.Name);
            _selection.Set(names);

            edit.Notify();
            Touch();
        }

        /// <summary>The components writing one of its keys: its variants, of which one only runs.</summary>
        public IReadOnlyList<ComponentEdit> RivalsOf(ComponentEdit edit) =>
            Edits.Where(e => ComponentVariants.Rivals(e.Declaration, edit.Declaration)).ToList();

        /// <summary>A component ticked has replaced its active variants: what the window offers next, the rest of its family.</summary>
        public event Action<ComponentEdit, IReadOnlyList<ComponentEdit>> Replaced;

        /// <summary>
        /// A component ticked or unticked in the list. Ticked, it replaces in the .model.xml the active components writing one of
        /// its keys — the kiosk takes one writer per key — and says so.
        /// </summary>
        public void Choose(ComponentEdit edit, bool active)
        {
            if (_selection == null) return;

            if (!active)
            {
                SetActive(edit, false);
                return;
            }

            var replaced = RivalsOf(edit).Where(IsActive).ToList();
            Apply(new[] { edit.Name }, replaced.Select(r => r.Name));
            if (replaced.Count > 0)
            {
                Status = $"“{edit.Name}” replaces " + string.Join(", ", replaced.Select(r => $"“{r.Name}”"))
                         + ": they write the same variables.";
                Changed(nameof(Status));
                Replaced?.Invoke(edit, replaced);
            }
        }

        /// <summary>Several components in and out of the .model.xml at once — a variant and its family — recomputed once.</summary>
        public void Apply(IEnumerable<string> on, IEnumerable<string> off)
        {
            if (_selection == null) return;
            var names = _selection.Active.ToList();
            foreach (var name in off) names.Remove(name);
            foreach (var name in on) if (!names.Contains(name)) names.Add(name);
            _selection.Set(names);

            foreach (var e in Edits) e.Notify();
            Touch();
            if (_onlyActive) ComponentsView.Refresh();
        }

        public void Renamed(string from, string to)
        {
            _selection?.Rename(from, to);
            StepGrid.Use(_categories, _catalogue.Components);
            Touch();
        }

        public void Add()
        {
            var name = "New component";
            for (int n = 2; _catalogue.Components.Any(m => m.Name == name); n++) name = $"New component ({n})";

            var component = new ComponentDeclaration { Name = name };
            _catalogue.Components.Add(component);
            var edit = new ComponentEdit(this, component);
            Edits.Add(edit);
            _selection?.Set(_selection.Active.Append(name));

            SelectedEdit = edit;
            edit.Notify();
            Touch();
        }

        /// <summary>
        /// A component named as a CROP2ML package and filled from it — its inputs, outputs, parameters and the states it
        /// carries. A package of no category takes the one named, and the component of the crop it implements. The step runs
        /// it when nothing it gives out is written by a component the step already runs.
        /// </summary>
        public ComponentEdit AddComponent(string package, string category, string implements)
        {
            var name = package;
            for (int n = 2; _catalogue.Components.Any(m => m.Name == name); n++) name = $"{package} ({n})";
            var component = new ComponentDeclaration { Name = name, PackageComponent = package };
            _catalogue.Components.Add(component);
            var edit = new ComponentEdit(this, component);
            Edits.Add(edit);
            // a package filed already stays where its modeller put it
            if (_categories.Of(package).Length == 0) Put(package, category, implements);
            Populate(edit, replaceAll: true);
            // put in a case to run there: it replaces what wrote the same variables, said in the status
            Choose(edit, true);
            CategoriesChanged();
            SelectedEdit = edit;
            edit.Notify();
            Touch();
            return edit;
        }

        public void Remove()
        {
            var edit = SelectedEdit;
            if (edit == null) return;

            int index = Edits.IndexOf(edit);
            _catalogue.Components.Remove(edit.Declaration);
            Edits.Remove(edit);
            _selection?.Remove(edit.Declaration.Name);

            SelectedEdit = Edits.Count == 0 ? null : Edits[Math.Min(index, Edits.Count - 1)];
            Touch();
        }

        /// <summary>
        /// Fills a component from its package's generated source: the entry point, the inputs and
        /// outputs with a proposed kiosk key each, and the parameters with a proposed source each.
        /// Everything stays editable; nothing is written until <see cref="Save"/>.
        /// </summary>
        /// <param name="replaceAll">False keeps what the component already has and fills only what is empty.</param>
        /// <summary>
        /// A component filled from its CROP2ML package's composition: an input per thing the composite takes in, a parameter per
        /// parameter of its units, an output per thing it gives out. The previous step's value (<c>X_t1</c>) of its own state is
        /// carried each morning; another's is read from the previous step's kiosk. The keys proposed are the kiosk's when it has one.
        /// </summary>
        private void PopulateFromPackage(ComponentEdit edit, bool replaceAll)
        {
            var layout = PackageUnits.Of(edit.PackageComponent);
            int known = 0, fresh = 0;
            var proposal = new KeyProposal(this, edit, edit.PackageComponent, keepKnownOutputs: true);
            string Key(string variable) => proposal.Input(variable, ref known, ref fresh);
            string OutKey(string variable) => proposal.Output(variable, ref known, ref fresh);

            var own = new HashSet<string>(layout.CompositeOutputs, StringComparer.Ordinal);
            foreach (var unit in layout.Units) own.UnionWith(unit.Writes);
            var inputs = new List<ComponentInput>();
            var carries = layout.CarriedFromPreviousStep;
            foreach (var name in layout.CompositeInputs.Where(n => !layout.Parameters.ContainsKey(n)))
            {
                if (name.EndsWith("_t1", StringComparison.Ordinal))
                {
                    var thisStep = name[..^3];
                    if (own.Contains(thisStep)) continue;
                    inputs.Add(new ComponentInput(Key(thisStep), true, false, name));
                    continue;
                }
                inputs.Add(new ComponentInput(Key(name), false, false, name));
            }
            var outputs = layout.CompositeOutputs.Select(v => (Key: OutKey(v), Var: v))
                .GroupBy(o => o.Key, StringComparer.Ordinal).Select(g => g.First()).ToList();
            int inFiles = 0;
            var parameters = layout.Parameters.Keys.OrderBy(n => layout.CompositeInputs.ToList().IndexOf(n)).Select(name =>
            {
                var file = _values.FileNameFor(name);
                if (file != null) inFiles++;
                return new ComponentParameter(name, ParameterSource.File, file == null || file == name ? null : file);
            }).ToList();

            edit.Fill("CalculateModel", inputs, outputs, parameters, replaceAll, carries);
            Status = $"Filled from {edit.PackageComponent}'s CROP2ML package: {inputs.Count} inputs ({inputs.Count(i => i.PreviousStep)} from the previous step), "
                     + $"{carries.Count} of its own states carried each morning, {outputs.Count} outputs — {known} known kiosk keys and {fresh} new; "
                     + $"{parameters.Count} parameters, {inFiles} in the project files. Its stage window is yours to set."
                     + (replaceAll ? "" : " Only what was empty has been filled.");
            Changed(nameof(Status));
        }

        /// <summary>
        /// The kiosk keys proposed for a component being filled. An input takes a key only when the model already has it —
        /// written by another of its components, or set by the simulation —: a name alone never links it to a component the
        /// model does not run (a maize's <c>cumulTT</c> to the wheat grain's). An output is published under the component's
        /// own name, so that filling a component never makes it a rival that ticking would put out; a package's output keeps
        /// the catalogue's key when no component of the model writes it.
        /// </summary>
        private sealed class KeyProposal
        {
            private readonly string _home;
            private readonly bool _keepKnownOutputs;
            private readonly List<string> _model;
            private readonly HashSet<string> _written;
            private readonly List<string> _catalogue;

            public KeyProposal(ComponentBench bench, ComponentEdit edit, string home, bool keepKnownOutputs)
            {
                _home = string.IsNullOrWhiteSpace(home) ? edit.Name : home.Trim();
                _catalogue = bench.KnownKeys.ToList();
                _keepKnownOutputs = keepKnownOutputs;
                var others = bench.Map?.Components.Where(m => m.Declaration.Name != edit.Declaration.Name)
                             ?? Enumerable.Empty<Component>();
                _written = others.SelectMany(m => m.Declaration.Called.SelectMany(d => d.Outputs))
                                 .Where(k => !string.IsNullOrWhiteSpace(k)).ToHashSet(StringComparer.Ordinal);
                _model = _written.Concat(Mosaic.Simulation.SimulationContract.Sets.Select(x => x.Variable.Key))
                                 .Distinct(StringComparer.Ordinal).ToList();
            }

            public string Input(string variable, ref int known, ref int fresh)
            {
                var (key, isKnown) = KioskKeys.Propose(variable, _home, _model);
                if (isKnown) { known++; return key; }
                fresh++;
                return Own(variable);
            }

            public string Output(string variable, ref int known, ref int fresh)
            {
                if (_keepKnownOutputs)
                {
                    var (key, isKnown) = KioskKeys.Propose(variable, _home, _catalogue);
                    if (isKnown && !_written.Contains(key)) { known++; return key; }
                }
                fresh++;
                return Own(variable);
            }

            private string Own(string variable) => $"{_home}.{variable}";
        }

        public void Populate(ComponentEdit edit, bool replaceAll)
        {
            if (edit == null) return;
            // a CROP2ML package says it in crop2ml/: what its composite takes in, gives out, and carries
            if (PackageUnits.Of(edit.PackageComponent ?? "").Units.Count > 0)
            {
                PopulateFromPackage(edit, replaceAll);
                return;
            }

            var shape = PackageShape.Read(SourceRoot, edit.PackageComponent, edit.Method);
            if (shape.Family == null)
            {
                Status = "Nothing to read: " + shape.Problem;
                Changed(nameof(Status));
                return;
            }

            int known = 0, fresh = 0;
            // its outputs under its own name: a key the model shares is the modeller's choice, never a name's coincidence
            var proposal = new KeyProposal(this, edit, edit.Name, keepKnownOutputs: false);
            string Key(ShapeVariable variable) => proposal.Input(variable.Name, ref known, ref fresh);
            string OutKey(ShapeVariable variable) => proposal.Output(variable.Name, ref known, ref fresh);

            int inFiles = 0, inProject = 0, absent = 0;
            ComponentParameter Source(ShapeParameter parameter)
            {
                var file = _values.FileNameFor(parameter.Name);
                if (file != null)
                {
                    inFiles++;
                    return new ComponentParameter(parameter.Name, ParameterSource.File, file == parameter.Name ? null : file);
                }

                var definition = ProjectValues.DefinitionFor(parameter.Name);
                if (definition != null)
                {
                    inProject++;
                    return new ComponentParameter(parameter.Name, ParameterSource.Project, definition);
                }

                absent++;
                return new ComponentParameter(parameter.Name, ParameterSource.File);
            }

            // the branchement comes with the keys: each one feeds, or is read from, the variable it was made from
            // the previous step's value of a state of its own is carried each morning, not read from the kiosk
            var writes = shape.Outputs.Select(v => v.Name).Concat(shape.States).ToHashSet(StringComparer.Ordinal);
            var carries = shape.Inputs.Where(v => v.PreviousStep && writes.Contains(v.Name)).Select(v => new ComponentCarry(v.Name)).ToList();
            // and a state of its own read this step is its own, not an input: it writes it, its state class keeps it
            var kept = shape.Outputs.Select(v => v.Name).Where(shape.States.Contains).ToHashSet(StringComparer.Ordinal);
            var inputs = shape.Inputs.Where(v => !(v.PreviousStep && writes.Contains(v.Name)) && !(!v.PreviousStep && kept.Contains(v.Name)))
                .Select(v => new ComponentInput(Key(v), v.PreviousStep, false, v.Name)).ToList();
            // what its Init takes, read once before the first step: a row of its own, ticked At init
            inputs.InsertRange(0, shape.InitInputs.Select(v => new ComponentInput(Key(v), false, false, v.Name, Init: true)));
            var outputs = shape.Outputs.Select(v => (Key: OutKey(v), Var: v.Name))
                .GroupBy(o => o.Key, StringComparer.Ordinal).Select(g => g.First()).ToList();
            var parameters = shape.Parameters.Select(Source).ToList();

            edit.Fill(shape.Method, inputs, outputs, parameters, replaceAll, carries);

            Status = $"Filled from {shape.PackageComponent} ({shape.Family}, {shape.Method}): "
                     + $"{inputs.Count} inputs ({inputs.Count(i => i.PreviousStep)} from the previous step), {carries.Count} of its own states carried each morning, {outputs.Count} outputs, "
                     + $"of which {known} known kiosk keys and {fresh} new; "
                     + $"{parameters.Count} parameters, of which {inFiles} in the project files, "
                     + $"{inProject} in its definitions and {absent} not found. "
                     + (shape.Methods.Count > 1
                         ? "Other passes of this package: " + string.Join(", ", shape.Methods.Where(m => m != shape.Method))
                           + " — one component each. "
                         : "")
                     + (shape.Family == "BioMA" ? "Reads from the previous step cannot be told apart in BioMA. " : "")
                     + (shape.Problem ?? "")
                     + (replaceAll ? "" : " Only what was empty has been filled.");
            Changed(nameof(Status));
        }

        /// <summary>
        /// What a link does to the value, as the graph edits it: written on the input the link arrives
        /// at, the declaration recomputed. False when the link is not an input of the registry's components.
        /// </summary>
        public bool SetLinkTransform(ComponentLink link, LinkTransform transform)
        {
            var edit = Edits.FirstOrDefault(e => e.Declaration.Name == link?.To?.Declaration.Name);
            var row = edit?.Inputs.FirstOrDefault(r => r.Key == link.Key && r.PreviousStep == link.PreviousStep);
            if (row == null) return false;

            row.Transform = transform;
            Status = $"Link “{link.Key}” → {link.To.Name}: "
                     + (transform == null || transform.IsNone ? "no transformation any more." : transform.Describe() + ".");
            Changed(nameof(Status));
            return true;
        }

        // what each file held when it was read or last written: only what differs from it is written again — a
        // registry saved untouched would overwrite a newer one, pulled or edited by someone else meanwhile
        private string _registryPrint, _categoriesPrint, _selectionPrint;

        /// <summary>
        /// A package changed is still under its version: said, so that the modeller gives it a new one when its results change
        /// — in its sheet, or in its metadata.xml for a CROP2ML package.
        /// </summary>
        public static IEnumerable<string> VersionReminders(IEnumerable<string> packageFolders) =>
            packageFolders.Distinct(StringComparer.OrdinalIgnoreCase).Select(folder =>
            {
                var (version, settable) = ComponentRegistry.VersionOf(folder);
                return $"{Path.GetFileName(folder)} changed, still version {version ?? "(none)"}"
                       + (settable ? ": give it a new one if its results change." : ": its version is its metadata.xml's.");
            });

        /// <summary>
        /// Writes what changed since it was read: the registry, the categories, the project's selection — each only if it
        /// differs. False, with the reason in <see cref="SaveError"/>, when a file could not be written.
        /// </summary>
        public bool Save()
        {
            var written = new List<string>();
            var reminders = new List<string>();
            SaveError = null;
            try
            {
                // installed, a shipped component changed — or a new one — is the modeller's: into the library
                if (_catalogue.ShippedReadOnly)
                {
                    if (ModelLibrary.Folder == null && _catalogue.Components.Any(m => !_catalogue.IsInLibrary(m) && IsChanged(m)))
                        throw new InvalidOperationException("the shipped components are the application's: choose a library to save your changes into.");
                    foreach (var component in _catalogue.Components.Where(m => !_catalogue.IsInLibrary(m) && IsChanged(m)).ToList())
                        _catalogue.ToLibrary(component);
                    foreach (var edit in Edits) edit.OriginChanged();
                }
                var categories = _categories.Fingerprint();
                _catalogue.GiveHomes();
                var registry = _catalogue.Fingerprint();
                if (RegistryUnreadable != null && (registry != _registryPrint || categories != _categoriesPrint))
                    throw new InvalidOperationException(
                        "the registry could not be read on opening, it is not rewritten: fix it, then reopen MOSAIC.\n"
                        + RegistryUnreadable);
                // the registry, its categories and the project's selection: written together, or none of them
                var selection = _selection?.Fingerprint();
                using (var transaction = Mosaic.Project.SafeFile.Begin())
                {
                    if (registry != _registryPrint)
                    {
                        _catalogue.Save();
                        written.Add("the components");
                        reminders.AddRange(VersionReminders(_catalogue.PackagesWritten));
                    }

                    if (categories != _categoriesPrint)
                    {
                        _categories.Save(PackageCategories.Location
                            ?? throw new InvalidOperationException("the categories are the modeller's: choose a library to save them into."));
                        written.Add(PackageCategories.FileName);
                    }

                    if (_selection != null && selection != _selectionPrint)
                    {
                        _selection.Save();
                        written.Add(Path.GetFileName(_selection.Location));
                    }

                    transaction.Commit();
                }
                if (_selection != null && selection != _selectionPrint) NameModel();

                // only once on disk are they the reference of “nothing to write”
                _registryPrint = registry;
                _categoriesPrint = categories;
                if (_selection != null) _selectionPrint = selection;

                Dirty = false;
                Status = written.Count == 0 ? "Components: nothing to save." : "Saved: " + string.Join(", ", written)
                         + (reminders.Count == 0 ? "" : ". " + string.Join(" ", reminders));
            }
            catch (Exception e)
            {
                SaveError = e.Message;
                Status = "Save failed: " + e.Message;
            }

            ChangedAll();
            return SaveError == null;
        }

        /// <summary>A word in the status bar.</summary>
        internal void Say(string message)
        {
            Status = message;
            Changed(nameof(Status));
        }

        /// <summary>Why the last <see cref="Save"/> failed; null when it did not.</summary>
        public string SaveError { get; private set; }

        // ------------------------------------------------------------------ the step, recomputed

        /// <summary>The composite of the project's step, with its step (<c>&lt;Step&gt;</c>), or why not.</summary>
        private (MosaicCompositeDeclaration Declared, string Refusal) StepOf(string composite)
        {
            var declared = _selection?.Composites.FirstOrDefault(c => c.Name == composite);
            return declared?.Step == null ? (null, $"The composite “{composite}” has no step.") : (declared, null);
        }

        /// <summary>
        /// A composite's step changed by <paramref name="edit"/> (in place, null when done, else why not): the step
        /// recomputed, how to undo it — the step as it was —, and what the change breaks. Saved with the project.
        /// </summary>
        private (Action Undo, string Note) EditStep(string composite, Func<MosaicCompositeDeclaration, string> edit, string said)
        {
            var (declared, why) = StepOf(composite);
            if (declared == null) return (null, why);
            var before = new System.Xml.Linq.XElement(declared.Step);
            void Restore() => declared.Step.ReplaceAll(before.Attributes(), before.Nodes());
            var refusal = edit(declared);
            if (refusal != null) { Restore(); return (null, refusal); }
            Touch();
            Say(said);
            return (() => { Restore(); Touch(); }, StepNote(declared));
        }

        /// <summary>
        /// An entry of a composite's step moved, the step recomputed: what the new order breaks shows as the composite's
        /// problems. Null when done, else why not.
        /// </summary>
        public (bool Moved, string Note) MoveEntry(string composite, int from, int to)
        {
            var (undo, note) = EditStep(composite, d => CompositeStep.MoveEntry(d.Step, from, to), $"An entry of “{composite}” moved.");
            if (undo == null) return (false, note);
            if (Map.Components.Any(m => m.Name == composite)) return (true, null);
            // the step no longer runs it: why, as the run says it
            var why = (Problem ?? "").Split('\n').Where(l => l.Contains($"“{composite}”")).ToList();
            return (true, "Not run in this order: " + (why.Count > 0 ? string.Join(" ", why) : Problem));
        }

        /// <summary>
        /// An input of a composite's call wired anew: the package's branchement reads <paramref name="key"/> (at the
        /// previous step when <paramref name="previousStep"/>) instead of <paramref name="oldKey"/>, and the composite's step
        /// says so. What the new wiring breaks shows as the composite's problems. Returns how to undo it, or why not.
        /// </summary>
        public (Action Undo, string Note) WireInput(string composite, string component, string variable, string oldKey, bool oldPreviousStep,
                                                    string key, bool previousStep)
        {
            var (declared, refused) = StepOf(composite);
            if (declared == null) return (null, refused);
            var edit = Edits.FirstOrDefault(e => e.Declaration.Name == component);
            var inputs = edit?.Inputs.Where(i => i.Var == variable).ToList() ?? new List<InputEdit>();
            var input = inputs.FirstOrDefault(i => i.Key == oldKey && i.PreviousStep == oldPreviousStep) ?? (inputs.Count == 1 ? inputs[0] : null);
            if (input == null) return (null, $"“{component}” has no input {variable} reading {oldKey}.");

            var target = edit.Declaration;
            var targetModel = AssemblyStep.ModelOf(target.PackageComponent ?? target.Name);
            if (targetModel == null) return (null, $"“{component}” is no package the step of “{composite}” can name.");
            var now = StepSourceOf(declared, key, previousStep);
            if (now.Outside) return (null, $"“{key}” is written by no package of the step: it cannot be wired here.");
            var var = PackageUnits.CompositeVariable(variable);
            var before = new System.Xml.Linq.XElement(declared.Step);
            var refusal = CompositeStep.Rewire(declared.Step, targetModel, var, StepSourceOf(declared, oldKey, oldPreviousStep), now);
            if (refusal != null) { declared.Step.ReplaceAll(before.Attributes(), before.Nodes()); return (null, refusal); }
            input.Rewire(key, previousStep);
            Dirty = true;
            Say($"{component} · {variable} reads {now}.");
            var note = StepNote(declared);
            return (() =>
            {
                declared.Step.ReplaceAll(before.Attributes(), before.Nodes());
                input.Rewire(oldKey, oldPreviousStep);
            }, note);
        }

        /// <summary>A key, as a composite's step says where it comes from: a model's output, the host's offer, an allocation's answer.</summary>
        private CompositeStep.StepSource StepSourceOf(MosaicCompositeDeclaration declared, string key, bool lagged)
        {
            var units = Map?.Components.FirstOrDefault(m => m.Name == declared.Name)?.Declaration.Units ?? new List<ComponentDeclaration>();
            string ModelOf(ComponentDeclaration d) => AssemblyStep.ModelOf(d.PackageComponent ?? d.Name);
            var host = declared.Hosts.FirstOrDefault(h => h.Value == key).Key;
            var writer = units.LastOrDefault(u => !u.IsArbitrator && u.Outputs.Contains(key))
                         ?? Map?.Components.Select(m => m.Declaration).FirstOrDefault(d => !d.IsComposite && d.Outputs.Contains(key) && ModelOf(d) != null)
                         ?? _catalogue.Components.FirstOrDefault(d => d.Outputs.Contains(key) && ModelOf(d) != null);
            if (writer != null && ModelOf(writer) is { } model && writer.OutputVariables.TryGetValue(key, out var v))
                return new CompositeStep.StepSource(model + "." + PackageUnits.CompositeVariable(v), null, null, lagged);
            if (host != null) return new CompositeStep.StepSource(host, null, null, lagged);
            if (units.Any(u => u.IsArbitrator && u.Outputs.Contains(key)) && key.LastIndexOf('.') is int dot and > 0)
            {
                var answered = StepSourceOf(declared, key[..dot], false);
                var of = answered.IsAnswer || answered.Outside ? null : answered.Output;
                if (of != null) return new CompositeStep.StepSource(null, of, key[(dot + 1)..], lagged);
            }
            return new CompositeStep.StepSource(null, null, null, lagged);
        }

        /// <summary>What a change of a composite's step breaks, as the run says it: the composite not run, or a read its step does not say.</summary>
        private string StepNote(MosaicCompositeDeclaration declared)
        {
            var why = (Problem ?? "").Split('\n').Where(l => l.Contains($"“{declared.Name}”")).Distinct().ToList();
            bool runs = Map.Components.Any(m => m.Name == declared.Name);
            return runs ? (why.Count > 0 ? string.Join(" ", why) : null)
                        : "Not run so: " + (why.Count > 0 ? string.Join(" ", why) : Problem);
        }

        /// <summary>
        /// The packages a composite's step can call: the components the project runs whose package the step can name (its
        /// composition's name), their units; the arbitrator apart.
        /// </summary>
        public IReadOnlyList<(string Model, string Component, IReadOnlyList<string> Units)> StepParticipants(string composite)
        {
            var (declared, _) = StepOf(composite);
            var result = new List<(string, string, IReadOnlyList<string>)>();
            if (declared == null) return result;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var component in _catalogue.Components.Where(m => _selection.Active.Contains(m.Name) && m.Name != declared.Arbitrator))
            {
                var package = component.PackageComponent ?? component.Name;
                var model = AssemblyStep.ModelOf(package);
                if (model == null || !seen.Add(model)) continue;
                var units = PackageUnits.Of(package).Units.Where(u => u.Repeats == null).Select(u => u.Name).ToList();
                if (units.Count > 0) result.Add((model, component.Name, units));
            }
            return result;
        }

        /// <summary>A call of a package's units put in a composite's step, before its <paramref name="at"/>-th entry.</summary>
        public (Action Undo, string Note) AddStepCall(string composite, int at, string model, IEnumerable<string> units) =>
            EditStep(composite, d => CompositeStep.InsertEntry(d.Step, at, new System.Xml.Linq.XElement("Call",
                new System.Xml.Linq.XAttribute("model", model), new System.Xml.Linq.XAttribute("units", string.Join(" ", units)))),
                $"{model} called in “{composite}”.");

        /// <summary>An allocation put in a composite's step, before its <paramref name="at"/>-th entry: its rule, a first demand and a first source.</summary>
        public (Action Undo, string Note) AddStepRound(string composite, int at, string name, string rule, string demand, string source, bool sourcePreviousStep,
                                                      string arbitrator = null)
        {
            // its first allocation: the composite names its arbitrator then
            var declared = _selection?.Composites.FirstOrDefault(c => c.Name == composite);
            string had = declared?.Arbitrator;
            if (declared != null && string.IsNullOrWhiteSpace(had))
            {
                var component = _catalogue.Components.FirstOrDefault(m => m.Name == arbitrator);
                if (component == null) return (null, "Choose the arbitrator that decides the allocation.");
                _selection.SetArbitrator(composite, component.Name);
                var (undo, note) = AddStepRoundTo(composite, at, name, rule, demand, source, sourcePreviousStep);
                if (undo == null)
                {
                    _selection.SetArbitrator(composite, had);
                    return (null, note);
                }
                return (() => { undo(); _selection.SetArbitrator(composite, had); Touch(); }, note);
            }
            return AddStepRoundTo(composite, at, name, rule, demand, source, sourcePreviousStep);
        }

        /// <summary>Whether the composite names its arbitrator yet: it does with its first allocation.</summary>
        public bool HasArbitrator(string composite) =>
            !string.IsNullOrWhiteSpace(_selection?.Composites.FirstOrDefault(c => c.Name == composite)?.Arbitrator);

        /// <summary>
        /// The components that can decide a composite's allocations: their package decides at each allocation, a repeatable
        /// unit told which one (its <c>round</c> input, as MOSAIC calls it).
        /// </summary>
        public IReadOnlyList<ComponentDeclaration> ArbitratorChoices() =>
            _catalogue.Components.Where(m => !string.IsNullOrWhiteSpace(m.PackageComponent)
                                          && PackageUnits.Of(m.PackageComponent).Units.Any(u => u.Repeats != null && (u.Inputs.Contains("round") || u.Reads.Contains("round"))))
                      .GroupBy(m => m.Name).Select(g => g.First()).OrderBy(m => m.Name, StringComparer.Ordinal).ToList();

        /// <summary>The components a composite can call: those whose package is a CROP2ML package with units, arbitrators apart.</summary>
        public IReadOnlyList<ComponentDeclaration> CompositeChoices()
        {
            var arbitrators = ArbitratorChoices().Select(m => m.Name).ToHashSet(StringComparer.Ordinal);
            return _catalogue.Components.Where(m => !arbitrators.Contains(m.Name) && !string.IsNullOrWhiteSpace(m.PackageComponent)
                                                 && PackageUnits.Of(m.PackageComponent).Units.Count > 0)
                             .GroupBy(m => m.Name).Select(g => g.First())
                             .OrderBy(m => _selection != null && _selection.Running.Contains(m.Name) ? 0 : 1)
                             .ThenBy(m => m.Name, StringComparer.Ordinal).ToList();
        }

        /// <summary>
        /// A new composite, put in the .model.xml with its step (<see cref="CompositeStep.Create"/>): its components each called
        /// once, in the order given, and no allocation yet. Refused by the run, it is taken back, and the run says why.
        /// </summary>
        public (bool Made, string Note) MakeComposite(string name, IReadOnlyList<string> components, string arbitrator)
        {
            if (_selection == null) return (false, "Open a project first: a composite is part of its step.");
            name = (name ?? "").Trim();
            if (name.Length == 0) return (false, "Name the composite.");
            if (_selection.Composites.Any(c => c.Name == name) || _catalogue.Components.Any(m => m.Name == name))
                return (false, $"“{name}” already names a component or a composite.");
            var participants = components.Select(n => _catalogue.Components.FirstOrDefault(m => m.Name == n)).Where(m => m != null).ToList();
            var decides = string.IsNullOrWhiteSpace(arbitrator) ? null : _catalogue.Components.FirstOrDefault(m => m.Name == arbitrator);
            var refusal = CompositeStep.Refusal(participants, decides);
            if (refusal != null) return (false, refusal);
            MosaicCompositeDeclaration made;
            try { made = CompositeStep.Create(name, participants, decides); }
            catch (Exception e) { return (false, e.Message); }
            var added = _selection.AddComposite(made);
            if (added != null) return (false, added);
            Touch();
            if (Map.Components.Any(m => m.Name == name)) { Say($"Composite “{name}” made."); return (true, StepNote(made)); }
            var why = StepNote(made);
            _selection.RemoveComposite(name);
            Touch();
            return (false, why);
        }

        private (Action Undo, string Note) AddStepRoundTo(string composite, int at, string name, string rule, string demand, string source, bool sourcePreviousStep) =>
            EditStep(composite, d =>
            {
                var round = new System.Xml.Linq.XElement("Allocation", new System.Xml.Linq.XAttribute("name", name), new System.Xml.Linq.XAttribute("rule", rule));
                var refusal = RoundSentence(d, round, "Demand", demand, false) ?? RoundSentence(d, round, "Source", source, sourcePreviousStep);
                return refusal ?? CompositeStep.InsertEntry(d.Step, at, round);
            }, $"Allocation “{name}” put in “{composite}”.");

        /// <summary>A demand or a source added to an allocation of a composite's step (its <paramref name="index"/>-th entry).</summary>
        public (Action Undo, string Note) AddToStepRound(string composite, int index, string kind, string key, bool previousStep) =>
            EditStep(composite, d =>
            {
                string refusal = null;
                var done = CompositeStep.ChangeRound(d.Step, index, round => refusal = RoundSentence(d, round, kind, key, previousStep));
                return refusal ?? done;
            }, $"{kind} {key} added to the allocation.");

        /// <summary>A demand or a source taken out of an allocation of a composite's step.</summary>
        public (Action Undo, string Note) RemoveFromStepRound(string composite, int index, string kind, string key) =>
            EditStep(composite, d =>
            {
                var output = StepSourceOf(d, key, false).Output;
                int gone = 0;
                var done = CompositeStep.ChangeRound(d.Step, index, round =>
                {
                    var those = round.Elements(kind).Where(e => (string)e.Attribute("output") == output).ToList();
                    gone = those.Count;
                    those.ForEach(e => e.Remove());
                });
                return gone == 0 && done == null ? $"The allocation reads no {kind.ToLowerInvariant()} {key}." : done;
            }, $"{kind} {key} taken out of the allocation.");

        /// <summary>An entry taken out of a composite's step (its <paramref name="index"/>-th).</summary>
        public (Action Undo, string Note) RemoveEntry(string composite, int index) =>
            EditStep(composite, d => CompositeStep.RemoveEntry(d.Step, index), $"An entry taken out of “{composite}”.");

        /// <summary>An allocation's demand or source, as the step writes it: what model output, or the host's offer.</summary>
        private string RoundSentence(MosaicCompositeDeclaration declared, System.Xml.Linq.XElement round, string kind, string key, bool previousStep)
        {
            var source = StepSourceOf(declared, key, previousStep);
            if (source.Output == null) return $"“{key}” is written by no package of the step of “{declared.Name}”: an allocation cannot rank it.";
            if (round.Elements(kind).Any(e => (string)e.Attribute("output") == source.Output)) return $"The allocation already has the {kind.ToLowerInvariant()} {source.Output}.";
            var sentence = new System.Xml.Linq.XElement(kind, new System.Xml.Linq.XAttribute("output", source.Output));
            if (previousStep && kind == "Source") sentence.Add(new System.Xml.Linq.XAttribute("yesterday", "true"));
            // demands first, then sources, as the step reads them
            var after = kind == "Demand" ? round.Elements("Demand").LastOrDefault() : round.Elements().LastOrDefault();
            if (after != null) after.AddAfterSelf(sentence);
            else round.AddFirst(sentence);
            return null;
        }

        internal void Touch()
        {
            Dirty = true;
            Recompute();
        }

        private void Recompute()
        {
            var names = _selection?.Active ?? Array.Empty<string>();

            // each component as the step sets it, as the run will: what the step leaves unsaid is a problem shown below
            var settling = new List<string>();
            var active = _selection == null
                ? _catalogue.Components.Where(m => names.Contains(m.Name)).ToList()
                : DeclaredStep.Resolve(_selection, _catalogue, settling);
            Map = ComponentMap.Of(active);
            // the kiosk of the model: each key as the component that writes it defines it, else as the registry still does
            Defined = DescribedByCode(KioskDefinitions.Of(active, _catalogue.Components), active);

            foreach (var edit in Edits)
                edit.Show(Map.Components.FirstOrDefault(m => m.Declaration.Name == edit.Declaration.Name
                                                          || m.Declaration.Units.Any(u => u.Name == edit.Declaration.Name)));

            // what the run refuses, the bench shows
            var problems = Map.Problems.ToList();
            problems.AddRange(settling);
            if (RegistryUnreadable != null) problems.Insert(0, "Registry read-only. " + RegistryUnreadable);
            // the options its packages declare, and what the .model.xml sets of them
            var declared = ModelOptions.Of(active, problems);
            foreach (var (option, value) in _selection?.Options ?? Array.Empty<KeyValuePair<string, string>>())
                if (declared.Refusal(option, value) is { } why) problems.Add(why);
            if (_selection?.WrittenInSteps == true)
                problems.Add("The .model.xml is written in steps, which no longer exist: saving it keeps only its list of components.");
            // what the registry does not have is said by the resolution, with the rest of what it refuses (settling)
            var unprovided = active.SelectMany(m => m.Called).SelectMany(m => m.Parameters).Count(p => !ParameterEdit.Provided(p, _values));

            Problem = string.Join("\n", problems);
            Summary = _selection == null
                ? ""
                : $"{Map.Components.Count} components in the project out of {Edits.Count} declared · {Map.Links.Count} links · "
                  + OrderCheck.Of(Map).Summary.Replace("Order OK", "order OK")
                  + (unprovided == 0 ? "" : $" · {unprovided} parameter(s) the project does not provide");

            RefreshKeys();

            Changed(nameof(Map));
            Changed(nameof(Problem));
            Changed(nameof(Summary));
            Changed(nameof(Dirty));
            Changed(nameof(DirtyText));
            Changed(nameof(SelectedPackageUsedBy));
        }

        /// <summary>The keys the pickers offer, kept sorted and only ever changed in place.</summary>
        private void RefreshKeys()
        {
            var wanted = KnownVariables.All.Keys
                .Concat(_catalogue.Components.SelectMany(m => m.Inputs.Select(i => i.Key).Concat(m.Outputs)))
                .Where(k => !string.IsNullOrWhiteSpace(k))
                .ToHashSet(StringComparer.Ordinal);

            for (int i = KnownKeys.Count - 1; i >= 0; i--)
                if (!wanted.Contains(KnownKeys[i])) KnownKeys.RemoveAt(i);

            var present = KnownKeys.ToHashSet(StringComparer.Ordinal);
            foreach (var key in wanted.Where(k => !present.Contains(k)).OrderBy(k => k, StringComparer.Ordinal))
            {
                int at = 0;
                while (at < KnownKeys.Count && string.CompareOrdinal(KnownKeys[at], key) < 0) at++;
                KnownKeys.Insert(at, key);
            }

            RefreshSources();
        }

        // ------------------------------------------------------------------ the modeller's library

        private readonly Dictionary<string, string> _printsAtLoad = new(StringComparer.Ordinal);

        private bool IsChanged(ComponentDeclaration component) =>
            !_printsAtLoad.TryGetValue(component.Name ?? "", out var print) || print != ComponentRegistry.Print(component);

        /// <summary>The modeller's library, where their models and components are written; null when none is set.</summary>
        public string LibraryFolder => ModelLibrary.Folder;

        /// <summary>Where a component comes from, said in the definition: the library's own, overriding the shipped one, or shipped.</summary>
        internal string OriginOf(ComponentDeclaration component) =>
            _catalogue.IsInLibrary(component)
                ? _catalogue.Shipped.ContainsKey(component.Name ?? "") ? "Your library (overrides shipped)" : "Your library"
                : "Shipped";

        /// <summary>What <see cref="OriginOf"/> means, on hover.</summary>
        internal string OriginTipOf(ComponentDeclaration component) =>
            _catalogue.IsInLibrary(component)
                ? _catalogue.Shipped.ContainsKey(component.Name ?? "") ? "In your library: it overrides the shipped component of this name." : "In your library, your own component."
                : _catalogue.ShippedReadOnly ? "Shipped with MOSAIC: a change is saved into your library."
                : "Shipped: declared by its package. “Move to my library” keeps your changes in your own library instead, where they take precedence.";

        /// <summary>
        /// What a component's package says of one of its variables — its description, with its unit —, read from its code
        /// (its CROP2ML headers); null when it says nothing.
        /// </summary>
        internal string SaidByPackage(ComponentDeclaration component, string variable)
        {
            var packageComponent = component?.PackageComponent?.Trim() ?? "";
            var name = (variable ?? "").Trim();
            int bracket = name.IndexOf('[');
            if (bracket > 0) name = name.Substring(0, bracket);
            if (packageComponent.Length == 0 || name.Length == 0 || SourceRoot == null) return null;
            if (!_keyShapes.TryGetValue(packageComponent, out var shape))
                _keyShapes[packageComponent] = shape = PackageShape.Read(SourceRoot, packageComponent, component.MethodOrDefault);
            if (shape?.Family is null or "host") return null;
            // an item of a list (cumulTT[6]) is described as its list
            static string Whole(string n) => n.IndexOf('[') is var i and > 0 ? n.Substring(0, i) : n;
            var said = shape.Inputs.Concat(shape.InitInputs).Concat(shape.Outputs).FirstOrDefault(v => Whole(v.Name) == name && v.Description.Length + v.Unit.Length > 0)
                       ?? shape.Inputs.Concat(shape.InitInputs).Concat(shape.Outputs).FirstOrDefault(v => Whole(v.Name) == name);
            if (said != null) return WithUnit(said.Description, said.Unit);
            var parameter = shape.Parameters.FirstOrDefault(p => p.Name == name);
            return parameter == null ? null : WithUnit(parameter.Description, parameter.Unit);
        }

        /// <summary>
        /// What a value given to one of a component's inputs must be, as its package declares it: “list of numbers,
        /// separated by spaces [°C d]”, “date (yyyy-mm-dd)”; null when its package does not say.
        /// </summary>
        internal string ExpectedOf(ComponentDeclaration component, string variable)
        {
            var packageComponent = component?.PackageComponent?.Trim() ?? "";
            var name = (variable ?? "").Trim();
            bool item = false;
            int bracket = name.IndexOf('[');
            if (bracket > 0) { name = name.Substring(0, bracket); item = true; }
            if (packageComponent.Length == 0 || name.Length == 0 || SourceRoot == null) return null;
            if (!_keyShapes.TryGetValue(packageComponent, out var shape))
                _keyShapes[packageComponent] = shape = PackageShape.Read(SourceRoot, packageComponent, component.MethodOrDefault);
            if (shape?.Family is null or "host" || !shape.Types.TryGetValue(name, out var type)) return null;
            var unit = shape.Inputs.Concat(shape.InitInputs).Concat(shape.Outputs)
                            .Select(v => (v.Name.IndexOf('[') is var i and > 0 ? v.Name.Substring(0, i) : v.Name) == name ? v.Unit : "").FirstOrDefault(u => !string.IsNullOrWhiteSpace(u))?.Trim() ?? "";
            var kind = KindOf(type, item);
            // a date says its form already: “Date” as its unit says nothing more
            if (unit.Equals("date", StringComparison.OrdinalIgnoreCase)) unit = "";
            return kind == null ? null : unit.Length == 0 ? kind : $"{kind} [{unit}]";
        }

        /// <summary>A C# type or a CROP2ML datatype in words; an item of a list in the words of one.</summary>
        private static string KindOf(string type, bool item)
        {
            var t = type.Replace(" ", "");
            var list = System.Text.RegularExpressions.Regex.Match(t, @"^(?:List<(\w+)>|(\w+)\[\])$");
            string one;
            if (list.Success)
            {
                one = list.Groups[1].Success ? list.Groups[1].Value : list.Groups[2].Value;
                if (!item) return OneOf(one) is { } k ? $"list of {Plural(k)}, separated by spaces" : null;
                return OneOf(one);
            }
            var crop2ml = System.Text.RegularExpressions.Regex.Match(t, @"^(\w+?)(LIST|ARRAY)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (crop2ml.Success)
                return item ? OneOf(crop2ml.Groups[1].Value) : OneOf(crop2ml.Groups[1].Value) is { } k ? $"list of {Plural(k)}, separated by spaces" : null;
            return OneOf(t);

            static string Plural(string kind) => kind switch
            {
                "date (yyyy-mm-dd)" => "dates (yyyy-mm-dd)",
                "true or false (1 or 0)" => "1 or 0",
                _ => kind + "s",
            };
            static string OneOf(string one) => one.ToLowerInvariant() switch
            {
                "double" or "float" or "decimal" => "number",
                "int" or "int32" or "long" => "whole number",
                "bool" or "boolean" => "true or false (1 or 0)",
                "datetime" or "date" => "date (yyyy-mm-dd)",
                "string" or "str" => "text",
                _ => null,
            };
        }

        /// <summary>A description and its unit, “day length [h]”; the unit alone when there is no description; null when neither.</summary>
        internal static string WithUnit(string description, string unit)
        {
            description = (description ?? "").Trim();
            unit = (unit ?? "").Trim();
            if (description.Length == 0) return unit.Length == 0 ? null : $"[{unit}]";
            return unit.Length == 0 || description.Contains($"[{unit}]") ? description : $"{description} [{unit}]";
        }

        /// <summary>A row's description, as its CROP2ML package says it (with its unit); said missing when it does not.</summary>
        internal static string DescriptionOf(ComponentEdit owner, string variable, string key)
        {
            if (string.IsNullOrEmpty(variable)) return null;
            var said = owner?.Bench.SaidByPackage(owner.Declaration, variable);
            return string.IsNullOrWhiteSpace(said) ? "No description in its package" : said;
        }

        internal bool IsInLibrary(ComponentDeclaration component) => _catalogue.IsInLibrary(component);

        internal bool Overrides(ComponentDeclaration component) => _catalogue.IsInLibrary(component) && _catalogue.Shipped.ContainsKey(component.Name ?? "");

        /// <summary>A component into the library: saved there from now on, the shipped one kept to go back to.</summary>
        public void MoveToLibrary(ComponentEdit edit)
        {
            if (edit == null) return;
            if (!_catalogue.ToLibrary(edit.Declaration))
            {
                Say("No library is set: choose one first (Library, beside Modeler mode).");
                return;
            }
            edit.OriginChanged();
            Say($"{edit.Declaration.Name} is now your library's; Save writes it into {ModelLibrary.ComponentsFileName}.");
            Touch();
        }

        /// <summary>The library's version of a component dropped: the shipped one comes back, and its definition with it.</summary>
        public void RevertToShipped(ComponentEdit edit)
        {
            if (edit == null) return;
            var shipped = _catalogue.RevertToShipped(edit.Declaration.Name);
            if (shipped == null) return;
            int at = Edits.IndexOf(edit);
            var back = new ComponentEdit(this, shipped);
            if (at >= 0) Edits[at] = back;
            SelectedEdit = back;
            Say($"{shipped.Name}: the shipped component again; Save removes it from your library.");
            Touch();
        }

        /// <summary>
        /// The model as the project now runs it, made the model <paramref name="name"/> of the library — the shipped model
        /// of that name overridden by it, or a model of its own. The project then starts from it.
        /// </summary>
        public bool SaveAsModel(string name, string version = null)
        {
            if (_selection == null) return false;
            try
            {
                var file = _selection.SaveAsModel(name, version);
                Say($"Model {ComponentSelection.NameOf(file)} written into your library: {file}");
                Dirty = true;
                Recompute();
                Changed(nameof(BaseModel));
                Changed(nameof(ComponentsLocation));
                return true;
            }
            catch (Exception e)
            {
                Say("The model could not be written: " + e.Message);
                return false;
            }
        }

        // ------------------------------------------------------------------ the kiosk of the model

        /// <summary>
        /// The keys a package with no CROP2ML package writes, defined by what its code says of them — the descriptions of
        /// its units' headers —, as soon as its component is in the model: the kiosk follows the components added, not a file.
        /// </summary>
        private IReadOnlyDictionary<string, KeyDefinition> DescribedByCode(IReadOnlyDictionary<string, KeyDefinition> defined, IEnumerable<ComponentDeclaration> active)
        {
            var found = new Dictionary<string, KeyDefinition>(defined, StringComparer.Ordinal);
            foreach (var unit in active.SelectMany(m => m.Called))
            {
                var packageComponent = unit.PackageComponent?.Trim() ?? "";
                if (packageComponent.Length == 0 || PackageUnits.Of(packageComponent).Units.Count > 0) continue;
                if (!_keyShapes.TryGetValue(packageComponent, out var shape))
                    _keyShapes[packageComponent] = shape = SourceRoot == null ? null : PackageShape.Read(SourceRoot, packageComponent, unit.MethodOrDefault);
                if (shape?.Family is null or "host") continue;
                foreach (var key in unit.Outputs.Where(k => !string.IsNullOrWhiteSpace(k)))
                {
                    // what someone already says of it stays: only a key nobody describes is described from the code
                    if (found.TryGetValue(key, out var had) && (had.Definer == KeyDefiner.PackageComponent || !string.IsNullOrWhiteSpace(had.Description))) continue;
                    var name = unit.OutputVariables.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : key;
                    var said = shape.Outputs.FirstOrDefault(o => o.Name == name);
                    found[key] = new KeyDefinition(key, said?.Unit ?? "",
                        string.IsNullOrWhiteSpace(said?.Description) ? $"{name}, written by {unit.Name} (its package describes it nowhere)" : said.Description,
                        KeyDefiner.PackageComponent, packageComponent);
                }
            }
            return found;
        }

        /// <summary>The keys of the model, each as its definer says it (<see cref="KioskDefinitions"/>); the last project's.</summary>
        internal static IReadOnlyDictionary<string, KeyDefinition> Defined { get; private set; } =
            new Dictionary<string, KeyDefinition>(StringComparer.Ordinal);

        /// <summary>A key's description: the writing component's, else the registry's; null when nobody says it.</summary>
        internal static string Describe(string key) =>
            key != null && Defined.TryGetValue(key, out var d) && d.Definer != KeyDefiner.None ? d.Description : KnownVariables.Describe(key);

        /// <summary>A key's unit: the writing component's, else the registry's; empty when none.</summary>
        internal static string UnitOf(string key) =>
            key != null && Defined.TryGetValue(key, out var d) && d.Definer != KeyDefiner.None ? d.Unit : KnownVariables.UnitOf(key);

        // ------------------------------------------------------------------ links, component to component

        private readonly Dictionary<string, string> _keyOfSource = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _sourceOfKey = new(StringComparer.Ordinal);

        /// <summary>
        /// Where an input can come from, said as a person reads it: “Crop.lue › lue” — a component and its output (the
        /// package's variable) —, or “Simulation › …” for what the host sets. Picking one links the input; the kiosk key
        /// behind it is the writer's, and stays out of sight. The components of the day first, then the others of the registry.
        /// </summary>
        public ObservableCollection<string> Sources { get; } = new();

        /// <summary>The source of a key, as <see cref="Sources"/> says it; the key itself when nothing writes it.</summary>
        internal string SourceOf(string key) =>
            string.IsNullOrEmpty(key) ? "" : _sourceOfKey.TryGetValue(key, out var source) ? source : key;

        /// <summary>The key a source names; a text that is no source is taken as a key, as it is.</summary>
        internal string KeyOfSource(string source)
        {
            source = (source ?? "").Trim();
            return _keyOfSource.TryGetValue(source, out var key) ? key : source;
        }

        /// <summary>A source offered for one input: the recommended first, then the model's, then the rest.</summary>
        public sealed record SourceChoice(string Label, string Note, bool Recommended);

        private HashSet<string> _stepSources = new(StringComparer.Ordinal);

        /// <summary>
        /// The sources offered for an input: those of the model whose variable is named like it, best first; the model's
        /// other sources; then those of components the model does not run.
        /// </summary>
        internal IReadOnlyList<SourceChoice> ChoicesFor(string variable, string component)
        {
            var own = (component ?? "") + " › ";
            var step = Sources.Where(_stepSources.Contains).ToList();
            var recommended = step.Where(l => !l.StartsWith(own, StringComparison.Ordinal))
                .Select(l => (Label: l, Score: Likeness(variable, l.Substring(l.LastIndexOf(" › ", StringComparison.Ordinal) + 3))))
                .Where(x => x.Score > 0).OrderByDescending(x => x.Score).ThenBy(x => x.Label, StringComparer.OrdinalIgnoreCase)
                .Take(8).Select(x => x.Label).ToList();
            var shown = new HashSet<string>(recommended, StringComparer.Ordinal);
            return recommended.Select(l => new SourceChoice(l, "recommended", true))
                .Concat(step.Where(l => !shown.Contains(l)).Select(l => new SourceChoice(l, "", false)))
                .Concat(Sources.Where(l => !_stepSources.Contains(l)).Select(l => new SourceChoice(l, "not in the model", false)))
                .ToList();
        }

        /// <summary>How alike two variable names are: the same, one inside the other, or words in common; 0 when not.</summary>
        private static int Likeness(string a, string b)
        {
            static string Flat(string s) => new string((s ?? "").Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
            static HashSet<string> Words(string s) => System.Text.RegularExpressions.Regex
                .Split(System.Text.RegularExpressions.Regex.Replace(s ?? "", "([a-z0-9])([A-Z])", "$1 $2"), @"[^A-Za-z0-9]+")
                .Select(w => w.ToLowerInvariant()).Where(w => w.Length >= 3).ToHashSet(StringComparer.Ordinal);
            var (fa, fb) = (Flat(a), Flat(b));
            if (fa.Length == 0 || fb.Length == 0) return 0;
            if (fa == fb) return 100;
            if (fa.Length >= 4 && fb.Length >= 4 && (fa.Contains(fb) || fb.Contains(fa))) return 50;
            return 10 * Words(a).Intersect(Words(b)).Count();
        }

        private void RefreshSources()
        {
            _keyOfSource.Clear();
            _sourceOfKey.Clear();
            var inStep = Map?.Components.SelectMany(m => m.Declaration.Called.Select(d => d.Name).Append(m.Name)).ToHashSet(StringComparer.Ordinal)
                        ?? new HashSet<string>(StringComparer.Ordinal);
            var labels = new List<(string Label, bool Step)>();
            foreach (var component in _catalogue.Components.OrderBy(m => inStep.Contains(m.Name) ? 0 : 1))
                foreach (var key in component.Outputs)
                {
                    var label = $"{component.Name} › {(component.OutputVariables.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : key)}";
                    if (!_keyOfSource.TryAdd(label, key)) continue;
                    labels.Add((label, inStep.Contains(component.Name)));
                    // the writer of the step names the key, before one off the step
                    if (!_sourceOfKey.ContainsKey(key) || inStep.Contains(component.Name) && !inStep.Contains(_sourceOfKey[key].Split(" › ")[0]))
                        _sourceOfKey[key] = label;
                }
            foreach (var key in (Map?.Links.Where(l => l.Kind == LinkKind.Simulation).Select(l => l.Key) ?? Enumerable.Empty<string>())
                     .Distinct().OrderBy(k => k, StringComparer.Ordinal))
            {
                var label = $"Simulation › {key}";
                if (_sourceOfKey.ContainsKey(key) || !_keyOfSource.TryAdd(label, key)) continue;
                _sourceOfKey[key] = label;
                labels.Add((label, true));
            }

            _stepSources = labels.Where(l => l.Step).Select(l => l.Label).ToHashSet(StringComparer.Ordinal);
            var wanted = labels.OrderBy(l => l.Step ? 0 : 1).ThenBy(l => l.Label, StringComparer.OrdinalIgnoreCase).Select(l => l.Label).ToList();
            if (wanted.SequenceEqual(Sources)) return;
            // changed in place: a picker whose list is replaced loses the text being typed into it
            for (int i = Sources.Count - 1; i >= 0; i--)
                if (!_keyOfSource.ContainsKey(Sources[i])) Sources.RemoveAt(i);
            for (int i = 0; i < wanted.Count; i++)
            {
                int at = Sources.IndexOf(wanted[i]);
                if (at == i) continue;
                if (at >= 0) Sources.Move(at, i);
                else Sources.Insert(i, wanted[i]);
            }
            foreach (var edit in Edits) edit.SourcesChanged();
        }

        /// <summary>
        /// The repository's Code folder: the registry's source file is under it, so that what the
        /// screen writes is what the repository keeps, and so are the packages' sources. Null when
        /// no source tree is above the executable.
        /// </summary>
        private static readonly Lazy<string> SourceRootOnce = new(LocateSourceRoot);

        /// <summary>
        /// The folder of the shipped models, species and calendars MOSAIC works on: the sources' when it runs beside them, else
        /// the one beside the executable.
        /// </summary>
        private static string ShippedFolderOf(string sourceRoot) =>
            sourceRoot == null ? Path.Combine(AppContext.BaseDirectory, DeclaredStep.ModelsFolderName) : DeclaredStep.ModelsFolderOf(sourceRoot);

        /// <summary>The species MOSAIC reads: those the project's model grows; the registry's alone without one.</summary>
        public static SpeciesRegistry Species => SpeciesRegistry.Model;

        private static string LocateSourceRoot()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                var code = Path.Combine(dir.FullName, "Code");
                if (File.Exists(Path.Combine(code, "mosaic-platform", "Mosaic.Platform.csproj"))) return code;
            }

            return null;
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void Changed(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        private void ChangedAll()
        {
            foreach (var name in new[]
                     {
                         nameof(ProjectPath), nameof(Map), nameof(SelectedEdit), nameof(Summary),
                         nameof(Problem), nameof(Status), nameof(Dirty), nameof(DirtyText),
                         nameof(SelectedPackageUsedBy), nameof(ReferenceChoices),
                     })
                Changed(name);
        }
    }

    /// <summary>
    /// One component of the registry, as the first screen edits it. Every setter writes through to the
    /// declaration and recomputes the step.
    /// </summary>
    public sealed class ComponentEdit : INotifyPropertyChanged
    {
        private readonly ComponentBench _bench;
        private bool _filling;

        internal ComponentEdit(ComponentBench bench, ComponentDeclaration declaration)
        {
            _bench = bench;
            Declaration = declaration;

            // when it runs is its window, not its inputs: the conditions the window says are not rows
            var window = StageWindow.Of(declaration.Inputs.Where(i => i.Condition).ToList());
            _windowFrom = window?.From ?? "";
            _windowUntil = window?.Until ?? "";
            foreach (var input in declaration.Inputs.Where(i => window == null || !i.Condition))
                Inputs.Add(new InputEdit(input) { Owner = this });
            foreach (var output in declaration.Outputs)
                Outputs.Add(new OutputEdit(output, declaration.OutputVariables.TryGetValue(output, out var variable) ? variable : "") { Owner = this });
            foreach (var parameter in declaration.Parameters)
                Parameters.Add(new ParameterEdit(parameter) { Owner = this });

            Inputs.CollectionChanged += (_, e) => { Adopt(e); InputsChanged(); };
            Outputs.CollectionChanged += (_, e) => { Adopt(e); OutputsChanged(); };
            Parameters.CollectionChanged += (_, e) => { Adopt(e); ParametersChanged(); };
        }

        public ComponentDeclaration Declaration { get; }

        private string _windowFrom, _windowUntil;

        /// <summary>
        /// The stage its window starts at — <c>sowing</c>: the crop in the ground —, blank when it runs every step of the
        /// simulation (the weather, the soil). Said in the stage calendar's words, not as conditions on its inputs.
        /// </summary>
        public string WindowFrom
        {
            get => _windowFrom;
            set
            {
                value = (value ?? "").Trim();
                if (value == _windowFrom) return;
                _windowFrom = value;
                if (value.Length == 0) _windowUntil = "";
                Changed(nameof(WindowFrom));
                Changed(nameof(WindowUntil));
                Changed(nameof(HasWindow));
                Rows();
            }
        }

        /// <summary>The stage its window ends at (that step excluded), blank to the end of the crop.</summary>
        public string WindowUntil
        {
            get => _windowUntil;
            set
            {
                value = (value ?? "").Trim();
                if (value == _windowUntil) return;
                _windowUntil = value;
                Changed(nameof(WindowUntil));
                Rows();
            }
        }

        public bool HasWindow => _windowFrom.Length > 0;

        /// <summary>What a window can start at: blank (every step), then the calendar's stages.</summary>
        public IReadOnlyList<string> WindowStarts => new[] { "" }.Concat(_bench.Stages).ToList();

        /// <summary>What a window can end at: blank (to the end of the crop), then the stages after sowing.</summary>
        public IReadOnlyList<string> WindowEnds => new[] { "" }.Concat(_bench.Stages.Where(s => s != StageWindow.Sowing)).ToList();

        /// <summary>The unit of the package it calls (its class), rather than the package's composite: blank for the composite.</summary>
        public string Unit
        {
            get => Declaration.Unit ?? "";
            set
            {
                var unit = (value ?? "").Trim();
                if (unit == (Declaration.Unit ?? "")) return;
                Declaration.Unit = unit.Length == 0 ? null : unit;
                Changed(nameof(Unit));
                _bench.Touch();
            }
        }

        public ObservableCollection<InputEdit> Inputs { get; } = new();
        public ObservableCollection<OutputEdit> Outputs { get; } = new();
        public ObservableCollection<ParameterEdit> Parameters { get; } = new();

        public bool HasContent => Inputs.Count + Outputs.Count + Parameters.Count > 0;

        /// <summary>
        /// What a package's source declares, in one go and one recomputation.
        /// <paramref name="replaceAll"/> false keeps each list the component already has and the method
        /// it already names.
        /// </summary>
        internal void Fill(
            string method, IReadOnlyList<ComponentInput> inputs, IReadOnlyList<(string Key, string Var)> outputs,
            IReadOnlyList<ComponentParameter> parameters, bool replaceAll, IReadOnlyList<ComponentCarry> carries = null)
        {
            _filling = true;
            try
            {
                if (replaceAll || Declaration.MethodOrDefault == ComponentDeclaration.DefaultMethod)
                    Declaration.Method = method;

                if (replaceAll || Inputs.Count == 0)
                {
                    Inputs.Clear();
                    foreach (var input in inputs)
                        Inputs.Add(new InputEdit(input) { Owner = this });
                }

                if (replaceAll || Outputs.Count == 0)
                {
                    Outputs.Clear();
                    foreach (var output in outputs) Outputs.Add(new OutputEdit(output.Key, output.Var) { Owner = this });
                }

                if (replaceAll || Parameters.Count == 0)
                {
                    Parameters.Clear();
                    foreach (var parameter in parameters) Parameters.Add(new ParameterEdit(parameter) { Owner = this });
                }

                if (carries != null && (replaceAll || Declaration.Carries.Count == 0))
                    Declaration.Carries = carries.ToList();
            }
            finally
            {
                _filling = false;
            }

            Changed(nameof(Method));
            Changed(nameof(Carried)); Changed(nameof(ShowsCarried)); Changed(nameof(CarriedNames));
            Write();
            _bench.Touch();
        }

        public string Name
        {
            get => Declaration.Name;
            set
            {
                var name = (value ?? "").Trim();
                if (name == Declaration.Name) return;
                // a component is found by its name, in the registry and in every selection: never empty, never twice
                if (name.Length == 0 || _bench.Edits.Any(e => e != this && e.Name == name))
                {
                    _bench.Say(name.Length == 0 ? "A component needs a name." : $"The component “{name}” already exists: name refused.");
                    Changed(nameof(Name));
                    return;
                }
                var old = Declaration.Name;
                Declaration.Name = name;
                Changed(nameof(Name));
                _bench.Renamed(old, name);
            }
        }

        /// <summary>
        /// Its own states carried each morning (<c>&lt;carry var/&gt;</c>), space-separated: this step's value becomes the previous step's
        /// (<c>X_t1</c>) before the call. A name ending in ! gets its own copy (a list the package changes in place).
        /// </summary>
        /// <summary>Whether its package is a CROP2ML package: it says itself what it carries, its inputs and outputs.</summary>
        public bool IsPackage => PackageUnits.Of(Declaration.PackageComponent ?? "").Units.Count > 0;

        public bool CarriesByHand => !IsPackage;

        /// <summary>Its own states kept from the previous step, said only when there are some (a package says them itself).</summary>
        public bool ShowsCarried => CarriesByHand && Declaration.Carries.Count > 0;

        /// <summary>Its own states, one tag each.</summary>
        public IReadOnlyList<string> CarriedNames => Declaration.Carries.Select(c => c.Var).ToList();

        public string Carried
        {
            get => string.Join(" ", Declaration.Carries.Select(c => c.Copy ? c.Var + "!" : c.Var));
            set
            {
                var carries = (value ?? "").Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(v => v.EndsWith("!", StringComparison.Ordinal) ? new ComponentCarry(v.TrimEnd('!'), true) : new ComponentCarry(v))
                    .GroupBy(c => c.Var, StringComparer.Ordinal).Select(g => g.First()).ToList();
                if (carries.SequenceEqual(Declaration.Carries)) return;
                Declaration.Carries = carries;
                Changed(nameof(Carried)); Changed(nameof(ShowsCarried)); Changed(nameof(CarriedNames));
                _bench.Touch();
            }
        }

        public string PackageComponent
        {
            get => Declaration.PackageComponent;
            set
            {
                var packageComponent = (value ?? "").Trim();
                if (packageComponent == Declaration.PackageComponent) return;
                Declaration.PackageComponent = packageComponent;
                Changed(nameof(PackageComponent));
                Changed(nameof(IsPackage));
                Changed(nameof(CarriesByHand));
                Changed(nameof(ShowsCarried));
                _bench.PackageChanged(this);
                _bench.Touch();
            }
        }

        /// <summary>Blank goes back to <see cref="ComponentDeclaration.DefaultMethod"/>.</summary>
        /// <summary>The time steps a component can declare, as the definition offers them.</summary>
        public static IReadOnlyList<string> Steps { get; } = new[] { DailyStep, HourStep };

        private const string DailyStep = "Daily", HourStep = "Hourly";

        /// <summary>Its time step: daily, the clock's, or hourly — hour by hour inside the day.</summary>
        public string Step
        {
            get => Declaration.ByTheHour ? HourStep : DailyStep;
            set
            {
                var step = value == HourStep ? ComponentDeclaration.Hour : null;
                if (step == Declaration.Step) return;
                Declaration.Step = step;
                Changed(nameof(Step));
                _bench.Touch();
            }
        }

        public string Method
        {
            get => Declaration.MethodOrDefault;
            set
            {
                Declaration.Method = string.IsNullOrWhiteSpace(value)
                    ? ComponentDeclaration.DefaultMethod
                    : value.Trim();
                Changed(nameof(Method));
                _bench.Touch();
            }
        }

        /// <summary>The category of its package, in the registry of the packages: changed here, it is the package's that changes.</summary>
        public string Category
        {
            get => Declaration.Category;
            set
            {
                if ((value ?? "").Trim() == (Declaration.Category ?? "")) return;
                _bench.AssignCategory(Name, value);
                Changed(nameof(Category));
            }
        }

        /// <summary>Ticked in the list: one variant of a process at a time — ticking it puts out the components writing its keys.</summary>
        public bool IsActive
        {
            get => _bench.IsActive(this);
            set => _bench.Choose(this, value);
        }

        // what the derived step says about it
        public string Line { get; private set; } = "";
        public string Place { get; private set; } = "";
        public string Conditions { get; private set; } = "";
        public string Problems { get; private set; } = "";

        internal void Show(Component component)
        {
            Line = component == null
                ? "outside the project"
                : (component.Declaration.IsComposite ? $"in “{component.Name}” · " : "")
                  + $"#{component.Index + 1} · {Inputs.Count} inputs · {Outputs.Count} outputs";
            Place = component == null
                ? "The project does not run it: it has no place in the step."
                : $"Component #{component.Index + 1} of the step"
                  + (component.InCycle ? " — caught in a loop" : "");
            Conditions = StageWindow.TextOf(Declaration);
            Problems = component == null ? "" : string.Join("\n", component.Problems);

            var defaulted = component?.Declaration.Called.Where(d => d.Name == Declaration.Name)
                                 .SelectMany(d => d.Inputs.Where(i => i.Defaulted)).ToList() ?? new List<ComponentInput>();
            foreach (var row in Inputs)
                row.Show(component?.Inputs.FirstOrDefault(l => l.Key == row.Key && l.PreviousStep == row.PreviousStep),
                         defaulted.FirstOrDefault(i => i.HeldFrom == row.Key));
            // the rounds of its composite's arbitrator, as its package's step ranks them: where each output is drawn on or asked
            var rounds = component?.Declaration.Units.FirstOrDefault(u => u.IsArbitrator)?.Rounds ?? new List<ArbitrationRound>();
            foreach (var row in Outputs)
                row.Show(component?.Outputs.FirstOrDefault(o => o.Key == row.Key), rounds);
            foreach (var row in Parameters)
                row.Show(_bench.Values);

            Changed(nameof(Line));
            Changed(nameof(Place));
            Changed(nameof(Conditions));
            Changed(nameof(Problems));
        }

        internal void Notify() => Changed(nameof(IsActive));

        /// <summary>Where it comes from: the modeller's library — overriding a shipped component or its own —, or shipped.</summary>
        public string Origin => _bench.OriginOf(Declaration);
        public string OriginTip => _bench.OriginTipOf(Declaration);

        /// <summary>Shipped, with a library to take it: “Move to my library” offered.</summary>
        public bool CanMoveToLibrary => !_bench.IsInLibrary(Declaration) && _bench.LibraryFolder != null;

        /// <summary>Overriding a shipped component: “Revert to shipped” offered.</summary>
        public bool CanRevertToShipped => _bench.Overrides(Declaration);

        internal void OriginChanged()
        {
            Changed(nameof(Origin));
            Changed(nameof(OriginTip));
            Changed(nameof(CanMoveToLibrary));
            Changed(nameof(CanRevertToShipped));
        }

        internal void CategoryRenamed() => Changed(nameof(Category));

        internal ComponentBench Bench => _bench;

        /// <summary>The names of the sources changed: each input says its source again.</summary>
        internal void SourcesChanged()
        {
            foreach (var input in Inputs) input.SourceChanged();
        }

        internal void InputsChanged() => Rows();
        internal void OutputsChanged() => Rows();
        internal void ParametersChanged() => Rows();

        private void Rows()
        {
            if (_filling) return;
            Write();
            _bench.Touch();
        }

        /// <summary>
        /// The three lists, written back into the declaration with their branchement; blank rows are
        /// left out. A row without a key is kept as a constant (a variable and a value), or as a variable the step sets
        /// (day="true": its value is the .model.xml's) — dropping that one made every step that sets it refused.
        /// </summary>
        private void Write()
        {
            Declaration.Inputs = StageWindow.Conditions(_windowFrom, _windowUntil).Concat(Inputs
                .Select(r => r.ToInput()))
                .Where(i => !string.IsNullOrWhiteSpace(i.Key)
                            || ((i.IsConstant || i.ByStep) && !string.IsNullOrWhiteSpace(i.Var)))
                .ToList();
            Declaration.Outputs = Outputs
                .Where(r => !string.IsNullOrWhiteSpace(r.Key))
                .Select(r => r.Key)
                .ToList();
            Declaration.OutputVariables = Outputs
                .Where(r => !string.IsNullOrWhiteSpace(r.Key) && !string.IsNullOrWhiteSpace(r.Var))
                .GroupBy(r => r.Key, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First().Var, StringComparer.Ordinal);
            Declaration.Parameters = Parameters
                .Where(r => !string.IsNullOrWhiteSpace(r.Name))
                .Select(r => r.ToParameter())
                .ToList();
        }

        /// <summary>A row the grid created itself has no owner until it lands in the collection.</summary>
        private void Adopt(NotifyCollectionChangedEventArgs e)
        {
            foreach (var item in e.NewItems ?? Array.Empty<object>())
            {
                if (item is InputEdit input) input.Owner = this;
                if (item is OutputEdit output) output.Owner = this;
                if (item is ParameterEdit parameter) parameter.Owner = this;
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void Changed(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>One input row. The parameterless constructor is the grid's, for a row typed in.</summary>
    public sealed class InputEdit : INotifyPropertyChanged
    {
        private string _key = "";
        private bool _previousStep;
        private bool _condition;
        private string _until = "";
        private string _var = "";
        private string _value = "";
        private LinkTransform _transform;
        private bool _init;
        private string _project;
        private bool _byStep;
        private string _when;
        private string _default = "";
        private ComponentLink _link;

        public InputEdit() { }

        internal InputEdit(ComponentInput input)
        {
            _key = input.Key ?? "";
            _previousStep = input.PreviousStep;
            _condition = input.Condition;
            _until = input.Until ?? "";
            _var = input.Var ?? "";
            _value = input.Value ?? "";
            _transform = input.Transform;
            _init = input.Init;
            _project = input.Project;
            _byStep = input.ByStep;
            _when = input.When;
            _default = input.Default ?? "";
        }

        internal ComponentInput ToInput() => new(
            _key, _previousStep, _condition,
            string.IsNullOrWhiteSpace(_var) ? null : _var,
            string.IsNullOrWhiteSpace(_value) ? null : _value,
            _transform == null || _transform.IsNone ? null : _transform,
            _init, _project, _byStep,
            string.IsNullOrWhiteSpace(_until) ? null : _until.Trim(),
            string.IsNullOrWhiteSpace(_when) ? null : _when.Trim(),
            Default: string.IsNullOrWhiteSpace(_default) ? null : _default.Trim());

        /// <summary>What the input takes when no component of the step writes its key: the package's default. Blank: none, refused.</summary>
        public string Default
        {
            get => _default;
            set
            {
                var text = (value ?? "").Trim();
                if (text == _default) return;
                _default = text;
                Changed(nameof(Default));
                Owner?.InputsChanged();
            }
        }

        /// <summary>
        /// What the link arriving here does to the value — not a column of the grid: it is the link's,
        /// edited on the link, in the order's graph. The Lien column says it.
        /// </summary>
        internal LinkTransform Transform
        {
            get => _transform;
            set
            {
                var transform = value == null || value.IsNone ? null : value;
                if (Equals(transform, _transform)) return;
                _transform = transform;
                ShowKind();
                Owner?.InputsChanged();
            }
        }

        /// <summary>The variable of the package this input feeds: the branchement.</summary>
        public string Var
        {
            get => _var;
            set
            {
                var variable = (value ?? "").Trim();
                if (variable == _var) return;
                _var = variable;
                Changed(nameof(Var));
                _description = null; _expected = null;
                Changed(nameof(Description)); Changed(nameof(Expected)); Changed(nameof(ValueHint));
                Owner?.InputsChanged();
            }
        }

        /// <summary>A constant given to the package instead of a kiosk value, when there is no key.</summary>
        public string Value
        {
            get => _value;
            set
            {
                var constant = (value ?? "").Trim();
                if (constant == _value) return;
                _value = constant;
                Changed(nameof(Value));
                Changed(nameof(ValueHint));
                // a value given takes the place of a source: the engine reads it only when no key is linked
                if (constant.Length > 0 && !string.IsNullOrEmpty(_key))
                {
                    Key = "";
                    return;
                }
                Owner?.InputsChanged();
            }
        }

        internal ComponentEdit Owner { get; set; }

        public string Key
        {
            get => _key;
            set
            {
                var key = (value ?? "").Trim();
                if (key == _key) return;
                _key = key;
                Changed(nameof(Key));
                Changed(nameof(ValueHint));
                Changed(nameof(Source));
                Changed(nameof(IsStage));
                Changed(nameof(FromText));
                Changed(nameof(KeyTip));
                Owner?.InputsChanged();
            }
        }

        /// <summary>
        /// Where it comes from: the component and its output (“Crop.lue › lue”), or the simulation — what a person picks;
        /// the kiosk key follows. A text that names no source is taken as a key.
        /// </summary>
        /// <summary>The sources its picker offers, the recommended first.</summary>
        public IReadOnlyList<ComponentBench.SourceChoice> Choices =>
            Owner?.Bench.ChoicesFor(_var, Owner.Name) ?? (IReadOnlyList<ComponentBench.SourceChoice>)Array.Empty<ComponentBench.SourceChoice>();

        public string Source
        {
            get => Owner?.Bench.SourceOf(_key) ?? _key;
            set => Key = Owner?.Bench.KeyOfSource(value) ?? value;
        }

        internal void SourceChanged()
        {
            Changed(nameof(Source));
            Changed(nameof(FromText));
        }

        /// <summary>
        /// What the From column shows: the source, or for a stage read as a window (until), the window — “from emergence
        /// to end of grain filling”.
        /// </summary>
        public string FromText =>
            IsStage && _until.Length > 0 && StageWindow.StageOf(_until) is { } end
                ? StageWindow.Text((StageWindow.StageOf(_key), end)) : Source;

        /// <summary>The kiosk key behind the source: never typed, said on hover.</summary>
        public string KeyTip => _key.Length == 0 ? null : "Kiosk key: " + _key + (_until.Length > 0 ? "  until " + _until : "");

        /// <summary>A stage's flag: the input can be read as a window, true from that stage until another.</summary>
        public bool IsStage => StageWindow.StageOf(_key) != null;

        /// <summary>The stage that closes the window, by its name; blank: the flag as it is.</summary>
        public string UntilStage
        {
            get => StageWindow.StageOf(_until) ?? "";
            set => Until = string.IsNullOrWhiteSpace(value) ? "" : StageWindow.KeyOf(value);
        }

        public IReadOnlyList<string> UntilChoices => Owner?.WindowEnds ?? new List<string> { "" };

        /// <summary>Read once, for the package's own Init, before its first step: not read on the days after.</summary>
        public bool Init
        {
            get => _init;
            set
            {
                if (value == _init) return;
                _init = value;
                Changed(nameof(Init));
                Owner?.InputsChanged();
            }
        }

        /// <summary>Another key, as it stands or at the previous step: one change, the step recomputed once.</summary>
        internal void Rewire(string key, bool previousStep)
        {
            if (key == _key && previousStep == _previousStep) return;
            _key = key;
            _previousStep = previousStep;
            foreach (var p in new[] { nameof(Key), nameof(PreviousStep), nameof(Source), nameof(IsStage), nameof(FromText), nameof(KeyTip) }) Changed(p);
            Owner?.InputsChanged();
        }

        public bool PreviousStep
        {
            get => _previousStep;
            set
            {
                if (value == _previousStep) return;
                _previousStep = value;
                Changed(nameof(PreviousStep));
                Owner?.InputsChanged();
            }
        }

        /// <summary>The component does not run on a step this input is false.</summary>
        public bool Condition
        {
            get => _condition;
            set
            {
                if (value == _condition) return;
                _condition = value;
                Changed(nameof(Condition));
                Owner?.InputsChanged();
            }
        }

        /// <summary>The window's end: the key that, once true, closes what this input opens (APSIM's End).</summary>
        public string Until
        {
            get => _until;
            set
            {
                value ??= "";
                if (value == _until) return;
                _until = value;
                Changed(nameof(Until));
                Changed(nameof(UntilStage));
                Changed(nameof(FromText));
                Changed(nameof(KeyTip));
                Owner?.InputsChanged();
            }
        }

        public string Kind { get; private set; } = "";
        public string From { get; private set; } = "";

        private string _description;
        /// <summary>Read when the row is shown: its CROP2ML package's description, never the kiosk's.</summary>
        public string Description => _description ??= ComponentBench.DescriptionOf(Owner, _var, _key);

        private string _expected;
        /// <summary>What a value given to it must be, as its package declares it: “list of numbers, separated by spaces”.</summary>
        public string Expected => _expected ??= Owner?.Bench.ExpectedOf(Owner.Declaration, _var) ?? "";

        /// <summary>What the Value cell says when empty: what it would take, when no source is linked.</summary>
        public string ValueHint => string.IsNullOrEmpty(_value)
                                   && (string.IsNullOrEmpty(_key) || (_link == null || _link.From.Count == 0) && Source == _key) ? Expected : "";

        internal void Show(ComponentLink link, ComponentInput defaulted = null)
        {
            _link = link;
            ShowKind();
            From = defaulted != null ? $"no source: default {defaulted.Value}"
                 : link == null || link.From.Count == 0 ? "—" : string.Join(", ", link.From.Select(m => m.Name));
            _description = null;
            _expected = null;

            Changed(nameof(From));
            Changed(nameof(Description));
            Changed(nameof(Expected));
            Changed(nameof(ValueHint));
        }

        /// <summary>The kind of link, and what it does to the value when it does something.</summary>
        private void ShowKind()
        {
            var kind = _link == null ? "" : LinkLabels.Of(_link.Kind);
            var transform = _transform == null || _transform.IsNone ? "" : _transform.Describe();
            Kind = kind.Length == 0 ? transform : transform.Length == 0 ? kind : kind + " · " + transform;
            Changed(nameof(Kind));
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void Changed(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>One output row. The parameterless constructor is the grid's, for a row typed in.</summary>
    /// <summary>A category, with its line from the top — down to a component of the crop its packages implement, when it says one.</summary>
    public sealed record CategoryPlace(string Name, string Path, string Implements = "");

    public sealed class OutputEdit : INotifyPropertyChanged
    {
        private string _key = "";
        private string _var = "";

        public OutputEdit() { }

        internal OutputEdit(string key, string variable)
        {
            _key = key;
            _var = variable ?? "";
        }

        /// <summary>The variable of the package this output publishes: the branchement.</summary>
        public string Var
        {
            get => _var;
            set
            {
                var variable = (value ?? "").Trim();
                if (variable == _var) return;
                _var = variable;
                Changed(nameof(Var));
                // a new output needs no key typed: the component's own, after its name — the kiosk stays out of sight
                if (_key.Length == 0 && variable.Length > 0 && Owner != null)
                {
                    var owner = System.Text.RegularExpressions.Regex.Replace(KioskKeys.Snake(Owner.Name), "[^a-z0-9]+", "_").Trim('_');
                    _key = $"{owner}.{KioskKeys.Snake(variable)}";
                    Changed(nameof(Key)); Changed(nameof(KeyTip));
                }
                _description = null;
                Changed(nameof(Description)); Changed(nameof(VarTip));
                Owner?.OutputsChanged();
            }
        }

        internal ComponentEdit Owner { get; set; }

        public string Key
        {
            get => _key;
            set
            {
                var key = (value ?? "").Trim();
                if (key == _key) return;
                _key = key;
                Changed(nameof(Key)); Changed(nameof(KeyTip)); Changed(nameof(VarTip));
                Owner?.OutputsChanged();
            }
        }

        /// <summary>The kiosk key it writes, made from the component and the variable: never typed, said on hover.</summary>
        public string KeyTip => _key.Length == 0 ? null : "Kiosk key: " + _key;

        /// <summary>On hover of its name: its package's description, then the kiosk key it writes.</summary>
        public string VarTip => string.Join("\n", new[] { Description, KeyTip }.Where(s => !string.IsNullOrEmpty(s)));

        public string ReadBy { get; private set; } = "";

        private string _description;
        /// <summary>Read when the row is shown: its CROP2ML package's description, never the kiosk's.</summary>
        public string Description => _description ??= ComponentBench.DescriptionOf(Owner, _var, _key);

        /// <summary>The arbitrator's rounds that rank it — as a demand or a source —, in their order; "" when none does.</summary>
        public string ArbitratedIn { get; private set; } = "";

        internal void Show(ComponentOutput output, IReadOnlyList<ArbitrationRound> rounds = null)
        {
            ArbitratedIn = string.Join(", ", (rounds ?? Array.Empty<ArbitrationRound>())
                .Where(r => r.Demands.Contains(_key) || r.Sources.Contains(_key))
                .Select(r => r.Demands.Contains(_key) ? r.Name + " (demand)" : r.Name));
            Changed(nameof(ArbitratedIn));
            ReadBy = output == null ? ""
                   : output.ReadBy.Count == 0 ? "no component"
                   : string.Join(", ", output.ReadBy.Select(m => m.Name));
            if (output != null && output.AlsoWrittenBy.Count > 0)
                ReadBy += "   (also written by " + string.Join(", ", output.AlsoWrittenBy.Select(m => m.Name)) + ")";
            // the arbitration it takes part in, when one does: said with its readers, no column of its own
            if (ArbitratedIn.Length > 0) ReadBy += (ReadBy.Length > 0 ? " · " : "") + "arbitrated in " + ArbitratedIn;
            _description = null;

            Changed(nameof(ReadBy));
            Changed(nameof(Description));
            Changed(nameof(VarTip));
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void Changed(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>
    /// One parameter row: the package's parameter, where its value comes from, and whether the open
    /// project provides it. The parameterless constructor is the grid's, for a row typed in.
    /// </summary>
    public sealed class ParameterEdit : INotifyPropertyChanged
    {
        public static readonly IReadOnlyList<string> Sources = new[] { "file", "project", "constant" };

        private string _name = "";
        private string _source = Sources[0];
        private string _reference = "";
        private string _factor = "";
        private string _offset = "";
        private int? _item;
        // not edited here, but part of the link: lost on save before (16 Oct. 2026)
        private string _field;
        private double? _divisor;
        private bool _optional;
        private bool _byStep;

        public ParameterEdit() { }

        internal ParameterEdit(ComponentParameter parameter)
        {
            _name = parameter.Name;
            _source = Sources[(int)parameter.Source];
            _reference = parameter.Reference ?? "";
            _factor = LinkTransform.Text(parameter.Link.Factor);
            _offset = LinkTransform.Text(parameter.Link.Offset);
            _item = parameter.Link.Item;
            _field = parameter.Link.Field;
            _divisor = parameter.Link.Divisor;
            _optional = parameter.Optional;
            _byStep = parameter.ByStep;
        }

        /// <summary>
        /// The conversion the source's link applies — factor × value + offset, the file's degrees into
        /// the package's radians. A parameter is not drawn on the graph: its source is its link, and
        /// this row is where that link is edited.
        /// </summary>
        public string Factor
        {
            get => _factor;
            set => Set(ref _factor, (value ?? "").Trim(), nameof(Factor));
        }

        public string Offset
        {
            get => _offset;
            set => Set(ref _offset, (value ?? "").Trim(), nameof(Offset));
        }

        internal ComponentEdit Owner { get; set; }

        /// <summary>The package's own name for it.</summary>
        public string Name
        {
            get => _name;
            set => Set(ref _name, (value ?? "").Trim(), nameof(Name));
        }

        public string Source
        {
            get => _source;
            set => Set(ref _source, Sources.Contains(value) ? value : Sources[0], nameof(Source));
        }

        /// <summary>The name in the files (blank: its own), the definition path, or the constant.</summary>
        public string Reference
        {
            get => _reference;
            set => Set(ref _reference, (value ?? "").Trim(), nameof(Reference));
        }

        public string State { get; private set; } = "";

        internal ComponentParameter ToParameter() => new(
            _name,
            (ParameterSource)Math.Max(0, Sources.ToList().IndexOf(_source)),
            string.IsNullOrWhiteSpace(_reference) ? null : _reference,
            Conversion(),
            _optional, _byStep);

        /// <summary>The source link's transformation; a text that is not a number counts as blank.</summary>
        private LinkTransform Conversion()
        {
            var transform = new LinkTransform(
                _item,
                LinkTransform.TryNumber(_factor, out var factor) ? factor : null,
                LinkTransform.TryNumber(_offset, out var offset) ? offset : null,
                _field,
                _divisor);
            return transform.IsNone ? null : transform;
        }

        internal void Show(ProjectValues values)
        {
            var parameter = ToParameter();
            State = parameter.Source switch
            {
                ParameterSource.File => values.Parameters.TryGetValue(parameter.FileName, out var value)
                    ? $"project files: {value:G6}"
                    : "ABSENT from the project files",
                ParameterSource.Project when ProjectOptions.IsOption(parameter.Reference) =>
                    ProjectOptions.Declarations().Declared.ContainsKey(ProjectOptions.NameOf(parameter.Reference))
                        ? "project option, otherwise " + ProjectOptions.Without(ProjectOptions.NameOf(parameter.Reference))
                        : "option UNKNOWN to the model",
                ParameterSource.Project => ProjectValues.IsDefinitionPath(parameter.Reference ?? "")
                    ? "project definition"
                    : "path UNKNOWN to the definitions",
                _ => string.IsNullOrWhiteSpace(parameter.Reference) ? "constant WITHOUT value" : "component constant",
            };
            Changed(nameof(State));
        }

        /// <summary>Whether the project gives this parameter a value.</summary>
        public static bool Provided(ComponentParameter parameter, ProjectValues values) => parameter.Source switch
        {
            ParameterSource.File => values.Parameters.ContainsKey(parameter.FileName),
            // an option always has a value: the package that declares it gives its default
            ParameterSource.Project => ProjectOptions.IsOption(parameter.Reference) || ProjectValues.IsDefinitionPath(parameter.Reference ?? ""),
            _ => !string.IsNullOrWhiteSpace(parameter.Reference),
        };

        private void Set(ref string field, string value, string name)
        {
            if (value == field) return;
            field = value;
            Changed(name);
            Owner?.ParametersChanged();
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void Changed(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public static class LinkLabels
    {
        public static string Of(LinkKind kind) => kind switch
        {
            LinkKind.ThisStep => "today",
            LinkKind.PreviousStep => "yesterday",
            LinkKind.Own => "its own state",
            LinkKind.Exogenous => "exogenous",
            LinkKind.Simulation => "set by the simulation",
            LinkKind.Initial => "at initialisation",
            _ => kind.ToString(),
        };
    }

}
