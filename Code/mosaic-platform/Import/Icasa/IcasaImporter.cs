using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Reflection;

using Mosaic.Outputs;
using Mosaic.Orchestration;
using Mosaic.Project;
using Mosaic.Registry;

namespace Mosaic.Import.Icasa
{
    /// <summary>
    /// The ICASA workbook made into a MOSAIC project, in two steps: <see cref="Analyse"/> reads the workbook as it
    /// is delivered and decides everything, reporting it, and writes nothing; <see cref="ProjectWriter.Write"/> writes the
    /// plan when the report holds no error.
    ///
    /// <para><b>The rules</b> are those of the ICASA data standard (AgMIP). One run per treatment × cultivar of the
    /// Plots sheet; one management per treatment; one site per weather dataset; one soil per soil profile; one variety per
    /// cultivar, under its own name. What the workbook does not give is the model's default, and said so; what would stop
    /// or hang a run is an error before it is written. The scientific choices stay the user's: the report says what was
    /// taken, where from, and what not.</para>
    /// </summary>
    public static class IcasaImporter
    {
        private static readonly string[] Unread = { "ReadMe_format", "Comments", "Definitions", "Institutions", "Persons", "Crop_codes", "Codes", "Dataset_description" };

        /// <summary>The weather a run needs before its first simulated day (the model's reader looks back over it).</summary>
        private const int WeatherDaysBefore = 11;

        public static ImportPlan Analyse(ImportOptions options)
        {
            var plan = new ImportPlan { Options = options };
            var report = plan.Report;

            var models = Mosaic.Orchestration.DeclaredStep.Models();
            if (string.IsNullOrWhiteSpace(options.Model))
                report.Error("model", "", $"No model chosen for the project ({string.Join(", ", models)}).");
            else if (!models.Contains(options.Model, StringComparer.OrdinalIgnoreCase))
                report.Error("model", options.Model, $"Model unknown ({string.Join(", ", models)}).");

            var parameters = ReadParameters(plan);
            if (!File.Exists(options.Workbook))
            {
                report.Error("workbook", "", $"Workbook not found: {options.Workbook}");
                return plan;
            }

            IcasaWorkbook book;
            try { book = new IcasaWorkbook(options.Workbook); }
            catch (Exception e)
            {
                report.Error("workbook", Path.GetFileName(options.Workbook), "The workbook cannot be read: " + e.Message);
                return plan;
            }

            try
            {
                Analyse(plan, book, parameters);
            }
            catch (Exception e)
            {
                report.Error("workbook", Path.GetFileName(options.Workbook), $"The analysis stopped: {e.Message}");
            }

            // the cells read as numbers or dates that were not, the ICASA missing-value codes: said, sheet by sheet
            foreach (var sheet in book.ReadSheets)
            {
                foreach (var (code, (count, example)) in sheet.Unreadable)
                    report.Warn("workbook", sheet.Name, $"{code}: {count} unreadable value(s), treated as missing (for example {example}).", sheet.Name);
                foreach (var (code, (count, example)) in sheet.MissingCodes)
                    report.Info("workbook", sheet.Name, $"{code}: {count} missing-value code(s) (−99…) read as missing (for example {example}).", sheet.Name);
            }

            return plan;
        }

        private static void Analyse(ImportPlan plan, IcasaWorkbook book, ParameterInputs parameters)
        {
            var options = plan.Options;
            var report = plan.Report;
            plan.Name = ProjectName(options, book);
            var weather = WeatherSheets(book, report);
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var w in weather) used.Add(w.Name);
            int errorsBefore = report.Count(Severity.Error);   // the parameter files' own: they do not stop the workbook's analysis

            IcasaSheet Need(string name)
            {
                var s = book.Sheet(name);
                if (s == null) report.Error("workbook", name, $"Sheet '{name}' missing: the import cannot be done without it.");
                else if (s.Rows.Count == 0) report.Error("workbook", name, $"Sheet '{name}' has no readable data (are the ICASA codes on a header row?).", name);
                used.Add(name);
                return s;
            }

            IcasaSheet May(string name)
            {
                used.Add(name);
                var s = book.Sheet(name);
                if (s != null && s.Rows.Count == 0 && s.Codes.Count == 0)
                    report.Warn("workbook", name, "Sheet without readable ICASA codes: ignored.", name);
                return s;
            }

            var treatments = Need("Treatments");
            var plots = Need("Plots");
            var planting = Need("Planting_events");
            var soilMeta = Need("Soil_metadata");
            var soilLayers = Need("Soil_profile_layers");
            var stations = Need("Weather_stations");
            if (report.Count(Severity.Error) > errorsBefore || weather.Count == 0) return;

            var context = new Context(book, report, treatments, May("Experiment_description"), May("Genotypes"), planting,
                May("Fertilizer_events"), May("Irrigation_events"), May("Harvest_events"), May("Residue"), May("Env_modifications"),
                stations, weather, soilMeta, soilLayers, Codes(book)) { Crops = parameters.Species };
            foreach (var name in new[] { "Tillage_events", "Chemicals_events" })
                if (May(name) is { Rows.Count: > 0 } s)
                    report.Info("management", name, $"{s.Rows.Count} rows not modelled by MOSAIC, not imported.", name);
            if (book.Sheet("Initial_conditions") is { Rows.Count: > 0 } || book.Sheet("initial_condition_layers") is { Rows.Count: > 0 })
                report.Warn("management", "Initial_conditions", "Initial conditions present but not yet read by the import: the model's defaults.");
            used.Add("Initial_conditions");
            used.Add("initial_condition_layers");

            // ---------------------------------------------------------------- the treatments: one each, names usable as file names
            foreach (var dup in treatments.Rows.GroupBy(r => r.Text("TREAT_ID")).Where(g => g.Key.Length > 0 && g.Count() > 1))
                report.Error("runs", dup.Key, "TREAT_ID given several times in Treatments: it must be unique.", string.Join(", ", dup.Select(r => r.Source("TREAT_ID"))));

            // ---------------------------------------------------------------- the runs: treatment × cultivar of the Plots
            var runs = new List<(string Treatment, string Cultivar)>();
            foreach (var row in plots.Rows)
            {
                var t = row.Text("TREAT_ID");
                var c = row.Text("CUL_NAME");
                if (t.Length == 0 || c.Length == 0)
                {
                    report.Warn("runs", $"Plots row {row.Number}", "Plot without TREAT_ID or CUL_NAME: ignored.", row.Source(t.Length == 0 ? "TREAT_ID" : "CUL_NAME"));
                    continue;
                }

                if (!runs.Contains((t, c))) runs.Add((t, c));
            }

