using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Mosaic.Registry;

namespace Mosaic.Orchestration
{
    /// <summary>
    /// The stage calendars (<c>registry/calendars.txt</c>, standard scales: Zadoks, BBCH…): how a simulation names the
    /// crop's stages, each on a moment shared by every calendar (<see cref="MomentRegistry"/>) or one the calendar adds. A calendar is configuration, not a component — one may serve several species, a species may be
    /// described in several. The simulation chooses its own (<see cref="RunCalendar"/>), the model gives, species by
    /// species, the one of a simulation that chooses none (<see cref="SpeciesRegistry.Crop.Calendar"/>), and a management
    /// says the one its stages are written in.
    ///
    /// <para><b>A calendar is neutral; the link to a model is the model's.</b> A phenology publishes the stages it has
    /// reached, in its own words, in <c>phenology.calendar_stages</c> (their dates in <c>phenology.calendar_dates</c>); the
    /// model says, in its .model.xml and species by species, the word each stage of a calendar is reached on
    /// (<see cref="PhenologyBridge"/>). The file has no word of a phenology.</para>
    ///
    /// <para><b>The registry gives the scale's codes; a model adds its own stages.</b> Read with a model
    /// (<see cref="ForModelFile"/>), a calendar also has the stages the model's bridge gives a label — those its phenology
    /// has between two codes —, each after the stage before it in the bridge, and the moments the bridge says.</para>
    ///
    /// <para>The file follows the contract <c>calendars 2</c>, in the registry's form (<see cref="RegistryText"/>).</para>
    /// </summary>
    public sealed class StageCalendarRegistry
    {
        public const string FileName = "calendars.txt";

        /// <summary>The contract the file follows, said on its first line.</summary>
        public const string Contract = "calendars 2";

        /// <summary>
        /// A stage: the name a management says, the interface's label, the output files' word, the moment the outputs ask
        /// for; and the phenology's word, empty in the registry, set by a model's bridge (<see cref="PhenologyBridge.Bind"/>).
        /// </summary>
        public sealed record Stage(string Name, string Label, string Report, string Moment, string Phenology)
        {
            public override string ToString() => Label;
        }

        /// <summary>
        /// A moment a calendar adds to the shared ones (<see cref="MomentRegistry"/>): one its species have and others do not
        /// (<c>FirstTiller</c>), or a shared one it redefines, said (<paramref name="Overrides"/>).
        /// </summary>
        public sealed record OwnMoment(string Name, bool Overrides);

        /// <summary>A calendar: its stages, in the order the crop goes through them, and the moments it adds.</summary>
        public sealed record Calendar(string Name, string Label, IReadOnlyList<Stage> Stages)
        {
            /// <summary>The moments it adds to the shared ones, as its file says them.</summary>
            public IReadOnlyList<OwnMoment> Own { get; init; } = Array.Empty<OwnMoment>();

            /// <summary>Its stage of that name; null when it has none.</summary>
            public Stage Named(string name) =>
                Stages.FirstOrDefault(s => string.Equals(s.Name, (name ?? "").Trim(), StringComparison.Ordinal));

            /// <summary>Its stage at that moment (<c>Anthesis</c>); null when it has none — maize has no heading.</summary>
            public Stage At(string moment) =>
                string.IsNullOrEmpty(moment) ? null : Stages.FirstOrDefault(s => string.Equals(s.Moment, moment, StringComparison.Ordinal));

            /// <summary>Its stage reached on that word of the phenology; null when it has none — always, before a model's bridge binds it.</summary>
            public Stage OnWord(string word) =>
                string.IsNullOrEmpty(word) ? null : Stages.FirstOrDefault(s => string.Equals(s.Phenology, word, StringComparison.Ordinal));

            /// <summary>The place of a stage in the calendar, −1 when it has none: the order a management's applications are sorted in.</summary>
            public int IndexOf(string name)
            {
                for (int i = 0; i < Stages.Count; i++)
                    if (string.Equals(Stages[i].Name, (name ?? "").Trim(), StringComparison.Ordinal)) return i;
                return -1;
            }

            /// <summary>
            /// The date each of its stages was reached, by the stage's name, off what a phenology published: its words, and
            /// the date of each, in the same order. A stage the phenology has not reached is not in it.
            /// </summary>
            public Dictionary<string, DateTime> Dates(IReadOnlyList<string> words, IReadOnlyList<DateTime> dates)
            {
                var reached = new Dictionary<string, DateTime>(StringComparer.Ordinal);
                if (words == null || dates == null) return reached;
                foreach (var stage in Stages)
                {
                    if (string.IsNullOrEmpty(stage.Phenology)) continue;
                    for (int i = 0; i < words.Count && i < dates.Count; i++)
                        if (string.Equals(words[i], stage.Phenology, StringComparison.Ordinal))
                        {
                            reached[stage.Name] = dates[i];
                            break;
                        }
                }
                return reached;
            }

