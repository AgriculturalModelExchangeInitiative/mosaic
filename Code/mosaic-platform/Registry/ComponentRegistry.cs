using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

using Mosaic.Components;
using Mosaic.Orchestration;
using Mosaic.Project;

namespace Mosaic.Registry
{
    /// <summary>
    /// The components installed, whatever the project: what each package of the packages folder declares of itself
    /// (<c>&lt;Package&gt;.component.xml</c>), then the modeller's library. No list of them is written anywhere: a component is
    /// known because its package is there.
    ///
    /// <para><b>No order.</b> The step's order is derived from the links (<see cref="ComponentMap"/>); the order the
    /// packages are read in means nothing.</para>
    /// </summary>
    public sealed class ComponentRegistry
    {
        public List<ComponentDeclaration> Components { get; } = new();

        /// <summary>
        /// The components that still say when they run by an activation condition (<c>&lt;in key condition="true"&gt;</c>):
        /// refused before a run — a component runs in a window of the stage calendar (<see cref="StageWindow"/>), or every step.
        /// </summary>
        public List<string> Conditioned { get; } = new();

        // ------------------------------------------------------------------ the packages' branchements

        private readonly Dictionary<string, string> _packagePrints = new(System.StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The branchement of each package of <c>packages/</c>, its <c>&lt;Package&gt;.component.xml</c> — the one place it is
        /// written.
        /// </summary>
        private void ReadPackages()
        {
            foreach (var file in PackageFiles())
            {
                var path = Path.GetFullPath(file);
                XElement root;
                try { root = XDocument.Load(path).Root; }
                catch (System.Xml.XmlException e) { throw new InvalidDataException($"{Path.GetFileName(path)}: {e.Message}", e); }
                var declared = new ComponentRegistry();
                declared.Read(new XDocument(root.Name.LocalName == "component" ? new XElement("components", new XElement(root)) : root), path);
                var version = PackageVersion(path, root);
                foreach (var component in declared.Components)
                {
                    component.Package = Path.GetFileName(Path.GetDirectoryName(path));
                    component.PackageVersion = version;
                    Components.Add(component);
                }
                Conditioned.AddRange(declared.Conditioned);
                _packagePrints[path] = PackagePrint(path);
            }
        }

        /// <summary>
        /// A package's version: its CROP2ML <c>metadata.xml</c>'s (<c>&lt;Package version&gt;</c>), else its branchement's
        /// (<c>&lt;component version="1.0"&gt;</c>); null when neither says one.
        /// </summary>
        private static string PackageVersion(string branchement, XElement root) =>
            MetadataVersion(Path.GetDirectoryName(branchement)) ?? (((string)root.Attribute("version"))?.Trim() is { Length: > 0 } own ? own : null);

        private const string Metadata = "metadata.xml";

        /// <summary>The version a package's CROP2ML <c>metadata.xml</c> says; null without one.</summary>
        private static string MetadataVersion(string folder)
        {
            var metadata = Path.Combine(folder ?? "", Metadata);
            if (!File.Exists(metadata)) return null;
            try
            {
                var settings = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Ignore };
                using var reader = System.Xml.XmlReader.Create(metadata, settings);
                return ((string)XDocument.Load(reader).Root?.Attribute("version"))?.Trim() is { Length: > 0 } said ? said : null;
            }
            catch (System.Xml.XmlException) { return null; }
        }

        /// <summary>
        /// The version of the package in that folder, and whether MOSAIC may change it: not when its CROP2ML
        /// <c>metadata.xml</c> says it (MOSAIC does not write that file), nor without a branchement of its own.
        /// </summary>
        public static (string Version, bool Settable) VersionOf(string packageFolder)
        {
            if (packageFolder == null || !Directory.Exists(packageFolder)) return (null, false);
            if (File.Exists(Path.Combine(packageFolder, Metadata))) return (MetadataVersion(packageFolder), false);
            var branchements = Directory.GetFiles(packageFolder, "*.component.xml");
            if (branchements.Length != 1) return (null, false);
            try { return (((string)XDocument.Load(branchements[0]).Root?.Attribute("version"))?.Trim() is { Length: > 0 } v ? v : null, true); }
            catch (System.Xml.XmlException) { return (null, false); }
        }

