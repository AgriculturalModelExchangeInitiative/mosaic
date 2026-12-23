using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Mosaic.Orchestration;

namespace Mosaic.Registry
{
    /// <summary>
    /// The species: those the platform knows (<c>registry/species.txt</c>: the name a management and a model say, the label,
    /// the ICASA crop codes), and, read with a model, those it grows and how (<c>&lt;grows species&gt;</c> in its .model.xml:
    /// whether the ICASA import can write it, the stage calendar of a simulation that chooses none, the
    /// irrigation window of a new management). The registry lists; the model chooses and implements. What used to be asked
    /// with <c>isMaize</c> is asked here.
    ///
    /// <para>Read with a model, the species are the model's, in its order: the first is the one of a project that does not
    /// say its own. Read without one (<see cref="Platform"/>), they are the registry's, with no calendar nor window. A
    /// species not there is none: <see cref="Of"/> answers null, and the caller says so.</para>
    /// </summary>
    public sealed class SpeciesRegistry
    {
        public const string FileName = "species.txt";

        /// <summary>The contract the registry's file follows (<see cref="RegistryText"/>).</summary>
        public const string Contract = "species 1";

        public sealed record Crop(string Name, string Label, string Icasa, bool Import)
        {
            /// <summary>Whether a model grows it: read without one, a species is only known.</summary>
            public bool Grown { get; init; }

            /// <summary>The stage calendar of a simulation that chooses none (the model's calendars).</summary>
            public string Calendar { get; init; } = "";

            /// <summary>The stages a new management's automatic irrigation window spans, in that calendar's words.</summary>
            public string IrrigationStart { get; init; } = "";
            public string IrrigationEnd { get; init; } = "";

            public override string ToString() => Label;
        }

        private readonly List<Crop> _crops = new();

        public IReadOnlyList<Crop> Crops => _crops;

        /// <summary>The platform's file the species come from.</summary>
        public string Path { get; private set; } = "";

        /// <summary>The model whose species these are; null when read without one.</summary>
        public string ModelFile { get; private set; }

        // the registry's species, as its file says them, whatever the model grows
        private readonly List<(string Name, string Label, string Icasa)> _known = new();

