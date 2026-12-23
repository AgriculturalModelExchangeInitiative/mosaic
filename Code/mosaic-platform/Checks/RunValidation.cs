using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Mosaic.Orchestration;
using Mosaic.Project;
using Mosaic.Registry;
using Mosaic.Runs;
using Mosaic.Simulation;
using K = Mosaic.Kiosk.SimulationVariables;

namespace Mosaic.Checks
{
    /// <summary>An error stops the run; a warning is what it runs with, and may not mean.</summary>
    public enum Severity { Error, Warning }

    /// <summary>
    /// One thing found: how grave, what and why — and where to correct it: a project file and one of its items
    /// (<see cref="FileId"/>, <see cref="Item"/>), when there is one. <see cref="Treatments"/> says for which.
    /// </summary>
    public sealed record Finding(Severity Severity, string What, string Detail, string FileId = null, string Item = null)
    {
        public string Treatments { get; init; } = "";

        /// <summary>« error » or « warning », as a screen says it.</summary>
        public string SeverityText => Severity == Severity.Error ? "error" : "warning";

        public override string ToString() =>
            $"{(Severity == Severity.Error ? "error" : "warning")}: {What} — {Detail}" + (Treatments.Length == 0 ? "" : $" [{Treatments}]");
    }

    /// <summary>A treatment as the run resolves it: a label and the names it uses.</summary>
    public sealed record Treatment(
        string Label, string Management, string Species, string Variety, string Site, string Soil,
        string Envirotyping, string Components, string RunId);

    /// <summary>
    /// The validation before a run, in the model: what a run will meet, said before it starts, treatment by treatment —
    /// the items it names, the step it runs, the weather it needs, how it ends, what it brings, what an option makes a
    /// component read. Every host calls it: the application shows it, the console and the non-regression print it and stop
    /// on an error. PlantSimEngine's <c>to_initialize</c>, APSIM's links resolved at the start of a simulation: the
    /// engine's, not the screen's.
    ///
    /// <para><b>Two levels.</b> The step's (<see cref="DeclaredStep"/>: two writers, a loop, a step that misses an input)
    /// is said once per .model.xml, here as « Components ». The treatment's is its data against its step: its items, its
    /// parameters (<see cref="ParameterValidation"/>), what its items already say is wrong (<see cref="InputWarnings"/>).
    /// A host may add what only it knows (<c>more</c>).</para>
    ///
    /// <para><b>Per treatment, then gathered.</b> Sixteen treatments sharing one variety that lacks a parameter make
    /// one line, « 16 treatments », not sixteen.</para>
    /// </summary>
    public static class RunValidation
    {
        /// <summary>The steps a season needs at least after sowing, for the weather to be said too short.</summary>
        private const int SeasonDays = 180;

        /// <summary>The components a treatment's .model.xml names, as the registry declares them, and why when it cannot say.</summary>
        public delegate IReadOnlyList<ComponentDeclaration> ComponentsResolver(string modelFile, string species, out string problem);

