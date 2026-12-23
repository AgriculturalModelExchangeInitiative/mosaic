using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Text;

using Mosaic.Orchestration;
using Mosaic.Project;
using Mosaic.Runs;

namespace Mosaic.Import.Icasa
{
    /// <summary>The template an imported project starts from, beside this library: an experiment document that holds its conditions.</summary>
    public static class Templates
    {
        public static string ProjectFile => Path.Combine(AppContext.BaseDirectory, "IcasaTemplates", "new-project" + ExperimentDocument.Extension);

        /// <summary>The template's items: the project an import adds the workbook's to.</summary>
        public static FileContainer Project()
        {
            var files = new FileContainer();
            ExperimentDocument.Read(ProjectFile, files);
            return files;
        }

        public static IReadOnlyList<string> Conditions() => Project().EnvirotypingFile.Items.Select(i => i.Name).ToList();
    }

    /// <summary>
    /// The plan written: 1-Project (the experiment document, its crop library, its model, the report), 2-WeatherData (one
    /// .sr per site), 3-Output, 6-Observations. Written whole into a temporary folder, then put in place: a failure leaves
    /// the old project as it was. Everything is decided before; nothing here chooses.
    /// </summary>
    public static class ProjectWriter
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>The document the plan is written in: <c>&lt;project folder&gt;/1-Project/&lt;name&gt;.experiment.json</c>.</summary>
        public static string DocumentOf(ImportPlan plan) =>
            Path.Combine(plan.ProjectFolder, "1-Project", plan.Name + ExperimentDocument.Extension);