        /// <summary>Whether the registry knows a species of that name (any case), grown or not.</summary>
        public bool Knows(string name) => _known.Any(k => string.Equals(k.Name, (name ?? "").Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>The species of a project that does not say its own.</summary>
        public Crop First => _crops.FirstOrDefault();

        /// <summary>The species of that name (any case); null when the registry has none.</summary>
        public Crop Of(string name) =>
            _crops.FirstOrDefault(c => string.Equals(c.Name, (name ?? "").Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>Why a crop cannot be simulated: what the registry does not know, or what the model does not grow.</summary>
        public string Refusal(string name) =>
            !string.IsNullOrWhiteSpace(name) && !Knows(name)
                ? $"it sows “{name}”, a species the species registry does not know ({Path})."
                : (string.IsNullOrWhiteSpace(name) ? "it names no species, and the model grows " : $"it sows “{name}”, and the model grows ")
                  + (_crops.Count == 0 ? "none" : "only " + string.Join(", ", _crops.Select(c => c.Name)))
                  + $" (<grows> of {(ModelFile == null ? "its .model.xml" : System.IO.Path.GetFileName(ModelFile))}).";

        /// <summary>The species an ICASA crop code names (<c>WH</c>, <c>WHT</c>, <c>MZ</c>, <c>MAZ</c>…: the registry's prefixes); null when none.</summary>
        public Crop OfIcasa(string code) =>
            _crops.FirstOrDefault(c => c.Icasa.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                                          .Any(prefix => (code ?? "").Trim().StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));

        // ================================================================== written: the registry's line, the model's <grows>

        /// <summary>
        /// A species' attributes written back: its label and its ICASA codes in the registry, the rest in the model's
        /// <c>&lt;grows&gt;</c> when read with one. Its name is the key the managements and the models say it by: not changed here.
        /// </summary>
        public static void Update(SpeciesRegistry registry, Crop crop)
        {
            int at = registry._known.FindIndex(k => string.Equals(k.Name, crop.Name, StringComparison.Ordinal));
            if (at < 0) throw new InvalidOperationException($"The species registry has no species “{crop.Name}”.");
            var known = registry._known.ToList();
            known[at] = (crop.Name, crop.Label, crop.Icasa);
            WriteRegistry(registry.Path, known);
            if (registry.ModelFile != null) WriteGrows(registry.ModelFile, crop);
        }

        /// <summary>A new species, after the last: in the registry, and grown by the model when read with one.</summary>
        public static void Add(SpeciesRegistry registry, Crop crop)
        {
            if (registry._crops.Any(c => string.Equals(c.Name, crop.Name, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"There is already a species “{crop.Name}”.");
            if (!registry.Knows(crop.Name)) WriteRegistry(registry.Path, registry._known.Append((crop.Name, crop.Label, crop.Icasa)).ToList());
            if (registry.ModelFile != null) WriteGrows(registry.ModelFile, crop);
        }

        /// <summary>
        /// A species taken out: the model stops growing it when read with one (its registry entry stays, for the other models);
        /// out of the registry otherwise.
        /// </summary>
        public static void Remove(SpeciesRegistry registry, string name)
        {
            if (registry.ModelFile == null)
            {
                if (!registry.Knows(name)) throw new InvalidOperationException($"The species registry has no species “{name}”.");
                WriteRegistry(registry.Path, registry._known.Where(k => !string.Equals(k.Name, name, StringComparison.Ordinal)).ToList());
                return;
            }
            var document = XDocument.Load(registry.ModelFile, LoadOptions.PreserveWhitespace);
            var root = document.Root ?? throw new InvalidOperationException("The model has no root.");
            var mine = Grows(root, name);
            if (mine != null)
            {
                if (mine.PreviousNode is XText indent && string.IsNullOrWhiteSpace(indent.Value)) indent.Remove();
                mine.Remove();
            }
            // still grown: its base's — switched off here
            if (ComponentSelection.BasesOf(registry.ModelFile).Count > 0)
                Place(root, new XElement("grows", new XAttribute("species", name), new XAttribute("off", "true")));
            Mosaic.Project.SafeFile.Save(document, registry.ModelFile);
        }

        private static XElement Grows(XElement root, string name) =>
            root.Elements("grows").FirstOrDefault(g => string.Equals(((string)g.Attribute("species") ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));

        // a new <grows> after the model's last one, else before its first calendar bridge, else at its end
        private static void Place(XElement root, XElement element)
        {
            var after = root.Elements("grows").LastOrDefault();
            if (after != null) { after.AddAfterSelf(new XText("\n  "), element); return; }
            var before = root.Elements("calendar").FirstOrDefault();
            if (before != null) { before.AddBeforeSelf(element, new XText("\n\n  ")); return; }
            root.Add(new XText("  "), element, new XText("\n"));
        }

        private static void WriteGrows(string modelFile, Crop crop)
        {
            var document = XDocument.Load(modelFile, LoadOptions.PreserveWhitespace);
            var root = document.Root ?? throw new InvalidOperationException("The model has no root.");
            var element = Grows(root, crop.Name);
            if (element == null) Place(root, element = new XElement("grows", new XAttribute("species", crop.Name)));
            element.SetAttributeValue("off", null);
            element.SetAttributeValue("import", crop.Import ? "true" : "false");
            element.SetAttributeValue("calendar", crop.Calendar ?? "");
            element.SetAttributeValue("irrigationStart", crop.IrrigationStart ?? "");
            element.SetAttributeValue("irrigationEnd", crop.IrrigationEnd ?? "");
            Mosaic.Project.SafeFile.Save(document, modelFile);
        }

        private static void WriteRegistry(string path, List<(string Name, string Label, string Icasa)> known) =>
            RegistryText.Write(path, RegistryText.Header(path) ?? new[] { "# The species the platform knows." }, Contract,
                "\n" + string.Concat(known.Select(k => $"species {RegistryText.Name(k.Name)} label {RegistryText.Quoted(k.Label)} icasa {RegistryText.Quoted(k.Icasa)}\n")));

        // ================================================================== read

        /// <summary>The platform's file: the sources' registry when MOSAIC runs beside them, else the one shipped.</summary>
        public static string Shipped => System.IO.Path.Combine(RegistryText.Folder, FileName);

        /// <summary>The registry's species alone: no model, so no calendar nor window.</summary>
        public static SpeciesRegistry Platform => Load(Shipped, null);

        /// <summary>The species a model grows (its .model.xml, its bases under it).</summary>
        public static SpeciesRegistry ForModelFile(string modelFile) => Load(Shipped, modelFile);

        /// <summary>The species a model of the library or of the registry grows, by its name; the registry's alone for none.</summary>
        public static SpeciesRegistry OfModel(string name) =>
            string.IsNullOrWhiteSpace(name) ? Platform : ForModelFile(DeclaredStep.ModelFile(name));

        /// <summary>
        /// The species of the model at hand: the treatment's in a run, else the loaded project's; the registry's alone when
        /// there is no model (no project, or one that names none).
        /// </summary>
        public static SpeciesRegistry Model
        {
            get
            {
                var file = DeclaredStep.ProjectModelFile(DeclaredStep.RunComponents);
                return file != null && File.Exists(file) ? ForModelFile(file) : Platform;
            }
        }

        private static readonly Dictionary<string, (string Stamp, SpeciesRegistry Registry)> Cache = new(StringComparer.OrdinalIgnoreCase);

        private static string WrittenAt(string file) => File.Exists(file) ? File.GetLastWriteTimeUtc(file).Ticks.ToString() : "-";

        /// <summary>The species of that registry, grown by that model when one is said; read again only when a file has changed. A missing registry is an error.</summary>
        public static SpeciesRegistry Load(string path, string modelFile)
        {
            if (!File.Exists(path)) throw new FileNotFoundException($"Species registry not found: {path}.");
            var key = path + "|" + (modelFile ?? "");
            var stamp = WrittenAt(path) + "|" + (modelFile == null ? "" : WrittenAt(modelFile) + "|"
                        + string.Join("|", ComponentSelection.BasesOf(modelFile).Select(WrittenAt)));
            lock (Cache)
            {
                if (Cache.TryGetValue(key, out var cached) && cached.Stamp == stamp) return cached.Registry;
                var registry = new SpeciesRegistry { Path = path, ModelFile = modelFile == null ? null : System.IO.Path.GetFullPath(modelFile) };
                foreach (var line in RegistryText.Read(path, Contract))
                {
                    if (line.Keyword != "species") throw new InvalidDataException($"{line.Where}: “{line.Keyword}” is not a species.");
                    if (line.Name.Length == 0) throw new InvalidDataException($"{line.Where}: a species without a name.");
                    if (registry.Knows(line.Name)) throw new InvalidDataException($"{line.Where}: the species {line.Name} is said twice.");
                    registry._known.Add((line.Name, line.Value("label"), line.Value("icasa")));
                }

                if (modelFile == null)
                    registry._crops.AddRange(registry._known.Select(k => new Crop(k.Name, k.Label, k.Icasa, false)));
                else
                    foreach (var grows in ComponentSelection.At(modelFile).Grows)
                    {
                        string Said(string attribute) => ((string)grows.Attribute(attribute) ?? "").Trim();
                        var name = Said("species");
                        var known = registry._known.FirstOrDefault(k => string.Equals(k.Name, name, StringComparison.OrdinalIgnoreCase));
                        if (known.Name == null)
                            throw new InvalidDataException($"{System.IO.Path.GetFileName(modelFile)}: the model grows {name}, a species the registry ({FileName}) does not know.");
                        registry._crops.Add(new Crop(known.Name, known.Label, known.Icasa, Said("import") == "true")
                        {
                            Grown = true,
                            Calendar = Said("calendar"),
                            IrrigationStart = Said("irrigationStart"),
                            IrrigationEnd = Said("irrigationEnd"),
                        });
                    }
                Cache[key] = (stamp, registry);
                return registry;
            }
        }
    }
}
