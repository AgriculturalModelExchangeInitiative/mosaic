using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Serialization;
using Mosaic.Runs;

namespace Mosaic.Project
{
    /// <summary>
    /// The experiment document (<c>&lt;name&gt;.experiment.json</c>, contract <c>experiment 1</c>): everything a project
    /// says, in one file — its sites, soils, managements, conditions, observations, runs and their treatments,
    /// calibrations and graphs — and the crop libraries it takes its parameter sets and varieties from
    /// (<see cref="CropLibrary"/>). The fields' names are
    /// <see cref="DocumentFields"/>.
    ///
    /// <para>Read, the document fills the project's items as the files did; written, it holds of each item only what
    /// differs from a new item's value. Paths in it are relative to it.</para>
    /// </summary>
    public static class ExperimentDocument
    {
        public const string Contract = "experiment 1";
        public const string Extension = ".experiment.json";

        private static readonly JsonDocumentOptions Reading = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
        private static readonly JsonSerializerOptions Writing = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        /// <summary>Whether that file is an experiment document, by its name.</summary>
        public static bool Is(string path) => (path ?? "").EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

        /// <summary>The document's name for a file of that path (<c>Trial.experiment.json</c> → <c>Trial</c>).</summary>
        public static string Stem(string path)
        {
            var name = Path.GetFileName(path ?? "");
            return Is(name) ? name[..^Extension.Length] : Path.GetFileNameWithoutExtension(name);
        }

        /// <summary>Reads a JSON file of the platform: an object, comments and trailing commas allowed.</summary>
        internal static JsonObject Parse(string path, string contract)
        {
            JsonNode node;
            try { node = JsonNode.Parse(File.ReadAllText(path), null, Reading); }
            catch (JsonException e) { throw new FormatException($"{Path.GetFileName(path)}: not JSON ({e.Message})", e); }
            if (node is not JsonObject root) throw new FormatException($"{Path.GetFileName(path)}: a JSON object was expected.");
            var said = root["contract"]?.GetValue<string>();
            if (said != contract)
                throw new FormatException($"{Path.GetFileName(path)}: contract “{said ?? "none"}”, “{contract}” expected.");
            return root;
        }

        internal static void Save(JsonObject root, string path)
        {
            var text = root.ToJsonString(Writing).Replace("\r\n", "\n") + "\n";
            SafeFile.WriteBytes(path, new UTF8Encoding(false).GetBytes(text));
        }

        // ================================================================== reading

        /// <summary>
        /// Fills the project's items from the document at <paramref name="path"/>. Every item is new: what the project
        /// held before is gone. A field the contract does not know, an item named twice, a treatment naming an item the
        /// document does not have, refuse the document.
        /// </summary>
        public static void Read(string path, FileContainer files)
        {
            path = Path.GetFullPath(path);
            Read(Parse(path, Contract), path, crop => Parse(crop, CropLibrary.Contract), files);
        }