        /// <summary>
        /// The findings for a run, over its treatments. The components are
        /// <paramref name="componentsFor"/>'s when given — the application's, which knows the registry it edits — else the
        /// model's; the weather's span is <paramref name="weatherSpan"/>'s, else read here.
        /// </summary>
        public static List<Finding> Check(RunItem run, ComponentsResolver componentsFor = null,
                                          Func<SiteItem, (DateTime First, DateTime Last)?> weatherSpan = null,
                                          Func<Treatment, (string Species, IReadOnlyList<ComponentDeclaration> Components), IEnumerable<Finding>> more = null)
        {
            var found = new List<(Finding Finding, string Treatment)>();
            var files = ProjectFile.This?.FileContainer;
            if (files == null || run == null) return new List<Finding>();

            componentsFor ??= ComponentsOf;
            weatherSpan ??= WeatherSpan.Of;
            var treatments = Treatments(run);
            if (treatments.Count == 0)
                return new List<Finding> { new(Severity.Error, "No treatment", "the run has none: it will stop.", FileContainer.RunID, run.Name) };
            var spans = new Dictionary<string, (DateTime First, DateTime Last)?>(StringComparer.Ordinal);
            // one look a species, a variety and a step: sixteen treatments sharing them are read once
            var books = new Dictionary<(string, string, string, string), List<Finding>>();

            foreach (var t in treatments)
            {
                void Add(Finding f) => found.Add((f, t.Label));

                // ---------------------------------------------------------------- the items it names
                var management = Find(files.ManagementFile?.Items, t.Management, "Management", FileContainer.ManagementID, Add);
                var site = Find(files.SiteFile?.Items, t.Site, "Site", FileContainer.SiteID, Add);
                Find(files.SoilFile?.Items, t.Soil, "Soil", FileContainer.SoilID, Add);
                var envirotyping = Find(files.EnvirotypingFile?.Items, t.Envirotyping, "Envirotyping", FileContainer.EnvirotypingID, Add);

                var speciesItem = Find(files.NonVarietyFile?.Items, t.Species, "Species parameters", FileContainer.NonVarietyID, Add);
                var varietyItem = Find(files.VarietyFile?.Items, t.Variety, "Variety", FileContainer.VarietyID, Add);
                // the crop its management sows, else the model's first
                var species = SpeciesRegistry.Model.Of(management?.Species)?.Name ?? SpeciesRegistry.Model.First?.Name;

                if (management != null && (string.IsNullOrWhiteSpace(management.Species) ? SpeciesRegistry.Model.First : SpeciesRegistry.Model.Of(management.Species)) == null)
                    Add(new Finding(Severity.Error, "Species", SpeciesRegistry.Model.Refusal(management.Species), FileContainer.ManagementID, management.Name));

                // ---------------------------------------------------------------- its step
                var components = componentsFor(t.Components, management?.Species, out var componentsProblem) ?? Array.Empty<ComponentDeclaration>();
                if (componentsProblem != null) Add(new Finding(Severity.Error, "Components", componentsProblem));
                else foreach (var (what, detail) in StandIns(components)) Add(new Finding(Severity.Warning, what, detail));

                // ---------------------------------------------------------------- the model it pins, installed in another version
                if (SelectionOf(t.Components)?.Drift is { } drift)
                    Add(new Finding(Severity.Warning, "Model version", "the project's .model.xml is " + drift));

                // ---------------------------------------------------------------- a stress the model does not lift
                if (envirotyping != null && SelectionOf(t.Components) is { } model)
                {
                    var lifts = model.Lifts.Select(l => l.Stress).ToList();
                    foreach (var stress in envirotyping.Lifted().Where(s => !lifts.Contains(s)))
                        Add(new Finding(Severity.Error, $"Stress “{stress}”",
                            $"lifted over the whole season, but the model does not lift it: it lifts "
                            + (lifts.Count == 0 ? "no stress" : string.Join(", ", lifts)) + " (<lifts> of its .model.xml).",
                            FileContainer.EnvirotypingID, envirotyping.Name));
                }

                // ---------------------------------------------------------------- the weather over the season
                if (management != null && site != null)
                {
                    if (!spans.TryGetValue(site.Name, out var span)) spans[site.Name] = span = weatherSpan(site);
                    var start = Start(management);
                    if (span == null)
                        Add(new Finding(Severity.Error, "Unreadable weather", $"no readable day in the files of site “{site.Name}”.",
                            FileContainer.SiteID, site.Name));
                    else if (span.Value.First > start)
                        Add(new Finding(Severity.Error, "Weather that starts too late",
                            $"site “{site.Name}” starts on {span.Value.First:dd/MM/yyyy}, the simulation on {start:dd/MM/yyyy}.",
                            FileContainer.SiteID, site.Name));
                    else if (LastDayNeeded(management) is var (needed, why) && span.Value.Last < needed)
                        Add(new Finding(Severity.Warning, "Short weather",
                            $"site “{site.Name}” stops on {span.Value.Last:dd/MM/yyyy}, "
                            + $"{(span.Value.Last - management.SowingDate).Days} days after sowing: {why}. "
                            + "The simulation will end on the weather, and say so in the journal.",
                            FileContainer.SiteID, site.Name));
                }

                if (management != null)
                {
                    // ---------------------------------------------------------------- how it ends
                    foreach (var (severity, what, detail) in End(management, components, componentsProblem == null))
                        Add(new Finding(severity, what, detail, FileContainer.ManagementID, management.Name));

                    if (componentsProblem == null && components.Count > 0)
                    {
                        // ---------------------------------------------------------------- what it brings, and whether the step takes it in
                        foreach (var (severity, what, detail) in Brings(management, components))
                            Add(new Finding(severity, what, detail, FileContainer.ManagementID, management.Name));

                        // ---------------------------------------------------------------- the stages it names, in the simulation's calendar
                        foreach (var (severity, what, detail) in Stages(management, components))
                            Add(new Finding(severity, what, detail, FileContainer.ManagementID, management.Name));

                        // ---------------------------------------------------------------- what an option makes a component read
                        foreach (var (severity, what, detail) in Conditions(management, components))
                            Add(new Finding(severity, what, detail, FileContainer.ManagementID, management.Name));
                    }
                }

                // ---------------------------------------------------------------- its parameters
                if (speciesItem != null && varietyItem != null && components.Count > 0 && componentsProblem == null)
                {
                    var key = (species ?? "", t.Species, t.Variety, t.Components ?? "");
                    if (!books.TryGetValue(key, out var parameterFindings))
                        books[key] = parameterFindings = ParameterValidation.Check(components,
                            species, speciesItem, varietyItem,
                            ModelParameters.OfProject(t.Components));
                    foreach (var f in parameterFindings) Add(f);
                }

                // ---------------------------------------------------------------- what its items already say
                foreach (var f in InputWarnings.For((FileContainer.ManagementID, t.Management), (FileContainer.SiteID, t.Site),
                                                    (FileContainer.SoilID, t.Soil), (FileContainer.EnvirotypingID, t.Envirotyping),
                                                    (FileContainer.NonVarietyID, t.Species), (FileContainer.VarietyID, t.Variety)))
                    Add(f);

                // ---------------------------------------------------------------- what only the host knows
                if (more != null && componentsProblem == null)
                    foreach (var f in more(t, (species, components))) Add(f);
            }

            // ---------------------------------------------------------------- the RunIDs
            foreach (var g in treatments.Where(t => !string.IsNullOrWhiteSpace(t.RunId))
                                            .GroupBy(t => t.RunId.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                    foreach (var t in g)
                        found.Add((new Finding(Severity.Error, $"RunID “{g.Key}” duplicated",
                            $"{g.Count()} treatments carry it: their outputs overwrite each other."), t.Label));

            // the same thing for several treatments is one line
            return found
                .GroupBy(x => x.Finding)
                .Select(g => g.Key with { Treatments = Label(g.Select(x => x.Treatment).Distinct().ToList(), treatments.Count, treatments.Select(t => t.Label).ToList()) })
                .OrderBy(f => f.Severity)
                .ThenBy(f => f.What, StringComparer.CurrentCulture)
                .ToList();
        }

        /// <summary>
        /// Every run of the loaded project checked, for a host without a screen: the findings written on
        /// <paramref name="say"/>; false when one is an error — the host stops.
        /// </summary>
        public static bool CheckProject(TextWriter say)
        {
            var runs = ProjectFile.This?.FileContainer?.RunFile?.Items;
            if (runs == null) return true;
            bool ok = true;
            foreach (var run in runs)
            {
                var findings = Check(run);
                foreach (var f in findings) say.WriteLine($"[validation] {run.Name}: {f}");
                say.WriteLine($"[validation] {run.Name}: {findings.Count(f => f.Severity == Severity.Error)} error(s), "
                              + $"{findings.Count(f => f.Severity == Severity.Warning)} warning(s)");
                ok &= findings.All(f => f.Severity != Severity.Error);
            }
            return ok;
        }

        private static string Label(List<string> treatments, int of, List<string> all) =>
            of == 1 ? treatments[0]
            : treatments.Count == of ? $"the {of} treatments"
            : treatments.Count <= 3 ? string.Join(", ", treatments)
            : of - treatments.Count <= 3 ? $"the {of} except " + string.Join(", ", all.Except(treatments))
            : $"{treatments.Count} treatments: {string.Join(", ", treatments.Take(3))}…";

        /// <summary>The run's treatments.</summary>
        public static List<Treatment> Treatments(RunItem run)
        {
            int i = 0;
            return run.Multi.MultiRuns.Select(m =>
            {
                i++;
                var id = m.RunIDAgMip;
                return new Treatment(string.IsNullOrWhiteSpace(id) ? $"no. {i}" : $"no. {i} ({id.Trim()})",
                    m.ManagementItem, m.ParameterItem, m.VarietyItem, m.SiteItem, m.SoilItem,
                    m.EnvirotypingItem, m.ModelItem,
                    m.RunIDAgMip);
            }).ToList();
        }

        /// <summary>
        /// What the step puts in place of what it does not compute, input by input: an input the registry links to a key,
        /// which the .model.xml holds at a value (or at a definition of the project) or links to another key. Not an error —
        /// a simplified model, said before the run so that no one reads its outputs as the full model's.
        /// </summary>
        public static IEnumerable<(string What, string Detail)> StandIns(IReadOnlyList<ComponentDeclaration> components)
        {
            foreach (var component in components)
                foreach (var input in component.Inputs)
                {
                    if (input.Defaulted)
                        yield return ($"No source, package default: {input.HeldFrom}",
                            $"“{component.Name}” reads {input.Value} in its place ({input.Var}), the default its branchement gives: "
                            + "no component of the step writes it.");
                    else if (input.IsHeld)
                        yield return ($"Held by the step: {input.HeldFrom}",
                            $"“{component.Name}” reads {(input.Project != null ? $"the project's {input.Project}" : input.Value.Length == 0 ? "an empty value" : input.Value)} "
                            + $"in its place ({input.Var}), as the .model.xml says: no component of the step computes it.");
                    else if (input.IsRelinked)
                        yield return ($"Read as another variable: {input.RelinkedFrom}",
                            $"“{component.Name}” reads {input.Key}{(input.PreviousStep ? " of the previous step" : "")} in its place ({input.Var}), as the .model.xml says.");
                }
        }

        /// <summary>
        /// The model's own answer: the treatment's .model.xml, else the project's — as the run resolves
        /// it, from the installed packages.
        /// </summary>
        /// <summary>The treatment's .model.xml as it reads; null when it cannot be read.</summary>
        private static ComponentSelection SelectionOf(string modelFile)
        {
            try
            {
                var path = DeclaredStep.ProjectModelFile(modelFile);
                return path == null || !File.Exists(path) ? null : ComponentSelection.At(path);
            }
            catch (Exception) { return null; }
        }

        /// <summary>The options the treatment's .model.xml sets (the model's with them); none when it cannot be read.</summary>
        private static HashSet<string> SetBy(string modelFile) =>
            SelectionOf(modelFile)?.Options.Select(o => o.Key).ToHashSet(StringComparer.Ordinal) ?? new HashSet<string>();

        public static IReadOnlyList<ComponentDeclaration> ComponentsOf(string modelFile, string species, out string problem)
        {
            problem = null;
            try
            {
                var path = DeclaredStep.ProjectModelFile(modelFile);
                if (path == null)
                {
                    problem = DeclaredStep.NoModel;
                    return Array.Empty<ComponentDeclaration>();
                }
                if (!File.Exists(path))
                {
                    problem = $"{Path.GetFileName(path)} not found: the run will stop.";
                    return Array.Empty<ComponentDeclaration>();
                }
                var refused = new List<string>();
                var components = DeclaredStep.Resolve(ComponentSelection.At(path), ComponentRegistry.Load(), refused)
                    .SelectMany(m => m.Called).ToList();
                if (refused.Count > 0) problem = string.Join(" ; ", refused) + " — the run will stop.";
                return components;
            }
            catch (Exception e)
            {
                problem = e.Message;
                return Array.Empty<ComponentDeclaration>();
            }
        }

        private static T Find<T>(IEnumerable<T> items, string name, string what, string fileId, Action<Finding> add)
            where T : class, IProjectDataFileItem
        {
            var item = items?.FirstOrDefault(i => i.Name == name);
            if (item == null) add(Missing(what, name, fileId));
            return item;
        }

        private static Finding Missing(string what, string name, string fileId) =>
            string.IsNullOrWhiteSpace(name)
                ? new Finding(Severity.Error, $"{what}: none", "the simulation names none: it will stop.", fileId)
                : new Finding(Severity.Error, $"{what} “{name}” not found", "absent from the project files: the simulation will stop.", fileId);

        /// <summary>
        /// The first step simulated, by the clock's own rule (<see cref="SimulationClock.Start(ManagementItem, DateTime)"/>)
        /// from the nominal sowing date — the final one is settled when the run opens.
        /// </summary>
        public static DateTime Start(ManagementItem management)
        {
            try
            {
                var (dayBefore, firstDay) = SimulationClock.Start(management, management.SowingDate);
                return firstDay ?? dayBefore?.AddDays(1) ?? management.SowingDate;
            }
            catch (Exception)
            {
                // a start the clock refuses is the form's to say; the weather is judged from sowing
                return management.SowingDate;
            }
        }

        /// <summary>The last step the weather must cover for the end rule to end the simulation, and why that step.</summary>
        public static (DateTime Day, string Why) LastDayNeeded(ManagementItem management)
        {
            var season = (Day: management.SowingDate.AddDays(SeasonDays), Why: "the crop may not reach maturity");
            // the harvest date ends it: the last step run is the one before
            var harvest = (Day: management.HarvestDate.AddDays(-1), Why: $"short of the harvest date, {management.HarvestDate:dd/MM/yyyy}");

            var needed = !management.StopAtHarvest ? season
                : management.StopAtMaturityToo && season.Day < harvest.Day ? season
                : harvest;

            // the guard ends it earlier, whatever the rule
            var guard = management.SowingDate.AddDays(management.MaxDurationDays);
            return management.MaxDurationDays > 0 && guard < needed.Day
                ? (guard, "short of the maximum duration from sowing")
                : needed;
        }

        /// <summary>
        /// The end rule against what can end it: a component of the step that writes maturity, when the rule waits for it;
        /// a harvest date after the start, when the rule ends on it.
        /// </summary>
        private static IEnumerable<(Severity, string, string)> End(ManagementItem management,
                                                                    IReadOnlyList<ComponentDeclaration> components, bool componentsKnown)
        {
            if (management.StopAtHarvest && management.HarvestDate <= Start(management))
                yield return (Severity.Error, "Harvest date before the start",
                    $"the end rule ends on the harvest date, {management.HarvestDate:dd/MM/yyyy}, and the simulation starts on "
                    + $"{Start(management):dd/MM/yyyy}: it would end on its first day.");

            bool waitsForMaturity = !management.StopAtHarvest || management.StopAtMaturityToo;
            if (!waitsForMaturity || !componentsKnown) yield break;

            var key = K.Phenology.MaturityReached.Key;
            if (components.Any(m => m.Outputs.Contains(key, StringComparer.Ordinal))) yield break;

            if (management.StopAtHarvest)
                yield return (Severity.Warning, "No component writes maturity",
                    $"no component of the step writes {key}: the simulation will end on the harvest date only.");
            else if (management.MaxDurationDays > 0)
                yield return (Severity.Warning, "No component writes maturity",
                    $"no component of the step writes {key}: the simulation will end at the maximum duration from sowing. "
                    + "Set the end rule to the harvest date.");
            else
                yield return (Severity.Error, "No component writes maturity",
                    $"the end rule waits for maturity and no component of the step writes {key}: "
                    + "the simulation would run to the end of the weather. Set the end rule to the harvest date, or a maximum duration.");
        }

        /// <summary>
        /// The treatment's fertilisation and irrigation against the step: a step whose fluxes no component takes in is not
        /// in the step, and what the treatment brings with it would be lost without a word.
        /// </summary>
        private static IEnumerable<(Severity, string, string)> Brings(ManagementItem management, IReadOnlyList<ComponentDeclaration> components)
        {
            bool planned = management.DateApplications.Any(a => a.WaterMM > 0)
                           || management.GrowthStageApplications.Any(a => a.WaterMM > 0);
            bool automatic = management.AutoIrrigAtSow || management.AutoIrrigAfterEmergence;
            bool nitrogen = management.DateApplications.Any(a => a.Nitrogen > 0)
                            || management.GrowthStageApplications.Any(a => a.Nitrogen > 0);
            foreach (var (step, brought) in new[] { ("Fertilisation", nitrogen), ("Scheduled irrigation", planned), ("Automatic irrigation", automatic) })
                if (brought && components.All(m => m.Name != step))
                    yield return (Severity.Warning, $"{step} without effect",
                        "the treatment sets it and no component of the step takes in what it brings: it will not be applied.");
        }

        /// <summary>
        /// The stages the treatment names, against the stage calendars: the management's (its own, else its species'), the
        /// simulation's (the run's, else the species'), and what the step publishes of the stages reached. A stage the
        /// simulation cannot date is an application never made, or an irrigation window never opened.
        /// </summary>
        private static IEnumerable<(Severity, string, string)> Stages(ManagementItem management, IReadOnlyList<ComponentDeclaration> components)
        {
            var named = management.GrowthStageApplications
                .Where(a => a.WaterMM > 0 || a.Nitrogen > 0)
                .Select(a => (Stage: a.GrowthStage, Use: "an application"))
                .ToList();
            if (management.AutoIrrigAfterEmergence && management.GSIrrEme)
            {
                named.Add((management.StartIrrigGS, "the start of the irrigation window"));
                named.Add((management.EndIrrigGS, "the end of the irrigation window"));
            }
            named = named.Where(n => !string.IsNullOrWhiteSpace(n.Stage) && n.Stage != "Unknown").ToList();
            if (named.Count == 0) yield break;

            StageCalendarRegistry registry;
            StageCalendarRegistry.Calendar own = null, simulation = null;
            string problem = null;
            try
            {
                registry = StageCalendarRegistry.Model;
                // the words the model's phenology reaches each stage on: its bridges, species by species
                var phenology = DeclaredStep.ForLoadedProject()?.Phenology ?? PhenologyBridge.None;
                own = phenology.Bind(registry.For(management.StageCalendar, management.Species), management.Species);
                simulation = phenology.Bind(registry.For(StageCalendarRegistry.RunCalendar, management.Species), management.Species);
            }
            catch (Exception e) { problem = e.Message; }
            if (problem != null)
            {
                yield return (Severity.Error, "Stage calendar", problem);
                yield break;
            }
            if (own == null || simulation == null)
            {
                yield return (Severity.Warning, "No stage calendar",
                    $"neither the treatment nor its species names a stage calendar ({StageCalendarRegistry.FileName}): its stages will never be reached.");
                yield break;
            }

            foreach (var (stage, use) in named.Distinct())
            {
                if (own.Named(stage) == null)
                {
                    yield return (Severity.Warning, $"Stage {stage}",
                        $"{use} names a stage the calendar “{own.Name}” does not have: it will never be reached.");
                    continue;
                }
                var there = StageCalendarRegistry.Translate(own, simulation, stage);
                if (there == null)
                    yield return (Severity.Warning, $"Stage {stage}",
                        $"{use} names a stage the simulation's calendar “{simulation.Name}” has no equivalent of: it will never be reached.");
                else if (string.IsNullOrEmpty(simulation.Named(there)?.Phenology))
                    yield return (Severity.Warning, $"Stage {there}",
                        $"{use} names a stage of the calendar “{simulation.Name}” the model's phenology reaches on no word (its <calendar> in the .model.xml): it will never be reached.");
            }

            var publishes = StageCalendar.PhenologyStages;
            if (!components.Any(m => m.Outputs.Contains(publishes, StringComparer.Ordinal)))
                yield return (Severity.Warning, "No component publishes the stages reached",
                    $"the treatment names stages and no component of the step writes {publishes}: none will be reached.");
        }

        /// <summary>
        /// What an option of the treatment makes a component read (<c>&lt;in … when="…"/&gt;</c>), and no component of the step
        /// writes: the run would refuse it before its first step; said here, with the option to untick.
        /// </summary>
        private static IEnumerable<(Severity, string, string)> Conditions(ManagementItem management, IReadOnlyList<ComponentDeclaration> components)
        {
            var written = components.SelectMany(m => m.Outputs).ToHashSet(StringComparer.Ordinal);
            foreach (var component in components)
                foreach (var input in component.Inputs.Where(i => i.WhenParameters.Count > 0 && !i.IsConstant))
                {
                    if (written.Contains(input.Key) || SimulationContract.IsSet(input.Key)) continue;
                    var on = input.WhenParameters
                        .Select(p => (Parameter: p, Setting: component.Parameters.FirstOrDefault(x => x.Name == p)))
                        .Where(p => IsOn(p.Setting, management))
                        .ToList();
                    if (on.Count == 0) continue;
                    var options = string.Join(", ", on.Select(p => p.Setting?.Source == ParameterSource.Project ? p.Setting.Reference : p.Parameter));
                    yield return (Severity.Error, $"{component.Name} reads {input.Key}",
                        $"because the treatment sets {options}, and no component of the step writes it: the run will stop. "
                        + "Untick the option, or run a step that writes it.");
                }
        }

        /// <summary>
        /// Whether a component's parameter, as the treatment sets it, is on: true, non-zero, a list not empty. What cannot be
        /// read here (a parameter file's, a path outside the management) is taken as on: the run says the last word.
        /// </summary>
        private static bool IsOn(ComponentParameter parameter, ManagementItem management)
        {
            if (parameter == null) return true;
            object value;
            switch (parameter.Source)
            {
                case ParameterSource.Constant:
                    value = parameter.Reference;
                    break;
                case ParameterSource.Project when parameter.Reference?.StartsWith("management.", StringComparison.Ordinal) == true:
                    if (!DocumentFields.TryValue("management", management, parameter.Reference.Substring("management.".Length), out value))
                        return true;
                    break;
                default:
                    return true;
            }
            return value switch
            {
                null => false,
                bool b => b,
                string s => !string.IsNullOrWhiteSpace(s) && s != "0" && !s.Equals("false", StringComparison.OrdinalIgnoreCase),
                ICollection c => c.Count > 0,
                IConvertible n => Convert.ToDouble(n, CultureInfo.InvariantCulture) != 0,
                _ => true,
            };
        }
    }

    /// <summary>
    /// The steps a site's weather files cover: the first and the last, read off the year and the day of the year that
    /// begin every row, whatever the format. Null when no file reads.
    /// </summary>
    public static class WeatherSpan
    {
        public static (DateTime First, DateTime Last)? Of(SiteItem site)
        {
            try
            {
                var files = site?.WeatherFiles?.Select(w => w.AbsoluteFile).Where(f => !string.IsNullOrEmpty(f) && File.Exists(f)).ToList();
                if (files == null || files.Count == 0) return null;
                DateTime? first = null, last = null;
                foreach (var line in files.SelectMany(File.ReadLines))
                {
                    var cells = line.Split(new[] { ' ', '\t', ';' }, StringSplitOptions.RemoveEmptyEntries);
                    if (cells.Length < 2 || cells[0].StartsWith("#")
                        || !double.TryParse(cells[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var year)
                        || !double.TryParse(cells[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var day)
                        || year < 1 || year > 9999 || day < 1 || day > 366) continue;
                    var date = new DateTime((int)year, 1, 1).AddDays(day - 1);
                    if (first == null || date < first) first = date;
                    if (last == null || date > last) last = date;
                }
                return first == null ? null : (first.Value, last.Value);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
