using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

using Mosaic.Checks;
using Mosaic.Components;
using Mosaic.Orchestration;
using Mosaic.Project;
using Mosaic.Registry;
using Mosaic.Runs;
using Component = Mosaic.Orchestration.Component;

namespace Mosaic.Ui
{
    public partial class MainWindow : Window
    {
        private readonly ComponentBench _bench = new();
        private readonly RunEngine _engine;

        public MainWindow()
        {
            InitializeComponent();
            // the packages are read into memory: rebuilt while MOSAIC is open, they are not locked
            PackageLibrary.InMemory = true;
            DataContext = _bench;
            _engine = new RunEngine(Dispatcher);
            _engine.PropertyChanged += (_, _) => ShowEngine();
            _engine.Ended += RunEnded;
            Graph.Pick = Pick;
            Graph.EditLink = _bench.SetLinkTransform;
            // the step: the schema in the middle; on the right the plan's tree (the phases of the step on the Graph), what
            // is chosen, the order check
            ShowListFor(true);
            CategorySheet.NodeChosen += NodeChosen;
            CategorySheet.AddHere += AddComponentHere;
            ComponentSummary.Define += OpenDefinition;
            CategorySummary.Define += OpenCategoryDefinition;
            CategorySummary.Navigate += name =>
            {
                _bench.Select(name);
                InspectComponent();
                ShowInspector(true);
            };
            ComponentSummary.Navigate += name =>
            {
                _bench.Select(name);
                InspectComponent();
                ShowInspector(true);
            };
            ComponentSummary.OpenCheck += ShowCheck;
            CheckSummary.Navigate += name =>
            {
                _bench.Select(name);
                InspectComponent();
            };
            // the summary line under the schema walks through the components concerned: their check shows
            Graph.Diagnose = ShowCheck;
            Graph.MoveEntry = (composite, from, to) => _bench.MoveEntry(composite, from, to);
            Graph.Bench = _bench;
            Graph.WireInput = (composite, component, variable, oldKey, oldPreviousStep, key, previousStep) =>
                _bench.WireInput(composite, component, variable, oldKey, oldPreviousStep, key, previousStep);
            // inside a composite, its own section takes the details' place: what to add to its step, the node chosen
            InspectorPane.Children.Add(Graph.ComposerPane);
            Graph.InsideChanged = inside =>
            {
                ViewSwitch.Visibility = inside ? Visibility.Collapsed : Visibility.Visible;
                RightPanes.Retitle(DetailsView, inside ? "Composite" : "Details");
                if (inside) RightPanes.Show(DetailsView, true);
            };
            // the simulation's page edits each treatment's start, sowing and end in their files: saved with the rest
            SimulationSheet.Host = new ItemHost(RunsChanged, Renamed, RunReferences.UsedBy, OpenOutput);
            SimulationSummary.OpenSettings += () => OpenSimulation();
            SimulationSheet.OpenItem += (fileId, name) => OpenFile(new ProjectNode { FileId = fileId, Title = name, IsItem = true });
            Graph.SimulationChosen = () =>
            {
                InspectSimulation();
                ShowInspector(true);
            };
            Graph.SimulationOpened = () => OpenSimulation();
            SimulationSummary.Navigate += name =>
            {
                _bench.Select(name);
                InspectComponent();
                ShowInspector(true);
            };
            Graph.CategoryChosen = group =>
            {
                InspectCategory(group);
                ShowInspector(true);
                CategorySheet.SelectNode(group);
            };
            ParameterSheet.Attach(_bench, RunsChanged, Renamed);
            ComponentSummary.Bench = _bench;
            // the page opens on the plan's list, to find one's way
            StackPanes();
            Documents.SelectionChanged += LayOutLater;
            // the page opens on the plan's list, to find one's way
            RightPanes.Show(ListView, true);
            WarningSheet.Counted += n => WarningsButton.Content = n == 0 ? "No warnings" : $"{n} warning(s)";
            WarningSheet.Attach(GoTo);
            CategorySheet.Attach(_bench, name =>
            {
                _bench.Select(name);
                OpenDefinition();
            });
            _bench.PropertyChanged += Redraw;
            _bench.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is not (nameof(ComponentBench.Packages) or nameof(ComponentBench.PackageSearch))) return;
                Dispatcher.BeginInvoke(() => { if (ShowCategories.IsChecked == true) PackageTree.Fill(_bench); });
            };
            PackageTree.AskCategory += ChangeCategory;
            _queue.Ticked += ShowTicked;
            // a variant ticked: the rest of its family, offered once the click is done
            _bench.Replaced += (chosen, replaced) => Dispatcher.BeginInvoke(new Action(() => OfferFamily(chosen, replaced)));
            // a biologist sees the project, the runs and the results; the modeler, the model's insides too
            DesignSettings.Modeler = DesignSettings.ModelerMode(fromSources: _bench.SourceRoot != null);
            ApplyMode();
            RefreshSide();
            RefreshExplorer();

