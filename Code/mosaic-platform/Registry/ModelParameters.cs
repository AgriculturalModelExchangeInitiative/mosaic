using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Mosaic.Orchestration;

namespace Mosaic.Registry
{
    /// <summary>
    /// The values a model's parameters start from, species by species, as its .model.xml says them: what a new parameter file, an
    /// import and the parameter editor go by.
    /// <code>
    /// &lt;parameters&gt;
    ///   &lt;species name="Wheat"&gt;
    ///     &lt;parameter name="Dgf" default="650" home="variety" source="calibration" /&gt;
    /// </code>
    ///
    /// <para><b>A value, not a definition.</b> What a parameter is — its unit, its description, its bounds — is said by the
    /// package that reads it (<see cref="ParameterDefinitions"/>); the model says bounds only when its species' are narrower.
    /// A model that says nothing of a parameter leaves it at the package's default.</para>
    /// </summary>
    public sealed class ModelParameters
    {
        /// <summary>
        /// A parameter's value for one species: its default and where it comes from, where it lives — in the variety
        /// or in the species' parameter set —, and whether it is read only under an option of the project.
        /// </summary>
        public sealed record Entry(string Key, double? Default, bool InVariety, bool Optional, double? Min, double? Max, string Source);

        public static readonly ModelParameters None = new(Array.Empty<XElement>());

        private readonly Dictionary<string, List<Entry>> _species = new(StringComparer.Ordinal);

        /// <summary>The values of the <c>&lt;species&gt;</c> elements of a model.</summary>
        public ModelParameters(IEnumerable<XElement> species)
        {
            foreach (var s in species)
                _species[Name(s)] = s.Elements("parameter").Where(p => Name(p).Length > 0).Select(p => new Entry(
                    Name(p), Number(p, "default"), (string)p.Attribute("home") == "variety", (string)p.Attribute("optional") == "true",
                    Number(p, "min"), Number(p, "max"), (string)p.Attribute("source") ?? "")).ToList();
        }

        /// <summary>Why the model did not read; null when it did.</summary>
        public string Problem { get; private init; }

        /// <summary>The species it gives values for.</summary>
        public IReadOnlyCollection<string> Species => _species.Keys;

        /// <summary>The values it gives a species, in the order it writes them.</summary>
        public IReadOnlyList<Entry> OfSpecies(string species) =>
            species != null && _species.TryGetValue(species, out var entries) ? entries : Array.Empty<Entry>();

        /// <summary>The value it gives a parameter for a species; null when it says none.</summary>
        public Entry Of(string key, string species) => OfSpecies(species).FirstOrDefault(e => e.Key == key);

        // ------------------------------------------------------------------ the models

        private static readonly Dictionary<string, (string Stamp, ModelParameters Parameters)> Cache = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The values of the model of that file, those of the models it starts from included; read again only when one of the
        /// files changed. None for no file; none, with the reason (<see cref="Problem"/>), for one that does not read.
        /// </summary>
        public static ModelParameters OfFile(string modelFile)
        {
            if (string.IsNullOrWhiteSpace(modelFile) || !File.Exists(modelFile)) return None;
            var stamp = string.Join("|", ComponentSelection.BasesOf(modelFile).Prepend(modelFile).Select(f => f + File.GetLastWriteTimeUtc(f).Ticks));
            lock (Cache)
            {
                if (Cache.TryGetValue(modelFile, out var cached) && cached.Stamp == stamp) return cached.Parameters;
                ModelParameters parameters;
                try { parameters = ComponentSelection.At(modelFile).Parameters; }
                catch (Exception e) { parameters = new ModelParameters(Array.Empty<XElement>()) { Problem = $"{Path.GetFileName(modelFile)}: {e.Message}" }; }
                Cache[modelFile] = (stamp, parameters);
                return parameters;
            }
        }

        /// <summary>The values of the model of that name: the modeller's library's, else the shipped one's.</summary>
        public static ModelParameters OfModel(string name) =>
            string.IsNullOrWhiteSpace(name) ? None : OfFile(DeclaredStep.ModelFile(name));

        /// <summary>The values of the loaded project's model, or of the .model.xml a run names instead (<paramref name="named"/>).</summary>
        public static ModelParameters OfProject(string named = null) => OfFile(DeclaredStep.ProjectModelFile(named));

        internal static string Name(XElement e) => ((string)e.Attribute("name") ?? "").Trim();

        private static double? Number(XElement e, string attribute) =>
            double.TryParse((string)e.Attribute(attribute), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;
    }
}