            public override string ToString() => Label;
        }

        private readonly List<Calendar> _calendars = new();

        public IReadOnlyList<Calendar> Calendars => _calendars;

        /// <summary>The shared moments the calendars were checked against.</summary>
        public MomentRegistry Shared { get; private set; }

        /// <summary>What an output may ask for, each once: the shared moments, then those the calendars add, in their order.</summary>
        public IReadOnlyList<string> Moments =>
            Shared.Moments.Select(m => m.Name).Concat(_calendars.SelectMany(c => c.Own).Select(o => o.Name)).Distinct(StringComparer.Ordinal).ToList();

        /// <summary>Whether that moment is a shared one or one a calendar adds.</summary>
        public bool HasMoment(string moment) => Shared.Has(moment) || _calendars.Any(c => c.Own.Any(o => o.Name == moment));

        public string Path { get; private set; } = "";

        /// <summary>The model whose stages are added to the calendars; null when read without one.</summary>
        public string ModelFile { get; private set; }

        /// <summary>The calendar of that name; null when there is none.</summary>
        public Calendar Of(string name) =>
            _calendars.FirstOrDefault(c => string.Equals(c.Name, (name ?? "").Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// The calendar chosen, else the species' (the registry's first species when none is said); null when neither
        /// names one. A calendar chosen that the registry does not have is an error, said.
        /// </summary>
        public Calendar For(string chosen, string species)
        {
            if (!string.IsNullOrWhiteSpace(chosen))
                return Of(chosen) ?? throw new InvalidOperationException($"No stage calendar “{chosen}” in {FileName}.");
            var registry = ModelFile != null ? SpeciesRegistry.ForModelFile(ModelFile) : SpeciesRegistry.Model;
            var crop = (string.IsNullOrWhiteSpace(species) ? null : registry.Of(species)) ?? registry.First;
            return crop == null ? null : Of(crop.Calendar);
        }

        /// <summary>
        /// A stage of one calendar said in another: the stage reached on the same word of the phenology, when a model's bridge
        /// has bound both; failing that, the stage at the same moment; null when the other calendar has none.
        /// </summary>
        public static string Translate(Calendar from, Calendar to, string name)
        {
            if (string.IsNullOrWhiteSpace(name) || to == null) return null;
            if (from == null || ReferenceEquals(from, to) || from.Name == to.Name) return to.Named(name)?.Name;
            var stage = from.Named(name);
            if (stage == null) return null;
            return (to.OnWord(stage.Phenology) ?? to.At(stage.Moment))?.Name;
        }

        /// <summary>
        /// What is wrong with the moments of a calendar: a moment it adds twice, a shared one it redefines without saying so
        /// (or says it redefines one that is not shared), a stage on a moment neither shared nor added — a word mistyped.
        /// </summary>
        public static IEnumerable<string> Checked(Calendar calendar, MomentRegistry shared)
        {
            var added = new HashSet<string>(StringComparer.Ordinal);
            foreach (var own in calendar.Own)
            {
                if (own.Name.Length == 0) yield return $"calendar “{calendar.Name}”: a moment without a name.";
                else if (!added.Add(own.Name)) yield return $"calendar “{calendar.Name}”: the moment “{own.Name}” is added twice.";
                else if (shared.Has(own.Name) && !own.Overrides)
                    yield return $"calendar “{calendar.Name}”: “{own.Name}” is a shared moment; to redefine it, say so (overrides=\"true\").";
                else if (!shared.Has(own.Name) && own.Overrides)
                    yield return $"calendar “{calendar.Name}”: “{own.Name}” redefines no shared moment.";
            }
            foreach (var stage in calendar.Stages.Where(s => s.Moment.Length > 0))
                if (!shared.Has(stage.Moment) && !added.Contains(stage.Moment))
                    yield return $"calendar “{calendar.Name}”, stage “{stage.Name}”: the moment “{stage.Moment}” is neither shared "
                                 + $"({string.Join(", ", shared.Moments.Select(m => m.Name))}) nor added by the calendar (<moment name=\"{stage.Moment}\" />).";
        }

        /// <summary>
        /// The moments a calendar adds once edited: those it had, and the new words its stages were given — in the editor, a
        /// moment typed is a moment added.
        /// </summary>
        private static IReadOnlyList<OwnMoment> WithTyped(Calendar calendar, MomentRegistry shared)
        {
            var own = calendar.Own.ToList();
            foreach (var moment in calendar.Stages.Select(s => s.Moment).Where(m => !string.IsNullOrEmpty(m)).Distinct(StringComparer.Ordinal))
                if (!shared.Has(moment) && own.All(o => o.Name != moment)) own.Add(new OwnMoment(moment, false));
            return own;
        }

        // ================================================================== written back: the registry's calendars, in its form

        /// <summary>
        /// Writes a calendar back into the file: its label, the moments it adds, its stages in their order; the other
        /// calendars, their order and the file's opening comment kept. Its name is the key the simulations, the managements
        /// and the models say it by: it is not changed here. A model's stages are not the registry's: they are not written.
        /// </summary>
        public static void Update(string path, Calendar calendar)
        {
            var calendars = Load(path, null)._calendars.ToList();
            int at = calendars.FindIndex(c => c.Name == calendar.Name);
            if (at < 0) throw new InvalidOperationException($"The stage calendar registry has no calendar “{calendar.Name}”.");
            calendars[at] = calendar;
            Write(path, calendars);
        }

        /// <summary>A new calendar, after the last.</summary>
        public static void Add(string path, Calendar calendar)
        {
            var calendars = Load(path, null)._calendars.ToList();
            if (calendars.Any(c => string.Equals(c.Name, calendar.Name, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"The stage calendar registry already has a calendar “{calendar.Name}”.");
            calendars.Add(calendar);
            Write(path, calendars);
        }

        /// <summary>A calendar out of the file.</summary>
        public static void Remove(string path, string name)
        {
            var calendars = Load(path, null)._calendars.ToList();
            if (calendars.RemoveAll(c => c.Name == name) == 0)
                throw new InvalidOperationException($"The stage calendar registry has no calendar “{name}”.");
            Write(path, calendars);
        }

        private static void Write(string path, IEnumerable<Calendar> calendars)
        {
            var body = new System.Text.StringBuilder();
            foreach (var calendar in calendars)
            {
                body.Append('\n').Append("calendar ").Append(RegistryText.Name(calendar.Name)).Append(" label ").Append(RegistryText.Quoted(calendar.Label)).Append('\n');
                foreach (var own in WithTyped(calendar, MomentRegistry.Shipped))
                    body.Append("  moment ").Append(RegistryText.Name(own.Name)).Append(own.Overrides ? " overrides" : "").Append('\n');
                foreach (var stage in calendar.Stages)
                {
                    body.Append("  stage ").Append(RegistryText.Name(stage.Name)).Append(" label ").Append(RegistryText.Quoted(stage.Label ?? stage.Name));
                    if (!string.IsNullOrEmpty(stage.Report) && stage.Report != stage.Name) body.Append(" report ").Append(RegistryText.Quoted(stage.Report));
                    if (!string.IsNullOrEmpty(stage.Moment)) body.Append(" moment ").Append(RegistryText.Name(stage.Moment));
                    body.Append('\n');
                }
            }
            RegistryText.Write(path, RegistryText.Header(path) ?? new[] { "# The stage calendars." }, Contract, body.ToString());
        }

        /// <summary>
        /// The stage calendar the simulation in progress chose, by its name; empty for its species'. Set by the run mode
        /// beside <see cref="DeclaredStep.RunComponents"/>.
        /// </summary>
        public static string RunCalendar { get; set; }

        /// <summary>The platform's file: the sources' registry when MOSAIC runs beside them, else the one shipped.</summary>
        public static string Shipped => System.IO.Path.Combine(RegistryText.Folder, FileName);

        /// <summary>The registry's calendars alone: the scales' codes, no model's stage.</summary>
        public static StageCalendarRegistry Platform => Load(Shipped, null);

        /// <summary>The calendars as a model reads them: with the stages and moments its bridges add (its bases' under its own).</summary>
        public static StageCalendarRegistry ForModelFile(string modelFile) => Load(Shipped, modelFile);

        /// <summary>
        /// The calendars of the model at hand — the treatment's in a run, else the loaded project's —; the registry's alone
        /// when there is no model.
        /// </summary>
        public static StageCalendarRegistry Model
        {
            get
            {
                var file = DeclaredStep.ProjectModelFile(DeclaredStep.RunComponents);
                return file != null && File.Exists(file) ? ForModelFile(file) : Platform;
            }
        }

        private static readonly Dictionary<string, (string Stamp, StageCalendarRegistry Registry)> Cache = new(StringComparer.OrdinalIgnoreCase);

        private static string WrittenAt(string file) => File.Exists(file) ? File.GetLastWriteTimeUtc(file).Ticks.ToString() : "-";

        /// <summary>
        /// The calendars of that file, with a model's stages when one is said; read again only when a file has changed. A
        /// missing file is an error, and so is a calendar that says something wrong.
        /// </summary>
        public static StageCalendarRegistry Load(string path, string modelFile)
        {
            if (!File.Exists(path)) throw new FileNotFoundException($"Stage calendar registry not found: {path}.");
            var key = path + "|" + (modelFile ?? "");
            var stamp = WrittenAt(path) + "|" + (modelFile == null ? "" : WrittenAt(modelFile) + "|"
                        + string.Join("|", ComponentSelection.BasesOf(modelFile).Select(WrittenAt)));
            lock (Cache)
            {
                if (Cache.TryGetValue(key, out var cached) && cached.Stamp == stamp) return cached.Registry;
                var registry = new StageCalendarRegistry { Path = path, ModelFile = modelFile == null ? null : System.IO.Path.GetFullPath(modelFile), Shared = MomentRegistry.Shipped };
                var problems = new List<string>();

                // the registry's calendars: a calendar line, then its moments and stages indented under it
                string name = null, label = "";
                List<Stage> stages = null;
                List<OwnMoment> own = null;
                void Close()
                {
                    if (name != null) registry._calendars.Add(new Calendar(name, label, stages) { Own = own });
                }
                foreach (var line in RegistryText.Read(path, Contract))
                {
                    if (line.Name.Length == 0) { problems.Add($"{line.Where}: a {line.Keyword} without a name."); continue; }
                    if (line.Keyword == "calendar")
                    {
                        Close();
                        (name, label, stages, own) = (line.Name, line.Value("label"), new List<Stage>(), new List<OwnMoment>());
                        if (registry._calendars.Any(c => c.Name == name)) problems.Add($"{line.Where}: the calendar {name} is said twice.");
                    }
                    else if (name == null || line.Indent == 0) problems.Add($"{line.Where}: a {line.Keyword} in no calendar.");
                    else if (line.Keyword == "moment")
                        own.Add(new OwnMoment(line.Name, line.Tokens.Skip(2).Any(t => !t.Quoted && t.Text == "overrides")));
                    else if (line.Keyword == "stage")
                    {
                        var said = line.Value("label");
                        var report = line.Value("report");
                        stages.Add(new Stage(line.Name, said.Length > 0 ? said : line.Name, report.Length > 0 ? report : line.Name, line.Value("moment"), ""));
                    }
                    else problems.Add($"{line.Where}: “{line.Keyword}” is neither a calendar, a moment nor a stage.");
                }
                Close();

                // the model's: the stages its bridges give a label, after the one before them; the moments they say
                if (modelFile != null)
                    foreach (var element in ComponentSelection.At(modelFile).CalendarElements)
                    {
                        int at = registry._calendars.FindIndex(c => string.Equals(c.Name, ((string)element.Attribute("name") ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
                        if (at < 0) continue;   // said by the bridge's check (PhenologyBridge.Checked)
                        var calendar = registry._calendars[at];
                        var merged = calendar.Stages.ToList();
                        var moments = calendar.Own.ToList();
                        foreach (var moment in element.Elements("moment"))
                        {
                            var said = ((string)moment.Attribute("name") ?? "").Trim();
                            if (moments.All(m => m.Name != said)) moments.Add(new OwnMoment(said, (bool?)moment.Attribute("overrides") ?? false));
                        }
                        int after = -1;
                        foreach (var stage in element.Elements("stage"))
                        {
                            var stageName = ((string)stage.Attribute("name") ?? "").Trim();
                            int found = merged.FindIndex(s => s.Name == stageName);
                            if (found >= 0) { after = found; continue; }
                            if (stage.Attribute("label") == null) continue;   // a stage the calendar has not, and not added: said by the bridge's check
                            var report = ((string)stage.Attribute("report") ?? "").Trim();
                            merged.Insert(++after, new Stage(stageName, ((string)stage.Attribute("label")).Trim(), report.Length > 0 ? report : stageName,
                                                             ((string)stage.Attribute("moment") ?? "").Trim(), ""));
                        }
                        registry._calendars[at] = calendar with { Stages = merged, Own = moments };
                    }

                foreach (var calendar in registry._calendars) problems.AddRange(Checked(calendar, registry.Shared));
                if (problems.Count > 0)
                    throw new InvalidDataException($"{System.IO.Path.GetFileName(path)}{(modelFile == null ? "" : " with " + System.IO.Path.GetFileName(modelFile))}:{Environment.NewLine}{string.Join(Environment.NewLine, problems)}");
                Cache[key] = (stamp, registry);
                return registry;
            }
        }
    }
}