        /// <summary>
        /// The version of the package in that folder changed, on the root of its branchement — the rest of the file as it
        /// was, to the byte. Refused for a package whose <c>metadata.xml</c> says it (<see cref="VersionOf"/>).
        /// </summary>
        public static void SetVersion(string packageFolder, string version)
        {
            version = (version ?? "").Trim();
            if (version.Length == 0 || version.Any(c => char.IsWhiteSpace(c) || c == '"' || c == '<' || c == '>' || c == '&'))
                throw new System.ArgumentException($"“{version}” is no version.");
            if (!VersionOf(packageFolder).Settable)
                throw new System.InvalidOperationException("its version is its CROP2ML metadata.xml's, which MOSAIC does not write.");
            var path = Directory.GetFiles(packageFolder, "*.component.xml")[0];
            var bytes = File.ReadAllBytes(path);
            bool mark = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
            var text = new System.Text.UTF8Encoding(false).GetString(bytes, mark ? 3 : 0, bytes.Length - (mark ? 3 : 0));
            var root = System.Text.RegularExpressions.Regex.Match(text, @"<(components|component)(\s[^>]*)?>");
            if (!root.Success) throw new InvalidDataException($"{Path.GetFileName(path)}: no <component> nor <components> root.");
            var tag = root.Value;
            var said = System.Text.RegularExpressions.Regex.Match(tag, @"\sversion\s*=\s*""[^""]*""");
            var written = said.Success
                ? tag.Remove(said.Index, said.Length).Insert(said.Index, $" version=\"{version}\"")
                : tag.Substring(0, tag.Length - 1).TrimEnd() + $" version=\"{version}\">";
            text = text.Remove(root.Index, root.Length).Insert(root.Index, written);
            SafeFile.WriteBytes(path, (mark ? new byte[] { 0xEF, 0xBB, 0xBF } : System.Array.Empty<byte>())
                                .Concat(new System.Text.UTF8Encoding(false).GetBytes(text)).ToArray());
        }

        /// <summary>The packages' branchements a registry reads (<see cref="ReadPackages"/>): what a cache of the step must watch.</summary>
        public static IEnumerable<string> PackageFiles()
        {
            var componentsFolder = PackageLibrary.Root();
            return componentsFolder == null || !Directory.Exists(componentsFolder)
                ? Enumerable.Empty<string>()
                : Directory.GetDirectories(componentsFolder).SelectMany(d => Directory.GetFiles(d, "*.component.xml")).OrderBy(f => f, System.StringComparer.OrdinalIgnoreCase);
        }

        private string PackagePrint(string path) => string.Join("\n", OfPackage(path).Select(Print));

        /// <summary>A package file's components — the shipped one of a component the library overrides: the package keeps it.</summary>
        private List<ComponentDeclaration> OfPackage(string path) =>
            Components.Select(m => string.Equals(FileOf(m), path, System.StringComparison.OrdinalIgnoreCase) ? m
                                : _shipped.TryGetValue(m.Name ?? "", out var s) && string.Equals(FileOf(s), path, System.StringComparison.OrdinalIgnoreCase) ? s
                                : null)
                   .Where(m => m != null).ToList();