        private static void Read(JsonObject root, string path, Func<string, JsonObject> library, FileContainer files)
        {
            Known(root, "the document", "contract", "name", "comment", "model", "crops", "sites", "soils", "managements",
                  "conditions", "observations", "runs", "calibrations", "graphs");
            var name = Text(root["name"]) ?? Stem(path);
            files.Name = name;
            files.Comments = Text(root["comment"]) ?? "";
            files.ModelFileName = Text(root["model"]) ?? "?";

            // the crop libraries: the parameter sets and the varieties, wherever they come from
            var crops = (root["crops"] as JsonArray ?? new JsonArray()).Select(c => FileHelper.GetAbsolute(path, Text(c))).ToList();
            var cropPath = crops.Count == 0 ? "?" : crops[0];
            var parameterSets = new List<CropParameterItem>();
            var varieties = new List<CropParameterItem>();
            files.CropLibraries.Clear();
            foreach (var crop in crops)
                files.CropLibraries.Add((crop, CropLibrary.Read(library(crop), crop, parameterSets, varieties)));

            // the files' places first: a path in an item is read against them (weather files, observations)
            foreach (var id in files.AllID) files[id].AbsoluteFileName = "?";
            foreach (var id in new[] { FileContainer.ManagementID, FileContainer.SiteID, FileContainer.SoilID, FileContainer.RunID,
                                       FileContainer.ObservationID, FileContainer.EnvirotypingID, FileContainer.OptimizationID,
                                       FileContainer.GraphID })
                files[id].AbsoluteFileName = path;
            files[FileContainer.NonVarietyID].AbsoluteFileName = cropPath;
            files[FileContainer.VarietyID].AbsoluteFileName = cropPath;

            Fill(files, FileContainer.NonVarietyID, new NonVarietyFile(), parameterSets);
            Fill(files, FileContainer.VarietyID, new VarietyFile(), varieties);
            Fill(files, FileContainer.SiteID, new SiteFile(), Items(root, "sites", (n, o) => Site(n, o)));
            Fill(files, FileContainer.SoilID, new SoilFile(), Items(root, "soils", (n, o) => Soil(n, o)));
            Fill(files, FileContainer.ManagementID, new ManagementFile(), Items(root, "managements", (n, o) => Management(n, o, name)));
            Fill(files, FileContainer.EnvirotypingID, new EnvirotypingFile(), Items(root, "conditions", (n, o) => Conditions(n, o)));
            Fill(files, FileContainer.ObservationID, new ObservationFile(), Items(root, "observations", (n, o) => Observation(n, o)));
            var runs = Items(root, "runs", (n, o) => Run(n, o));
            Fill(files, FileContainer.RunID, new RunFile(), runs);
            var observations = files.ObservationFile.Items.ToDictionary(o => o.Name);
            Fill(files, FileContainer.OptimizationID, new OptimizationFile(),
                 Items(root, "calibrations", (n, o) => Calibration(n, o, runs, observations)));
            Fill(files, FileContainer.GraphID, new GraphFile(), Items(root, "graphs", (n, o) => Graph(n, o)));
            foreach (var id in files.AllID.Where(id => files[id].AbsoluteFileName == "?"))
                files[id].CopyFrom((IProjectDataFile)Activator.CreateInstance(files.TypeFromID(id)));

            Check(files);
            foreach (var id in files.AllID)
            {
                files[id].CheckWarnings();
                files[id].IsModified = false;
            }
        }

        private static void Fill<T>(FileContainer files, string id, ProjectDataFile<T> file, IEnumerable<T> items)
            where T : IProjectDataFileItem, new()
        {
            file.ItemsArray = items.ToArray();
            file.ClearWarnings();
            files[id].CopyFrom(file);
        }

        // the items of a section: an object of objects, by name
        private static List<T> Items<T>(JsonObject root, string section, Func<string, JsonObject, T> read)
        {
            var list = new List<T>();
            if (root[section] == null) return list;
            if (root[section] is not JsonObject items) throw new FormatException($"“{section}”: an object of named items was expected.");
            foreach (var (name, node) in items)
            {
                if (node is not JsonObject item) throw new FormatException($"{section}.{name}: an object was expected.");
                list.Add(read(name, item));
            }
            return list;
        }

        private static SiteItem Site(string name, JsonObject node)
        {
            var site = new SiteItem(name);
            var weather = node["weather"] as JsonObject;
            var copy = Without(node, "weather");
            if (weather != null)
            {
                var rest = Without(weather, "format", "files");
                if (rest.Count > 0) copy["weather"] = rest;
                if (weather["format"] != null)
                    site.Format = (WeatherFileFormat)DocumentFields.Convert(weather["format"], typeof(WeatherFileFormat), $"sites.{name}: weather.format");
                foreach (var file in weather["files"] as JsonArray ?? new JsonArray())
                    site.WeatherFiles.Add(new WeatherFile(Text(file)));
            }
            DocumentFields.Read(copy, site, DocumentFields.Site, $"sites.{name}");
            return site;
        }

        private static SoilItem Soil(string name, JsonObject node)
        {
            var soil = new SoilItem(name);
            DocumentFields.Read(Without(node, "layers"), soil, DocumentFields.Soil, $"soils.{name}");
            var layers = new List<SoilLayer>();
            var i = 0;
            foreach (var layer in node["layers"] as JsonArray ?? new JsonArray())
            {
                if (layer is not JsonObject o) throw new FormatException($"soils.{name}.layers[{i}]: an object was expected.");
                var l = new SoilLayer();
                DocumentFields.Read(o, l, DocumentFields.Layer, $"soils.{name}.layers[{i++}]");
                layers.Add(l);
            }
            soil.LayersArray = layers.ToArray();
            // the document keeps what was typed; what the soil estimates is worked out again, as its form did
            if (soil.EstimateHydraulicProperties) SoilEstimation.Estimate(soil);
            else
            {
                if (soil.CalcKoRate) SoilEstimation.KoLayers(soil);
                if (soil.IsOrgNCalc) _ = soil.NoEst;
            }
            return soil;
        }