            if (runs.Count == 0) report.Error("runs", "Plots", "No plot with TREAT_ID and CUL_NAME: no run to create.");
            report.Info("runs", "", $"{runs.Count} runs (treatment × cultivar) from {plots.Rows.Count} plots; the replicates are averaged in the observations.", "Plots");
            foreach (var (t, c) in runs)
                foreach (var (what, value) in new[] { ("TREAT_ID", t), ("CUL_NAME", c) })
                    if (value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                        report.Error("runs", value, $"{what} contains a character not allowed in a file name (/ \\ : * ? \" < > |): rename it.", "Plots");

            foreach (var t in runs.Select(r => r.Treatment).Distinct())
            {
                var tr = treatments.Rows.FirstOrDefault(r => r.Text("TREAT_ID") == t);
                if (tr == null)
                {
                    report.Error("runs", t, "Treatment of the plots missing from the Treatments sheet.", "Plots");
                    continue;
                }

                var management = context.Management(tr, runs.Where(r => r.Treatment == t).Select(r => r.Cultivar).ToList());
                if (management != null) plan.Managements.Add(management);
            }

            foreach (var (t, cultivar) in runs)
            {
                var tr = treatments.Rows.FirstOrDefault(r => r.Text("TREAT_ID") == t);
                var m = plan.Managements.FirstOrDefault(x => x.Name == t);
                if (tr == null || m == null) continue;
                var site = context.SiteName(tr);
                var soil = tr.Text("SOIL_ID");
                if (site.Length == 0) report.Error("site", t, "Treatment without WST_DATASET or WST_ID: no weather.", tr.Source("WST_ID"));
                else if (site.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    report.Error("site", site, "Weather dataset name with a character not allowed in a file name: rename it.", tr.Source("WST_DATASET"));
                else if (plan.Sites.All(s => s.Name != site) && context.Site(tr) is { } sp) plan.Sites.Add(sp);
                if (soil.Length == 0) report.Error("soil", t, "Treatment without SOIL_ID.", tr.Source("SOIL_ID"));
                else if (plan.Soils.All(s => s.Name != soil) && context.Soil(soil) is { } so) plan.Soils.Add(so);
                plan.Runs.Add(new RunPlan($"{t}-{cultivar}", t, cultivar, site, soil));
            }

            CheckWeatherCoverage(plan);
            plan.Species = parameters.Species;
            plan.Crop = CropOf(plan, parameters.Species);
            ComposeParameters(plan, runs.Select(r => r.Cultivar).Distinct().ToList(), parameters);
            context.Observations(plan, runs, used);
            ChooseOutputs(plan);

            foreach (var name in book.SheetNames.Where(n => !used.Contains(n)))
            {
                if (name.StartsWith("Obs", StringComparison.OrdinalIgnoreCase)) continue;      // said by the observations
                if (Unread.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
                if (name.StartsWith("Weather_daily", StringComparison.OrdinalIgnoreCase)) continue;  // said by the weather
                report.Info("workbook", name, "Sheet not read by the import.", name);
            }
        }

        /// <summary>
        /// Every run's weather covers its simulation: from <see cref="WeatherDaysBefore"/> days before its first day to after
        /// its sowing — or the model's reader stops every run of the site.
        /// </summary>
        private static void CheckWeatherCoverage(ImportPlan plan)
        {
            foreach (var group in plan.Runs.GroupBy(r => (r.Management, r.Site)))
            {
                var m = plan.Managements.FirstOrDefault(x => x.Name == group.Key.Management);
                var site = plan.Sites.FirstOrDefault(s => s.Name == group.Key.Site);
                if (m == null || site == null || site.Days.Count == 0) continue;
                var need = m.Start.AddDays(-WeatherDaysBefore);
                if (site.Days[0].Date > need)
                    plan.Report.Error("weather", m.Name, $"The weather of '{site.Name}' starts on {site.Days[0].Date:yyyy-MM-dd}: it is needed from {need:yyyy-MM-dd} ({WeatherDaysBefore} days before the start of the simulation, on {m.Start:yyyy-MM-dd}).", site.Name);
                if (site.Days[^1].Date <= m.SowingDate)
                    plan.Report.Error("weather", m.Name, $"The weather of '{site.Name}' stops on {site.Days[^1].Date:yyyy-MM-dd}, before sowing ({m.SowingDate:yyyy-MM-dd}).", site.Name);
            }
        }

        // ------------------------------------------------------------------ choices around the workbook

        private static string ProjectName(ImportOptions options, IcasaWorkbook book)
        {
            var name = options.Name.Trim();
            if (name.Length == 0)
                name = book.Sheet("Dataset_description")?.Rows.Select(r => r.Text("SUITEID")).FirstOrDefault(s => s.Length > 0) ?? "";
            name = Plain(name);
            if (name.Length == 0) name = Plain(Path.GetFileNameWithoutExtension(options.Workbook));
            return name.Length == 0 ? "Project" : name;
        }

        /// <summary>
        /// A name a folder and the project's files can carry anywhere: accents dropped, letters, digits, - and _ kept, any
        /// other run of characters made one _; a name Windows reserves (CON, NUL, COM1…) gets a _ after it.
        /// </summary>
        public static string Plain(string text)
        {
            var b = new System.Text.StringBuilder();
            foreach (var c in (text ?? "").Normalize(System.Text.NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_') b.Append(c);
                else if (b.Length > 0 && b[^1] != '_') b.Append('_');
            }
            var name = b.ToString().Trim('_', '-');
            var reserved = new[] { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
                                   "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };
            return reserved.Contains(name, StringComparer.OrdinalIgnoreCase) ? name + "_" : name;
        }

        /// <summary>The daily weather: every sheet named Weather_daily… that holds weather (TMAX); the others are said.</summary>
        private static List<IcasaSheet> WeatherSheets(IcasaWorkbook book, ImportReport report)
        {
            var candidates = book.SheetNames.Where(n => n.StartsWith("Weather_daily", StringComparison.OrdinalIgnoreCase))
                .Select(book.Sheet).ToList();
            if (candidates.Count == 0)
            {
                report.Error("weather", "Weather_daily", "No Weather_daily sheet: no weather.");
                return candidates;
            }

            int Filled(IcasaSheet s) => s.Rows.Count(r => r.Value("TMAX") != null);
            var kept = candidates.Where(c => Filled(c) > 0).ToList();
            if (kept.Count == 0) report.Error("weather", candidates[0].Name, "No day with TMAX in the Weather_daily sheets.");
            foreach (var other in candidates.Where(c => !kept.Contains(c)))
                report.Warn("weather", other.Name, $"Sheet without any filled day (TMAX): ignored; the weather is read from {string.Join(", ", kept.Select(k => $"'{k.Name}'"))}.", other.Name);
            return kept;
        }

        /// <summary>The Codes sheet as code → label (FE001 → Ammonium nitrate…): the header is the row holding « Code » and « Description ».</summary>
        private static Dictionary<string, string> Codes(IcasaWorkbook book)
        {
            var codes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var raw = book.Raw("Codes");
            foreach (var (number, header) in raw.Take(10))
            {
                string Column(string title) => header.FirstOrDefault(p => p.Value.ToString().Trim().Equals(title, StringComparison.OrdinalIgnoreCase)).Key;
                var code = Column("Code");
                var label = Column("Description");
                if (code == null || label == null) continue;
                foreach (var row in raw.Where(p => p.Key > number).Select(p => p.Value))
                    if (row.TryGetValue(code, out var c) && row.TryGetValue(label, out var l))
                        codes.TryAdd(c.ToString().Trim(), l.ToString().Trim());
                break;
            }

            return codes;
        }

        /// <summary>
        /// What the parameters start from: the values of the model the project starts from, and the species; the user's own
        /// crop library, when given: its parameter set and its varieties. The species the workbook grows is known only once
        /// it is read: the keys its step reads are taken then (<see cref="ComposeParameters"/>).
        /// </summary>
        private sealed class ParameterInputs
        {
            public ModelParameters Parameters;
            public SpeciesRegistry Species;
            public string Library = "";
            public ParameterItem ParameterSet;
            public Dictionary<string, ParameterItem> Varieties;
            public string Reference = "";
        }

        /// <summary>An item of a crop library: its values and its comments.</summary>
        private sealed record ParameterItem(string Name, Dictionary<string, double> Values, string Comments);

        private static ParameterInputs ReadParameters(ImportPlan plan)
        {
            var o = plan.Options;
            var r = plan.Report;
            var inputs = new ParameterInputs { Parameters = ModelParameters.OfModel(o.Model) };
            if (inputs.Parameters.Problem != null) r.Error("parameters", o.Model, inputs.Parameters.Problem);
            try { inputs.Species = SpeciesRegistry.OfModel(o.Model); }
            catch (Exception e) { r.Error("parameters", SpeciesRegistry.FileName, $"Species registry unreadable: {e.Message}"); }
            if (!Templates.Conditions().Contains(o.EnvirotypingItem, StringComparer.Ordinal))
                r.Error("conditions", o.EnvirotypingItem, "Conditions unknown to the project template.");

            var library = o.CropLibrary.Trim();
            if (library.Length == 0) return inputs;
            var file = Path.GetFileName(library);
            if (!File.Exists(library)) { r.Error("parameters", file, "Crop library not found.", library); return inputs; }
            Dictionary<string, ParameterItem> sets, varieties;
            try { (sets, varieties) = Library(library); }
            catch (Exception e) when (e is FormatException or IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                r.Error("parameters", file, $"Crop library unreadable: {e.Message}", library);
                return inputs;
            }
            if (sets.Count == 0 && varieties.Count == 0) { r.Error("parameters", file, "The crop library holds no parameter set and no variety.", library); return inputs; }

            inputs.Library = library;
            if (sets.Count > 0)
            {
                var name = ItemNamed(sets.Keys, o.ParameterSet);
                if (name == null) r.Error("parameters", o.ParameterSet, $"Parameter set '{o.ParameterSet}' missing from {file}.");
                else
                {
                    inputs.ParameterSet = sets[name];
                    plan.SpeciesItem = name;
                    plan.SpeciesSource = $"'{name}' ({file})";
                    r.Info("parameters", name, $"Parameter set read from {file}.", library);
                }
            }
            if (varieties.Count > 0)
            {
                var reference = ItemNamed(varieties.Keys, o.ReferenceVariety);
                if (reference == null) r.Error("parameters", o.ReferenceVariety, $"Reference variety '{o.ReferenceVariety}' missing from {file}.");
                else
                {
                    inputs.Varieties = varieties;
                    inputs.Reference = reference;
                }
            }
            return inputs;
        }

        /// <summary>The parameter sets and the varieties a crop library holds, by name.</summary>
        private static (Dictionary<string, ParameterItem> ParameterSets, Dictionary<string, ParameterItem> Varieties) Library(string path)
        {
            var sets = new List<CropParameterItem>();
            var varieties = new List<CropParameterItem>();
            CropLibrary.Read(path, sets, varieties);
            static Dictionary<string, ParameterItem> ByName(List<CropParameterItem> items) => items.ToDictionary(i => i.Name,
                i => new ParameterItem(i.Name, new Dictionary<string, double>(i.ParamValue, StringComparer.Ordinal), i.Comments ?? ""), StringComparer.Ordinal);
            return (ByName(sets), ByName(varieties));
        }

        /// <summary>The names of a crop library's parameter sets and varieties; none when it does not read.</summary>
        public static (IReadOnlyList<string> ParameterSets, IReadOnlyList<string> Varieties) Names(string path)
        {
            if (!File.Exists(path)) return (Array.Empty<string>(), Array.Empty<string>());
            try
            {
                var (sets, varieties) = Library(path);
                return (sets.Keys.ToList(), varieties.Keys.ToList());
            }
            catch (Exception) { return (Array.Empty<string>(), Array.Empty<string>()); }
        }

        /// <summary>The item of that name: the exact one, else the only one that differs by case alone; null when none or several.</summary>
        private static string ItemNamed(IEnumerable<string> names, string name)
        {
            var all = names.ToList();
            if (all.Contains(name, StringComparer.Ordinal)) return name;
            var near = all.Where(n => n.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
            return near.Count == 1 ? near[0] : null;
        }

        /// <summary>
        /// The quantities the workbooks and the model code differently, and that are the same: the observed code, then the
        /// model's. NSLD1, « soil nitrogen by layer », is in FFAST the layer's mineral nitrogen (NO3 + NH4, kg N/ha) — the
        /// model's NILD.
        /// </summary>
        private static readonly Dictionary<string, string> SameQuantity = new(StringComparer.OrdinalIgnoreCase) { ["NSLD1"] = "NILD" };

        /// <summary>
        /// The model's columns the observations measure — by their code, else by their long name —, looked up among the
        /// tables the model's outputs file declares (one row per run for the summary observations, per step for the daily
        /// ones, per soil layer for the layers'). The tables write every column, so nothing is to select; the observed
        /// variables no table writes are said: they are left out of the comparison.
        /// </summary>
        private static void ChooseOutputs(ImportPlan plan)
        {
            var o = plan.Options;
            var r = plan.Report;
            if (plan.SummaryObservations.IsEmpty && plan.DailyObservations.IsEmpty && plan.SoilLayerObservations.IsEmpty) return;

            // what the model writes: the tables its outputs file declares, one row per run, per step, per soil layer
            Mosaic.Outputs.Declared.OutputsFile outputs;
            try { outputs = DeclaredStep.ForModel(o.Model).Outputs; }
            catch (Exception e) { r.Warn("outputs", o.Model, $"The model's outputs are not readable ({e.Message}): the observed variables are not checked.", ""); return; }
            List<(string Code, string Name)> Declared(Func<Mosaic.Outputs.Declared.OutputTable, bool> kind) =>
                outputs.Tables.Where(kind).SelectMany(t => t.Columns).Select(c => (c.Name, c.Description)).Distinct().ToList();
            var missing = new List<string>();
            var renamed = new List<string>();
            foreach (var (table, page) in new[] { (plan.SummaryObservations, Declared(t => !t.EveryStep)),
                                                  (plan.DailyObservations, Declared(t => t.EveryStep && t.LayerThickness == null && t.By == null)),
                                                  (plan.SoilLayerObservations, Declared(t => t.LayerThickness != null)) })
                for (int i = 0; i < table.Codes.Count; i++)
                {
                    var code = table.Codes[i];
                    var name = i < table.LongNames.Count ? table.LongNames[i] : "";
                    if (code is "RUID" or "DATE" or "SATL" or "SABL") continue;
                    // a quantity ICASA and the model code differently: written under the model's code, so that it pairs
                    if (SameQuantity.TryGetValue(code, out var ours) && page.FirstOrDefault(v => v.Code == ours) is { Code: not null } same)
                    {
                        table.Codes[i] = same.Code;
                        table.LongNames[i] = same.Name;
                        renamed.Add($"{name} ({code} observed, compared as the model's {same.Code}, {same.Name})");
                        continue;
                    }
                    // by its code, else by its name
                    var found = page.FirstOrDefault(v => v.Code == code);
                    if (found.Code == null) found = page.FirstOrDefault(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));
                    if (found.Code == null) { missing.Add($"{name} ({code})"); continue; }
                    if (found.Code != code) renamed.Add($"{name} ({code} observed, {found.Code} simulated)");
                }

            if (renamed.Count > 0)
                r.Info("outputs", string.Join(", ", renamed), "Observed under another code than the model's: compared with the model's same quantity.", "Obs");
            if (missing.Count > 0)
                r.Info("outputs", $"{missing.Count} variable(s)", "Observed but not simulated by the model, left out of the comparison: "
                                                                 + string.Join(", ", missing) + ".", "Obs");
        }

        /// <summary>
        /// The species the workbook grows: its managements' (<see cref="ManagementPlan.Species"/>), one per project, and one
        /// the import can write (the model's <grows import="true">); null, and said, otherwise.
        /// </summary>
        private static SpeciesRegistry.Crop CropOf(ImportPlan plan, SpeciesRegistry species)
        {
            if (species == null) return null;
            var named = plan.Managements.Select(m => m.Species).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (named.Count > 1)
            {
                plan.Report.Error("management", string.Join(", ", named), "Several species in the workbook: one project per species.", "Genotypes");
                return null;
            }

            var crop = named.Count == 0 ? species.First : species.Of(named[0]);
            if (crop == null) return null;   // said by the management
            if (!crop.Import)
            {
                plan.Report.Error("management", crop.Label, $"The species {crop.Label} is not yet supported by the ICASA import.", "Genotypes");
                return null;
            }

            return crop;
        }

        /// <summary>
        /// What the species' files need: the values the model gives, then those of the parameters its components read and it says
        /// nothing of, at their package's default — said, since they are no one's species'.
        /// </summary>
        private static List<ModelParameters.Entry> Needed(ModelParameters values, string model, SpeciesRegistry.Crop crop, ImportReport r)
        {
            var needed = values.OfSpecies(crop.Name).ToList();
            var known = needed.Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
            if (!DeclaredStep.Models().Contains(model, StringComparer.OrdinalIgnoreCase)) return needed;
            foreach (var component in DeclaredStep.Resolve(ComponentSelection.At(DeclaredStep.ModelFile(model)),
                                                           ComponentRegistry.Load(), new List<string>()).SelectMany(c => c.Called))
                foreach (var parameter in component.Parameters.Where(p => p.Source == ParameterSource.File && !p.Optional && known.Add(p.FileName)))
                {
                    var defined = ParameterDefinitions.Of(component, parameter, values, crop.Name);
                    if (defined.Default is not double value)
                    {
                        r.Error("parameters", parameter.FileName, $"Read by {component.Name}: neither the model nor its package gives it a value.", model);
                        continue;
                    }
                    needed.Add(new ModelParameters.Entry(parameter.FileName, value, ParameterDefinitions.InVariety(defined, values, crop.Name), false, null, null, defined.DefaultSource));
                    r.Default("parameters", parameter.FileName, $"The model gives it no value for {crop.Label}: the default of {defined.DefinedBy}.", model);
                }
            return needed;
        }

        /// <summary>
        /// The project's crop library. Each cultivar a variety of its own name: its entry in the user's library (any case),
        /// else the reference variety, else nothing — to be calibrated, and said so. A key stays where the user's library
        /// puts it; a key the step reads and it does not give goes where the model says it lives, with the model's value,
        /// and is said. Optional keys too: « optional » says a key is read only under some option of the project (the roots'
        /// architecture, the drought as a potential…), and a component that reads one absent gets NaN.
        /// </summary>
        private static void ComposeParameters(ImportPlan plan, List<string> cultivars, ParameterInputs inputs)
        {
            var r = plan.Report;
            var crop = plan.Crop;
            if (crop == null || inputs.Parameters == null) return;
            var model = plan.Options.Model;
            var library = Path.GetFileName(inputs.Library);
            static string F(double v) => v.ToString("R", CultureInfo.InvariantCulture);

            var needed = Needed(inputs.Parameters, model, crop, r);
            if (inputs.ParameterSet == null)
            {
                plan.SpeciesItem = crop.Name;
                plan.SpeciesSource = "the model's values";
                r.Default("parameters", crop.Label, $"{crop.Label} species parameters: the model's values, to calibrate.", model);
            }

            // what the user's library holds that the species' step does not read: kept as it is, said once
            var read = needed.Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
            var unread = (inputs.ParameterSet?.Values.Keys ?? Enumerable.Empty<string>())
                .Concat(inputs.Varieties?.Values.SelectMany(v => v.Values.Keys) ?? Enumerable.Empty<string>())
                .Where(k => !read.Contains(k)).Distinct().OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
            if (unread.Count > 0 && read.Count > 0)
                r.Info("parameters", library, $"{unread.Count} parameter(s) that no component of the {crop.Label} step reads, kept as they are: "
                                              + string.Join(", ", unread.Take(8)) + (unread.Count > 8 ? "…" : "") + ".", inputs.Library);

            var chosen = cultivars.Select(c =>
            {
                var own = inputs.Varieties == null ? null : ItemNamed(inputs.Varieties.Keys, c);
                var source = own ?? (inputs.Varieties != null ? inputs.Reference : null);
                return (Cultivar: c, Own: own, Item: source == null ? null : inputs.Varieties[source]);
            }).ToList();
            var inVarieties = chosen.Where(x => x.Item != null).SelectMany(x => x.Item.Values.Keys).ToHashSet(StringComparer.Ordinal);

            foreach (var (key, value) in inputs.ParameterSet?.Values ?? new Dictionary<string, double>()) plan.SpeciesValues[key] = value;
            foreach (var p in needed.Where(p => !p.InVariety && !plan.SpeciesValues.ContainsKey(p.Key) && !inVarieties.Contains(p.Key)))
            {
                if (p.Default is not double d) { r.Error("parameters", p.Key, "The model gives this parameter no value.", model); continue; }
                plan.SpeciesValues[p.Key] = d;
                if (inputs.ParameterSet != null)
                    r.Default("parameters", $"{p.Key} = {F(d)}", $"Missing from {library}: the model's value.", model);
            }

            var said = new HashSet<(string, string)>();
            foreach (var x in chosen)
            {
                var values = new Dictionary<string, double>(x.Item?.Values ?? new Dictionary<string, double>(), StringComparer.Ordinal);
                foreach (var p in needed.Where(p => !plan.SpeciesValues.ContainsKey(p.Key) && !values.ContainsKey(p.Key)))
                {
                    if (p.Default is not double d) { r.Error("parameters", p.Key, "The model gives this parameter no value.", model); continue; }
                    values[p.Key] = d;
                    if (x.Item != null && said.Add((x.Item.Name, p.Key)))
                        r.Default("parameters", $"{p.Key} = {F(d)}", $"Missing from variety '{x.Item.Name}' ({library}): the model's value.", model);
                }

                foreach (var key in values.Keys.Where(k => plan.SpeciesValues.TryGetValue(k, out var s) && !s.Equals(values[k])))
                    r.Error("parameters", $"{x.Cultivar}: {key}", $"Two values, {F(plan.SpeciesValues[key])} for the species and {F(values[key])} for the variety: the run would stop. Remove it from one of the two.", library);

                var comments = x.Own != null ? $"Parameters of '{x.Own}' ({library})."
                    : x.Item != null ? $"TO CALIBRATE: parameters of '{x.Item.Name}' ({library}), the cultivar having none."
                    : $"TO CALIBRATE: values of the model {model}.";
                plan.Varieties.Add(new VarietyPlan(x.Cultivar, x.Own ?? x.Item?.Name ?? "", x.Own == null, values,
                                                   comments + (x.Item?.Comments.Length > 0 ? " — " + x.Item.Comments : "")));
                if (x.Own != null) r.Info("parameters", x.Cultivar, $"Variety parameters taken from '{x.Own}'.", inputs.Library);
                else if (x.Item != null)
                    r.Default("parameters", x.Cultivar, $"Cultivar without parameters in {library}: it starts from '{x.Item.Name}', to calibrate on the observations.", "Genotypes");
                else r.Default("parameters", x.Cultivar, "Cultivar without parameters: it starts from the model's values, to calibrate on the observations.", "Genotypes");
            }

            plan.SpeciesComments = (inputs.ParameterSet != null
                ? $"Parameters of {plan.SpeciesSource}, completed by the model's values."
                : $"TO CALIBRATE: values of the model {model}.")
                + (inputs.ParameterSet?.Comments.Length > 0 ? " — " + inputs.ParameterSet.Comments : "");
        }

        // ------------------------------------------------------------------ the rules, sheet by sheet

        private sealed class Context
        {
            private static readonly string[] LevelOf = { "FE", "IR", "PL", "HA", "RE" };

            private readonly IcasaWorkbook _book;
            private readonly ImportReport _r;
            private readonly IcasaSheet _treatments, _experiments, _genotypes, _planting, _fertilizer, _irrigation, _harvest, _residue, _env,
                _stations, _soilMeta, _soilLayers;
            private readonly List<IcasaSheet> _weather;
            private readonly Dictionary<string, string> _codes;

            private SpeciesRegistry _species;

            /// <summary>The registry of the species: which species a crop code names.</summary>
            public SpeciesRegistry Crops { init => _species = value; }

            public Context(IcasaWorkbook book, ImportReport r, IcasaSheet treatments, IcasaSheet experiments, IcasaSheet genotypes,
                IcasaSheet planting, IcasaSheet fertilizer, IcasaSheet irrigation, IcasaSheet harvest, IcasaSheet residue, IcasaSheet env,
                IcasaSheet stations, List<IcasaSheet> weather, IcasaSheet soilMeta, IcasaSheet soilLayers, Dictionary<string, string> codes)
            {
                _book = book; _r = r; _treatments = treatments; _experiments = experiments; _genotypes = genotypes; _planting = planting;
                _fertilizer = fertilizer; _irrigation = irrigation; _harvest = harvest; _residue = residue; _env = env; _stations = stations;
                _weather = weather; _soilMeta = soilMeta; _soilLayers = soilLayers; _codes = codes;
            }

            /// <summary>
            /// A treatment's rows of an event sheet: its own, and those of its experiment that name no treatment — at the
            /// treatment's level of that factor (FE, IR, PL, HA, RE): none when the treatment's level is 0.
            /// </summary>
            private IEnumerable<IcasaRow> Of(IcasaSheet sheet, IcasaRow treatment, string level, string what)
            {
                if (sheet == null) yield break;
                var t = treatment.Text("TREAT_ID");
                var eid = treatment.Text("EID");
                var own = treatment.Value(level);
                foreach (var row in sheet.Rows)
                {
                    var rt = row.Text("TREAT_ID");
                    if (rt == t) { yield return row; continue; }
                    if (rt.Length > 0 || eid.Length == 0 || row.Text("EID") != eid) continue;
                    if (own == 0) continue;
                    if (own != null && row.Value(level) is { } rl && rl != own) continue;
                    _r.Info("management", t, $"{what} without TREAT_ID: applied to every treatment of experiment {eid}" +
                        (own == null ? " (the treatment gives no " + level + " level, to check)." : $" at level {level} = {own}."), row.Source("EID"));
                    yield return row;
                }
            }

            // ------------------------------------------------------------ management

            public ManagementPlan Management(IcasaRow tr, List<string> cultivars)
            {
                var t = tr.Text("TREAT_ID");
                var eid = tr.Text("EID");
                var m = new ManagementPlan { Name = t, Comments = tr.Text("TRT_NAME") };

                // species, from the cultivars' crop code
                var known = cultivars.Select(c => (Cultivar: c, Row: _genotypes?.Rows.FirstOrDefault(g => g.Text("CUL_NAME") == c))).ToList();
                foreach (var (c, _) in known.Where(k => k.Row == null))
                    _r.Warn("management", c, "Cultivar missing from Genotypes: its species is that of the treatment's other cultivars, or wheat.", "Genotypes");
                var crids = known.Where(k => k.Row != null).Select(k => k.Row!.Text("CRID")).Where(c => c.Length > 0).Distinct().ToList();
                var crops = crids.Select(c => _species?.OfIcasa(c)).Distinct().ToList();
                var first = _species?.First;
                if (crids.Count == 0)
                {
                    if (first != null) _r.Default("management", t, $"Species not given (Genotypes.CRID): {first.Label}.", "Genotypes");
                    m.Species = first?.Name ?? "";
                }
                else if (crops.Contains(null))
                    _r.Error("management", t, $"Crop code {string.Join(", ", crids.Where(c => _species?.OfIcasa(c) == null))} unknown to the species registry.", "Genotypes");
                else if (crops.Count > 1)
                    _r.Error("management", t, $"Cultivars of several species in the same treatment ({string.Join(", ", crops.Select(c => c!.Label))}).", "Genotypes");
                else m.Species = crops[0]!.Name;

                var exp = _experiments?.Rows.FirstOrDefault(e => e.Text("EID") == eid);
                m.Experiment = exp?.Text("EXNAME") is { Length: > 0 } x ? x : eid;
                if (exp == null || exp.Text("EXNAME").Length == 0)
                    _r.Default("management", t, "Experiment name (EXNAME) missing: the EID identifier replaces it.", "Experiment_description");

                // sowing
                var plantings = Of(_planting, tr, "PL", "Sowing").ToList();
                if (plantings.Count == 0)
                {
                    _r.Error("management", t, "No sowing row (Planting_events).", "Planting_events");
                    return null;
                }

                if (plantings.Count > 1) _r.Warn("management", t, "Several sowings: the first is taken.", plantings[1].Source("PDATE"));
                var p = plantings[0];
                if (p.Date("PDATE") is not { } sowing)
                {
                    _r.Error("management", t, $"Sowing date (PDATE) unreadable: '{p["PDATE"]}'.", p.Source("PDATE"));
                    return null;
                }

                m.SowingDate = sowing;
                if (p.Value("PLPOP") is > 0 and var pop) m.SowingDensity = pop;
                else _r.Default("management", t, "Sowing density (PLPOP) missing: 200 plants/m².", p.Source("PLPOP"));
                if (p.Value("PLDP") is > 0 and var depth)
                {
                    var unit = _planting.Unit("PLDP").ToLowerInvariant();
                    if (unit == "mm") m.SowingDepth = depth / 10;
                    else
                    {
                        m.SowingDepth = depth;
                        if (unit != "cm") _r.Warn("management", t, $"Unit of PLDP '{unit}': read as cm.", p.Source("PLDP"));
                    }
                }
                else _r.Default("management", t, "Sowing depth (PLDP) missing: 4 cm.", p.Source("PLDP"));

                if (tr.Date("SDAT") is { } start && start < sowing)
                {
                    m.StartBeforeSowing = true;
                    m.DaysBeforeSowing = (int)(sowing - start).TotalDays;
                }
                else if (tr.Date("SDAT") is { } late && late > sowing)
                    _r.Warn("management", t, "Simulation start (SDAT) after sowing: the simulation starts at sowing.", tr.Source("SDAT"));
                if (tr.Has("ENDAT") && tr.Date("ENDAT") == null)
                    _r.Warn("management", t, $"End date (ENDAT) unreadable: '{tr["ENDAT"]}'. It is not used.", tr.Source("ENDAT"));

                // CO2, from the weather station
                var station = _stations.Rows.FirstOrDefault(s => s.Text("WST_ID") == tr.Text("WST_ID"));
                if (station?.Value("CO2Y") is > 0 and var co2) m.CO2 = co2;
                else _r.Default("management", t, "Station CO2 (Weather_stations.CO2Y) missing: 350 ppm, the model's default.", station?.Source("CO2Y") ?? "Weather_stations");

                Applications(m, tr);

                if (tr.Value("IC") is not > 0)
                {
                    _r.Default("management", t, "Initial soil water missing: profile at field capacity.", tr.Source("IC"));
                    _r.Default("management", t, "Initial mineral nitrogen missing: the model's default (5 g N/m²).", tr.Source("IC"));
                }

                if (Of(_harvest, tr, "HA", "Harvest").Any())
                    _r.Info("management", t, "Harvest date (HADAT) read but not used: the simulation runs to maturity.", "Harvest_events");
                else if (tr.Value("HA") == 0 && tr.Text("TR_NOTES").Length > 0)
                    _r.Info("management", t, $"No harvest: '{tr.Text("TR_NOTES")}'.", tr.Source("TR_NOTES"));
                if (Of(_residue, tr, "RE", "Residue").FirstOrDefault() is { } residue)
                    _r.Info("management", t, residue.Text("ICPCR").Length > 0
                        ? $"Residues of the previous crop (ICPCR '{residue.Text("ICPCR")}') not imported."
                        : "Residue row without a crop (ICPCR): not imported.", residue.Source("ICPCR"));
                if (tr.Value("EM") is > 0)
                {
                    bool rows = _env?.Rows.Any(e => e.Text("TREAT_ID") == t) == true;
                    _r.Warn("management", t, rows
                        ? "Environment modifications (Env_modifications) not applied: the treatment's weather dataset is taken as it is."
                        : "Treatment EM = 1 without an Env_modifications row: the treatment's weather dataset is taken as it is.", tr.Source("EM"));
                }

                return m;
            }

            /// <summary>The irrigation operations whose IRVAL is not a water amount (depths, rates, heights).</summary>
            private static readonly HashSet<string> NotAmounts = new(StringComparer.OrdinalIgnoreCase) { "IR006", "IR007", "IR008", "IR009", "IR010", "IR011" };

            /// <summary>Fertiliser and irrigation, by date: nitrogen in g/m² (kg/ha ÷ 10), water in mm.</summary>
            private void Applications(ManagementPlan m, IcasaRow tr)
            {
                var t = m.Name;
                var byDate = new SortedDictionary<DateTime, (double? N, double Water, string Fertilizer)>();
                bool InSeason(DateTime d) => d >= m.SowingDate.AddDays(-366) && d <= m.SowingDate.AddDays(731);

                foreach (var f in Of(_fertilizer, tr, "FE", "Fertilisation"))
                {
                    var code = f.Text("FECD");
                    var label = _codes.TryGetValue(code, out var l) ? l : "";
                    var date = f.Date("FEDATE") ?? f.Date("FEIDATE");
                    if (date is not { } d) { _r.Warn("management", t, "Fertilisation without a readable date: ignored.", f.Source("FEDATE")); continue; }
                    if (!InSeason(d)) { _r.Warn("management", t, $"Fertilisation dated {d:yyyy-MM-dd}, outside the season: ignored.", f.Source("FEDATE")); continue; }

                    double? n = f.Value("FEAMN") is > 0 and var amn ? amn : null;
                    if (n == null && (f.Value("FENO3") ?? 0) + (f.Value("FENH4") ?? 0) is > 0 and var split)
                    {
                        n = split;
                        _r.Info("management", t, "Nitrogen of the application taken as FENO3 + FENH4 (FEAMN missing).", f.Source("FENO3"));
                    }

                    if (n == null)
                    {
                        _r.Info("management", t, $"Application without nitrogen ({code} {label}): P, K, S not modelled, ignored.", f.Source("FEAMN"));
                        continue;
                    }

                    var name = Fertilizer(code, label);
                    if (code.Length == 0) { name = "Ammonium_Nitrate"; _r.Default("management", t, "Fertiliser without a code (FECD): ammonium nitrate.", f.Source("FECD")); }
                    else if (name == null)
                    {
                        _r.Warn("management", t, $"Fertiliser {code} '{label}' without an equivalent in MOSAIC: counted as ammonium nitrate.", f.Source("FECD"));
                        name = "Ammonium_Nitrate";
                    }

                    var unit = _fertilizer.Unit("FEAMN").ToLowerInvariant().Replace(" ", "");
                    if (unit.Length > 0 && !unit.StartsWith("kg")) _r.Warn("management", t, $"Unit of FEAMN '{unit}': read as kg N/ha.", f.Source("FEAMN"));
                    byDate.TryGetValue(d, out var cur);
                    if (cur.Fertilizer != null && cur.Fertilizer != name)
                        _r.Warn("management", t, $"Two different fertilisers on {d:yyyy-MM-dd}: the nitrogen is summed, the first fertiliser is kept.", f.Source("FECD"));
                    byDate[d] = ((cur.N ?? 0) + n.Value / 10, cur.Water, cur.Fertilizer ?? name);
                }

                foreach (var i in Of(_irrigation, tr, "IR", "Irrigation"))
                {
                    if (i.Date("IDATE") is not { } d) { _r.Warn("management", t, "Irrigation without a readable date: ignored.", i.Source("IDATE")); continue; }
                    if (!InSeason(d)) { _r.Warn("management", t, $"Irrigation dated {d:yyyy-MM-dd}, outside the season: ignored.", i.Source("IDATE")); continue; }
                    if (NotAmounts.Contains(i.Text("IROP")))
                    {
                        _r.Warn("management", t, $"Irrigation operation {i.Text("IROP")}: IRVAL is not a water amount, ignored.", i.Source("IROP"));
                        continue;
                    }

                    if (i.Value("IRVAL") is not { } mm || mm < 0) { _r.Warn("management", t, "Irrigation without an amount (IRVAL): ignored.", i.Source("IRVAL")); continue; }
                    if (_irrigation.Unit("IRVAL").ToLowerInvariant() == "cm") mm *= 10;
                    byDate.TryGetValue(d, out var cur);
                    byDate[d] = (cur.N, cur.Water + mm, cur.Fertilizer);
                }

                foreach (var (d, a) in byDate)
                {
                    // the model would never apply it, and its own checks would say so again at every run: left out
                    if (d < m.Start)
                    {
                        _r.Warn("management", t, $"Application of {d:yyyy-MM-dd} before the start of the simulation ({m.Start:yyyy-MM-dd}): not imported, the model would never apply it.", "");
                        continue;
                    }
                    m.Applications.Add(new Application(d, a.N, a.Water, a.Fertilizer));
                }
            }

            /// <summary>The model's fertiliser for an ICASA code (the standard FE table), else for its label; null when it has none.</summary>
            private static string Fertilizer(string code, string label)
            {
                switch (code.ToUpperInvariant())
                {
                    case "FE001": case "FE003": case "FE011": return "Ammonium_Nitrate";
                    case "FE002": return "Ammonium_Sulfate";
                    case "FE004": case "FE009": return "Anhydrous_Ammonia";
                    case "FE005": case "FE019": case "FE051": return "Urea";
                    case "FE006": case "FE007": case "FE012": return "Ammonium_Phosphate";
                    case "FE008": return "Calcium_Nitrate";
                    case "FE010": return "Urea_Ammonium_Nitrate";
                }

                var l = label.ToLowerInvariant();
                if (l.Contains("urea ammonium nitrate")) return "Urea_Ammonium_Nitrate";
                if (l.Contains("urea")) return "Urea";
                if (l.Contains("anhydrous ammonia") || l.Contains("aqua ammonia")) return "Anhydrous_Ammonia";
                if (l.Contains("ammonium sulfate") || l.Contains("ammonium sulphate")) return "Ammonium_Sulfate";
                if (l.Contains("ammonium phosphate") || l.Contains("polyphosphate")) return "Ammonium_Phosphate";
                if (l.Contains("calcium nitrate")) return "Calcium_Nitrate";
                if (l.Contains("ammonium nitrate")) return "Ammonium_Nitrate";
                return null;
            }

            // ------------------------------------------------------------ site and weather

            /// <summary>The site of a treatment: its weather dataset, else its station.</summary>
            public string SiteName(IcasaRow tr) => tr.Text("WST_DATASET") is { Length: > 0 } d ? d : tr.Text("WST_ID");

            public SitePlan Site(IcasaRow tr)
            {
                var name = SiteName(tr);
                var station = _stations.Rows.FirstOrDefault(s => s.Text("WST_ID") == tr.Text("WST_ID"));
                if (station == null)
                {
                    _r.Error("site", name, $"Station '{tr.Text("WST_ID")}' missing from Weather_stations.", tr.Source("WST_ID"));
                    return null;
                }

                var site = new SitePlan { Name = name, Comments = station.Text("WST_SITE") };
                foreach (var (code, set) in new (string, Action<double>)[] { ("WST_LAT", v => site.Latitude = v), ("WST_LONG", v => site.Longitude = v), ("WST_ELEV", v => site.Elevation = v) })
                {
                    if (station.Value(code) is { } v) set(v);
                    else _r.Error("site", name, $"{code} missing for the station.", station.Source(code));
                }

                bool byDataset = tr.Text("WST_DATASET").Length > 0;
                var rows = _weather.SelectMany(s => s.Rows.Where(w => w.Text(byDataset && s.HasCode("WST_DATASET") ? "WST_DATASET" : "WST_ID") == name)).ToList();
                if (rows.Count == 0)
                {
                    _r.Error("weather", name, $"No day for this dataset in {string.Join(", ", _weather.Select(w => $"'{w.Name}'"))}.", _weather[0].Name);
                    return null;
                }

                // the units of the weather sheets: converted to what the .sr holds (MJ/m²/d, km/d, hPa)
                double Factor(IcasaSheet s, string code, Dictionary<string, double> known, string expected)
                {
                    var unit = s.Unit(code).ToLowerInvariant().Replace(" ", "");
                    foreach (var (u, f) in known) if (unit == u) return f;
                    if (unit.Length > 0 && unit != expected) _r.Warn("weather", name, $"Unit of {code} '{s.Unit(code)}' not recognised: read as {expected}.", s.Name);
                    return 1;
                }

                int noDate = 0, noValue = 0, noRain = 0, fromDew = 0, duplicates = 0, inverted = 0;
                var seen = new HashSet<DateTime>();
                foreach (var w in rows)
                {
                    var s = w.Sheet;
                    if (w.Date("W_DATE") is not { } d) { noDate++; continue; }
                    if (w.Value("TMIN") is not { } tmin || w.Value("TMAX") is not { } tmax || w.Value("SRAD") is not { } srad) { noValue++; continue; }
                    if (!seen.Add(d)) { duplicates++; continue; }
                    if (tmax < tmin) inverted++;
                    var rain = w.Value("RAIN");
                    if (rain == null) noRain++;
                    srad *= Factor(s, "SRAD", new() { ["kj/m2/d"] = 0.001, ["w/m2"] = 0.0864 }, "mj/m2/d");
                    double? wind = w.Value("WIND") is { } kmd ? kmd * Factor(s, "WIND", new() { ["m/s"] = 86.4, ["km/h"] = 24 }, "km/d") : null;
                    double? vp = w.Value("VPRSD") is { } vprsd ? vprsd * (s.Unit("VPRSD").Equals("hPa", StringComparison.OrdinalIgnoreCase) ? 1 : 10) : null;
                    if (vp == null && w.Value("TDEW") is { } dew)
                    {
                        vp = 6.108 * Math.Exp(17.27 * dew / (dew + 237.3));
                        fromDew++;
                    }

                    site.Days.Add(new WeatherDay(d, tmin, tmax, rain ?? 0, srad, wind, vp));
                }

                site.Days.Sort((a, b) => a.Date.CompareTo(b.Date));
                if (site.Days.Count == 0)
                {
                    // an empty weather file makes the model's reader loop forever
                    _r.Error("weather", name, $"No readable day ({noDate} without a readable date, {noValue} without TMIN, TMAX or SRAD).", _weather[0].Name);
                    return null;
                }

                if (noDate > 0) _r.Warn("weather", name, $"{noDate} days without a readable date (W_DATE): ignored.", _weather[0].Name);
                if (noValue > 0) _r.Warn("weather", name, $"{noValue} days without TMIN, TMAX or SRAD: ignored.", _weather[0].Name);
                if (duplicates > 0) _r.Warn("weather", name, $"{duplicates} duplicate days: the first is kept.", _weather[0].Name);
                if (noRain > 0) _r.Warn("weather", name, $"{noRain} days without rain (RAIN): 0 mm.", _weather[0].Name);
                if (inverted > 0) _r.Warn("weather", name, $"{inverted} days where TMAX < TMIN.", _weather[0].Name);
                if (fromDew > 0) _r.Info("weather", name, $"Vapour pressure computed from the dew point (TDEW) on {fromDew} days.", _weather[0].Name);
                foreach (var (a, b) in site.Days.Zip(site.Days.Skip(1)))
                {
                    int gap = (b.Date - a.Date).Days - 1;
                    if (gap >= 5) _r.Error("weather", name, $"{gap} missing days in a row after {a.Date:yyyy-MM-dd}: the model refuses more than 4 missing days.", _weather[0].Name);
                    else if (gap > 0) _r.Warn("weather", name, $"{gap} missing day(s) after {a.Date:yyyy-MM-dd}.", _weather[0].Name);
                }

                site.WindAndVapourPressure = site.Days.All(d => d.Wind != null && d.VapourPressure != null);
                if (!site.WindAndVapourPressure)
                    _r.Warn("weather", name, "Wind or vapour pressure missing on some days: the weather is written without them.", _weather[0].Name);
                else if (fromDew < site.Days.Count) _r.Info("weather", name, "Vapour pressure = VPRSD, the actual pressure (kPa × 10 = hPa).", _weather[0].Name);
                return site;
            }

            // ------------------------------------------------------------ soil

            public SoilPlan Soil(string id)
            {
                var meta = _soilMeta.Rows.FirstOrDefault(s => s.Text("SOIL_ID") == id);
                if (meta == null) _r.Error("soil", id, "Soil missing from Soil_metadata.", "Soil_metadata");
                var layers = _soilLayers.Rows.Where(l => l.Text("SOIL_ID") == id).OrderBy(l => l.Value("SLLB") ?? 0).ToList();
                if (layers.Count == 0)
                {
                    _r.Error("soil", id, "No layer in Soil_profile_layers.", "Soil_profile_layers");
                    return null;
                }

                var soil = new SoilPlan { Name = id, Comments = meta?.Text("SL_NOTES") ?? "" };
                soil.TextureSystem = meta?.Text("SL_SYSTEM") ?? "";
                soil.TextureClass = TextureClass(meta?.Text("SLTX") ?? "");
                if (meta != null && meta.Text("SLTX").Length > 0 && soil.TextureClass.Length == 0)
                    _r.Info("soil", id, $"Texture class '{meta.Text("SLTX")}' not recognised: not written.", meta.Source("SLTX"));

                // a water fraction: cm³/cm³, or % when the unit says so
                double? Fraction(IcasaRow l, string code) => l.Value(code) is { } v ? (_soilLayers.Unit(code).Contains('%') ? v / 100 : v) : null;

                // the water limits: the first pair complete on every horizon
                var pairs = new[] { ("SLDUL", "SLLL"), ("SLFC1", "SLWP") };
                var pair = pairs.FirstOrDefault(p => layers.All(l => Fraction(l, p.Item1) != null && Fraction(l, p.Item2) != null));
                if (pair.Item1 == null)
                {
                    _r.Error("soil", id, "Field capacity and wilting point missing (neither SLDUL/SLLL nor SLFC1/SLWP on every layer).", "Soil_profile_layers");
                    return null;
                }

                _r.Info("soil", id, $"Field capacity and wilting point read from {pair.Item1} / {pair.Item2}.", "Soil_profile_layers");
                var other = pairs.First(p => p != pair);
                if (layers.All(l => Fraction(l, other.Item1) != null && Fraction(l, other.Item2) != null)
                    && layers.Any(l => Math.Abs(Fraction(l, other.Item1)!.Value - Fraction(l, pair.Item1)!.Value) > 0.005))
                    _r.Info("soil", id, $"{other.Item1} / {other.Item2} also present and different: not used.", "Soil_profile_layers");

                double top = 0;
                int k = 0;
                foreach (var l in layers)
                {
                    k++;
                    var bottom = l.Value("SLLB");
                    if (bottom is not > 0) { _r.Error("soil", id, $"Layer {k} without a depth (SLLB).", l.Source("SLLB")); continue; }
                    if (l.Value("SLLT") is { } lt && Math.Abs(lt - top) > 1e-6)
                        _r.Warn("soil", id, $"Layer {k}: SLLT = {lt} does not follow the previous layer ({top}).", l.Source("SLLT"));
                    top = bottom.Value;

                    var layer = new LayerPlan { Depth = bottom.Value / 100 };
                    var bd = l.Value("SLBDM");
                    if (Fraction(l, "SLSAT") is { } sat) layer.SSAT = sat * 100;
                    else if (bd is { } b)
                    {
                        layer.SSAT = (1 - b / 2.65) * 100;
                        _r.Default("soil", id, "Saturation (SLSAT) missing: computed from the bulk density.", l.Source("SLSAT"));
                    }
                    else _r.Error("soil", id, $"Layer {k} without saturation (SLSAT) or bulk density (SLBDM).", l.Source("SLSAT"));

                    layer.SDUL = Fraction(l, pair.Item1)!.Value * 100;
                    layer.SLL = Fraction(l, pair.Item2)!.Value * 100;
                    // as the model will see them: rounded to 2 decimals, strictly ordered
                    double r2(double x) => Math.Round(x, 2);
                    if (!(0 < r2(layer.SLL) && r2(layer.SLL) < r2(layer.SDUL) && r2(layer.SDUL) < r2(layer.SSAT)))
                        _r.Error("soil", id, $"Layer {k}: 0 < wilting point < field capacity < saturation is required ({layer.SLL:0.##} / {layer.SDUL:0.##} / {layer.SSAT:0.##} %) — otherwise the run stops.", l.Source(pair.Item1));

                    // to two decimals, as the model reads them (SoilLayer rounds its texture): what is written is what it uses
                    static double? Texture(double? value) => value is { } v ? Math.Round(v, 2) : null;
                    layer.Clay = Texture(l.Value("SLCLY"));
                    layer.Silt = Texture(l.Value("SLSIL"));
                    layer.Sand = Texture(l.Value("SLSND"));
                    var given = new[] { layer.Clay, layer.Silt, layer.Sand }.Count(x => x != null);
                    if (given < 3)
                        _r.Default("soil", id, $"Layer {k}: clay, silt or sand missing — the model's default replaces it (30 / 50 / 20 %).", l.Source(layer.Clay == null ? "SLCLY" : layer.Silt == null ? "SLSIL" : "SLSND"));
                    // the model's own check, word for word, which otherwise warns before every run: said here, once; the values stay the workbook's
                    else if (layer.Clay!.Value + layer.Silt!.Value + layer.Sand!.Value != 100)
                        _r.Warn("soil", id, $"Layer {k}: clay + silt + sand = {layer.Clay + layer.Silt + layer.Sand:0.##} % to two decimals, not 100 %: written as they are, the model's check will warn before each run.", l.Source("SLCLY"));
                    layer.OrganicCarbon = l.Value("SLOC") ?? (l.Value("SLOMC") is { } om ? om / 1.72 : null);
                    if (l.Value("SLOC") == null && layer.OrganicCarbon != null) _r.Info("soil", id, "Organic carbon computed from the organic matter (SLOMC / 1.72).", l.Source("SLOMC"));
                    if (layer.OrganicCarbon == null) _r.Default("soil", id, "Organic carbon (SLOC) missing: 2.5 %.", l.Source("SLOC"));
                    layer.Gravel = l.Value("SLCF");
                    if (layer.Gravel == null) _r.Default("soil", id, "Coarse fragments (SLCF) missing: 17 %.", l.Source("SLCF"));
                    layer.BulkDensity = bd;
                    if (bd == null) _r.Default("soil", id, "Bulk density (SLBDM) missing: 1.4 g/cm³.", l.Source("SLBDM"));
                    soil.Layers.Add(layer);
                }

                if (meta?.Value("SLOBS") is { } obs && obs < top)
                    _r.Info("soil", id, $"Profile written down to the last layer ({top} cm), not only down to SLOBS ({obs} cm).", meta.Source("SLOBS"));

                // organic nitrogen, pH, C/N over 0-40 cm, as the original model's translator computed them — from the horizons in 0-40 cm
                var topsoil = new List<IcasaRow>();
                double t0 = 0;
                foreach (var l in layers) { if (t0 < 40) topsoil.Add(l); t0 = l.Value("SLLB") ?? t0; }
                double Bd(IcasaRow l) => l.Value("SLBDM") ?? 1.4;
                double? Ni(IcasaRow l) => l.Value("SLNI") ?? (l.Value("SLOC") is { } oc ? oc / 10 : null);
                if (topsoil.All(l => Ni(l) != null))
                {
                    soil.OrganicNitrogen = Math.Round(Sum40(layers, l => (Ni(l) ?? 0) * Bd(l), false) * 0.4 * 1e6 / 100, 2);
                    if (topsoil.Any(l => l.Value("SLNI") == null)) _r.Info("soil", id, "Organic nitrogen computed from the organic carbon (SLOC / 10).", "Soil_profile_layers");
                }
                else _r.Error("soil", id, "Organic nitrogen missing over 0-40 cm (neither SLNI nor SLOC): the model would run with 0.", "Soil_profile_layers");
                if (topsoil.All(l => l.Value("SLPHW") != null)) soil.PH = Math.Round(Sum40(layers, l => l.Value("SLPHW") ?? 0, true), 2);
                else _r.Default("soil", id, "pH (SLPHW) missing over 0-40 cm: the model's default.", "Soil_profile_layers");
                if (soil.OrganicNitrogen is { } no && topsoil.All(l => l.Value("SLOC") != null))
                {
                    double norg = no / 0.4 / 1e6 / Sum40(layers, Bd, true) * 100;
                    soil.CtoN = Math.Round(Sum40(layers, l => l.Value("SLOC") ?? 0, true) / norg, 2);
                }
                else _r.Default("soil", id, "C/N cannot be computed (SLOC missing over 0-40 cm): 10.", "Soil_profile_layers");
                if (meta?.Value("SALB") is { } alb) soil.Albedo = alb;
                else _r.Default("soil", id, "Albedo (SALB) missing: 0.23.", meta?.Source("SALB") ?? "Soil_metadata");
                return soil;
            }

            /// <summary>
            /// Over 0-40 cm, each horizon weighted by its thickness inside it: an amount over 40 cm (÷ 40), or a mean over
            /// the depth the profile covers (÷ the covered depth, when the profile is shallower).
            /// </summary>
            private static double Sum40(List<IcasaRow> layers, Func<IcasaRow, double> f, bool mean)
            {
                double sum = 0, top = 0;
                for (int i = 0; i < layers.Count; i++)
                {
                    var l = layers[i];
                    var bottom = l.Value("SLLB") ?? top;
                    if (i == 0 && bottom >= 40) return f(l);
                    sum += f(l) * Math.Max(0, Math.Min(bottom, 40) - Math.Min(top, 40)) / 40;
                    top = bottom;
                    if (top >= 40) break;
                }

                return mean && top < 40 && top > 0 ? sum * 40 / top : sum;
            }

            private static string TextureClass(string code) => code.Trim().ToUpperInvariant() switch
            {
                "SA" => "Sand", "LOSA" => "Loamy Sand", "SALO" => "Sandy Loam", "LO" => "Loam", "SILO" => "Silt Loam", "SI" => "Silt",
                "SACLLO" or "SACLL" => "Sandy Clay Loam", "CLLO" => "Clay Loam", "SICLLO" or "SICLL" => "Silty Clay Loam", "SACL" => "Sandy Clay",
                "SICL" => "Silty Clay", "CL" => "Clay", _ => "",
            };

            // ------------------------------------------------------------ observations

            private static readonly HashSet<string> Keys = new(StringComparer.OrdinalIgnoreCase)
                { "PLTID", "PLANTID", "EID", "TREAT_ID", "CUL_NAME", "BLOCK", "PLOTNO", "RP", "DATE", "PLANT_NB" };

            /// <summary>The keys that index a row below the plot (a leaf, an internode, a soil layer, a sensor): such a sheet
            /// cannot be averaged onto a run's page.</summary>
            private static readonly string[] Index = { "LEAF_RANK", "INTERNODE_NO", "SATL", "SABL", "SLD", "SENSOR_ID" };

            /// <summary>
            /// The observation sheets (Obs…): with a DATE, one row per run and date; without, one row per run — the mean of
            /// the plots. Written as the model writes its pages, so that MOSAIC pairs them by run and by code.
            /// </summary>
            public void Observations(ImportPlan plan, List<(string Treatment, string Cultivar)> runs, HashSet<string> used)
            {
                var names = _book.SheetNames.Where(n => n.StartsWith("Obs", StringComparison.OrdinalIgnoreCase)).ToList();
                if (names.Count == 0)
                {
                    _r.Warn("observations", "", "The workbook has no observation sheet (Obs_…): the project will have nothing to compare the simulations with.");
                    return;
                }

                var summary = new List<IcasaSheet>();
                var daily = new List<IcasaSheet>();
                var layers = new List<IcasaSheet>();
                foreach (var name in names)
                {
                    used.Add(name);
                    var s = _book.Sheet(name);
                    if (s == null || s.Rows.Count == 0) { _r.Info("observations", name, "Sheet empty or without readable ICASA codes.", name); continue; }
                    // a soil layer's measures, by date: the soil page's
                    if (s.HasCode("SATL") && s.HasCode("SABL") && s.HasCode("DATE") && s.HasCode("TREAT_ID") && !s.HasCode("SENSOR_ID"))
                    {
                        layers.Add(s);
                        continue;
                    }
                    var index = Index.FirstOrDefault(s.HasCode);
                    if (index != null) { _r.Info("observations", name, $"Sheet indexed by {index} (below the plot): not imported.", name); continue; }
                    if (!s.HasCode("TREAT_ID")) { _r.Info("observations", name, "Sheet without TREAT_ID: not imported.", name); continue; }
                    (s.HasCode("DATE") ? daily : summary).Add(s);
                }

                var sowing = plan.Managements.ToDictionary(m => m.Name, m => m.SowingDate);
                plan.SummaryObservations = Table(summary, runs, sowing, daily: false);
                plan.DailyObservations = Table(daily, runs, sowing, daily: true);
                plan.SoilLayerObservations = SoilLayers(layers, runs, plan.SoilLayerBands);
            }

            /// <summary>
            /// The soil layers' measures: a row per run, date and layer — the plots' mean. A sheet without CUL_NAME measures
            /// the treatment's soil, which all its cultivars share: its rows are each of its runs'. The layers observed are
            /// the bands the soil page will be written on.
            /// </summary>
            private ObservationTable SoilLayers(List<IcasaSheet> sheets, List<(string Treatment, string Cultivar)> runs, List<(double Top, double Base)> bands)
            {
                var table = new ObservationTable();
                if (sheets.Count == 0) return table;
                var cultivarsOf = runs.GroupBy(r => r.Treatment).ToDictionary(g => g.Key, g => g.Select(r => r.Cultivar).ToList());
                var columns = new List<(IcasaSheet Sheet, string Code)>();
                foreach (var s in sheets)
                    foreach (var code in s.Codes.Where(c => !Keys.Contains(c) && c is not ("SATL" or "SABL") && columns.All(x => x.Code != c)))
                        if (s.Rows.Any(r => r[code].Value != null)) columns.Add((s, code));
                if (columns.Count == 0) return table;

                table.Codes.AddRange(new[] { "DATE", "SATL", "SABL", "RUID" });
                table.Units.AddRange(new[] { "yyyy-mm-dd", "cm", "cm", "text" });
                table.LongNames.AddRange(new[] { "date", "soil_layer_top_depth", "soil_layer_base_depth", "run_id" });
                foreach (var c in columns)
                {
                    table.Codes.Add(c.Code);
                    table.Units.Add(c.Sheet.Unit(c.Code));
                    table.LongNames.Add(c.Sheet.LongNames.TryGetValue(c.Code, out var n) ? n : c.Code);
                }

                var groups = new SortedDictionary<(string Run, DateTime Date, double Top, double Base), Dictionary<string, List<double>>>();
                int undated = 0, shared = 0;
                foreach (var s in sheets)
                    foreach (var row in s.Rows)
                    {
                        if (row["DATE"].Date is not { } date || row.Value("SATL") is not { } top || row.Value("SABL") is not { } bottom) { undated++; continue; }
                        var t = row.Text("TREAT_ID");
                        var cultivars = s.HasCode("CUL_NAME") ? new List<string> { row.Text("CUL_NAME") }
                            : cultivarsOf.TryGetValue(t, out var cs) ? cs : new List<string>();
                        if (!s.HasCode("CUL_NAME")) shared++;
                        if (!bands.Contains((top, bottom))) bands.Add((top, bottom));
                        foreach (var cultivar in cultivars.Where(c => runs.Contains((t, c))))
                        {
                            var key = ($"{t}-{cultivar}", date, top, bottom);
                            if (!groups.TryGetValue(key, out var values)) groups[key] = values = new Dictionary<string, List<double>>();
                            foreach (var c in columns.Where(c => c.Sheet == s))
                                if (row.Value(c.Code) is { } v)
                                {
                                    if (!values.TryGetValue(c.Code, out var list)) values[c.Code] = list = new List<double>();
                                    list.Add(v);
                                }
                        }
                    }
                bands.Sort();

                foreach (var ((run, date, top, bottom), values) in groups)
                {
                    var line = new List<string> { date.ToString("yyyy-MM-dd"), N(top), N(bottom), run };
                    foreach (var c in columns)
                        line.Add(values.TryGetValue(c.Code, out var list) ? N(list.Average()) : "na");
                    table.Rows.Add(line);
                }

                if (undated > 0) _r.Warn("observations", "soil layers", $"{undated} rows without a readable DATE, SATL or SABL: ignored.", string.Join(", ", sheets.Select(s => s.Name)));
                _r.Info("observations", "soil layers",
                    $"{table.Rows.Count} rows, {columns.Count} variables, on the layers {string.Join(", ", bands.Select(b => $"{N(b.Top)}-{N(b.Base)} cm"))}"
                    + (shared > 0 ? "; measured by treatment, compared with each of its runs." : "."), string.Join(", ", sheets.Select(s => s.Name)));
                return table;
            }

            private static string N(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);

            private ObservationTable Table(List<IcasaSheet> sheets, List<(string Treatment, string Cultivar)> runs,
                Dictionary<string, DateTime> sowing, bool daily)
            {
                var table = new ObservationTable();
                var columns = new List<(IcasaSheet Sheet, string Code, bool Date)>();
                var cultivarsOf = runs.GroupBy(r => r.Treatment).ToDictionary(g => g.Key, g => g.Select(r => r.Cultivar).ToList());
                var kept = new List<IcasaSheet>();
                foreach (var s in sheets)
                {
                    // without CUL_NAME, a treatment's rows belong to its run only when it has one cultivar
                    if (!s.HasCode("CUL_NAME") && s.Rows.Select(r => r.Text("TREAT_ID")).Distinct().Any(t => cultivarsOf.TryGetValue(t, out var c) && c.Count > 1))
                    {
                        _r.Warn("observations", s.Name, "Sheet without CUL_NAME for treatments with several cultivars: cannot be assigned to a run, not imported.", s.Name);
                        continue;
                    }

                    kept.Add(s);
                    foreach (var code in s.Codes.Where(c => !Keys.Contains(c)))
                    {
                        if (columns.Any(c => c.Code == code))
                        {
                            _r.Info("observations", s.Name, $"{code} already read in another sheet: this one is ignored for this code.", s.Name);
                            continue;
                        }

                        var cells = s.Rows.Select(r => r[code]).Where(c => !c.IsEmpty && !c.IsMissingCode).ToList();
                        if (cells.Count == 0) continue;
                        int errors = cells.Count(c => c.Kind == CellKind.Error);
                        if (errors > 0) _r.Warn("observations", s.Name, $"{code}: {errors} cells in error (#VALUE!, #REF!…) ignored.", s.Name);
                        var unit = s.Unit(code).ToLowerInvariant();
                        bool date = unit.Contains("date") || unit.Contains("yyyy") || cells.Count(c => c.Kind == CellKind.Date || c.Kind == CellKind.Text && c.Date != null) * 2 > cells.Count;
                        columns.Add((s, code, date));
                    }
                }

                if (columns.Count == 0) return table;
                table.Codes.AddRange(daily ? new[] { "DATE", "RUID" } : new[] { "RUID", "PDATE" });
                table.Units.AddRange(daily ? new[] { "yyyy-mm-dd", "text" } : new[] { "text", "yyyy-mm-dd" });
                table.LongNames.AddRange(daily ? new[] { "date", "run_id" } : new[] { "run_id", "planting_date" });
                foreach (var c in columns)
                {
                    table.Codes.Add(c.Code);
                    table.Units.Add(c.Date ? "yyyy-mm-dd" : c.Sheet.Unit(c.Code));
                    table.LongNames.Add(c.Sheet.LongNames.TryGetValue(c.Code, out var n) ? n : c.Code);
                }

                // the rows of every sheet, grouped by run (and date)
                var groups = new Dictionary<(string Treatment, string Cultivar, DateTime Date), Dictionary<string, List<double>>>();
                var unknown = new HashSet<string>();
                foreach (var s in kept)
                {
                    int undated = 0;
                    foreach (var row in s.Rows)
                    {
                        var t = row.Text("TREAT_ID");
                        var cultivars = s.HasCode("CUL_NAME") ? new List<string> { row.Text("CUL_NAME") } : cultivarsOf.TryGetValue(t, out var cs) ? cs : new List<string>();
                        DateTime date = DateTime.MinValue;
                        if (daily)
                        {
                            if (row["DATE"].Date is not { } d) { undated++; continue; }
                            date = d;
                        }

                        foreach (var cultivar in cultivars)
                        {
                            if (!runs.Contains((t, cultivar))) { unknown.Add($"{t}-{cultivar}"); continue; }
                            var key = (t, cultivar, date);
                            if (!groups.TryGetValue(key, out var values)) groups[key] = values = new Dictionary<string, List<double>>();
                            foreach (var c in columns.Where(c => c.Sheet == s))
                            {
                                var cell = row[c.Code];
                                double? v = c.Date ? cell.Date?.ToOADate() : cell.Kind == CellKind.Error ? null : cell.Value;
                                if (v == null) continue;
                                if (!values.TryGetValue(c.Code, out var list)) values[c.Code] = list = new List<double>();
                                list.Add(v.Value);
                            }
                        }
                    }

                    if (undated > 0) _r.Warn("observations", s.Name, $"{undated} rows without a readable DATE: ignored.", s.Name);
                }

                if (unknown.Count > 0) _r.Warn("observations", string.Join(", ", unknown.Take(5)), $"{unknown.Count} treatment × cultivar observed without a run: ignored.", "");

                foreach (var ((t, cultivar, date), values) in groups.OrderBy(g => g.Key.Treatment, StringComparer.Ordinal)
                             .ThenBy(g => g.Key.Cultivar, StringComparer.Ordinal).ThenBy(g => g.Key.Date))
                {
                    var run = $"{t}-{cultivar}";
                    var row = daily
                        ? new List<string> { date.ToString("yyyy-MM-dd"), run }
                        : new List<string> { run, sowing.TryGetValue(t, out var s) ? s.ToString("yyyy-MM-dd") : "na" };
                    foreach (var c in columns)
                    {
                        if (!values.TryGetValue(c.Code, out var list)) { row.Add("na"); continue; }
                        var mean = list.Average();
                        row.Add(c.Date ? DateTime.FromOADate(Math.Round(mean)).ToString("yyyy-MM-dd") : mean.ToString("0.######", CultureInfo.InvariantCulture));
                    }

                    table.Rows.Add(row);
                }

                _r.Info("observations", daily ? "daily" : "summary",
                    $"{table.Rows.Count} rows, {columns.Count} variables, means of the plots by treatment × cultivar{(daily ? " and by date" : "")}.",
                    string.Join(", ", kept.Select(s => s.Name)));
                return table;
            }
        }
    }
}