        private static bool IsPackageFile(string file) =>
            Path.IsPathRooted(file) && file.EndsWith(".component.xml", System.StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// A package's component.xml written back as it was laid out — one component as the root, or several under &lt;components&gt; —
        /// with its header and its comments; only when one of its components changed.
        /// </summary>
        /// <summary>The packages whose branchement the last <see cref="Save"/> wrote: their folders.</summary>
        public List<string> PackagesWritten { get; } = new();

        private void SavePackage(string path)
        {
            var mine = OfPackage(path);
            if (_packagePrints.TryGetValue(path, out var print) && print == PackagePrint(path)) return;
            var previous = XmlCarry.Previous(path);
            var before = new XElement("components", previous?.Root == null ? null
                                                 : previous.Root.Name.LocalName == "component" ? new XElement(previous.Root) : previous.Root.Nodes());
            var written = InPlace(new XElement("components", mine.Select(WriteComponent)), before,
                                  e => (string)e.Attribute("name"), inner: true);
            XElement root = written;
            if (mine.Count == 1 && previous?.Root?.Name.LocalName != "components")
            {
                root = written.Elements("component").First();
                root.Remove();
            }
            // the package's version, said on the file's root, is the modeller's: kept
            if ((string)previous?.Root?.Attribute("version") is { } version && root.Attribute("version") == null)
                root.Add(new XAttribute("version", version));
            var document = new XDocument(new XDeclaration("1.0", "utf-8", null));
            // the file's header — what stands before its root — kept
            foreach (var node in previous?.Nodes().TakeWhile(n => n is not XElement) ?? Enumerable.Empty<XNode>())
                if (node is XComment comment) document.Add(new XComment(comment));
            document.Add(root);
            // as the file was: with or without its byte-order mark, its line ends
            var bytes = File.Exists(path) ? File.ReadAllBytes(path) : System.Array.Empty<byte>();
            bool mark = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
            bool crlf = bytes.Length == 0 || System.Array.IndexOf(bytes, (byte)'\r') >= 0;
            var settings = new System.Xml.XmlWriterSettings
            {
                Encoding = new System.Text.UTF8Encoding(mark), Indent = true, IndentChars = "  ", NewLineChars = crlf ? "\r\n" : "\n",
            };
            using (var stream = new MemoryStream())
            {
                using (var writer = System.Xml.XmlWriter.Create(stream, settings)) document.Save(writer);
                stream.Write(System.Text.Encoding.UTF8.GetBytes(settings.NewLineChars));
                SafeFile.WriteBytes(path, stream.ToArray());
            }
            PackagesWritten.Add(Path.GetDirectoryName(path));
            _packagePrints[path] = PackagePrint(path);
        }

        /// <summary>
        /// <paramref name="written"/>, with the comments of <paramref name="previous"/> where they stood: each before the element it
        /// stood before (matched by <paramref name="key"/>), those at the end at the end; a comment of an element removed goes with
        /// it. Hand-written files keep their notes beside what they annotate, where <see cref="XmlCarry"/> would gather them.
        /// </summary>
        private static XElement InPlace(XElement written, XElement previous, System.Func<XElement, string> key, bool inner)
        {
            if (previous == null) return written;
            var before = new Dictionary<string, List<XComment>>(System.StringComparer.Ordinal);
            var olds = new Dictionary<string, XElement>(System.StringComparer.Ordinal);
            var pending = new List<XComment>();
            foreach (var node in previous.Nodes())
            {
                if (node is XComment comment) { pending.Add(comment); continue; }
                if (node is not XElement element) continue;
                var k = key(element);
                if (!before.ContainsKey(k)) { before[k] = pending; olds[k] = element; }
                pending = new List<XComment>();
            }
            var merged = new XElement(written.Name, written.Attributes());
            foreach (var element in written.Elements())
            {
                var k = key(element);
                if (before.Remove(k, out var comments)) foreach (var c in comments) merged.Add(new XComment(c));
                // a component: its entries in place too
                merged.Add(inner && olds.TryGetValue(k, out var old) ? InPlace(element, old, EntryKey, inner: false) : new XElement(element));
            }
            foreach (var c in pending) merged.Add(new XComment(c));
            return merged;
        }

        /// <summary>An entry of a component, by what it names: an input's key, an output's, a parameter's name, the window.</summary>
        private static string EntryKey(XElement e) =>
            e.Name.LocalName + "|" + ((string)e.Attribute("key") ?? (string)e.Attribute("name") ?? (string)e.Attribute("var") ?? "")
            + "|" + ((string)e.Attribute("var") ?? "");

        /// <summary>The modeller's library's components file, written back with its components; null without a library.</summary>
        public string LibraryFile { get; private set; }

        /// <summary>
        /// Installed, the shipped registry is the application's: <see cref="Save"/> writes the library alone, and a shipped
        /// component changed goes into it (<see cref="ToLibrary"/>).
        /// </summary>
        public bool ShippedReadOnly { get; set; }

        private readonly Dictionary<string, ComponentDeclaration> _shipped = new(System.StringComparer.Ordinal);

        /// <summary>The shipped components the library overrides, by name: what “Revert to shipped” brings back.</summary>
        public IReadOnlyDictionary<string, ComponentDeclaration> Shipped => _shipped;

        /// <summary>Whether a component is the library's: overriding a shipped one (<see cref="Shipped"/>), or the modeller's own.</summary>
        public bool IsInLibrary(ComponentDeclaration component) =>
            LibraryFile != null && string.Equals(FileOf(component), LibraryFile, System.StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// A component into the library: written there from now on, the shipped one of its name kept to go back to. False
        /// without a library.
        /// </summary>
        public bool ToLibrary(ComponentDeclaration component)
        {
            if (LibraryFile == null || component == null) return false;
            if (IsInLibrary(component)) return true;
            if (!string.IsNullOrWhiteSpace(component.Name) && !_shipped.ContainsKey(component.Name))
                _shipped[component.Name] = Copy(component);
            component.RegistryFile = LibraryFile;
            return true;
        }

        /// <summary>The library's version of a component dropped: the shipped one of its name takes its place again. Null when there is none.</summary>
        public ComponentDeclaration RevertToShipped(string name)
        {
            if (name == null || !_shipped.TryGetValue(name, out var shipped)) return null;
            int at = Components.FindIndex(m => m.Name == name);
            if (at >= 0) Components[at] = shipped;
            _shipped.Remove(name);
            return shipped;
        }

        /// <summary>The XML of one component as the registry writes it: what a copy is made of, what a change is told by.</summary>
        public static string Print(ComponentDeclaration component) => WriteComponent(component).ToString();

        private static ComponentDeclaration Copy(ComponentDeclaration component)
        {
            var copy = new ComponentRegistry();
            copy.Read(new XDocument(new XElement("components", WriteComponent(component))), component.RegistryFile);
            var made = copy.Components.Single();
            made.Category = component.Category;
            made.Implements = component.Implements;
            made.Package = component.Package;
            return made;
        }

        public static ComponentRegistry Load() => Load(ModelLibrary.ComponentsFile);

        /// <summary>
        /// The installed packages, then the modeller's library (<see cref="ModelLibrary"/>): a component of the library takes the
        /// place of the shipped component of that name — kept in <see cref="Shipped"/>, to go back to —, the others are added.
        /// Their categories are not read here: a run needs none (<see cref="PackageCategories"/>).
        /// </summary>
        public static ComponentRegistry Load(string library)
        {
            var catalogue = new ComponentRegistry();
            catalogue.ReadPackages();
            if (!string.IsNullOrWhiteSpace(library))
            {
                catalogue.LibraryFile = Path.GetFullPath(library);
                if (File.Exists(library))
                {
                    var mine = new ComponentRegistry();
                    mine.Read(library, catalogue.LibraryFile);
                    foreach (var component in mine.Components)
                    {
                        int at = catalogue.Components.FindIndex(m => m.Name == component.Name);
                        if (at < 0) { catalogue.Components.Add(component); continue; }
                        catalogue._shipped[component.Name] = catalogue.Components[at];
                        component.Package = catalogue.Components[at].Package;
                        catalogue.Components[at] = component;
                    }
                    catalogue.Conditioned.AddRange(mine.Conditioned);
                }
            }
            return catalogue;
        }

        /// <summary>
        /// The components of a declaration that is no file of the registry — the simulation's own steps, which the model
        /// carries in itself (Simulation/Management): read as the registry's are, kept apart from it.
        /// </summary>
        public static ComponentRegistry Of(XDocument document)
        {
            var catalogue = new ComponentRegistry();
            catalogue.Read(document, null);
            return catalogue;
        }

        private void Read(string path, string registryFile) => Read(XDocument.Load(path), registryFile);

        private void Read(XDocument document, string registryFile)
        {
            if (document.Root != null && (document.Root.Name.LocalName != "components" || document.Root.Elements("module").Any()))
                throw new InvalidDataException($"{registryFile}: its root is <{document.Root.Name.LocalName}>, where <component>, or <components> holding several, is expected.");
            foreach (var element in document.Root?.Elements("component")
                                    ?? Enumerable.Empty<XElement>())
            {
                var component = new ComponentDeclaration
                {
                    Name = (string)element.Attribute("name") ?? "",
                    PackageComponent = (string)element.Attribute("component") ?? "",
                    Method = (string)element.Attribute("method") ?? ComponentDeclaration.DefaultMethod,
                    Unit = string.IsNullOrWhiteSpace((string)element.Attribute("unit")) ? null : ((string)element.Attribute("unit")).Trim(),
                    Category = (string)element.Attribute("category") ?? "",
                    Step = string.IsNullOrWhiteSpace((string)element.Attribute("step")) ? null : ((string)element.Attribute("step")).Trim(),
                    RegistryFile = registryFile,
                };

                component.Inputs.AddRange(StageWindow.Read(element.Element("window")));
                if (element.Elements("in").Any(i => (bool?)i.Attribute("condition") ?? false)) Conditioned.Add(component.Name);
                component.Inputs.AddRange(element.Elements("in").Select(ReadInput)
                    .Where(i => !string.IsNullOrWhiteSpace(i.Key) || i.IsConstant || i.ByStep));
                foreach (var output in element.Elements("out"))
                {
                    var key = (string)output.Attribute("key");
                    if (string.IsNullOrWhiteSpace(key)) continue;

                    component.Outputs.Add(key);
                    var variable = (string)output.Attribute("var");
                    if (!string.IsNullOrWhiteSpace(variable)) component.OutputVariables[key] = variable;
                    string unit = ((string)output.Attribute("unit") ?? "").Trim(), description = ((string)output.Attribute("description") ?? "").Trim();
                    if (unit.Length > 0 || description.Length > 0) component.OutputDefinitions[key] = (unit, description);
                    if (Mosaic.Checks.MatterEntry.Read(output) is { } matter) component.Matters[key] = matter;
                }
                component.Parameters.AddRange(element.Elements("param")
                    .Where(p => !string.IsNullOrWhiteSpace((string)p.Attribute("name")))
                    .Select(ReadParameter));
                foreach (var said in element.Elements("option"))
                {
                    var (option, problem) = OptionDeclaration.Read(said);
                    if (option != null) component.Options.Add(option);
                    if (problem != null) component.OptionProblems.Add($"{component.Name}: {problem}");
                }
                // a CROP2ML package says the states it carries (its X_t1): what a registry says of them is not read
                var layout = PackageUnits.Of(component.PackageComponent);
                if (layout.Units.Count > 0) component.Carries.AddRange(layout.CarriedFromPreviousStep);
                else
                    component.Carries.AddRange(element.Elements("carry")
                        .Where(c => !string.IsNullOrWhiteSpace((string)c.Attribute("var")))
                        .Select(c => new ComponentCarry(((string)c.Attribute("var")).Trim(), (bool?)c.Attribute("copy") ?? false)));
                component.ProbeShares.AddRange(element.Elements("probes")
                    .Where(p => !string.IsNullOrWhiteSpace((string)p.Attribute("list")) && !string.IsNullOrWhiteSpace((string)p.Attribute("entry")))
                    .Select(p => new ComponentProbeShare(((string)p.Attribute("list")).Trim(), ((string)p.Attribute("entry")).Trim())));
                component.ProbeResets.AddRange(element.Elements("probes")
                    .Where(p => !string.IsNullOrWhiteSpace((string)p.Attribute("reset")))
                    .Select(p => new ComponentProbeReset(((string)p.Attribute("reset")).Trim())));

                Components.Add(component);
            }
        }

        /// <summary>The attributes this catalogue reads and writes, on a component or its entries: the others are carried as they were.</summary>
        private static readonly HashSet<string> KnownAttributes = new(System.StringComparer.Ordinal)
        {
            "component", "condition", "copy", "divisor", "factor", "field", "file", "category", "init", "item", "key",
            "method", "name", "offset", "optional", "project", "scale", "value", "var", "yesterday", "day",
            "until", "step", "aggregate", "when", "unit", "description", "default", "list", "entry", "reset",
        };

        private static readonly HashSet<string> KnownChildren = new(System.StringComparer.Ordinal) { "window", "in", "out", "param", "option", "carry", "probes" };

        /// <summary>The names declared more than once, in one file or across them.</summary>
        public IEnumerable<string> Duplicates =>
            Components.Select(m => m.Name).GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key);

        /// <summary>
        /// A component that has no file yet gets one: its package's branchement when it calls an installed package, else the
        /// modeller's library.
        /// </summary>
        public void GiveHomes()
        {
            foreach (var component in Components.Where(m => FileOf(m).Length == 0))
            {
                var package = (component.PackageComponent ?? "").Trim();
                var folder = package.Length == 0 || ShippedReadOnly || PackageLibrary.Root() is not { } root ? null : Path.Combine(root, package);
                if (folder != null && Directory.Exists(folder))
                {
                    component.Package = package;
                    component.RegistryFile = Path.GetFullPath(Path.Combine(folder, package + ".component.xml"));
                }
                else
                    component.RegistryFile = LibraryFile ?? throw new System.InvalidOperationException(
                        $"“{component.Name}” calls no installed package, and there is no library to write it into.");
            }
        }

        /// <summary>Every file written back with its own components: each package's branchement, and the library.</summary>
        public void Save()
        {
            GiveHomes();
            // the files together, or none: one written without the others would split a component from its links
            PackagesWritten.Clear();
            using var transaction = SafeFile.Begin();
            foreach (var file in FileNames())
            {
                bool library = string.Equals(file, LibraryFile, System.StringComparison.OrdinalIgnoreCase);
                // installed, the packages are the application's: only the library is written
                if (ShippedReadOnly && !library) continue;
                if (!library) { SavePackage(file); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(file) ?? "");
                var document = Document(Components.Where(m => FileOf(m) == file));
                // what was added by hand — a comment, an attribute the catalogue does not read — stays
                XmlCarry.Carry(document.Root, XmlCarry.Previous(file)?.Root, "component", e => (string)e.Attribute("name"),
                               KnownAttributes, KnownChildren, new HashSet<string>(System.StringComparer.Ordinal) { "composite" });
                SafeFile.Save(document, file);
            }
            transaction.Commit();
        }

        /// <summary>
        /// What <see cref="Save"/> would write, as one text: compared with the one taken when the files were read, it
        /// says whether there is anything to write at all — a registry saved untouched would overwrite a newer one.
        /// </summary>
        public string Fingerprint() =>
            string.Join("", FileNames().Select(f => f + "" + (IsPackageFile(f) ? PackagePrint(f)
                : Document(Components.Where(m => FileOf(m) == f)).ToString())));

        private static string FileOf(ComponentDeclaration m) => string.IsNullOrWhiteSpace(m.RegistryFile) ? "" : m.RegistryFile.Trim();

        /// <summary>The files its components came from, those emptied since included, the library when there is one.</summary>
        private IEnumerable<string> FileNames() =>
            _packagePrints.Keys.Concat(File.Exists(LibraryFile) ? new[] { LibraryFile } : System.Array.Empty<string>())
                          .Concat(Components.Select(FileOf)).Distinct(System.StringComparer.OrdinalIgnoreCase).ToList();

        private static XDocument Document(IEnumerable<ComponentDeclaration> components)
        {
            return new XDocument(
                new XElement("components",
                    new XComment(
                        " The modeller's components. "
                        + "Each calls a package once a step, by its "
                        + "Estimate method unless said otherwise, and reads and writes variables of the "
                        + "kiosk. An input marked yesterday reads the previous step's value; window says on which "
                        + "window of the stage calendar the component runs (from a stage, until another; sowing = "
                        + "the crop in the ground), none: every step of the simulation. The order of the "
                        + "step is derived from the inputs of the step. var names the package variable "
                        + "an input feeds or an output publishes (x, s1.x, a.b, x[i]); item, factor, divisor and "
                        + "offset are the link's transformation (an item, then factor × value ÷ divisor + "
                        + "offset); an input marked init is read once, for the package's Init; an "
                        + "input without key but with value is a component constant; an input marked crosses reads, by "
                        + "declaring it, the intermediate state of another group's stock; carry carries "
                        + "each morning a variable of this step's state into the previous step's (s1), "
                        + "copy to give it its own copy. "
                        + "Written by the Components screen. "),
                    components.Select(WriteComponent)));
        }

        private static XElement WriteComponent(ComponentDeclaration component) => new XElement(
            "component",
            new XAttribute("name", component.Name ?? ""),
            new XAttribute("component", component.PackageComponent ?? ""),
            component.MethodOrDefault == ComponentDeclaration.DefaultMethod
                ? null
                : new XAttribute("method", component.MethodOrDefault),
            string.IsNullOrWhiteSpace(component.Unit) ? null : new XAttribute("unit", component.Unit),
            string.IsNullOrWhiteSpace(component.Step) ? null : new XAttribute("step", component.Step),
            StageWindow.Write(component.Inputs, out var unwindowed),
            component.Inputs.Where(i => !i.Condition || unwindowed.Contains(i)).Select(i => new XElement(
                "in",
                i.IsConstant ? null : new XAttribute("key", i.Key),
                string.IsNullOrWhiteSpace(i.Var) ? null : new XAttribute("var", i.Var),
                i.Value == null ? null : new XAttribute("value", i.Value),
                i.Project == null ? null : new XAttribute("project", i.Project),
                WriteTransform(i.Link),
                i.PreviousStep ? new XAttribute("yesterday", "true") : null,
                i.Init ? new XAttribute("init", "true") : null,
                i.Condition ? new XAttribute("condition", "true") : null,
                string.IsNullOrWhiteSpace(i.Until) ? null : new XAttribute("until", i.Until),
                string.IsNullOrWhiteSpace(i.When) ? null : new XAttribute("when", i.When),
                i.ByStep ? new XAttribute("day", "true") : null,
                i.Default == null ? null : new XAttribute("default", i.Default))),
            component.Outputs.Select(k => new XElement(
                "out",
                new XAttribute("key", k),
                component.OutputVariables.TryGetValue(k, out var variable) ? new XAttribute("var", variable) : null,
                component.OutputDefinitions.TryGetValue(k, out var said) && said.Unit.Length > 0 ? new XAttribute("unit", said.Unit) : null,
                said.Description?.Length > 0 ? new XAttribute("description", said.Description) : null,
                component.Matters.TryGetValue(k, out var matter) ? matter.Attributes() : null)),
            component.Parameters.Select(WriteParameter),
            component.Options.Select(o => new XElement(o.Element)),
            (PackageUnits.Of(component.PackageComponent).Units.Count > 0 ? Enumerable.Empty<ComponentCarry>() : component.Carries).Select(c => new XElement(
                "carry",
                new XAttribute("var", c.Var),
                c.Copy ? new XAttribute("copy", "true") : null)),
            component.ProbeShares.Select(p => new XElement("probes", new XAttribute("list", p.List), new XAttribute("entry", p.Entry))),
            component.ProbeResets.Select(p => new XElement("probes", new XAttribute("reset", p.Var))));

        /// <summary>
        /// <c>&lt;param name="X"/&gt;</c> reads X from the parameter files, <c>file="Y"</c> reads Y
        /// instead, <c>project="management.sowing.density"</c> reads a definition of the project, <c>value="0"</c>
        /// is a constant of the component; <c>factor</c> and <c>offset</c> convert whichever it is.
        /// <c>optional="true"</c>: a file parameter the files may not carry, NaN when they do not — a
        /// configuration that does not use it need not provide it.
        /// </summary>
        internal static ComponentParameter ReadParameter(XElement element)
        {
            var name = (string)element.Attribute("name");
            var value = (string)element.Attribute("value");
            var project = (string)element.Attribute("project");
            var transform = ReadTransform(element);
            var optional = (bool?)element.Attribute("optional") ?? false;
            var byStep = (bool?)element.Attribute("day") ?? false;

            var parameter = value != null ? new ComponentParameter(name, ParameterSource.Constant, value, transform, false, byStep)
                 : project != null ? new ComponentParameter(name, ParameterSource.Project, project, transform, false, byStep)
                 : new ComponentParameter(name, ParameterSource.File, (string)element.Attribute("file"), transform, optional, byStep);
            return parameter with { Unit = (string)element.Attribute("unit") ?? "", Description = (string)element.Attribute("description") ?? "" };
        }

        /// <summary>An entry of a component: <c>&lt;in key var the previous step …/&gt;</c>, as the registry or a step writes it.</summary>
        internal static ComponentInput ReadInput(XElement i) => new(
            (string)i.Attribute("key") ?? "",
            (bool?)i.Attribute("yesterday") ?? false,
            (bool?)i.Attribute("condition") ?? false,
            (string)i.Attribute("var"),
            (string)i.Attribute("value"),
            ReadTransform(i),
            (bool?)i.Attribute("init") ?? false,
            (string)i.Attribute("project"),
            (bool?)i.Attribute("day") ?? false,
            (string)i.Attribute("until"),
            (string)i.Attribute("when"),
            Default: (string)i.Attribute("default"));

        private static XElement WriteParameter(ComponentParameter parameter) => new XElement(
            "param",
            new XAttribute("name", parameter.Name),
            parameter.Source switch
            {
                ParameterSource.Constant => new XAttribute("value", parameter.Reference ?? ""),
                ParameterSource.Project => new XAttribute("project", parameter.Reference ?? ""),
                _ => parameter.FileName == parameter.Name ? null : new XAttribute("file", parameter.FileName),
            },
            parameter.Optional ? new XAttribute("optional", "true") : null,
            parameter.ByStep ? new XAttribute("day", "true") : null,
            WriteTransform(parameter.Link),
            parameter.Unit.Length > 0 ? new XAttribute("unit", parameter.Unit) : null,
            parameter.Description.Length > 0 ? new XAttribute("description", parameter.Description) : null);

        /// <summary>
        /// <c>field</c>, <c>item</c>, <c>factor</c>, <c>divisor</c>, <c>offset</c>: what the link does to the value, a
        /// record's column then SSP's index and linear transformation (factor × value ÷ divisor + offset). An older <c>scale</c> is read as
        /// the factor.
        /// </summary>
        private static LinkTransform ReadTransform(XElement element)
        {
            var transform = new LinkTransform(
                (int?)element.Attribute("item"),
                (double?)element.Attribute("factor") ?? (double?)element.Attribute("scale"),
                (double?)element.Attribute("offset"),
                (string)element.Attribute("field"),
                (double?)element.Attribute("divisor"),
                string.IsNullOrWhiteSpace((string)element.Attribute("aggregate")) ? null : ((string)element.Attribute("aggregate")).Trim().ToLowerInvariant());
            return transform.IsNone ? null : transform;
        }

        private static object[] WriteTransform(LinkTransform transform) => new object[]
        {
            transform.Field is string field ? new XAttribute("field", field) : null,
            transform.Item is int item ? new XAttribute("item", item) : null,
            transform.Aggregate is string aggregate ? new XAttribute("aggregate", aggregate) : null,
            transform.Factor is double factor ? new XAttribute("factor", factor) : null,
            transform.Divisor is double divisor ? new XAttribute("divisor", divisor) : null,
            transform.Offset is double offset ? new XAttribute("offset", offset) : null,
        };
    }
}