            // the start window comes first, over the main one, as in Visual Studio
            ContentRendered += (_, _) => ShowStart();
            PreviewKeyDown += Shortcut;
        }

        /// <summary>Ctrl+S saves, Ctrl+O opens a project, Ctrl+W closes the document in front, Ctrl+B hides or shows the side panel, F5 runs the run in front.</summary>
        private void Shortcut(object sender, System.Windows.Input.KeyEventArgs e)
        {
            var ctrl = (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) != 0;
            switch (e.Key)
            {
                // Escape is first the field's: a dropdown closes, a cell's edit is cancelled; the tab only when nothing is being edited
                case System.Windows.Input.Key.Escape when Documents.SelectedItem == DefineTab && !Editing():
                    Close(DefineTab);
                    e.Handled = true;
                    break;
                case System.Windows.Input.Key.S when ctrl:
                    SaveAll(this, e);
                    e.Handled = true;
                    break;
                case System.Windows.Input.Key.B when ctrl:
                    ToggleSide();
                    e.Handled = true;
                    break;
                case System.Windows.Input.Key.I when ctrl:
                    ToggleInspector(this, e);
                    e.Handled = true;
                    break;
                case System.Windows.Input.Key.L when ctrl:
                    ListToggleClicked(this, e);
                    e.Handled = true;
                    break;
                case System.Windows.Input.Key.K when ctrl:
                    CheckToggleClicked(this, e);
                    e.Handled = true;
                    break;
                case System.Windows.Input.Key.O when ctrl:
                    OpenProject(this, e);
                    e.Handled = true;
                    break;
                case System.Windows.Input.Key.W when ctrl && Documents.SelectedItem is TabItem tab:
                    // the tab's own close button, so that whatever closing does there is done
                    var close = tab.Header is DependencyObject header ? Descendants<Button>(header).LastOrDefault() : null;
                    if (close != null) close.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    else Hide(tab);
                    e.Handled = true;
                    break;
                case System.Windows.Input.Key.F5 when Documents.SelectedItem is TabItem { Content: RunDocument run }:
                    _ = run.Start();
                    e.Handled = true;
                    break;
            }
        }

        private void OpenProject(object sender, RoutedEventArgs e)
        {
            if (_engine.IsRunning)
            {
                MessageBox.Show(this, $"“{_engine.Running.Name}” is running: changing project will wait for it to finish, or to be stopped.",
                                "MOSAIC", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (!SavedOrDiscarded()) return;
            ShowStart();
        }

        /// <summary>The start window: a recent project, another one, a new one — or none.</summary>
        private void ShowStart()
        {
            var start = new StartWindow { Owner = this };
            if (start.ShowDialog() != true) return;
            if (start.ImportChosen) OpenImport();
            else if (start.ChosenPath != null) OpenAt(start.ChosenPath);
        }

        private void OpenAt(string path)
        {
            // opening reloads the project: the runs' tabs held the last one's objects — even when it is
            // the same project, read again
            ForgetRunsAndOutputs();
            _bench.Open(path);
            // a project that does not read is not one to come back to
            if (!_bench.HasSelection)
            {
                RefreshExplorer();
                MessageBox.Show(this, _bench.Status, "Open a project", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            RecentProjects.Add(path);
            // no model installed, none to choose: the project builds its own from the components
            if (!_bench.HasModel && DeclaredStep.Models().Count > 0) ChooseModel();
        }

        /// <summary>The model of a project that has none, chosen among the shipped ones and the library's.</summary>
        private void ChooseModel()
        {
            if (DeclaredStep.Models().Count == 0)
            {
                MessageBox.Show(this, "No model is installed. Tick the components this project runs in the library: they become its model.",
                                "Model", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var model = ChoiceWindow.Ask(this, "Model", $"The model {ExperimentDocument.Stem(_bench.ProjectPath)} starts from:",
                                         DeclaredStep.Models());
            if (model == null) return;
            if (_bench.StartFrom(model)) RefreshExplorer();
            else MessageBox.Show(this, _bench.Status, "Model", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private void SaveAll(object sender, RoutedEventArgs e)
        {
            CommitPendingEdits();
            // a run or an optimisation reads the files and, for an optimisation, writes its trial values into them:
            // saved now, the trial values and the temporary output folder would be the project's
            if (_engine.IsRunning)
            {
                MessageBox.Show(this, $"“{_engine.Running.Name}” is running: save once it has finished (or after stopping it).",
                                "Save", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            SaveBench();
            SaveRuns();
        }

        /// <summary>The bench saved; a failure said in a dialog, not only in the status bar.</summary>
        private bool SaveBench()
        {
            if (_bench.Save()) return true;
            MessageBox.Show(this, "The components could not be saved:\n\n" + _bench.SaveError, "MOSAIC",
                            MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }

        /// <summary>
        /// The edit in progress written through: a text box keeps its value until it loses the focus, a grid until its
        /// row is left — closing or saving before that would lose the last thing typed.
        /// </summary>
        private void CommitPendingEdits()
        {
            switch (System.Windows.Input.Keyboard.FocusedElement)
            {
                case TextBox box:
                    box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                    break;
                case ComboBox { IsEditable: true } combo:
                    combo.GetBindingExpression(ComboBox.TextProperty)?.UpdateSource();
                    break;
            }

            foreach (var grid in Descendants<DataGrid>(this))
            {
                grid.CommitEdit(DataGridEditingUnit.Cell, true);
                grid.CommitEdit(DataGridEditingUnit.Row, true);
            }
        }

        private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T found) yield return found;
                foreach (var deeper in Descendants<T>(child)) yield return deeper;
            }
        }

        private void PopulateComponent(object sender, RoutedEventArgs e)
        {
            var edit = _bench.SelectedEdit;
            if (edit == null) return;

            bool replaceAll = true;
            if (edit.HasContent)
            {
                var answer = MessageBox.Show(
                    this,
                    "This component already has inputs, outputs or parameters.\n\n"
                    + "Yes: replace everything with what the package declares.\n"
                    + "No: fill only what is empty.",
                    "Fill from the package", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (answer == MessageBoxResult.Cancel) return;
                replaceAll = answer == MessageBoxResult.Yes;
            }

            _bench.Populate(edit, replaceAll);
        }

        // ------------------------------------------------------------------ a package's sources

        /// <summary>A CROP2ML package brought into Components, built, then a component that calls it offered.</summary>
        private async void ImportPackage(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "The CROP2ML package's folder (its project, or its src/cs) — one already in Components is taken in where it is",
                InitialDirectory = PackageLibrary.Root() ?? "",
            };
            if (dialog.ShowDialog(this) != true) return;

            PackageWorkshop.Imported imported;
            try { imported = PackageWorkshop.Import(dialog.FolderName, PackageLibrary.Root()); }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, ex.Message, "Import a CROP2ML package", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // where it is filed: the modeller's choice, kept in the registry of the packages
            if (CategoryPicker.Ask(this, imported.Name, _bench.FilingPlaces, "No category") is { } place) _bench.FileImported(imported.Name, place);

            PackageWorkshop.AddToSolution(_bench.SourceRoot, imported.Project);
            var built = await BuildPackage(imported.Project);
            _bench.RefreshPackages(imported.Name);
            if (!built) return;

            // its wiring already written (<Package>.component.xml): the registry reads it — the component is there once it is read again
            var wiring = Path.Combine(imported.Folder, Path.GetFileName(imported.Folder) + ".component.xml");
            if (File.Exists(wiring))
            {
                if (!SavedOrDiscarded()) return;
                _bench.Revert();
                var declared = _bench.Edits.FirstOrDefault(m => string.Equals(m.Declaration.Package, Path.GetFileName(imported.Folder), StringComparison.Ordinal));
                _bench.Say($"“{imported.Name}” is built; its wiring, {Path.GetFileName(wiring)}, is read"
                           + (declared != null ? $": component “{declared.Name}”. Add it to a model to run it." : ", but declares no component."));
                if (declared == null) return;
                ShowDocument(StepTab);
                CategorySheet.SelectNode(declared.Name);
                OpenDefinition();
                return;
            }

            if (MessageBox.Show(this, $"“{imported.Name}” is built, in packages/{Path.GetFileName(imported.Folder)}.\n\n"
                                      + "Create a component that calls it, filled from its CROP2ML package (inputs, outputs, parameters, carried states)?",
                                "Import a CROP2ML package", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            var shape = PackageShape.Read(_bench.SourceRoot, imported.Name, null);
            _bench.Add();
            var edit = _bench.SelectedEdit;
            edit.PackageComponent = imported.Name;
            if (shape.Family != null && !string.IsNullOrEmpty(shape.Method)) edit.Method = shape.Method;
            edit.Name = imported.Name;
            _bench.Populate(edit, true);
            ShowDocument(StepTab);
            CategorySheet.SelectNode(edit.Name);
            OpenDefinition();
        }

        /// <summary>The category of a package changed: the chosen one's, or the one asked for in the tree.</summary>
        private void ChangeCategory(string package)
        {
            var row = _bench.Packages.FirstOrDefault(p => p.Name == package);
            if (row == null) return;
            if (PackageCategories.IsSimulation(row.Category))
            {
                _bench.Say($"“{package}” is a step of the simulation: its category is MOSAIC's.");
                return;
            }
            if (CategoryPicker.Ask(this, package, _bench.FilingPlaces, "Cancel", row.Category, row.Implements) is { } place)
                _bench.FilePackage(package, place.Name, place.Implements);
        }

        private void ChangeSelectedCategory(object sender, RoutedEventArgs e) => ChangeCategory(_bench.SelectedPackage?.Name);

        private void NewPackageCategory(object sender, RoutedEventArgs e) => PackageTree.New("");

        /// <summary>The packages as a list, or in their categories.</summary>
        private void PackageViewChosen(object sender, RoutedEventArgs e)
        {
            if (PackageTree == null || PackageList == null || NewCategoryButton == null) return;   // the page is being built
            bool categories = ShowCategories.IsChecked == true;
            PackageTree.Visibility = NewCategoryButton.Visibility = categories ? Visibility.Visible : Visibility.Collapsed;
            PackageList.Visibility = categories ? Visibility.Collapsed : Visibility.Visible;
            if (categories) PackageTree.Fill(_bench);
        }

        private void OpenPackageFolder(object sender, RoutedEventArgs e) =>
            PackageWorkshop.OpenFolder(_bench.SelectedPackageFolder);

        private async void RebuildPackage(object sender, RoutedEventArgs e)
        {
            var project = _bench.SelectedPackageProject;
            if (project == null) return;
            if (await BuildPackage(project)) _bench.RefreshPackages();
        }

        /// <summary>The project built, what came of it said under the package's name.</summary>
        private async Task<bool> BuildPackage(string project)
        {
            PackageBuildReport.Visibility = Visibility.Visible;
            PackageBuildReport.Foreground = Brushes.DimGray;
            PackageBuildReport.Text = "Building " + Path.GetFileNameWithoutExtension(project) + "…";
            var (ok, report) = await PackageWorkshop.Build(project);
            PackageBuildReport.Foreground = ok ? Brushes.DimGray : Brushes.Firebrick;
            PackageBuildReport.Text = report;
            // its code changed: its version, said
            if (ok) PackageBuildReport.Text += Environment.NewLine
                + string.Join(" ", ComponentBench.VersionReminders(new[] { Path.GetDirectoryName(project) }));
            return ok;
        }

        private void AddComponent(object sender, RoutedEventArgs e)
        {
            _bench.Add();
            // chosen in the tree now that it is there — under “No category” until it is given one
            CategorySheet.SelectNode(_bench.SelectedEdit?.Name);
            OpenDefinition();
        }

        /// <summary>A CROP2ML package chosen for a case of the plan: the component made, filled from it, its sheet opened.</summary>
        private void AddComponentHere(string group, string tertiary)
        {
            var packages = (_bench.PackageNames ?? Array.Empty<string>())
                .Where(n => PackageUnits.Of(n).Units.Count > 0)
                .OrderBy(n => _bench.PackagesIn(group).Contains(n) ? 0 : 1).ThenBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            var place = tertiary.Length > 0 ? tertiary : group;
            var package = PackagePicker.Pick(this, packages, $"Add a component to “{place}”");
            if (package == null) return;
            var edit = _bench.AddComponent(package, group, tertiary);
            CategorySheet.Invalidate();
            CategorySheet.SelectNode(edit.Name);
            OpenDefinition();
        }

        private void AddTopCategory(object sender, RoutedEventArgs e) => CategorySheet.NewCategory(inChosen: false);

        private void AddSubcategory(object sender, RoutedEventArgs e) => CategorySheet.NewCategory(inChosen: true);

        private void MoveCategoryUp(object sender, RoutedEventArgs e) => CategorySheet.MoveChosen(-1);

        private void MoveCategoryDown(object sender, RoutedEventArgs e) => CategorySheet.MoveChosen(+1);

        /// <summary>A button that holds a menu: the menu, under the button.</summary>
        private void OpenMenu(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { ContextMenu: { } menu } button) return;
            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        /// <summary>The “Delete” shown while a category or a component is chosen; “component” or “category” says which.</summary>
        private void Chosen(string what)
        {
            DeleteChosen.Visibility = what == null ? Visibility.Collapsed : Visibility.Visible;
            MoveUpButton.Visibility = MoveDownButton.Visibility = what == "category" ? Visibility.Visible : Visibility.Collapsed;
            DeleteChosen.ToolTip = what == "category"
                ? "Delete the category: what it holds moves up into the one above"
                : "Delete the component from the registry";
        }

        /// <summary>One “Delete” for what the inspector shows: the category, or the component.</summary>
        private void DeleteChosenClicked(object sender, RoutedEventArgs e)
        {
            if (CategorySummary.Visibility == Visibility.Visible)
            {
                if (CategorySheet.RemoveCategory(_inspectedCategory)) Chosen(null);
                return;
            }

            var edit = _bench.SelectedEdit;
            if (edit == null) return;
            var answer = MessageBox.Show(this,
                $"Delete the component “{edit.Name}” from the registry?\n\nThe registry is shared by all projects: "
                + "a selection that names it will no longer run.",
                "Delete a component", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (answer == MessageBoxResult.Yes) _bench.Remove();
        }

        private void ConfirmClose(object sender, CancelEventArgs e)
        {
            if (_engine.IsRunning
                && MessageBox.Show(this, $"“{_engine.Running.Name}” is still running. Quit anyway?", "MOSAIC",
                                   MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }

            e.Cancel = !SavedOrDiscarded();
        }

        /// <summary>True when there is nothing unsaved left, or the user chose to drop it.</summary>
        private bool SavedOrDiscarded()
        {
            CommitPendingEdits();
            if (!_bench.Dirty && !RunsModified) return true;

            var answer = MessageBox.Show(
                this, "Some changes are not saved. Save them?", "MOSAIC",
                MessageBoxButton.YesNoCancel, MessageBoxImage.Question);

            if (answer == MessageBoxResult.Cancel) return false;
            if (answer == MessageBoxResult.No)
            {
                // dropped, not kept aside: a later “Save” must not write them after all
                _bench.Revert();
                return true;
            }

            if (!SaveBench()) return false;
            SaveRuns();
            return !_bench.Dirty && !RunsModified;
        }

        // ------------------------------------------------------------------ the step: list, schema, inspector

        /// <summary>The step's list as the plan's tree, or as the order the step runs its components in.</summary>
        private void StepListChosen(object sender, RoutedEventArgs e)
        {
            // the plan's tree stays on the left, to find one's way; the schema shows the plan or the order
            if (Graph == null) return;
            Graph.ByPlan = ShowPlan.IsChecked == true;
            ShowListFor(Graph.ByPlan);
        }

        /// <summary>The right panel's first view: the plan's tree beside the Model, the phases of the step beside the Graph.</summary>
        private void ShowListFor(bool plan)
        {
            if (ListHost == null) return;
            ListHost.Content = plan ? CategorySheet.Navigator : Graph.PhasesPane;
            ListActions.Visibility = plan ? Visibility.Visible : Visibility.Collapsed;
            ListGlyph.Text = plan ? "\uE8FD" : "\uE787";
            RightPanes?.Retitle(ListView, plan ? "Categories and components" : "Phases");
            if (RightPanes != null) LightIcons();
        }

        /// <summary>A node of the plan chosen: a component shows its sheet, a category its page and its components in the schema.</summary>
        private void NodeChosen(ModelNode node)
        {
            if (node.Kind != ModelNode.CategoryKind) ShowInspector(true);
            if (node.Kind == ModelNode.SimulationKind)
            {
                InspectSimulation();
                return;
            }
            // a tertiary component: the component it runs, or its first
            if (node.Kind == ModelNode.ImplementedKind)
            {
                var filling = _bench.Edits.Select(e => e.Name).Where(n => StepGrid.ImplementedBy(n) == node.Name).ToList();
                var chosen = filling.FirstOrDefault(n => _bench.ActiveComponents.Contains(n)) ?? filling.FirstOrDefault();
                if (chosen == null) return;
                _bench.Select(chosen);
                InspectComponent();
                return;
            }
            if (node.Kind is ModelNode.ComponentKind)
            {
                _bench.Select(node.Name);
                InspectComponent();
                return;
            }
            // a category: its components shown in the schema — a category has no details of its own
            if (node.Kind != ModelNode.CategoryKind || node.Name.Length == 0) return;
            var members = StepGrid.Catalogue.Subtree(node.Name);
            Graph.Focus(_bench.Map?.Components.Where(m => members.Contains(StepGrid.CategoryOf(m))).Select(m => m.Name)
                        ?? Enumerable.Empty<string>());
        }

        private string _inspectedCategory;

        private void InspectComponent()
        {
            ComponentSummary.Visibility = Visibility.Visible;
            CategorySummary.Visibility = Visibility.Collapsed;
            SimulationSummary.Visibility = Visibility.Collapsed;
            RefreshSoon();
            Chosen(_bench.SelectedEdit == null ? null : "component");
        }

        /// <summary>
        /// The chosen component's definition — its sheet, to edit it —, in a tab of its own. The tab comes first, its sheet
        /// right after: what is opened shows at once, and fills as it is built.
        /// </summary>
        private bool _componentPanesOpened;

        /// <summary>The simulation's page: the treatments read again, after it shows.</summary>
        private void OpenSimulation()
        {
            ShowDocument(SimulationTab);
            Dispatcher.BeginInvoke(new Action(SimulationSheet.Reload), System.Windows.Threading.DispatcherPriority.Background);
        }

        private void OpenDefinition()
        {
            if (_bench.SelectedEdit == null) return;
            InspectComponent();
            var name = _bench.SelectedEdit.Name;
            DefineTabTitle.Text = "Component · " + name;
            DefineTitle.Text = name;
            CategorySheet.Visibility = Visibility.Collapsed;
            ComponentSheet.Visibility = Visibility.Collapsed;
            ComponentPaneIcons.Visibility = Visibility.Visible;
            ComponentPanes.Suspended = false;
            if (!_componentPanesOpened)
            {
                // the first definition opened shows them both: is the component where it was meant to be
                _componentPanesOpened = true;
                ComponentPanes.Show(PlaceView, true);
                ComponentPanes.Show(CheckView, true);
            }
            ShowDocument(DefineTab);
            RefreshSoon();
            Dispatcher.BeginInvoke(new Action(() => ComponentSheet.Visibility = Visibility.Visible),
                System.Windows.Threading.DispatcherPriority.Background);
        }

        /// <summary>The chosen category's page — what it publishes, to edit it —, in a tab of its own, filled right after it shows.</summary>
        private void OpenCategoryDefinition()
        {
            if (string.IsNullOrEmpty(_inspectedCategory)) return;
            var group = _inspectedCategory;
            DefineTabTitle.Text = "Category · " + group;
            DefineTitle.Text = group;
            ComponentPaneIcons.Visibility = Visibility.Collapsed;
            ComponentPanes.Suspended = true;
            ComponentSheet.Visibility = Visibility.Collapsed;
            CategorySheet.Visibility = Visibility.Collapsed;
            ShowDocument(DefineTab);
            Dispatcher.BeginInvoke(new Action(() =>
            {
                CategorySheet.Visibility = Visibility.Visible;
                CategorySheet.Choose(group);
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        private void InspectCategory(string group)
        {
            _inspectedCategory = group;
            ComponentSummary.Visibility = Visibility.Collapsed;
            CategorySummary.Visibility = Visibility.Visible;
            SimulationSummary.Visibility = Visibility.Collapsed;
            CategorySummary.Show(_bench.Map, group);
            ShowCheckOf();
            Chosen(string.IsNullOrEmpty(group) ? null : "category");
        }

        /// <summary>The simulation — its clock, its crop calendar, its stage calendar —, beside the schema: nothing to delete or move.</summary>
        private void InspectSimulation()
        {
            _inspectedCategory = null;
            ComponentSummary.Visibility = Visibility.Collapsed;
            CategorySummary.Visibility = Visibility.Collapsed;
            SimulationSummary.Visibility = Visibility.Visible;
            SimulationSummary.Show(_bench.Map);
            ShowCheckOf();
            Graph.ChooseSimulation();
            Chosen(null);
        }

        private void Redraw(object sender, PropertyChangedEventArgs e)
        {
            // another project: its components start again from the layout their order derives
            if (e.PropertyName is nameof(ComponentBench.ProjectPath)) Graph.Forget();

            if (e.PropertyName is nameof(ComponentBench.Dirty) or nameof(ComponentBench.DirtyText)) ShowUnsaved();

            if (e.PropertyName is nameof(ComponentBench.Map) or nameof(ComponentBench.SelectedEdit)) RefreshSoon();

            // a component chosen anywhere: its sheet, and its line in the plan's tree
            if (e.PropertyName is nameof(ComponentBench.SelectedEdit) && _bench.SelectedEdit != null)
            {
                InspectComponent();
                CategorySheet.SelectNode(_bench.SelectedEdit.Declaration.Name);
            }

            if (e.PropertyName is nameof(ComponentBench.ProjectPath) or nameof(ComponentBench.Map))
            {
                RefreshExplorer();
                ParameterSheet.Invalidate();
                CategorySheet.Invalidate();
            }
        }

        // ------------------------------------------------------------------ the details, on the right

        private const string ListView = "list", DetailsView = "details", CheckView = "check", PlaceView = "place";

        private void ToggleInspector(object sender, RoutedEventArgs e) => RightPanes.Toggle(DetailsView);

        private void ListToggleClicked(object sender, RoutedEventArgs e) => RightPanes.Toggle(ListView);

        private void CheckToggleClicked(object sender, RoutedEventArgs e) => RightPanes.Toggle(CheckView);

        /// <summary>The details of what was just chosen shown, or folded; the other views stay as they are.</summary>
        private void ShowInspector(bool open) => RightPanes.Show(DetailsView, open);

        /// <summary>The order check shown, on what is chosen.</summary>
        private void ShowCheck() => RightPanes.Show(CheckView, true);

        /// <summary>
        /// The side views, handed to their stacks: beside the model's schema the plan's list, the details and the order
        /// check; beside a component's definition its place in the step and its order check. Side by side, as Claude's.
        /// </summary>
        private void StackPanes()
        {
            PaneHolder.Children.Clear();
            RightPanes.Add(ListView, "Categories and components", ListPane, 300, "Hide the categories and components (Ctrl+L)");
            RightPanes.Add(DetailsView, "Details", InspectorPane, 360, "Hide the details (Ctrl+I)");
            RightPanes.Add(CheckView, "Order check", CheckSummary, 380, "Hide the order check (Ctrl+K)");
            RightPanes.Changed += () =>
            {
                LightIcons();
                RefreshSoon();
            };
            ComponentPanes.Add(PlaceView, "In the order", ComponentPlace, 340, "Hide where it stands in the order");
            ComponentPanes.Add(CheckView, "Order check", ComponentCheck, 380, "Hide its order check");
            ComponentPanes.Changed += () =>
            {
                LightIcons();
                RefreshSoon();
            };
            // the schema drawn again only where it is seen: when its tab comes back after changes made elsewhere
            Documents.SelectionChanged += (_, e) =>
            {
                if (e.OriginalSource == Documents && Documents.SelectedItem == StepTab && _graphStale) RefreshSoon();
            };
            void Define(string name)
            {
                _bench.Select(name);
                OpenDefinition();
            }
            ComponentPlace.Navigate += Define;
            ComponentCheck.Navigate += Define;
            LightIcons();
        }

        private void PlaceToggleClicked(object sender, RoutedEventArgs e) => ComponentPanes.Toggle(PlaceView);

        private void ComponentCheckToggleClicked(object sender, RoutedEventArgs e) => ComponentPanes.Toggle(CheckView);

        /// <summary>Each icon lit while its view shows.</summary>
        private void LightIcons()
        {
            var lit = (Brush)FindResource("HoverFill");
            void Light(Button icon, bool on, string shown, string folded)
            {
                icon.Background = on ? lit : Brushes.Transparent;
                icon.ToolTip = on ? shown : folded;
            }
            string list = ShowOrder?.IsChecked == true ? "the phases" : "the groups and components";
            Light(ListToggle, RightPanes.IsOpen(ListView), $"Hide {list} (Ctrl+L)", $"{char.ToUpper(list[4])}{list[5..]} (Ctrl+L)");
            Light(InspectorToggle, RightPanes.IsOpen(DetailsView), "Hide the details (Ctrl+I)", "Details (Ctrl+I)");
            Light(CheckToggle, RightPanes.IsOpen(CheckView), "Hide the order check (Ctrl+K)", "Order check (Ctrl+K)");
            Light(PlaceToggle, ComponentPanes.IsOpen(PlaceView), "Hide where it stands in the order", "Where it stands in the order");
            Light(ComponentCheckToggle, ComponentPanes.IsOpen(CheckView), "Hide its order check", "Its order check");
        }

        /// <summary>The component's side views, beside its definition: on the component the tab defines, redrawn with the map.</summary>
        private void ShowComponentPanes()
        {
            if (DefineTab.Visibility != Visibility.Visible || CategorySheet.Visibility == Visibility.Visible) return;
            if (ComponentPanes.IsOpen(PlaceView)) ComponentPlace.Show(_bench.Map, Selected());
            if (ComponentPanes.IsOpen(CheckView))
            {
                ComponentCheck.Show(_bench.Map, Selected(), ofComponent: true);
            }
        }

        private bool _refreshPending, _graphStale;

        /// <summary>
        /// The views a selection or an edit changes, redrawn once, after what was clicked has shown: several changes in a
        /// row — a component chosen, its tab opened — make one redraw, and the schema, the heaviest, only where it is seen.
        /// </summary>
        private void RefreshSoon()
        {
            if (_refreshPending) return;
            _refreshPending = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _refreshPending = false;
                if (Documents.SelectedItem == StepTab)
                {
                    Graph.Show(_bench.Map, Selected());
                    _graphStale = false;
                }
                else _graphStale = true;
                if (RightPanes.IsOpen(DetailsView))
                {
                    if (ComponentSummary.Visibility == Visibility.Visible) ComponentSummary.Show(_bench.Map, Selected(), _bench.SelectedEdit);
                    if (CategorySummary.Visibility == Visibility.Visible) CategorySummary.Show(_bench.Map, _inspectedCategory);
                    if (SimulationSummary.Visibility == Visibility.Visible) SimulationSummary.Show(_bench.Map);
                }
                ShowCheckOf();
                ShowComponentPanes();
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        /// <summary>The order check of the chosen component; of the whole step when no component is chosen.</summary>
        private void ShowCheckOf()
        {
            if (!RightPanes.IsOpen(CheckView)) return;
            bool component = ComponentSummary.Visibility == Visibility.Visible;
            CheckSummary.Show(_bench.Map, component ? Selected() : null);
        }

        private Component Selected() =>
            _bench.Map?.Components.FirstOrDefault(m => m.Declaration.Name == _bench.SelectedEdit?.Declaration.Name);

        private void Pick(Component component, bool open)
        {
            _bench.SelectedEdit = _bench.Edits.FirstOrDefault(edit => edit.Declaration.Name == component.Declaration.Name);
            InspectComponent();
            ShowInspector(true);
            if (open)
            {
                ShowDocument(StepTab);
                OpenDefinition();
            }
        }

        // ------------------------------------------------------------------ the sidebar

        /// <summary>The width the sidebar had, dragged or not: given back when it opens again.</summary>
        private double _sideWidth = 280;

        private const double RailWidth = 50;

        private bool SideFolded => SideRail.Visibility == Visibility.Visible;

        /// <summary>The sidebar down to its rail of icons, as in Claude.</summary>
        private void FoldSide(object sender, RoutedEventArgs e)
        {
            if (SideFolded) return;
            _sideWidth = SideColumn.ActualWidth > RailWidth ? SideColumn.ActualWidth : _sideWidth;
            SideFull.Visibility = Visibility.Collapsed;
            SideRail.Visibility = Visibility.Visible;
            SideColumn.MinWidth = RailWidth;
            SideColumn.Width = new GridLength(RailWidth);
            SideSplitter.IsEnabled = false;
        }

        private void UnfoldSide(object sender, RoutedEventArgs e)
        {
            if (!SideFolded) return;
            SideRail.Visibility = Visibility.Collapsed;
            SideFull.Visibility = Visibility.Visible;
            SideColumn.MinWidth = 200;
            SideColumn.Width = new GridLength(_sideWidth);
            SideSplitter.IsEnabled = true;
        }

        /// <summary>Ctrl+B: the sidebar folded to its rail, or open again.</summary>
        private void ToggleSide()
        {
            if (SideFolded) UnfoldSide(this, null);
            else FoldSide(this, null);
        }

        /// <summary>A section of the sidebar: its header's chevron and its content, as tall as its list.</summary>
        private (TextBlock Chevron, FrameworkElement Content) Section(string name) => name switch
        {
            "Project" => (ProjectChevron, ProjectSection),
            "Simulations" => (SimulationsChevron, RunPanel),
            "Graphs" => (GraphsChevron, BoardsSection),
            _ => (ResultsChevron, ResultPanel),
        };

        /// <summary>
        /// The wheel over a list of the sidebar scrolls the sidebar: the lists are as tall as they are and do not scroll
        /// themselves, but they would swallow the wheel.
        /// </summary>
        private void SideWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
        {
            if (e.Handled) return;
            e.Handled = true;
            SideScroll.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
            {
                RoutedEvent = UIElement.MouseWheelEvent,
                Source = sender,
            });
        }

        private readonly HashSet<string> _foldedSections = new();

        private void SectionHeaderClicked(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.OriginalSource is DependencyObject source && Ancestor<Button>(source) != null) return;
            if (sender is not FrameworkElement { Tag: string name }) return;
            if (!_foldedSections.Remove(name)) _foldedSections.Add(name);
            RefreshSide();
        }

        /// <summary>The model's registries, under their entry: folded or open.</summary>
        private void RegistryFold(object sender, RoutedEventArgs e)
        {
            bool open = RegistryItems.Visibility != Visibility.Visible;
            RegistryItems.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            RegistryChevron.Text = open ? "\uE70D" : "\uE76C";
        }

        /// <summary>A section's icon on the rail: the sidebar open on it.</summary>
        private void RailSection(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { Tag: string name }) Reveal(name);
        }

        /// <summary>The sidebar open, with that section unfolded: where a run's outputs or the project's runs are shown.</summary>
        private void Reveal(string section)
        {
            UnfoldSide(this, null);
            _foldedSections.Remove(section);
            RefreshSide();
        }

        /// <summary>
        /// What the sidebar shows of the project: each section open or folded, the lists filled the first time they
        /// are seen; the model's insides in the modeler's mode only.
        /// </summary>
        private void RefreshSide()
        {
            bool opened = ProjectTree.HasItems;
            ProjectTree.Visibility = opened ? Visibility.Visible : Visibility.Collapsed;
            NoProject.Visibility = opened ? Visibility.Collapsed : Visibility.Visible;

            foreach (var name in new[] { "Project", "Simulations", "Results", "Graphs" })
            {
                var (chevron, content) = Section(name);
                bool open = !_foldedSections.Contains(name);
                chevron.Text = open ? "\uE70D" : "\uE76C";
                // the runs, the results and the graphs need a project; its files say there is none
                bool shown = open && (opened || name == "Project");
                content.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
            }

            if (opened && RunPanel.Visibility == Visibility.Visible && RunList.ItemsSource == null) RefreshRuns();
            if (opened && ResultPanel.Visibility == Visibility.Visible && ResultTree.ItemsSource == null) RefreshResults();
            if (opened && BoardsSection.Visibility == Visibility.Visible && BoardList.ItemsSource == null) RefreshBoards();
        }

        /// <summary>A row of the sidebar, or its icon on the rail: a document of the model, the calibration, a tool.</summary>
        private void NavClicked(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { Tag: string what } element) return;
            switch (what)
            {
                case "Calibrate":
                    OpenOptimisations(sender, e);
                    break;
                case "Import":
                    OpenImport();
                    break;
                case "More":
                    var menu = new ContextMenu { PlacementTarget = element, Placement = System.Windows.Controls.Primitives.PlacementMode.Right };
                    foreach (var (tool, title) in new[] { ("Move", "Parameters: species ↔ variety"), ("Cache", "Clear the weather cache") })
                    {
                        var item = new MenuItem { Header = title };
                        item.Click += (_, _) => RunTool(tool);
                        menu.Items.Add(item);
                    }
                    menu.IsOpen = true;
                    break;
                default:
                    if (FindName(what) is TabItem tab) ShowDocument(tab);
                    break;
            }
        }

        // ------------------------------------------------------------------ the explorer

        private void RefreshExplorer()
        {
            bool opened = File.Exists(_bench.ProjectPath);
            ProjectName.Text = opened ? ExperimentDocument.Stem(_bench.ProjectPath) : "no project";

            // the model's list of components is the modeler's
            ProjectTree.ItemsSource = opened
                ? ProjectExplorer.Build(_bench.ProjectPath, _bench.ComponentsLocation, _bench.ActiveComponents, _bench.HasModel)
                      .Where(n => DesignSettings.Modeler || n.FileId != ProjectExplorer.ComponentsId).ToList()
                : null;

            RefreshSide();
        }

        /// <summary>The right click on a file of the explorer: its folder.</summary>
        private void ProjectMenu(object sender, ContextMenuEventArgs e)
        {
            var menu = ProjectTree.ContextMenu;
            menu.Items.Clear();
            var node = (e.OriginalSource as FrameworkElement)?.DataContext as ProjectNode;
            if (node == null || node.IsItem || !File.Exists(node.Path)) { e.Handled = true; return; }

            var folder = new MenuItem { Header = "Open folder" };
            folder.Click += (_, _) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{node.Path}\"") { UseShellExecute = true });
            menu.Items.Add(folder);
        }

        private static string Folder(string path)
        {
            try
            {
                var folder = Path.GetDirectoryName(path ?? "");
                return Directory.Exists(folder) ? folder : null;
            }
            catch (Exception) { return null; }
        }

        /// <summary>The project under another name, in another folder if wished — then opened.</summary>
        private void SaveProjectAs(object sender, RoutedEventArgs e)
        {
            if (!File.Exists(ProjectFile.This?.Path)) return;
            CommitPendingEdits();

            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Save the project as", Filter = ProjectFiles.Filter, OverwritePrompt = true,
                InitialDirectory = Folder(ProjectFile.This.Path) ?? "",
                FileName = ExperimentDocument.Stem(ProjectFile.This.Path) + " (copy)" + ExperimentDocument.Extension,
            };
            if (dialog.ShowDialog(this) != true) return;

            // the new project is made of what is on disk: what is not saved is saved first, or dropped
            if (!SavedOrDiscarded()) return;
            try { ProjectFiles.SaveProjectAs(dialog.FileName); }
            catch (Exception ex)
            {
                MessageBox.Show(this, "The project could not be saved: " + ex.Message, "Save as", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            OpenAt(dialog.FileName);
        }

        /// <summary>
        /// The file or item already chosen, clicked again after its document was closed: open again — the tree says
        /// nothing when what is chosen does not change. Not its arrow, which only folds it.
        /// </summary>
        private void ProjectNodeClicked(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.OriginalSource is DependencyObject source && Ancestor<System.Windows.Controls.Primitives.ToggleButton>(source) != null) return;
            if ((e.OriginalSource as FrameworkElement)?.DataContext is ProjectNode node && node == ProjectTree.SelectedItem)
                ProjectNodeSelected(ProjectTree, new RoutedPropertyChangedEventArgs<object>(null, node));
        }

        private void ProjectNodeSelected(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (e.NewValue is not ProjectNode node) return;

            if (node.FileId == ProjectExplorer.SimulationId)
            {
                OpenSimulation();
                return;
            }

            if (node.FileId == ProjectExplorer.ModelId)
            {
                // once the tree is done selecting: choosing builds it again
                Dispatcher.BeginInvoke(new Action(ChooseModel));
                return;
            }

            if (node.FileId == ProjectExplorer.ComponentsId)
            {
                ShowDocument(StepTab);
                if (node.IsItem)
                {
                    _bench.Select(node.Title);
                    OpenDefinition();
                }
                return;
            }

            // the parameter files have theirs: one editor for the species and the variety
            if (node.FileId == ProjectExplorer.ParametersId
                || ParameterBook.SpeciesFiles.Contains(node.FileId) || ParameterBook.VarietyFiles.Contains(node.FileId))
            {
                ShowDocument(ParametersTab);
                if (node.IsItem) ParameterSheet.Choose(node.FileId, node.Title);
                else ParameterSheet.Invalidate();
                return;
            }

            // the runs have their screen now: a run opens it, the file opens the space
            if (node.FileId == FileContainer.RunID && Runs != null)
            {
                if (node.IsItem && Runs.Items.FirstOrDefault(r => r.Name == node.Title) is { } run) OpenRun(run);
                else Reveal("Simulations");
                return;
            }

            OpenFile(node);
        }

        // ------------------------------------------------------------------ the documents

        private readonly Dictionary<string, TabItem> _files = new(System.StringComparer.OrdinalIgnoreCase);

        /// <summary>A file of the project, in a tab of its own; the same file twice is the same tab.</summary>
        private void OpenFile(ProjectNode node)
        {
            // an item opens its file
            var file = node.IsItem
                ? ((IEnumerable<ProjectNode>)ProjectTree.ItemsSource ?? Enumerable.Empty<ProjectNode>())
                      .FirstOrDefault(f => f.FileId == node.FileId) ?? node
                : node;

            var key = file.FileId + "|" + file.Path;
            if (!_files.TryGetValue(key, out var tab))
            {
                tab = new TabItem();
                var header = new DockPanel();
                var close = new Button { Style = (Style)FindResource("DocumentClose") };
                close.Click += (_, _) => { Documents.Items.Remove(tab); _files.Remove(key); };
                DockPanel.SetDock(close, Dock.Right);
                header.Children.Add(close);
                header.Children.Add(new TextBlock { Text = file.Title, VerticalAlignment = VerticalAlignment.Center });
                tab.Header = header;
                _files[key] = tab;
                Documents.Items.Add(tab);
                ShowDocument(tab);

                // a file with a form gets its editor; the others say where they are, until they have one — built once
                // the tab shows, the item asked for chosen in it then
                var spec = file.FileId == FileContainer.OptimizationID ? OptimisationForm.Spec(Optimiser) : FormSpecs.For(file.FileId);
                var chosen = node.IsItem ? node.Title : null;
                FillLater(tab,
                    () => spec != null
                        ? new ItemDocument(spec, new ItemHost(RunsChanged, Renamed, RunReferences.UsedBy, OpenOutput))
                        : new FileDocument(file),
                    content => { if (chosen != null && content is ItemDocument built) built.Select(chosen); });
                return;
            }

            ShowDocument(tab);
            if (node.IsItem && ContentOf(tab) is ItemDocument items) items.Select(node.Title);
        }

        /// <summary>
        /// A document's content built just after its tab shows: the click is answered at once, the screen fills a moment
        /// later instead of the whole window waiting for it. What cannot be built says why, in the tab.
        /// </summary>
        private void FillLater(TabItem tab, Func<object> build, Action<object> then = null)
        {
            tab.Content = new TextBlock
            {
                Text = "Opening…", FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(0x8A, 0x8A, 0x93)),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            Dispatcher.BeginInvoke(new Action(() =>
            {
                object content;
                try { content = build(); }
                catch (Exception e)
                {
                    content = new TextBlock
                    {
                        Text = "Could not open: " + e.Message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24),
                        Foreground = new SolidColorBrush(Color.FromRgb(0xB9, 0x1C, 0x1C)),
                    };
                }
                tab.Content = content;
                then?.Invoke(content);
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        /// <summary>The “Run” section of an optimisation, with the engine and the checks a run goes through.</summary>
        private FrameworkElement Optimiser(OptimizationItem item, ItemHost host) =>
            new OptimisationRunner(item, host, _engine, () => _bench.ShippedFolder, () => _bench.ComponentsLocation, ReadyToRun);

        /// <summary>The keyboard in a field: a text, a dropdown (open or not), a table's cell.</summary>
        private static bool Editing()
        {
            var focused = System.Windows.Input.Keyboard.FocusedElement as DependencyObject;
            return focused is System.Windows.Controls.Primitives.TextBoxBase or ComboBoxItem
                   || Ancestor<ComboBox>(focused) != null || Ancestor<DataGrid>(focused) != null;
        }

        private static T Ancestor<T>(DependencyObject node) where T : DependencyObject
        {
            for (; node != null; node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
                if (node is T found) return found;
            return null;
        }

        // ------------------------------------------------------------------ the graph boards, a section of Results

        private bool _listingBoards;

        private ProjectNode GraphNode =>
            ((IEnumerable<ProjectNode>)ProjectTree.ItemsSource ?? Enumerable.Empty<ProjectNode>())
            .FirstOrDefault(n => n.FileId == FileContainer.GraphID);

        private void RefreshBoards()
        {
            GraphFile file = null;
            try { file = ProjectFile.This?.FileContainer?.GraphFile; }
            catch (Exception) { }

            bool named = file != null && !string.IsNullOrWhiteSpace(file.AbsoluteFileName) && !file.AbsoluteFileName.TrimEnd().EndsWith("?");
            var names = named ? file.Items.Select(i => i.Name).ToList() : new List<string>();

            _listingBoards = true;
            BoardList.ItemsSource = names;
            BoardList.SelectedItem = null;
            _listingBoards = false;

            NoBoards.Text = !named ? "No graph file." : names.Count == 0 ? "No graphs." : "";
            NoBoards.Visibility = NoBoards.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private void BoardSelected(object sender, SelectionChangedEventArgs e)
        {
            if (_listingBoards || BoardList.SelectedItem is not string name || GraphNode is not { } file) return;
            OpenFile(new ProjectNode { Title = name, FileId = FileContainer.GraphID, Path = file.Path, IsItem = true });
            _listingBoards = true;
            BoardList.SelectedItem = null;
            _listingBoards = false;
        }

        /// <summary>A new board — or, for a project that names no graph file yet, the editor that offers to create one.</summary>
        private void NewBoard(object sender, RoutedEventArgs e)
        {
            if (GraphNode is not { } file) return;
            OpenFile(file);
            // after the editor is built: a file opened for the first time fills its tab a moment after it shows
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (ContentOf(_files.Values.FirstOrDefault(t => ContentOf(t) is ItemDocument d && d.FileId == FileContainer.GraphID)) is ItemDocument document)
                    document.New();
                RefreshBoards();
            }), System.Windows.Threading.DispatcherPriority.ContextIdle);
        }

        /// <summary>The project's calibrations, from the sidebar's “Calibrate varieties”.</summary>
        private void OpenOptimisations(object sender, RoutedEventArgs e)
        {
            var node = ((IEnumerable<ProjectNode>)ProjectTree.ItemsSource ?? Enumerable.Empty<ProjectNode>())
                .FirstOrDefault(n => n.FileId == FileContainer.OptimizationID);
            if (node != null) OpenFile(node);
        }

        /// <summary>An item was renamed in its editor: the runs that named it follow, and the explorer.</summary>
        private void Renamed(string fileId, string from, string to)
        {
            RunReferences.Rename(fileId, from, to);
            RefreshExplorer();
            RunsChanged();
        }

        // ------------------------------------------------------------------ every tab, filled a moment after it shows

        /// <summary>The tabs whose content waits for the next moment to be laid out, with that content.</summary>
        private readonly Dictionary<TabItem, object> _waiting = new();

        /// <summary>A tab's content, whether it is laid out yet or still waiting.</summary>
        private object ContentOf(TabItem tab) => tab == null ? null : _waiting.TryGetValue(tab, out var waiting) ? waiting : tab.Content;

        /// <summary>
        /// Any tab chosen — clicked, or opened from anywhere —: its header shows at once, an empty page under it, and its
        /// content is laid out a moment later, so that the click never waits for a heavy page (the schema, a table of
        /// parameters). The content is the same object: nothing is rebuilt, only laid out after the tab has shown.
        /// </summary>
        private void LayOutLater(object sender, SelectionChangedEventArgs e)
        {
            if (e.OriginalSource != Documents || Documents.SelectedItem is not TabItem tab) return;
            if (_waiting.ContainsKey(tab) || tab.Content is not FrameworkElement content || Equals(content.Tag, Waiting)) return;
            _waiting[tab] = content;
            tab.Content = new Border { Background = Brushes.Transparent, Tag = Waiting };
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_waiting.Remove(tab, out var held) && tab.Content is Border { Tag: Waiting }) tab.Content = held;
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        private const string Waiting = "laid out in a moment";

        private void ShowDocument(TabItem tab)
        {
            tab.Visibility = Visibility.Visible;
            Documents.SelectedItem = tab;
        }

        /// <summary>The model's documents close by hiding: they are the bench's, and reopen as they were.</summary>
        private void CloseDocument(object sender, RoutedEventArgs e)
        {
            if (FindName((string)((FrameworkElement)sender).Tag) is TabItem tab) Close(tab);
        }

        private void Close(TabItem tab)
        {
            tab.Visibility = Visibility.Collapsed;
            if (Documents.SelectedItem == tab)
                Documents.SelectedItem = Documents.Items.OfType<TabItem>().FirstOrDefault(t => t.Visibility == Visibility.Visible);
        }

        // ------------------------------------------------------------------ the runs

        private readonly Dictionary<RunItem, TabItem> _runs = new();
        private readonly RunQueue _queue = new();
        private bool _queueRunning;

        private void LaunchQueue(object sender, RoutedEventArgs e) => RunQueued(all: false);

        private void LaunchAll(object sender, RoutedEventArgs e) => RunQueued(all: true);

        /// <summary>
        /// The runs ticked — or all of them — one after the other, in the list's order: checked together first, then
        /// each run. A run that fails does not stop
        /// the others; a run stopped stops the queue.
        /// </summary>
        private async void RunQueued(bool all)
        {
            if (Runs == null) return;
            if (_engine.IsRunning || _queueRunning)
            {
                MessageBox.Show(this, "A run is running: wait for it to finish, or stop it.", "Queue", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var runs = Runs.Items.Where(r => all || _queue.Of(r).Queued).ToList();
            if (runs.Count == 0)
            {
                MessageBox.Show(this, "No run ticked: tick the ones to launch in the list, or “Run all”.", "Queue",
                                MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (!ReadyToRun(runs[0])) return;
            var findings = new List<Finding>();
            System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
            try
            {
                foreach (var run in runs)
                    findings.AddRange(RunValidationWindow.Findings(run, _bench).Select(f => f with { What = $"{run.Name} · {f.What}" }));
            }
            finally { System.Windows.Input.Mouse.OverrideCursor = null; }
            if (!RunValidationWindow.Ask(this, runs.Count == 1 ? runs[0].Name : $"the queue ({runs.Count} runs)", findings, GoTo)) return;

            foreach (var mark in Runs.Items.Select(_queue.Of)) mark.State = "";
            foreach (var run in runs) _queue.Of(run).State = "waiting";
            _queueRunning = true;
            try
            {
                for (int i = 0; i < runs.Count; i++)
                {
                    var run = runs[i];
                    var mark = _queue.Of(run);
                    mark.State = $"running ({i + 1}/{runs.Count})";
                    bool went = await _engine.Run(run, _bench.ShippedFolder, _bench.ComponentsLocation);
                    mark.State = !went ? "failed — see its log" : _engine.Stopped ? "stopped" : "done";
                    if (went && _engine.Stopped)
                    {
                        foreach (var rest in runs.Skip(i + 1)) _queue.Of(rest).State = "not run (queue stopped)";
                        break;
                    }
                }
            }
            finally { _queueRunning = false; }
        }
        private bool _listing;

        private static RunFile Runs => ProjectFile.This?.FileContainer?.RunFile;

        /// <summary>The project's items this window edits and “Save” writes, by what they are.</summary>
        private static readonly (string Id, string Title)[] EditedFiles =
        {
            (FileContainer.RunID, "runs"),
            (FileContainer.NonVarietyID, "species"),
            (FileContainer.VarietyID, "variety"),
            (FileContainer.ManagementID, "management"),
            (FileContainer.SiteID, "site"),
            (FileContainer.SoilID, "soil"),
            (FileContainer.EnvirotypingID, "envirotyping"),
            (FileContainer.ObservationID, "observations"),
            (FileContainer.OptimizationID, "optimisations"),
            (FileContainer.GraphID, "graphs"),
        };

        private static IEnumerable<(string Id, string Title, IProjectDataFile File)> Modified()
        {
            var files = ProjectFile.This?.FileContainer;
            if (files == null) yield break;

            foreach (var (id, title) in EditedFiles)
            {
                IProjectDataFile file;
                try { file = files[id]; }
                catch (Exception) { continue; }
                if (file?.IsModified == true) yield return (id, title, file);
            }
        }

        private static bool RunsModified => Modified().Any();

        private void RefreshRuns()
        {
            var chosen = (RunList.SelectedItem as RunEntry)?.Run;
            var entries = Runs?.Items.Select(r => new RunEntry(r, _queue.Of(r))).ToList() ?? new List<RunEntry>();
            _listing = true;
            RunList.ItemsSource = entries;
            RunList.SelectedItem = entries.FirstOrDefault(e => e.Run == chosen);
            _listing = false;
            RunsChanged();
        }

        private string UniqueRunName(string wanted)
        {
            var names = Runs?.Items.Select(r => r.Name).ToHashSet() ?? new HashSet<string>();
            if (!names.Contains(wanted)) return wanted;
            for (int n = 2; ; n++)
                if (!names.Contains($"{wanted} ({n})")) return $"{wanted} ({n})";
        }

        private void Added(RunItem run)
        {
            Runs.Items.Add(run);
            Runs.IsModified = true;
            RefreshRuns();
            OpenRun(run);
            _listing = true;
            RunList.SelectedItem = ((IEnumerable<RunEntry>)RunList.ItemsSource).FirstOrDefault(e => e.Run == run);
            _listing = false;
        }

        /// <summary>A run with nothing in it yet: its screen says, field by field, what it still needs.</summary>
        private void NewRun(object sender, RoutedEventArgs e)
        {
            if (Runs == null) return;
            Added(new RunItem(UniqueRunName("new run")));
        }

        /// <summary>A copy of the run chosen — its values, its treatments, its outputs' settings — under another name.</summary>
        private void DuplicateRun(object sender, RoutedEventArgs e)
        {
            if (Runs == null || RunList.SelectedItem is not RunEntry { Run: var source }) return;
            var copy = (RunItem)CloneHelper.Clone((object)source);
            copy.Name = UniqueRunName(source.Name + " (copy)");
            Added(copy);
        }

        private void DeleteRun(object sender, RoutedEventArgs e)
        {
            if (Runs == null || RunList.SelectedItem is not RunEntry { Run: var run }) return;
            if (_engine.Running == run)
            {
                MessageBox.Show(this, $"“{run.Name}” is running: stop it first.", "Delete", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (MessageBox.Show(this, $"Delete the run “{run.Name}”? Its outputs stay on disk.", "Delete",
                                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            if (_runs.Remove(run, out var tab)) Documents.Items.Remove(tab);
            Runs.Items.Remove(run);
            Runs.IsModified = true;
            RefreshRuns();
        }

        /// <summary>The simulation already chosen, clicked again after its tab was closed: open again.</summary>
        private void RunClicked(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.OriginalSource is DependencyObject source && Ancestor<System.Windows.Controls.Primitives.ToggleButton>(source) != null) return;
            if ((e.OriginalSource as FrameworkElement)?.DataContext is RunEntry entry && entry == RunList.SelectedItem) OpenRun(entry.Run);
        }

        private void RunSelected(object sender, SelectionChangedEventArgs e)
        {
            DuplicateRunItem.IsEnabled = DeleteRunItem.IsEnabled = RunList.SelectedItem is RunEntry;
            if (!_listing && RunList.SelectedItem is RunEntry entry) OpenRun(entry.Run);
        }

        // ------------------------------------------------------------------ what the sidebar offers, when it applies

        private List<string> _unsavedFiles = new();

        /// <summary>Save, and what it would write, only when something is modified: the files of the project, the model's components.</summary>
        private void ShowUnsaved()
        {
            var unsaved = _unsavedFiles.ToList();
            if (_bench.Dirty) unsaved.Add("components");
            bool any = unsaved.Count > 0;
            SaveButton.Visibility = RailSave.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            UnsavedText.Text = any ? "Unsaved: " + string.Join(", ", unsaved) : "";
            UnsavedText.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>The Run button under the runs: there only with runs ticked, saying how many.</summary>
        private void ShowTicked()
        {
            int ticked = Runs?.Items.Count(r => _queue.Of(r).Queued) ?? 0;
            RunTicked.Visibility = ticked > 0 ? Visibility.Visible : Visibility.Collapsed;
            RunTickedText.Text = ticked == 1 ? "Run 1" : $"Run {ticked}";
            DuplicateRunItem.IsEnabled = DeleteRunItem.IsEnabled = RunList.SelectedItem is RunEntry;
        }

        /// <summary>A run, in a tab of its own. Closing hides it: its journal is still there when it reopens.</summary>
        private void OpenRun(RunItem run)
        {
            if (!_runs.TryGetValue(run, out var tab))
            {
                tab = Closable(run.Name, null, () =>
                {
                    Hide(_runs[run]);
                    _listing = true;
                    RunList.SelectedItem = null;
                    _listing = false;
                }, run);
                _runs[run] = tab;
                run.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == "Name") Dispatcher.BeginInvoke(new Action(RefreshRuns));
                };
                ShowDocument(tab);
                FillLater(tab, () => new RunDocument(run, _engine, new RunContext(Launch, RunsChanged, ShowResults, _bench.ComponentsLocation) { Open = GoTo }));
                return;
            }

            ShowDocument(tab);
        }

        private void Hide(TabItem tab)
        {
            tab.Visibility = Visibility.Collapsed;
            if (Documents.SelectedItem == tab)
                Documents.SelectedItem = Documents.Items.OfType<TabItem>().FirstOrDefault(t => t.Visibility == Visibility.Visible);
        }

        /// <summary>
        /// Runs a run. The run reads the registry and the .model.xml from disk, so unsaved component edits are
        /// offered for saving first; the run's own values are read where they are, in memory.
        /// </summary>
        private async Task Launch(RunItem run)
        {
            if (!ReadyToRun(run)) return;

            // what the run will meet, treatment by treatment — items, parameters, weather, RunIDs, warnings
            List<Finding> findings;
            System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
            try { findings = RunValidationWindow.Findings(run, _bench); }
            finally { System.Windows.Input.Mouse.OverrideCursor = null; }
            if (!RunValidationWindow.Ask(this, run.Name, findings, GoTo)) return;

            await _engine.Run(run, _bench.ShippedFolder, _bench.ComponentsLocation);
        }

        /// <summary>
        /// A component has replaced its variant: the same renaming applied to the rest of its family — « Maize » to
        /// « MaizeV2 », « .ArbitratedFirst » added — offered in one window, so that a variant is not left half put in.
        /// </summary>
        private void OfferFamily(ComponentEdit chosen, IReadOnlyList<ComponentEdit> replaced)
        {
            var registry = _bench.Edits.Select(e => e.Declaration).ToList();
            foreach (var old in replaced)
            {
                var changes = ComponentVariants.Family(old.Name, chosen.Name, registry, _bench.ActiveComponents.ToList(), _bench.SpeciesFilter,
                                                     replaced.Select(r => r.Name));
                if (changes.Count == 0) continue;
                var kept = FamilyWindow.Ask(this, old.Name, chosen.Name, changes);
                if (kept == null || kept.Count == 0) return;
                _bench.Apply(kept.Where(c => c.On != null).Select(c => c.On), kept.Where(c => c.Off != null).Select(c => c.Off));
                return;
            }
        }

        /// <summary>An item of a project file, opened where it is edited: the parameters' page, or the file's own editor.</summary>
        private void GoTo(string fileId, string item)
        {
            if (fileId == null) return;
            if (ParameterBook.SpeciesFiles.Contains(fileId) || ParameterBook.VarietyFiles.Contains(fileId))
            {
                ShowDocument(ParametersTab);
                if (!string.IsNullOrWhiteSpace(item)) ParameterSheet.Choose(fileId, item);
                return;
            }

            var file = ((IEnumerable<ProjectNode>)ProjectTree.ItemsSource ?? Enumerable.Empty<ProjectNode>()).FirstOrDefault(n => n.FileId == fileId);
            if (file == null) return;
            OpenFile(string.IsNullOrWhiteSpace(item) ? file : new ProjectNode { Title = item, FileId = fileId, Path = file.Path, IsItem = true });
        }

        /// <summary>
        /// What a run needs before it starts, a single one or an optimisation's hundred: the components saved,
        /// since it reads them from disk, and every package it calls compiled.
        /// </summary>
        private bool ReadyToRun(RunItem run)
        {
            if (_bench.Dirty)
            {
                var answer = MessageBox.Show(
                    this,
                    "The components have unsaved changes, and the run reads the registry and the .model.xml from disk.\n\n"
                    + "Yes: save them, then run.\nNo: run with what is on disk.",
                    "Run “" + run.Name + "”", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (answer == MessageBoxResult.Cancel) return false;
                if (answer == MessageBoxResult.Yes && !SaveBench()) return false;
            }

            // a package rebuilt since it was read: read again, so that the run takes the new code
            PackageLibrary.Refresh();

            var missing = _bench.MissingPackages();
            if (missing.Count > 0)
            {
                MessageBox.Show(
                    this,
                    "These packages have not been built yet:\n\n    " + string.Join("\n    ", missing) + "\n\n"
                    + "They are in the solution, but nothing references them: Visual Studio builds them only if it has "
                    + "loaded them. Reload the solution (close it, then reopen it) then build it, or from the command line:\n\n"
                    + "    dotnet build Code/Mosaic.sln",
                    "Run “" + run.Name + "”", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            return true;
        }

        private void RunEnded(RunItem run, bool succeeded)
        {
            // what it wrote may be open: read it again
            foreach (var tab in _outputs.Values)
                switch (ContentOf(tab))
                {
                    case TableDocument table: table.Reload(); break;
                    case TextDocument textual: textual.Reload(); break;
                }

            if (ResultPanel.Visibility == Visibility.Visible) RefreshResults();
        }

        private void ShowEngine() =>
            RunStatus.Text = _engine.IsRunning ? $"▶  {_engine.Running.Name} — {_engine.State}" : "";

        private void RunsChanged()
        {
            if (BoardsSection.Visibility == Visibility.Visible) RefreshBoards();
            _unsavedFiles = Modified().Select(m => m.Title).ToList();
            ShowUnsaved();
            ShowTicked();
        }

        /// <summary>The runs and the parameter files this window edited, each written where it was read.</summary>
        private void SaveRuns()
        {
            if (RunsModified || ProjectFile.This?.FileContainer?.IsModified == true)
                try { ProjectFile.Save(ProjectFile.This.Path); }
                catch (Exception e)
                {
                    MessageBox.Show(this, "The project could not be saved:\n\n" + e.Message, "MOSAIC", MessageBoxButton.OK, MessageBoxImage.Error);
                }

            RunsChanged();
        }

        // ------------------------------------------------------------------ the outputs

        private readonly Dictionary<string, TabItem> _outputs = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _otherFolders = new();

        private int _resultLoads;
        private const string NoResultsText = "No outputs yet.";

        /// <summary>
        /// The outputs' tree, built aside — a run's folder can hold thousands of files, on a network share — and shown
        /// when ready; a later refresh wins over an earlier one still under way.
        /// </summary>
        private void RefreshResults(string expand = null)
        {
            int ticket = ++_resultLoads;
            var roots = ResultsExplorer.RunFolders();
            foreach (var folder in _otherFolders.Where(f => roots.All(r => !ResultsExplorer.Same(r.Folder, f))))
                roots.Add((Path.GetFileName(folder.TrimEnd('\\', '/')), folder));

            NoResults.Text = "Reading the output folders…";
            NoResults.Visibility = Visibility.Visible;
            System.Threading.Tasks.Task.Run(() =>
            {
                List<ResultNode> built;
                try { built = ResultsExplorer.Build(roots, expand); }
                catch (Exception) { built = new List<ResultNode>(); }
                Dispatcher.BeginInvoke(new Action(() => ShowResultTree(ticket, built)));
            });
        }

        private void ShowResultTree(int ticket, List<ResultNode> nodes)
        {
            if (ticket != _resultLoads) return;
            ResultTree.ItemsSource = nodes;
            NoResults.Text = NoResultsText;
            NoResults.Visibility = nodes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            RefreshBoards();
        }

        private void RefreshResultsClicked(object sender, RoutedEventArgs e) => RefreshResults();

        private void AddResultFolder(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "An outputs folder" };
            if (dialog.ShowDialog(this) != true) return;

            if (!_otherFolders.Any(f => ResultsExplorer.Same(f, dialog.FolderName))) _otherFolders.Add(dialog.FolderName);
            RefreshResults(dialog.FolderName);
        }

        /// <summary>A run's outputs: the Results space, its folder unfolded, its summary open.</summary>
        private void ShowResults(string folder)
        {
            if (!Directory.Exists(folder)) return;

            if (ResultsExplorer.RunFolders().All(r => !ResultsExplorer.Same(r.Folder, folder))
                && !_otherFolders.Any(f => ResultsExplorer.Same(f, folder)))
                _otherFolders.Add(folder);

            Reveal("Results");
            RefreshResults(folder);
            if (ResultsExplorer.FirstFile(folder) is { } first) OpenOutput(first);
        }

        private void ResultNodeSelected(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (e.NewValue is ResultNode { IsFile: true } node) OpenOutput(node.Path);
        }

        /// <summary>The file already selected, clicked again after its tab was closed.</summary>
        private void ResultNodeClicked(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if ((e.OriginalSource as FrameworkElement)?.DataContext is ResultNode { IsFile: true } node
                && node == ResultTree.SelectedItem)
                OpenOutput(node.Path);
        }

        private void OpenOutput(string path)
        {
            if (!_outputs.TryGetValue(path, out var tab))
            {
                tab = Closable(Path.GetFileName(path), null, () =>
                {
                    Documents.Items.Remove(_outputs[path]);
                    _outputs.Remove(path);
                });
                tab.ToolTip = path;
                _outputs[path] = tab;
                ShowDocument(tab);
                // a page of outputs can be thousands of rows: the tab first, its table right after
                FillLater(tab, () =>
                    path.EndsWith(StepTrace.Extension, StringComparison.OrdinalIgnoreCase) ? new StepDocument(path)
                    : OutputTable.IsTable(path) ? new TableDocument(path)
                    : (object)new TextDocument(path));
                return;
            }

            ShowDocument(tab);
        }

        /// <summary>A new tab with a close button; what closing does is the caller's.</summary>
        private TabItem Closable(string title, object content, Action close, object named = null)
        {
            var tab = new TabItem { Content = content };
            var header = new DockPanel();
            var button = new Button { Style = (Style)FindResource("DocumentClose") };
            button.Click += (_, _) => close();
            DockPanel.SetDock(button, Dock.Right);
            header.Children.Add(button);
            var text = new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center };
            if (named != null) text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Name") { Source = named });
            header.Children.Add(text);
            tab.Header = header;
            Documents.Items.Add(tab);
            return tab;
        }

        /// <summary>Another project is open: the runs' tabs held the last one's objects, the outputs its files.</summary>
        // ------------------------------------------------------------------ the tools

        private readonly Dictionary<string, TabItem> _tools = new();

        private void RunTool(string tool)
        {
            switch (tool)
            {
                case "Import":
                    OpenImport();
                    break;

                case "Move":
                    if (!File.Exists(_bench.ProjectPath))
                    {
                        MessageBox.Show(this, "Open a project first: the tool moves the parameters of its files.", "MOSAIC",
                                        MessageBoxButton.OK, MessageBoxImage.Information);
                        return;
                    }

                    OpenTool(tool, "Species ↔ variety", () => new ParameterMoveDocument(() =>
                    {
                        RunsChanged();
                        ParameterSheet.Invalidate();
                    }));
                    break;

                case "Cache":
                    // parsed weather lives as long as the process: MOSAIC runs in it, as the former application did
                    Mosaic.Simulation.Weather.Clear();
                    MessageBox.Show(this, "Weather cache cleared: the next run reads the weather files again.", "MOSAIC",
                                    MessageBoxButton.OK, MessageBoxImage.Information);
                    break;
            }
        }

        /// <summary>The import screen, from the tools or straight from the start window.</summary>
        private void OpenImport()
        {
            OpenTool("Import", "Import from ICASA", () => new ImportDocument(path =>
            {
                if (_engine.IsRunning || !SavedOrDiscarded()) return;
                OpenAt(path);
                Reveal("Project");
            }, () => _engine.IsRunning));
        }

        private void OpenTool(string key, string title, Func<FrameworkElement> make)
        {
            if (!_tools.TryGetValue(key, out var tab))
            {
                tab = Closable(title, make(), () =>
                {
                    Documents.Items.Remove(_tools[key]);
                    _tools.Remove(key);
                });
                _tools[key] = tab;
            }

            ShowDocument(tab);
        }

        private void ForgetRunsAndOutputs()
        {
            // the tools that read the project go with it; the import makes projects and stays
            foreach (var key in _tools.Keys.Where(k => k != "Import").ToList())
            {
                Documents.Items.Remove(_tools[key]);
                _tools.Remove(key);
            }

            foreach (var tab in _runs.Values.Concat(_outputs.Values).Concat(_files.Values).ToList()) Documents.Items.Remove(tab);
            _runs.Clear();
            _queue.Clear();
            _outputs.Clear();
            _files.Clear();
            _otherFolders.Clear();
            RunList.ItemsSource = null;
            ResultTree.ItemsSource = null;
            RunsChanged();
        }

        // ------------------------------------------------------------------ the messages

        private void ShowWarnings(object sender, RoutedEventArgs e) => ShowDocument(WarningsTab);

        /// <summary>The tabs of the model's insides, which only the modeler's mode shows.</summary>
        private static readonly string[] ModelerTabs = { "StepTab", "PackagesTab", "SpeciesTab", "CalendarsTab" };

        // ------------------------------------------------------------------ the modeller's library

        /// <summary>The library's menu: where it is, open it, choose another, write the project's model into it.</summary>
        private void LibraryClicked(object sender, RoutedEventArgs e)
        {
            var folder = Mosaic.Registry.ModelLibrary.Folder;
            var menu = new ContextMenu { PlacementTarget = LibraryButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
            menu.Items.Add(new MenuItem { Header = folder == null ? "No library" : folder, IsEnabled = false });
            menu.Items.Add(new Separator());

            var open = new MenuItem { Header = "Open the library folder", IsEnabled = folder != null };
            open.Click += (_, _) =>
            {
                System.IO.Directory.CreateDirectory(folder);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", folder) { UseShellExecute = true });
            };
            menu.Items.Add(open);

            var choose = new MenuItem { Header = "Choose the library folder…" };
            choose.Click += (_, _) =>
            {
                var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Your library: your models and components", InitialDirectory = folder ?? "" };
                if (dialog.ShowDialog(this) != true) return;
                UseLibrary(dialog.FolderName);
            };
            menu.Items.Add(choose);

            var none = new MenuItem { Header = "No library (the shipped models only)", IsEnabled = folder != null };
            none.Click += (_, _) => UseLibrary("");
            menu.Items.Add(none);

            menu.Items.Add(new Separator());
            var model = _bench.BaseModel ?? "";
            var save = new MenuItem
            {
                Header = model.Length > 0 ? $"Save the project's model as {model} of my library" : "Save the project's model into my library…",
                IsEnabled = folder != null && _bench.HasModel,
                ToolTip = "The model as this project runs it becomes your library's: written as what differs from the shipped model of that "
                          + "name, which it overrides; the project then starts from it.",
            };
            save.Click += (_, _) => SaveModelToLibrary(model);
            menu.Items.Add(save);
            var saveAs = new MenuItem { Header = "Save the project's model as a new model…", IsEnabled = save.IsEnabled };
            saveAs.Click += (_, _) => SaveModelToLibrary("");
            menu.Items.Add(saveAs);

            menu.IsOpen = true;
        }

        /// <summary>Another library: remembered, and the registry read again through it.</summary>
        private void UseLibrary(string folder)
        {
            if (!SavedOrDiscarded()) return;
            DesignSettings.SetLibrary(folder);
            Mosaic.Registry.ModelLibrary.Folder = folder;
            _bench.Revert();
            _bench.Say(folder.Length == 0 ? "No library: the shipped models and components only." : "Library: " + folder);
        }

        private void SaveModelToLibrary(string name)
        {
            if (name.Length == 0)
            {
                name = NameWindow.Ask(this, "New model", "The name of the model, in your library (a .model.xml):", "",
                                      n => n.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 ? "Not a file name." : null) ?? "";
                if (name.Trim().Length == 0) return;
            }
            var version = NameWindow.Ask(this, "Model version", "The version of the model (change it when its results change):",
                                         _bench.ModelVersion ?? "1.0",
                                         v => v.Trim().Length == 0 || v.Any(c => char.IsWhiteSpace(c) || c == '"' || c == '<' || c == '>' || c == '&')
                                             ? "Not a version." : null);
            if (version == null) return;
            if (_bench.SaveAsModel(name, version)) RefreshExplorer();
        }

        private void MoveComponentToLibrary(object sender, RoutedEventArgs e) => _bench.MoveToLibrary(_bench.SelectedEdit);

        private void RevertComponentToShipped(object sender, RoutedEventArgs e) => _bench.RevertToShipped(_bench.SelectedEdit);

        private void ModelerClicked(object sender, RoutedEventArgs e)
        {
            DesignSettings.Modeler = ModelerBox.IsChecked == true;
            DesignSettings.SetModelerMode(DesignSettings.Modeler);
            ApplyMode();
            RefreshExplorer();
            // the outputs' tree shows the model's traces in the modeler's mode only
            if (ResultPanel.Visibility == Visibility.Visible) RefreshResults();
        }

        /// <summary>
        /// What each mode shows. Out of the modeler's: the model's tabs, its list but for its parameters — sorted by
        /// process —, the messages and the components' count in the status bar.
        /// </summary>
        private void ApplyMode()
        {
            bool modeler = DesignSettings.Modeler;
            ModelerBox.IsChecked = modeler;
            // the model's registries, all of them: the modeler's. The parameters page stays a user's, by the project's
            // Parameters and the rail -- it is the project's varieties too
            RegistryEntry.Visibility = modeler ? Visibility.Visible : Visibility.Collapsed;
            RegistryItems.Visibility = modeler && RegistryChevron.Text != "\uE76C" ? Visibility.Visible : Visibility.Collapsed;
            foreach (var entry in NavItems.Children.OfType<Button>().Concat(RegistryItems.Children.OfType<Button>()))
                entry.Visibility = !modeler && ModelerTabs.Contains(entry.Tag as string) ? Visibility.Collapsed : Visibility.Visible;
            if (!modeler)
                foreach (var name in ModelerTabs)
                    if (FindName(name) is TabItem tab) Hide(tab);

            MessagesButton.Visibility = modeler ? Visibility.Visible : Visibility.Collapsed;
            LibraryButton.Visibility = modeler ? Visibility.Visible : Visibility.Collapsed;
            SummaryText.Visibility = modeler ? Visibility.Visible : Visibility.Collapsed;
            if (!modeler) PanelRow.Height = new GridLength(0);
            ParameterSheet.Invalidate();
        }

        private void TogglePanel(object sender, RoutedEventArgs e) =>
            PanelRow.Height = PanelRow.Height.Value > 0 ? new GridLength(0) : new GridLength(110);
    }
}