        private static ManagementItem Management(string name, JsonObject node, string experiment)
        {
            var management = new ManagementItem(name, experiment);
            DocumentFields.Read(Without(node, "applications"), management, DocumentFields.Management, $"managements.{name}");
            var i = 0;
            foreach (var application in node["applications"] as JsonArray ?? new JsonArray())
            {
                var where = $"managements.{name}.applications[{i++}]";
                if (application is not JsonObject o) throw new FormatException($"{where}: an object was expected.");
                if (o["date"] != null && o["stage"] != null) throw new FormatException($"{where}: a date or a stage, not both.");
                if (o["date"] != null)
                {
                    var a = new DateApplication();
                    a.Date = (DateTime)DocumentFields.Convert(o["date"], typeof(DateTime), $"{where}: date");
                    DocumentFields.Read(Without(o, "date"), a, DocumentFields.Application, where);
                    management.DateApplications.Add(a);
                }
                else if (o["stage"] != null)
                {
                    var a = new GrowthStageApplication();
                    a.GrowthStage = Text(o["stage"]);
                    DocumentFields.Read(Without(o, "stage"), a, DocumentFields.Application, where);
                    management.GrowthStageApplications.Add(a);
                }
                else throw new FormatException($"{where}: a date or a stage is needed.");
            }
            return management;
        }

        private static EnvirotypingItem Conditions(string name, JsonObject node)
        {
            var conditions = new EnvirotypingItem(name);
            var copy = Without(node, "liftedStresses");
            DocumentFields.Read(copy, conditions, DocumentFields.Conditions, $"conditions.{name}");
            if (node["liftedStresses"] is JsonArray lifted)
                conditions.LiftedStresses = string.Join(" ", lifted.Select(Text));
            else if (node["liftedStresses"] != null)
                throw new FormatException($"conditions.{name}: liftedStresses is a list.");
            return conditions;
        }

        private static readonly (string Path, string Property)[] ObservationFields =
        {
            ("comment", "Comments"), ("summary", "SummaryObservationFile"), ("canopy", "CanopyObservationFile"),
            ("canopyLayers", "CanopyLayerObservationFile"), ("soilLayers", "SoilLayerObservationFile"),
            ("rootLayers", "RootLayerObservationFile"),
        };

        private static ObservationItem Observation(string name, JsonObject node)
        {
            var observation = new ObservationItem(name);
            var section = ObservationFields.Select(f => new DocumentField(f.Path, f.Property)).ToArray();
            DocumentFields.Read(node, observation, section, $"observations.{name}");
            // a kind not observed is “?” in the item, as the files said it
            foreach (var (path, property) in ObservationFields.Skip(1))
                if (node[path] == null) typeof(ObservationItem).GetProperty(property).SetValue(observation, "?");
            return observation;
        }

        private static readonly (string Path, string Property)[] TreatmentFields =
        {
            ("id", "RunIDAgMip"), ("management", "ManagementItem"), ("site", "SiteItem"), ("soil", "SoilItem"),
            ("parameters", "ParameterItem"), ("variety", "VarietyItem"), ("conditions", "EnvirotypingItem"),
            ("observations", "ExperimentItem"), ("model", "ModelItem"), ("stageCalendar", "StageCalendar"),
        };