        public static string Write(ImportPlan plan, bool replace)
        {
            if (!plan.CanWrite) throw new InvalidOperationException("The report holds errors: nothing is written.");
            var folder = plan.ProjectFolder;
            var document = DocumentOf(plan);
            if (File.Exists(document) && !replace) throw new InvalidOperationException($"{document} already exists.");

            Directory.CreateDirectory(folder);
            var temp = Path.Combine(folder, ".import-" + Guid.NewGuid().ToString("N")[..8]);
            try
            {
                WriteAll(plan, temp);
                Directory.CreateDirectory(Path.Combine(folder, "3-Output"));
                foreach (var file in Directory.GetFiles(temp, "*", SearchOption.AllDirectories))
                {
                    var target = Path.Combine(folder, Path.GetRelativePath(temp, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Move(file, target, overwrite: true);
                }
            }
            finally
            {
                try { if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true); } catch (IOException) { }
            }

            return document;
        }

        private static void WriteAll(ImportPlan plan, string root)
        {
            var name = plan.Name;
            var project = Path.Combine(root, "1-Project");
            var weather = Path.Combine(root, "2-WeatherData");
            var observations = Path.Combine(root, "6-Observations");
            foreach (var d in new[] { project, weather }) Directory.CreateDirectory(d);

            foreach (var site in plan.Sites) WriteWeather(site, Path.Combine(weather, site.Name + ".sr"));

            // a kind the workbook does not observe has no page; none at all, no observations
            string Observed(ObservationTable table, string kind)
            {
                var extension = ObservationKind.ExtensionOf(kind);
                if (table.IsEmpty) return "?";
                Directory.CreateDirectory(observations);
                WriteTable(table, Path.Combine(observations, name + extension));
                return $@"..\6-Observations\{name}{extension}";
            }
            var observation = new ObservationItem(name)
            {
                Comments = "Imported from the ICASA workbook: means of the plots by treatment × cultivar.",
                SummaryObservationFile = Observed(plan.SummaryObservations, ObservationKind.Summary),
                CanopyObservationFile = Observed(plan.DailyObservations, ObservationKind.Canopy),
                CanopyLayerObservationFile = "?",
                SoilLayerObservationFile = Observed(plan.SoilLayerObservations, ObservationKind.SoilLayers),
                RootLayerObservationFile = "?",
            };
            bool observed = Directory.Exists(observations);

            ComponentSelection.StartingFrom(plan.Options.Model).Save(Path.Combine(project, name + ComponentSelection.Extension));

            var files = Templates.Project();
            files.Name = name;
            files.ModelFileName = name + ComponentSelection.Extension;
            files.NonVarietyFile.ItemsArray = new[] { Parameters(plan.SpeciesItem, plan.SpeciesComments, plan.SpeciesValues) };
            files.VarietyFile.ItemsArray = plan.Varieties.Select(v => Parameters(v.Cultivar, v.Comments, v.Values)).ToArray();
            files.SiteFile.ItemsArray = plan.Sites.Select(Site).ToArray();
            files.SoilFile.ItemsArray = plan.Soils.Select(Soil).ToArray();
            files.ManagementFile.ItemsArray = plan.Managements.Select(m => Management(m, plan)).ToArray();
            if (observed) files.ObservationFile.ItemsArray = new[] { observation };
            files.RunFile.ItemsArray = new[] { Run(plan, observed) };
            ExperimentDocument.Write(Path.Combine(project, name + ExperimentDocument.Extension),
                                     Path.Combine(project, name + CropLibrary.Extension), files);

            File.WriteAllText(Path.Combine(project, name + "_import.txt"), plan.Report.ToText(), new UTF8Encoding(true));
        }

        // ------------------------------------------------------------------ the items

        private static string N(double v) => v.ToString("0.######", Inv);

        /// <summary>A value of the workbook, to six decimals: what its unit conversion adds beyond is noise.</summary>
        private static double R(double v) => double.Parse(N(v), Inv);

        /// <summary>A parameter set or a variety, its values in the order of their keys. The import date is said in its comments.</summary>
        private static CropParameterItem Parameters(string name, string comments, IReadOnlyDictionary<string, double> from)
        {
            var values = new SerializableDictionary<string, double>();
            foreach (var (key, value) in from.OrderBy(v => v.Key, StringComparer.OrdinalIgnoreCase)) values[key] = value;
            return new CropParameterItem(name)
            {
                Comments = $"ICASA import of {DateTime.Today:yyyy-MM-dd}. {comments}".Trim(),
                ParamValue = values,
            };
        }

        private static ManagementItem Management(ManagementPlan m, ImportPlan plan)
        {
            var item = new ManagementItem(m.Name, m.Experiment)
            {
                Comments = m.Comments,
                Species = m.Species,
                SowingDate = m.SowingDate,
                StartBefSow = m.StartBeforeSowing,
                // the irrigation window of a new management, in the species' stages
                StartIrrigGS = plan.Crop.IrrigationStart,
                EndIrrigGS = plan.Crop.IrrigationEnd,
            };
            if (m.SowingDensity is { } density) item.SowingDensity = R(density);
            if (m.SowingDepth is { } depth) item.SowingDepth = R(depth);
            if (m.CO2 is { } co2) item.CO2 = R(co2);
            if (m.StartBeforeSowing) item.NbDays2SowWin = m.DaysBeforeSowing;
            foreach (var a in m.Applications)
            {
                var application = new DateApplication { Date = a.Date, WaterMM = R(a.Water) };
                if (a.Nitrogen is { } n) application.Nitrogen = R(n);
                if (a.Fertilizer != null) application.FertilizerName = Enum.Parse<FertilizerName>(a.Fertilizer);
                item.DateApplications.Add(application);
            }
            return item;
        }

        private static SiteItem Site(SitePlan s)
        {
            var item = new SiteItem(s.Name)
            {
                Format = s.WindAndVapourPressure ? WeatherFileFormat.YearJdayMinMaxRainRadWindVp : WeatherFileFormat.YearJdayMinMaxRainRad,
                Comments = s.Comments,
                Latitude = R(s.Latitude),
                Longitude = R(s.Longitude),
                Elevation = R(s.Elevation),
            };
            item.WeatherFiles.Add(new WeatherFile($@"..\2-WeatherData\{s.Name}.sr"));
            return item;
        }

        private static SoilItem Soil(SoilPlan s)
        {
            var item = new SoilItem(s.Name) { Comments = s.Comments, IsOrgNCalc = s.OrganicNitrogen == null, CtoN = R(s.CtoN) };
            if (s.TextureSystem.Length > 0) item.TextureClassificationSystem = s.TextureSystem;
            if (s.TextureClass.Length > 0) item.TextureClass = s.TextureClass;
            if (s.OrganicNitrogen is { } no) item.NoUser = R(no);
            if (s.PH is { } ph) item.PH = R(ph);
            if (s.Albedo is { } albedo) item.Albedo = R(albedo);
            item.LayersArray = s.Layers.Select(l =>
            {
                var layer = new SoilLayer { Depth = R(l.Depth), SSATUser = R(l.SSAT), SDULUser = R(l.SDUL), SLLUser = R(l.SLL) };
                if (l.Clay is { } clay) layer.ClayUser = R(clay);
                if (l.Silt is { } silt) layer.SiltUser = R(silt);
                if (l.Sand is { } sand) layer.SandUser = R(sand);
                if (l.OrganicCarbon is { } carbon) layer.COrg = R(carbon);
                if (l.Gravel is { } gravel) layer.Gravel = R(gravel);
                if (l.BulkDensity is { } bd) { layer.BdUser = R(bd); layer.Bd0 = R(bd); }
                return layer;
            }).ToArray();
            return item;
        }

        private static RunItem Run(ImportPlan plan, bool observed)
        {
            var run = new RunItem(plan.Name);
            run.Multi.OutputDirectory = @"..\3-Output";
            run.Multi.OutputPattern = plan.Name;
            run.Multi.DailyOutputPattern = "$(RunIDAgMip)";
            run.Multi.MultiRunsArray = plan.Runs.Select(r => new MultiRunItem
            {
                RunIDAgMip = r.RunId,
                ManagementItem = r.Management,
                ParameterItem = plan.SpeciesItem,
                SiteItem = r.Site,
                SoilItem = r.Soil,
                VarietyItem = r.Cultivar,
                ExperimentItem = observed ? plan.Name : "",
                EnvirotypingItem = plan.Options.EnvirotypingItem,
            }).ToArray();
            return run;
        }

        // ------------------------------------------------------------------ the weather and observation pages

        /// <summary>One day per line, tab-separated: year, day of year, tmin, tmax, rain, radiation[, wind, vapour pressure].</summary>
        private static void WriteWeather(SitePlan site, string path)
        {
            var text = new StringBuilder();
            foreach (var d in site.Days)
            {
                text.Append(d.Date.Year).Append('\t').Append(d.Date.DayOfYear).Append('\t')
                    .Append(N(d.TMin)).Append('\t').Append(N(d.TMax)).Append('\t').Append(N(d.Rain)).Append('\t').Append(N(d.Radiation));
                if (site.WindAndVapourPressure) text.Append('\t').Append(N(d.Wind!.Value)).Append('\t').Append(N(Math.Round(d.VapourPressure!.Value, 4)));
                text.Append("\r\n");
            }

            File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
        }

        /// <summary>As the model writes its pages: long names, units, ICASA codes, then the rows; tab-separated, one line each.</summary>
        private static void WriteTable(ObservationTable table, string path)
        {
            static string Line(IEnumerable<string> cells) =>
                string.Join("\t", cells.Select(c => string.Join(" ", (c ?? "").Split(new[] { '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries))));
            var lines = new List<string> { Line(table.LongNames), Line(table.Units), Line(table.Codes) };
            lines.AddRange(table.Rows.Select(Line));
            File.WriteAllText(path, string.Join("\r\n", lines) + "\r\n", new UTF8Encoding(true));
        }
    }
}