        private static RunItem Run(string name, JsonObject node)
        {
            Known(node, $"runs.{name}", "comment", "outputDirectory", "outputPattern", "stepOutputPattern",
                  "zip", "years", "allTreatments", "treatments");
            var run = new RunItem(name);
            if (node["comment"] != null) run.Comments = Text(node["comment"]);
            var multi = run.Multi;
            if (node["outputDirectory"] != null) multi.OutputDirectory = Text(node["outputDirectory"]);
            if (node["outputPattern"] != null) multi.OutputPattern = Text(node["outputPattern"]);
            if (node["stepOutputPattern"] != null) multi.DailyOutputPattern = Text(node["stepOutputPattern"]);
            multi.SaveZip = node["zip"]?.GetValue<bool>() ?? false;
            if (node["years"] is JsonObject years)
            {
                Known(years, $"runs.{name}.years", "first", "last");
                multi.MultiYear = true;
                multi.FirstYear = years["first"].GetValue<int>();
                multi.LastYear = years["last"].GetValue<int>();
            }
            var shared = node["allTreatments"] as JsonObject ?? new JsonObject();
            Known(shared, $"runs.{name}.allTreatments", TreatmentFields.Skip(1).Select(f => f.Path).ToArray());
            var rows = new List<MultiRunItem>();
            var i = 0;
            foreach (var t in node["treatments"] as JsonArray ?? new JsonArray())
            {
                var where = $"runs.{name}.treatments[{i++}]";
                if (t is not JsonObject treatment) throw new FormatException($"{where}: an object was expected.");
                Known(treatment, where, TreatmentFields.Select(f => f.Path).ToArray());
                var row = new MultiRunItem();
                foreach (var (path, property) in TreatmentFields)
                {
                    var value = treatment[path] ?? shared[path];
                    if (value != null) typeof(MultiRunItem).GetProperty(property).SetValue(row, Text(value));
                }
                rows.Add(row);
            }
            multi.MultiRunsArray = rows.ToArray();
            return run;
        }

        private static OptimizationItem Calibration(string name, JsonObject node, List<RunItem> runs, Dictionary<string, ObservationItem> observations)
        {
            var where = $"calibrations.{name}";
            Known(node, where, "comment", "maximise", "singleRun", "iterative", "algorithm", "objective", "parameters", "weights",
                  "observations", "run", "treatments", "varieties", "simplex", "cmaes");
            var c = new OptimizationItem(name);
            if (node["comment"] != null) c.Comments = Text(node["comment"]);
            if (node["maximise"] != null) c.OptiOrMaxi = !node["maximise"].GetValue<bool>();
            if (node["singleRun"] != null) c.SingleOrBatch = node["singleRun"].GetValue<bool>();
            if (node["iterative"] != null) c.IsIterative = node["iterative"].GetValue<bool>();
            if (node["algorithm"] != null) c.ChoosedAlgo = Text(node["algorithm"]);
            if (node["objective"] != null) c.ChoosedObjFct = Text(node["objective"]);
            c.OptimizedParameter = (node["parameters"] as JsonArray ?? new JsonArray()).Select(p => new OptiParameter
            {
                Name = Text(p["name"]), Min = p["min"].GetValue<double>(), Max = p["max"].GetValue<double>(), Step = p["step"]?.GetValue<int>() ?? 1,
            }).ToList();
            c.Observations = (node["weights"] as JsonArray ?? new JsonArray()).Select(w => new OptiObservation
            {
                Name = Text(w["variable"]), Weight = w["weight"].GetValue<double>(), Step = w["step"]?.GetValue<int>() ?? 1,
            }).ToList();
            c.Varieties = (node["varieties"] as JsonArray ?? new JsonArray()).Select(Text).ToList();
            if (node["simplex"] is JsonObject s)
            {
                if (s["rounds"] != null) c.SimplexNbOfRound = s["rounds"].GetValue<int>();
                if (s["generations"] != null) c.SimplexNbOfGeneration = s["generations"].GetValue<int>();
                if (s["stopFitness"] != null) c.SimplexStopFitness = s["stopFitness"].GetValue<double>();
            }
            if (node["cmaes"] is JsonObject m)
            {
                if (m["rounds"] != null) c.CMAESNbOfRound = m["rounds"].GetValue<int>();
                if (m["generations"] != null) c.CMAESNbOfGeneration = m["generations"].GetValue<int>();
                if (m["u"] != null) c.CMAES_u = m["u"].GetValue<int>();
                if (m["stopFitness"] != null) c.CMAESStopFitness = m["stopFitness"].GetValue<double>();
            }
            var observed = Text(node["observations"]);
            if (observed != null)
                c.ObservationItem = observations.TryGetValue(observed, out var o) ? o
                    : throw new FormatException($"{where}: observations “{observed}” is none of the document's.");
            // the run the calibration replays: the treatments of it that it names (all when it names none), as a run of its own
            var runName = Text(node["run"]);
            if (runName == null) return c;   // not chosen yet
            var run = runs.FirstOrDefault(r => r.Name == runName) ?? throw new FormatException($"{where}: run “{runName}” is none of the document's.");
            var ids = node["treatments"] is JsonArray named ? named.Select(Text).ToList() : run.Multi.MultiRuns.Select(t => t.RunIDAgMip).ToList();
            var unknown = ids.Where(id => run.Multi.MultiRuns.All(t => t.RunIDAgMip != id)).ToList();
            if (unknown.Count > 0) throw new FormatException($"{where}: treatment “{unknown[0]}” is none of run {runName}'s.");
            var copy = new RunItem(run.Name);
            copy.Multi.OutputDirectory = run.Multi.OutputDirectory;
            copy.Multi.OutputPattern = run.Multi.OutputPattern;
            copy.Multi.DailyOutputPattern = run.Multi.DailyOutputPattern;
            copy.Multi.SaveZip = run.Multi.SaveZip;
            copy.Multi.MultiRunsArray = run.Multi.MultiRuns.Where(t => ids.Contains(t.RunIDAgMip)).Select(Copy).ToArray();
            c.RunItem = copy;
            return c;
        }

        private static MultiRunItem Copy(MultiRunItem t)
        {
            var row = new MultiRunItem();
            foreach (var (_, property) in TreatmentFields)
            {
                var p = typeof(MultiRunItem).GetProperty(property);
                p.SetValue(row, p.GetValue(t));
            }
            return row;
        }

        private static GraphItem Graph(string name, JsonObject node)
        {
            var where = $"graphs.{name}";
            Known(node, where, "comment", "orderByTreatment", "overlay", "charts", "treatments");
            var g = new GraphItem(name);
            if (node["comment"] != null) g.Comments = Text(node["comment"]);
            g.OrderByRun = node["orderByTreatment"]?.GetValue<bool>() ?? false;
            g.Overlay = node["overlay"]?.GetValue<bool>() ?? false;
            var charts = new List<ChartOption>();
            foreach (var c in node["charts"] as JsonArray ?? new JsonArray())
            {
                var chart = new ChartOption
                {
                    Name = Text(c["name"]), Biplot = c["biplot"]?.GetValue<bool>() ?? false,
                    DisplayObs = c["showObservations"]?.GetValue<bool>() ?? false, DisplayLegend = c["showLegend"]?.GetValue<bool>() ?? false,
                    ObsItem = Text(c["observations"]) ?? "", OutputType = Text(c["table"]),
                    XDailyVariable = Text(c["x"]?["step"]) ?? "", XSummaryVariable = Text(c["x"]?["summary"]) ?? "",
                    YDailyVariable = (c["y"]?["step"] as JsonArray ?? new JsonArray()).Select(Text).ToList(),
                    YSummaryVariable = (c["y"]?["summary"] as JsonArray ?? new JsonArray()).Select(Text).ToList(),
                };
                charts.Add(chart);
            }
            g.ChartOptionArray = charts.ToArray();
            g.CheckedRunsIdArray = (node["treatments"] as JsonArray ?? new JsonArray())
                .Select(t => new CheckedRunId { Name = Text(t), IsChecked = true }).ToArray();
            return g;
        }

        // every name a treatment says is an item of the document
        private static void Check(FileContainer files)
        {
            foreach (var run in files.RunFile.Items)
                foreach (var t in run.Multi.MultiRuns)
                {
                    var where = $"runs.{run.Name}, treatment {t.RunIDAgMip}";
                    Named(where, "management", t.ManagementItem, files.ManagementFile.Items.Select(i => i.Name));
                    Named(where, "site", t.SiteItem, files.SiteFile.Items.Select(i => i.Name));
                    Named(where, "soil", t.SoilItem, files.SoilFile.Items.Select(i => i.Name));
                    Named(where, "parameters", t.ParameterItem, files.NonVarietyFile.Items.Select(i => i.Name));
                    Named(where, "variety", t.VarietyItem, files.VarietyFile.Items.Select(i => i.Name));
                    Named(where, "conditions", t.EnvirotypingItem, files.EnvirotypingFile.Items.Select(i => i.Name));
                    Named(where, "observations", t.ExperimentItem, files.ObservationFile.Items.Select(i => i.Name));
                }
        }

        private static void Named(string where, string what, string name, IEnumerable<string> names)
        {
            if (string.IsNullOrEmpty(name)) return;
            if (!names.Contains(name)) throw new FormatException($"{where}: {what} “{name}” is none of the document's.");
        }

        // ================================================================== writing

        /// <summary>
        /// Writes the project's items into the document at <paramref name="path"/>, and its parameter sets and varieties
        /// into the crop library <paramref name="cropPath"/> — null: each into the library it was read from, a new one
        /// into the first (relative paths are written relative to the document).
        ///
        /// <para>What is written is read back first: a document that could not be opened again — a treatment naming an item
        /// that is gone — is not written, the error says why. The files are swapped in together, or none.</para>
        /// </summary>
        public static void Write(string path, string cropPath, FileContainer files)
        {
            path = Path.GetFullPath(path);
            var name = string.IsNullOrWhiteSpace(files.Name) ? Stem(path) : files.Name;
            var root = new JsonObject { ["contract"] = Contract, ["name"] = name };
            if (!string.IsNullOrWhiteSpace(files.Comments)) root["comment"] = DocumentFields.Lines(files.Comments);
            if (!string.IsNullOrWhiteSpace(files.ModelFileName) && files.ModelFileName != "?") root["model"] = files.ModelFileName;
            var libraries = cropPath != null ? new List<(string Path, string Comment)> { (cropPath, "") } : files.CropLibraries.ToList();
            if (libraries.Count == 0) throw new InvalidOperationException("The project has no crop library to write its parameters into.");
            root["crops"] = new JsonArray(libraries.Select(l => (JsonNode)JsonValue.Create(FileHelper.GetRelative(path, l.Path))).ToArray());

            root["sites"] = Section(files.SiteFile.Items, s =>
            {
                var o = DocumentFields.Write(s, new SiteItem(), DocumentFields.Site);
                var weather = o["weather"] as JsonObject ?? new JsonObject();
                o.Remove("weather");
                weather["format"] = s.Format.ToString();
                weather["files"] = new JsonArray(s.WeatherFiles.Select(w => (JsonNode)JsonValue.Create(w.File)).ToArray());
                o["weather"] = weather;
                return o;
            });
            root["soils"] = Section(files.SoilFile.Items, s =>
            {
                var o = DocumentFields.Write(s, new SoilItem(), DocumentFields.Soil);
                o["layers"] = new JsonArray(s.Layers.Select(l => (JsonNode)DocumentFields.Write(l, new SoilLayer(), DocumentFields.Layer)).ToArray());
                return o;
            });
            root["managements"] = Section(files.ManagementFile.Items, m =>
            {
                var o = DocumentFields.Write(m, new ManagementItem(), DocumentFields.Management);
                // the experiment is the document's unless the management says its own
                o.Remove("experiment");
                if (m.ExperimentName != name) o = Prepend(o, "experiment", m.ExperimentName);
                var applications = new JsonArray();
                foreach (var a in m.DateApplications)
                {
                    var e = new JsonObject { ["date"] = DocumentFields.ToJson(a.Date) };
                    Merge(e, DocumentFields.Write(a, new DateApplication(), DocumentFields.Application));
                    applications.Add(e);
                }
                foreach (var a in m.GrowthStageApplications)
                {
                    var e = new JsonObject { ["stage"] = a.GrowthStage };
                    Merge(e, DocumentFields.Write(a, new GrowthStageApplication(), DocumentFields.Application));
                    applications.Add(e);
                }
                if (applications.Count > 0) o["applications"] = applications;
                return o;
            });
            root["conditions"] = Section(files.EnvirotypingFile.Items, c =>
            {
                var o = DocumentFields.Write(c, new EnvirotypingItem(), DocumentFields.Conditions);
                if (o["liftedStresses"] != null)
                    o["liftedStresses"] = new JsonArray((c.LiftedStresses ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
                                                         .Select(s => (JsonNode)JsonValue.Create(s)).ToArray());
                return o;
            });
            root["observations"] = Section(files.ObservationFile.Items, ob =>
            {
                var o = new JsonObject();
                if (!string.IsNullOrWhiteSpace(ob.Comments)) o["comment"] = DocumentFields.Lines(ob.Comments);
                foreach (var (p, property) in ObservationFields.Skip(1))
                {
                    var v = (string)typeof(ObservationItem).GetProperty(property).GetValue(ob);
                    if (!string.IsNullOrWhiteSpace(v) && v.Trim() != "?") o[p] = v;
                }
                return o;
            });
            root["runs"] = Section(files.RunFile.Items, Run);
            var calibrations = Section(files.OptimizationFile.Items, c => Calibration(c, files));
            if (calibrations.Count > 0) root["calibrations"] = calibrations;
            var graphs = Section(files.GraphFile.Items, Graph);
            if (graphs.Count > 0) root["graphs"] = graphs;

            // a library's items: those read from it, and in the first those of none
            var crops = libraries.Select((l, i) =>
            {
                bool Of(CropParameterItem item) => cropPath != null || item.Library == l.Path
                                                   || (i == 0 && libraries.All(other => other.Path != item.Library));
                return (l.Path, Root: CropLibrary.Document(l.Comment, files.NonVarietyFile.Items.Where(Of), files.VarietyFile.Items.Where(Of)));
            }).ToList();

            var readBack = new FileContainer();
            Read(root, path, crop => crops.First(c => string.Equals(Path.GetFullPath(c.Path), Path.GetFullPath(crop), StringComparison.OrdinalIgnoreCase)).Root, readBack);
            foreach (var id in readBack.AllID) readBack[id].ClearWarnings();

            using (var together = SafeFile.Begin())
            {
                Save(root, path);
                foreach (var (library, document) in crops) Save(document, library);
                together.Commit();
            }
        }

        private static JsonObject Section<T>(IEnumerable<T> items, Func<T, JsonObject> write) where T : IProjectDataFileItem
        {
            var o = new JsonObject();
            foreach (var item in items)
            {
                if (o.ContainsKey(item.Name)) throw new InvalidOperationException($"Two items are named “{item.Name}”.");
                o[item.Name] = write(item);
            }
            return o;
        }

        private static JsonObject Run(RunItem run)
        {
            var m = run.Multi;
            var o = new JsonObject();
            if (!string.IsNullOrWhiteSpace(run.Comments)) o["comment"] = DocumentFields.Lines(run.Comments);
            o["outputDirectory"] = m.OutputDirectory;
            o["outputPattern"] = m.OutputPattern;
            o["stepOutputPattern"] = m.DailyOutputPattern;
            if (m.SaveZip) o["zip"] = true;
            if (m.MultiYear) o["years"] = new JsonObject { ["first"] = m.FirstYear, ["last"] = m.LastYear };
            var rows = m.MultiRuns.ToList();
            // what every treatment of the run says alike is said once
            var shared = new JsonObject();
            foreach (var (path, property) in TreatmentFields.Skip(1))
            {
                var p = typeof(MultiRunItem).GetProperty(property);
                var values = rows.Select(r => (string)p.GetValue(r)).Distinct().ToList();
                if (rows.Count > 0 && values.Count == 1 && !string.IsNullOrWhiteSpace(values[0])) shared[path] = values[0];
            }
            if (shared.Count > 0) o["allTreatments"] = shared;
            o["treatments"] = new JsonArray(rows.Select(r =>
            {
                var t = new JsonObject();
                foreach (var (path, property) in TreatmentFields)
                {
                    var v = (string)typeof(MultiRunItem).GetProperty(property).GetValue(r);
                    if (!shared.ContainsKey(path) && !string.IsNullOrWhiteSpace(v)) t[path] = v;
                }
                return (JsonNode)t;
            }).ToArray());
            return o;
        }

        // the step of a calibration by steps, said when it is not the first
        private static JsonObject Stepped(JsonObject node, int step)
        {
            if (step > 1) node["step"] = step;
            return node;
        }

        private static JsonObject Calibration(OptimizationItem c, FileContainer files)
        {
            var o = new JsonObject();
            if (!string.IsNullOrWhiteSpace(c.Comments)) o["comment"] = DocumentFields.Lines(c.Comments);
            o["maximise"] = !c.OptiOrMaxi;
            o["singleRun"] = c.SingleOrBatch;
            o["iterative"] = c.IsIterative;
            o["algorithm"] = c.ChoosedAlgo;
            o["objective"] = c.ChoosedObjFct;
            o["parameters"] = new JsonArray((c.OptimizedParameter ?? new List<OptiParameter>())
                .Select(p => (JsonNode)Stepped(new JsonObject { ["name"] = p.Name, ["min"] = p.Min, ["max"] = p.Max }, p.Step)).ToArray());
            o["weights"] = new JsonArray((c.Observations ?? new List<OptiObservation>())
                .Select(w => (JsonNode)Stepped(new JsonObject { ["variable"] = w.Name, ["weight"] = w.Weight }, w.Step)).ToArray());
            // by name: what the project no longer has is not chosen any more
            if (c.ObservationItem != null && files.ObservationFile.Contains(c.ObservationItem.Name)) o["observations"] = c.ObservationItem.Name;
            if (c.RunItem != null && files.RunFile.Items.FirstOrDefault(r => r.Name == c.RunItem.Name) is { } run)
            {
                o["run"] = run.Name;
                var all = run.Multi.MultiRuns.Select(t => t.RunIDAgMip).ToList();
                var chosen = c.RunItem.Multi.MultiRuns.Select(t => t.RunIDAgMip).Where(all.Contains).ToList();
                if (chosen.Count > 0 && !chosen.SequenceEqual(all))
                    o["treatments"] = new JsonArray(chosen.Select(t => (JsonNode)JsonValue.Create(t)).ToArray());
            }
            if (c.Varieties?.Count > 0) o["varieties"] = new JsonArray(c.Varieties.Select(v => (JsonNode)JsonValue.Create(v)).ToArray());
            o["simplex"] = new JsonObject { ["rounds"] = c.SimplexNbOfRound, ["generations"] = c.SimplexNbOfGeneration, ["stopFitness"] = c.SimplexStopFitness };
            o["cmaes"] = new JsonObject { ["rounds"] = c.CMAESNbOfRound, ["generations"] = c.CMAESNbOfGeneration, ["u"] = c.CMAES_u, ["stopFitness"] = c.CMAESStopFitness };
            return o;
        }

        private static JsonObject Graph(GraphItem g)
        {
            var o = new JsonObject();
            if (!string.IsNullOrWhiteSpace(g.Comments)) o["comment"] = DocumentFields.Lines(g.Comments);
            o["orderByTreatment"] = g.OrderByRun;
            o["overlay"] = g.Overlay;
            o["charts"] = new JsonArray(g.ChartsOption.Select(c => (JsonNode)new JsonObject
            {
                ["name"] = c.Name, ["biplot"] = c.Biplot, ["showObservations"] = c.DisplayObs, ["showLegend"] = c.DisplayLegend,
                ["observations"] = c.ObsItem ?? "", ["table"] = c.OutputType,
                ["x"] = new JsonObject { ["step"] = c.XDailyVariable ?? "", ["summary"] = c.XSummaryVariable ?? "" },
                ["y"] = new JsonObject
                {
                    ["step"] = new JsonArray((c.YDailyVariable ?? new List<string>()).Select(v => (JsonNode)JsonValue.Create(v)).ToArray()),
                    ["summary"] = new JsonArray((c.YSummaryVariable ?? new List<string>()).Select(v => (JsonNode)JsonValue.Create(v)).ToArray()),
                },
            }).ToArray());
            o["treatments"] = new JsonArray(g.CheckedRunsId.Where(r => r.IsChecked).Select(r => (JsonNode)JsonValue.Create(r.Name)).ToArray());
            return o;
        }

        // ================================================================== helpers

        internal static string Text(JsonNode node) => node == null ? null : node.GetValue<string>();

        // the object without those keys (the nodes are copied: a node has one parent)
        private static JsonObject Without(JsonObject node, params string[] keys)
        {
            var copy = new JsonObject();
            foreach (var (k, v) in node)
                if (!keys.Contains(k)) copy[k] = v?.DeepClone();
            return copy;
        }

        private static JsonObject Prepend(JsonObject node, string key, string value)
        {
            var copy = new JsonObject { [key] = value };
            foreach (var (k, v) in node) copy[k] = v?.DeepClone();
            return copy;
        }

        private static void Merge(JsonObject into, JsonObject from)
        {
            foreach (var (k, v) in from) into[k] = v?.DeepClone();
        }

        internal static void Known(JsonObject node, string where, params string[] keys)
        {
            foreach (var (k, _) in node)
                if (!keys.Contains(k)) throw new FormatException($"{where}: “{k}” is no field of the experiment document.");
        }
    }
}
