using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

using Mosaic.Orchestration;
using Mosaic.Project;

namespace Mosaic.Ui
{
    /// <summary>
    /// The forms of the project's files, field by field, as the former application laid them out, in
    /// one column of groups rather than a screen of absolute positions.
    ///
    /// <para><b>What the former application's forms computed is the model's</b> (<c>Mosaic.Project</c>): the
    /// soil's estimation, the residues' values, the site's temperatures. A form
    /// here calls it where the former application's called it — on a field's or a cell's change.</para>
    /// </summary>
    public static class FormSpecs
    {
        public static FormSpec For(string fileId) =>
            fileId == FileContainer.ManagementID ? Management
            : fileId == FileContainer.SiteID ? Site
            : fileId == FileContainer.SoilID ? Soil
            : fileId == FileContainer.EnvirotypingID ? Envirotyping
            : fileId == FileContainer.ObservationID ? Observation
            : fileId == FileContainer.GraphID ? GraphBoard.Spec
            : null;

        private static FieldSpec F(string property, string label, string unit = "", string hint = "") => new(property, label, unit, hint);

        /// <summary>The species the management may name: those the project's model grows (the registry's without one), none first.</summary>
        private static IEnumerable<string> SpeciesNames()
        {
            try { return new[] { "" }.Concat(ComponentBench.Species.Crops.Select(c => c.Name)).ToList(); }
            catch (Exception) { return new[] { "" }; }
        }


        // ------------------------------------------------------------------ management

        /// <summary>The applications are in gN/m², or in % of the total dose when the model counts them so (IsTotalNitrogen).</summary>
        private static string NitrogenUnit(object item) =>
            item is ManagementItem { IsTotalNitrogen: true } ? "% of the total dose" : "gN/m²";

        private static KeyValuePair<string, string> L(string name, string label) => new(name, label);

        /// <summary>
        /// The management's species' stages in the order the crop goes through them, in words: the registry of the species
        /// (the model's <c>&lt;grows&gt;</c>); the first species' when the management says none.
        /// </summary>
        /// <summary>The stage calendars, beside the registry of the species the interface reads.</summary>
        private static StageCalendarRegistry Calendars() => StageCalendarRegistry.Model;

        /// <summary>The calendars a management may write its stages in; empty for its species'.</summary>
        private static IReadOnlyList<KeyValuePair<string, string>> CalendarChoices(object item)
        {
            try { return new[] { L("", "the species'") }.Concat(Calendars().Calendars.Select(c => L(c.Name, c.Label))).ToList(); }
            catch (Exception) { return new List<KeyValuePair<string, string>>(); }
        }

        private static IReadOnlyList<KeyValuePair<string, string>> Stages(object item)
        {
            try
            {
                var management = item as ManagementItem;
                var calendar = Calendars().For(management?.StageCalendar, management?.Species);
                return calendar?.Stages.Select(s => L(s.Name, s.Label)).ToList() ?? new List<KeyValuePair<string, string>>();
            }
            catch (Exception) { return new List<KeyValuePair<string, string>>(); }
        }

        private static IReadOnlyList<KeyValuePair<string, string>> Fertilizers => new[]
        {
            L("Ammonium_Nitrate", "ammonium nitrate"), L("Urea_Ammonium_Nitrate", "urea ammonium nitrate solution"), L("Urea", "urea"),
            L("Calcium_Nitrate", "calcium nitrate"), L("Ammonium_Sulfate", "ammonium sulfate"),
            L("Ammonium_Phosphate", "ammonium phosphate"), L("Anhydrous_Ammonia", "anhydrous ammonia"),
        };

        public static readonly FormSpec Management = new(
            FileContainer.ManagementID, "Management",
            "",
            new GroupSpec("Treatment",
                F("ExperimentName", "Experiment"),
                F("Species", "Species") with { ChoicesOf = _ => SpeciesNames() },
                F("StageCalendar", "Stage calendar") with { LabelsOf = CalendarChoices }),

            new GroupSpec("Sowing",
                F("SowingDate", "Nominal sowing date"),
                F("SowingDensity", "Sowing density", "grains/m²"),
                F("TargetFertileShootNumber", "Target fertile shoots", "shoots/m²"),
                F("SowingDepth", "Sowing depth", "cm")),

            new GroupSpec("Simulation start",
                F("StartBefSow", "Start before sowing"),
                F("OptionStartSimulation", "Start defined") with { Choices = new[] { "In days", "By date" }, When = When.On("StartBefSow") },
                F("NbDays2SowWin", "Days between the start and sowing", "days")
                    with { When = When.All(When.On("StartBefSow"), When.Is("OptionStartSimulation", "In days")) },
                F("DateStartSimulation", "Start date") with { When = When.All(When.On("StartBefSow"), When.Is("OptionStartSimulation", "By date")) }),

            new GroupSpec("Simulation end",
                F("EndRule", "End rule") with { Choices = ManagementItem.EndRules },
                F("HarvestDate", "Harvest date") with { When = When.Not("EndRule", ManagementItem.EndRules[0]) },
                F("MaxDurationDays", "Maximum duration from sowing", "days", "0: no limit")),

            new GroupSpec("Sowing date estimation",
                F("IsSowDateEstimate", "Estimate the sowing date"),
                F("DoRelax", "Relax the criteria") with { When = When.On("IsSowDateEstimate") },
                F("CheckDepth", "Soil depth checked", "cm") with { When = When.On("IsSowDateEstimate") },
                F("SoilMoistThr", "Lower moisture threshold", "fraction of the AWC") with { When = When.On("IsSowDateEstimate") },
                F("SoilWorkabThr", "Upper moisture threshold", "fraction of field capacity") with { When = When.On("IsSowDateEstimate") },
                F("SkipDays", "Days simulated before the start", "days") with { When = When.On("IsSowDateEstimate") },
                F("CheckDaysPcp", "Days checked for rain") with { When = When.On("IsSowDateEstimate") },
                F("CumPcpThr", "Cumulative rain threshold", "mm") with { When = When.On("IsSowDateEstimate") },
                F("CheckDaysTemp", "Days checked for temperature") with { When = When.On("IsSowDateEstimate") },
                F("TMinThr", "Minimum temperature threshold", "°C") with { When = When.On("IsSowDateEstimate") },
                F("TAveThr", "Mean temperature threshold", "°C") with { When = When.On("IsSowDateEstimate") }),

            new GroupSpec("Initial water and nitrogen",
                F("IsWDinPerc", "Water deficit as a percentage"),
                F("SoilWaterDeficit", "Water deficit at sowing", hint: "in % if ticked above, otherwise in mm"),
                F("TotalNi", "Profile mineral nitrogen", "gN/m²"),
                F("TopNi", "Share in the top third", "%"),
                F("MidNi", "Share in the middle third", "%"),
                F("NitrateFrac", "Nitrate fraction", "0 – 1")),

            new GroupSpec("Atmospheric CO₂",
                F("CO2", "Reference CO₂", "ppm"),
                F("IsCO2TrendApplied", "Apply an annual trend"),
                F("CO2TrendBaseYear", "Base year") with { When = When.On("IsCO2TrendApplied") },
                F("CO2TrendSlope", "Annual change", "%/year") with { When = When.On("IsCO2TrendApplied") }),

            new GroupSpec("Previous crops, residues and organic matter",
                F("PrecedingCrops", "Define the previous crops"),
                F("PreceedingCropName", "Previous crop") with { When = When.On("PrecedingCrops") },
                F("AntePrecCropName", "Crop before the previous") with { When = When.On("PrecedingCrops") },
                F("AOMName", "Residue type") with { When = When.On("PrecedingCrops"), AfterChange = _ => true },
                F("Residues", "Residue") with
                {
                    When = When.On("PrecedingCrops"),
                    ChoicesOf = item => ResidueDefaults.Of(((ManagementItem)item).AOMName),
                    AfterChange = item =>
                    {
                        var management = (ManagementItem)item;
                        ResidueDefaults.Apply(management, management.Residues);
                        return false;
                    },
                },
                F("AverageDMaom", "Dry matter input", "t DM/ha") with { When = When.On("PrecedingCrops") },
                F("CarbonContentAOM", "Carbon content", "% DM") with { When = When.On("PrecedingCrops") },
                F("IsohumicCoeff", "Isohumic coefficient") with { When = When.On("PrecedingCrops") },
                F("MinC", "Residue mineralisation rate", "1/d") with { When = When.On("PrecedingCrops") },
                F("CtoNaom", "Residue C/N") with { When = When.On("PrecedingCrops") }),

            new GroupSpec("Automatic irrigation at sowing",
                F("AutoIrrigAtSow", "Irrigate automatically at sowing"),
                F("CumPrecipitationIrrSow", "Trigger on cumulative rain", hint: "unticked: on the soil water deficit")
                    with { When = When.On("AutoIrrigAtSow") },
                F("NumberCheckDays", "Days checked after sowing") with { When = When.All(When.On("AutoIrrigAtSow"), When.On("CumPrecipitationIrrSow")) },
                F("CumulativePrec", "Cumulative rain threshold", "mm") with { When = When.All(When.On("AutoIrrigAtSow"), When.On("CumPrecipitationIrrSow")) },
                F("AmountIrrigationSow", "Irrigation amount", "mm") with { When = When.All(When.On("AutoIrrigAtSow"), When.On("CumPrecipitationIrrSow")) },
                F("SoilWatDefThrSow", "Water deficit threshold", "%") with { When = When.All(When.On("AutoIrrigAtSow"), When.Off("CumPrecipitationIrrSow")) },
                F("SoilDepthSow", "Soil depth", "m") with { When = When.All(When.On("AutoIrrigAtSow"), When.Off("CumPrecipitationIrrSow")) },
                F("TargetWatDefSow", "Target deficit", "% of the AWC") with { When = When.All(When.On("AutoIrrigAtSow"), When.Off("CumPrecipitationIrrSow")) }),

            new GroupSpec("Automatic irrigation after emergence",
                F("AutoIrrigAfterEmergence", "Irrigate automatically after emergence"),
                F("GSIrrEme", "Period defined by stages", hint: "unticked: by dates") with { When = When.On("AutoIrrigAfterEmergence") },
                F("StartIrrigGS", "Start stage") with { LabelsOf = Stages, When = When.All(When.On("AutoIrrigAfterEmergence"), When.On("GSIrrEme")) },
                F("EndIrrigGS", "End stage") with { LabelsOf = Stages, When = When.All(When.On("AutoIrrigAfterEmergence"), When.On("GSIrrEme")) },
                F("StartIrrigDate", "Start date") with { When = When.All(When.On("AutoIrrigAfterEmergence"), When.Off("GSIrrEme")) },
                F("EndIrrigDate", "End date") with { When = When.All(When.On("AutoIrrigAfterEmergence"), When.Off("GSIrrEme")) },
                F("PotTranspIrrEme", "Trigger on the actual / potential transpiration ratio", hint: "unticked: on the water deficit")
                    with { When = When.On("AutoIrrigAfterEmergence") },
                F("TranspRatioThr", "Ratio threshold", "0 – 1") with { When = When.All(When.On("AutoIrrigAfterEmergence"), When.On("PotTranspIrrEme")) },
                F("SoilWatDefThrEme", "Water deficit threshold", "%") with { When = When.All(When.On("AutoIrrigAfterEmergence"), When.Off("PotTranspIrrEme")) },
                F("SoilDepthThrEme", "Deficit depth", "m") with { When = When.All(When.On("AutoIrrigAfterEmergence"), When.Off("PotTranspIrrEme")) },
                F("TargetWatDefEme", "Target deficit", "% of the AWC") with { When = When.On("AutoIrrigAfterEmergence") },
                F("RootingZoneIrrEme", "Fill the root zone", hint: "unticked: down to the depth below") with { When = When.On("AutoIrrigAfterEmergence") },
                F("SoilDepthEme", "Depth to fill", "m") with { When = When.All(When.On("AutoIrrigAfterEmergence"), When.Off("RootingZoneIrrEme")) },
                F("MinIrrigation", "Minimum amount", "mm") with { When = When.On("AutoIrrigAfterEmergence") },
                F("MaxIrrigation", "Maximum amount", "mm") with { When = When.On("AutoIrrigAfterEmergence") }),

            // each rule shows on its own box, the one the model reads: « Apply rules » (NFertilizer) hid them while the
            // model applied them all the same -- many treatments count their applications in % of a total
            // dose the form did not show
            new GroupSpec("Nitrogen fertilisation rules",
                F("IsCheckPcpN", "Check the rain"),
                F("CheckDaysPcpN", "Days checked") with { When = When.On("IsCheckPcpN") },
                F("MaxPostponeN", "Maximum postponement", "days") with { When = When.On("IsCheckPcpN") },
                F("CumPcpThrN", "Cumulative rain threshold", "mm") with { When = When.On("IsCheckPcpN") },
                F("IsTotalNitrogen", "Applications in % of a total dose", hint: "the applications below are then in %"),
                F("TotalNApplication", "Total dose", "gN/m²") with { When = When.On("IsTotalNitrogen") },
                F("IsNNIUsed", "Drive by the NNI"),
                F("NNIThreshold", "NNI threshold triggering an application") with { When = When.On("IsNNIUsed") },
                F("NNIMultiplier", "NNI multiplier") with { When = When.On("IsNNIUsed") },
                F("IsNTrendApplied", "Apply an annual trend"),
                F("NTrendBaseYear", "Base year") with { When = When.On("IsNTrendApplied") },
                F("NTrendSlope", "Annual change", "%/year") with { When = When.On("IsNTrendApplied") }),

            new TableSpec("Dated applications", "DateApplications",
                    new ColumnSpec("Date", "Date"),
                    new ColumnSpec("Nitrogen", "Nitrogen", "gN/m²") { UnitOf = NitrogenUnit },
                    new ColumnSpec("FertilizerName", "Fertiliser") { Labels = Fertilizers },
                    new ColumnSpec("WaterMM", "Irrigation", "mm"))
            {
                SortMethod = "Sort1",
                NewRow = (item, chosen) =>
                {
                    var management = (ManagementItem)item;
                    var last = management.DateApplications.Select(a => a.Date).DefaultIfEmpty(management.SowingDate).Max();
                    return new DateApplication(last.AddDays(1), 0, 0, FertilizerName.Ammonium_Nitrate);
                },
            },

            new TableSpec("Applications by stage", "GrowthStageApplications",
                    new ColumnSpec("GrowthStage", "Stage") { LabelsOf = Stages },
                    new ColumnSpec("Nitrogen", "Nitrogen", "gN/m²") { UnitOf = NitrogenUnit },
                    new ColumnSpec("FertilizerName", "Fertiliser") { Labels = Fertilizers },
                    new ColumnSpec("WaterMM", "Irrigation", "mm"))
            { SortMethod = "Sort2" },

            new GroupSpec("Totals",
                F("TotalIrrigation", "Total irrigation", "mm") with { ReadOnly = true },
                F("TotalNfertilisation", "Total nitrogen", "gN/m²") with { ReadOnly = true }))
        {
            GroupBy = "ExperimentName",
            NewName = "new management",
            Hidden = new HashSet<string> { "SoilWaterDeficitIrrSow", "StopAtHarvest", "StopAtMaturityToo", "NFertilizer" },
        };

        // ------------------------------------------------------------------ site

        private static readonly string[] SowingWindows =
        {
            "Fixed window", "Winter sowing (JRC algorithm)", "Spring sowing (JRC algorithm)", "From the nominal sowing date",
        };

        public static readonly FormSpec Site = new(
            FileContainer.SiteID, "Site and weather",
            "",
            new GroupSpec("Location",
                F("Latitude", "Latitude", "°"),
                F("Longitude", "Longitude", "°"),
                F("Elevation", "Elevation", "m"),
                F("AverageAnnualTemperature", "Mean annual temperature", "°C"),
                F("AmplitudeTemperature", "Annual temperature amplitude", "°C")),

            new GroupSpec("Sowing window",
                F("SowingWindowType", "Window type") with { Choices = SowingWindows },
                F("MinSowingDate", "Window start") with { When = When.Is("SowingWindowType", 0, 2) },
                F("MaxSowingDate", "Window end") with { When = When.Is("SowingWindowType", 0, 2) },
                F("InitSowWindow", "Initial window length", "days") with { When = When.Is("SowingWindowType", 3) },
                F("MinSowWinLength", "Minimum length", "days") with { When = When.Is("SowingWindowType", 1, 2, 3) },
                F("TempSum", "Temperature sum threshold", "°Cd") with { When = When.Is("SowingWindowType", 1) },
                F("PcpSum", "Cumulative rain threshold", "mm") with { When = When.Is("SowingWindowType", 2, 3) },
                F("TempThr", "Mean temperature threshold", "°C") with { When = When.Is("SowingWindowType", 1, 2, 3) },
                F("CheckDaysTemp", "Days checked (temperature)") with { When = When.Is("SowingWindowType", 2, 3) },
                F("CheckDaysPcp", "Days checked (rain)") with { When = When.Is("SowingWindowType", 2, 3) }),

            new GroupSpec("Weather",
                // a format change changes how the files read: the chart below is drawn again
                F("Format", "File format") with { Labels = WeatherFormats, AfterChange = _ => false },
                F("MeasurementHeight", "Wind measurement height", "m")),

            new TableSpec("Weather files", "WeatherFiles", new ColumnSpec("File", "File"))
            {
                Note = "Paths written relative to the project. A modified file is read again at the next run.",
                FilesInto = "File",
                SortMethod = "Sort",
            },

            new CustomSpec("The site's weather", WeatherChart.Build))
        {
            NewName = "new site",
            Hidden = new HashSet<string> { "FormatStr" },
        };

        /// <summary>
        /// The weather file formats, column by column, as the former application's readers take them. A property, not a field: the
        /// site's form, a field declared above, is built before a field declared here would be.
        /// </summary>
        private static IReadOnlyDictionary<string, string> WeatherFormats => new Dictionary<string, string>
        {
            [nameof(WeatherFileFormat.YearJdayMinMaxRainRad)] = "Daily: Tmin, Tmax, rain, radiation",
            [nameof(WeatherFileFormat.YearJdayMinMaxRainRadDay)] = "Daily: … + day length",
            [nameof(WeatherFileFormat.YearJdayMinMaxRainRadWindVp)] = "Daily: … + wind, vapour",
            [nameof(WeatherFileFormat.YearJdayMinMaxRainRadWindVpDay)] = "Daily: … + wind, vapour, day length",
            [nameof(WeatherFileFormat.YearJdayHourlyTempRainRadWindVp)] = "Hourly: 24 temperatures per line",
            [nameof(WeatherFileFormat.YearJdayTempRainRadWindVpHourly)] = "Hourly: one line per hour",
        };

        // ------------------------------------------------------------------ soil

        private static readonly string[] HydraulicStrategies = { "Manually", "Swrc", "Moisture", "Class PTFs", "Continuous PTFs" };

        /// <summary>The soil estimated again as the former application's form did on each change; the form shows the new values.</summary>
        private static bool Estimated(object item)
        {
            SoilEstimation.Estimate((SoilItem)item);
            return false;
        }

        private static SoilItem SoilOf(object item) => (SoilItem)item;

        /// <summary>The strategies that write a layer's moisture points (the former application's columns turned grey under them).</summary>
        private static bool MoistureComputed(object item) =>
            SoilOf(item).HydraulicStrategy is "Class PTFs" or "Continuous PTFs" or "Moisture";

        private static bool TextureComputed(object item) => SoilOf(item).HydraulicStrategy == "Class PTFs";

        private static bool CampbellComputed(object item) =>
            SoilOf(item).HydraulicStrategy is "Class PTFs" or "Continuous PTFs" or "Swrc";

        /// <summary>A retention curve per layer: its parameters in the table, the profile's otherwise.</summary>
        private static bool VanGenuchtenPerLayer(object item) => SoilOf(item).PropEachLayers && SoilOf(item).Swrc == "van Genuchten";

        private static bool CampbellPerLayer(object item) => SoilOf(item).PropEachLayers && SoilOf(item).Swrc == "Campbell";

        /// <summary>
        /// Another classification system: a texture it does not have, the profile's or a layer's, becomes its first —
        /// the former application reset them the same way — and the soil is estimated again.
        /// </summary>
        private static bool SystemChanged(object item)
        {
            var soil = SoilOf(item);
            var textures = SoilEstimation.Textures(soil.TextureClassificationSystem ?? "");
            var first = textures.FirstOrDefault() ?? "";
            if (!textures.Contains(soil.TextureClass)) soil.TextureClass = first;
            foreach (SoilLayer layer in soil.Layers)
                if (!textures.Contains(layer.Texture)) layer.Texture = first;
            SoilEstimation.Estimate(soil);
            return true;
        }

        /// <summary>
        /// What would make the soil wrong without anything saying so: a mineralisation deeper than the soil, a layer
        /// with no clay or no mineralisation constant. the former application put its defaults in silently as the form opened (30 %,
        /// 4·10⁻⁵ /j); here they are offered, and put in on a click. A bulk density of zero needs nothing: the layer
        /// reads 1,4 Mg/m³ in its place (SoilLayer.Bd0).
        /// </summary>
        private static FrameworkElement SoilChecks(object item, ItemHost host)
        {
            var soil = SoilOf(item);
            var layers = soil.Layers.Cast<SoilLayer>().ToList();
            var problems = new List<string>();
            double deepest = layers.Select(l => l.Depth).DefaultIfEmpty(0).Max();
            if (layers.Count > 0 && soil.MaxMineralizationDepth > deepest + 1e-9)
                problems.Add($"The maximum mineralisation depth ({soil.MaxMineralizationDepth:0.###} m) exceeds the soil's ({deepest:0.###} m).");

            var noClay = TextureComputed(item) ? new List<SoilLayer>() : layers.Where(l => l.Clay == 0).ToList();
            var noKo = soil.CalcKoRate ? new List<SoilLayer>() : layers.Where(l => l.Ko == 0).ToList();
            var noTotal = layers.Where(l => Math.Abs(l.Clay + l.Silt + l.Sand - 100) > 0.5 && l.Clay + l.Silt + l.Sand > 0).ToList();
            if (noClay.Count > 0) problems.Add($"{noClay.Count} layer(s) without clay.");
            if (noKo.Count > 0) problems.Add($"{noKo.Count} layer(s) without a mineralisation constant.");
            if (noTotal.Count > 0) problems.Add($"{noTotal.Count} layer(s) whose clay + silt + sand do not add up to 100 %.");

            var panel = new StackPanel();
            if (problems.Count == 0)
            {
                panel.Children.Add(new TextBlock { Text = "Nothing to report.", Foreground = Brushes.DimGray });
                return panel;
            }

            foreach (var problem in problems)
                panel.Children.Add(new TextBlock { Text = "· " + problem, Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap });

            if (noClay.Count + noKo.Count > 0)
            {
                var repair = new Button
                {
                    Content = "Put the default values where there is nothing (30 % clay; 4·10⁻⁵ /d)",
                    Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
                };
                repair.Click += (_, _) =>
                {
                    foreach (var layer in noClay) layer.ClayUser = 30;
                    foreach (var layer in noKo) layer.KoUser = 4e-5;
                    SoilEstimation.Estimate(soil);
                    if (soil.ProjectDataFileParent != null) soil.ProjectDataFileParent.IsModified = true;
                    host.Changed();
                    host.Refresh?.Invoke();
                };
                panel.Children.Add(repair);
            }

            return panel;
        }

        /// <summary>The same, and the form drawn again: the texture classes offered depend on the system.</summary>
        private static bool EstimatedAndRedrawn(object item)
        {
            SoilEstimation.Estimate((SoilItem)item);
            return true;
        }

        public static readonly FormSpec Soil = new(
            FileContainer.SoilID, "Soil",
            "",
            new GroupSpec("Soil properties",
                F("PH", "pH (water)") with { AfterChange = Estimated },
                F("CtoN", "C/N") with { AfterChange = Estimated },
                F("Caco3", "CaCO₃", "g/kg") with { AfterChange = Estimated },
                F("IsOrgNCalc", "Compute the organic nitrogen") with { AfterChange = Estimated },
                F("No", "Organic nitrogen down to the mineralisation depth", "gN/m²"),
                F("MaxMineralizationDepth", "Maximum mineralisation depth", "m") with { AfterChange = Estimated },
                F("Albedo", "Albedo"),
                F("TotalAWC", "Total available water capacity", "mm") with { ReadOnly = true }),

            new GroupSpec("Percolation",
                F("IsKqlUsed", "One coefficient per layer") with { AfterChange = item => { var s = (SoilItem)item; s.IsKqlCalc = s.IsKqlUsed; return false; } },
                F("IsKqlCalc", "Compute it from the texture") with { When = When.On("IsKqlUsed") },
                F("Kq", "Percolation coefficient", "dimensionless") with { When = When.Off("IsKqlUsed") }),

            new GroupSpec("Hydraulic properties",
                F("HydraulicStrategy", "Strategy") with { Choices = HydraulicStrategies, AfterChange = Estimated },
                F("TextureClassificationSystem", "Classification system") with { Choices = new[] { "HYPRES", "HYPRES with bulk density", "USDA" }, AfterChange = SystemChanged },
                F("TextureClass", "Texture class") with { ChoicesOf = item => SoilEstimation.Textures(((SoilItem)item).TextureClassificationSystem ?? ""), AfterChange = Estimated },
                F("Swrc", "Retention curve") with { Choices = new[] { "van Genuchten", "Campbell" }, AfterChange = Estimated },
                F("PropEachLayers", "Properties per layer", hint: "ticked: in the layers table") with { AfterChange = Estimated },
                F("ResidualWat", "Residual water content", "%vol") with { When = When.All(When.Off("PropEachLayers"), When.Is("Swrc", "van Genuchten")), AfterChange = Estimated },
                F("SaturatedWat", "Saturated water content", "%vol") with { When = When.All(When.Off("PropEachLayers"), When.Is("Swrc", "van Genuchten")), AfterChange = Estimated },
                F("Alpha", "Alpha", "1/cm") with { When = When.All(When.Off("PropEachLayers"), When.Is("Swrc", "van Genuchten")), AfterChange = Estimated },
                F("N", "n") with { When = When.All(When.Off("PropEachLayers"), When.Is("Swrc", "van Genuchten")), AfterChange = Estimated },
                F("AirEntryWatPot", "Air entry potential", "MPa") with { When = When.All(When.Off("PropEachLayers"), When.Is("Swrc", "Campbell")), AfterChange = Estimated },
                F("B", "b", "1/MPa") with { When = When.All(When.Off("PropEachLayers"), When.Is("Swrc", "Campbell")), AfterChange = Estimated }),

            new TableSpec("Layers", "Layers",
                    new ColumnSpec("Depth", "Depth", "m"),
                    new ColumnSpec("SSAT", "Saturation", "%vol") { ComputedWhen = MoistureComputed },
                    new ColumnSpec("SDUL", "Field capacity", "%vol") { ComputedWhen = MoistureComputed },
                    new ColumnSpec("SLL", "Wilting point", "%vol") { ComputedWhen = MoistureComputed },
                    new ColumnSpec("AWC", "AWC", "mm") { ReadOnly = true },
                    // a texture per layer: the class PTFs, the layers each their own
                    new ColumnSpec("Texture", "Texture")
                    {
                        When = item => SoilOf(item).HydraulicStrategy == "Class PTFs" && SoilOf(item).PropEachLayers,
                        ChoicesOf = item => SoilEstimation.Textures(SoilOf(item).TextureClassificationSystem ?? ""),
                    },
                    new ColumnSpec("Bd", "Bulk density", "Mg/m³"),
                    new ColumnSpec("Gravel", "Gravel", "%vol"),
                    new ColumnSpec("Clay", "Clay", "%") { ComputedWhen = TextureComputed },
                    new ColumnSpec("Silt", "Silt", "%") { ComputedWhen = TextureComputed },
                    new ColumnSpec("Sand", "Sand", "%") { ComputedWhen = TextureComputed },
                    new ColumnSpec("COrg", "Organic carbon", "%"),
                    new ColumnSpec("NorgLayer", "Organic nitrogen"),
                    new ColumnSpec("Residual", "Residual θ", "%vol") { When = VanGenuchtenPerLayer },
                    new ColumnSpec("Saturated", "Saturated θ", "%vol") { When = VanGenuchtenPerLayer },
                    new ColumnSpec("Alpha", "Alpha", "1/cm") { When = VanGenuchtenPerLayer },
                    new ColumnSpec("N", "n") { When = VanGenuchtenPerLayer },
                    new ColumnSpec("AirEntry", "Air entry", "MPa") { When = CampbellPerLayer, ComputedWhen = CampbellComputed },
                    new ColumnSpec("B", "b", "1/MPa") { When = CampbellPerLayer, ComputedWhen = CampbellComputed },
                    new ColumnSpec("Kql", "Kq") { When = item => SoilOf(item).IsKqlUsed, ComputedWhen = item => SoilOf(item).IsKqlCalc },
                    new ColumnSpec("Ko", "Mineralisation", "1/d") { ComputedWhen = item => SoilOf(item).CalcKoRate },
                    new ColumnSpec("Growth", "Growth (roots)"),
                    new ColumnSpec("Ramif", "Ramif (roots)"),
                    new ColumnSpec("ICMeca", "iCMeca (roots)"),
                    new ColumnSpec("OCMeca", "oCMeca (roots)"))
            {
                SortMethod = "Sort",
                AfterEdit = (item, _, _) => SoilEstimation.Estimate((SoilItem)item),
                NewRow = (item, chosen) =>
                {
                    var soil = (SoilItem)item;
                    var source = chosen as SoilLayer ?? soil.Layers.OrderBy(l => l.Depth).LastOrDefault();
                    var deepest = soil.Layers.Select(l => l.Depth).DefaultIfEmpty(0).Max();
                    var layer = source == null ? new SoilLayer() : (SoilLayer)CloneHelper.Clone((object)source);
                    layer.Depth = Math.Round(deepest + 0.1, 3);
                    return layer;
                },
            },

            new CustomSpec("Checks", SoilChecks),

            new CustomSpec("Retention curves", RetentionCurves.Build),

            new GroupSpec("Mineralisation",
                F("CalcKoRate", "Mineralisation parameters") with { AfterChange = Estimated },
                F("Kopot", "Potential mineralisation constant", "1/d") with { When = When.On("CalcKoRate"), AfterChange = Estimated },
                F("MicrobialUseEfficiency", "Microbial efficiency") with { When = When.On("CalcKoRate") },
                F("TRefMin", "Reference temperature", "°C") with { When = When.On("CalcKoRate") },
                F("AsymTsoil", "Asymptote of the temperature response") with { When = When.On("CalcKoRate") },
                F("KTsoil", "Temperature coefficient", "1/°C") with { When = When.On("CalcKoRate") },
                F("ActOrgN", "Active fraction of organic nitrogen") with { When = When.On("CalcKoRate"), AfterChange = Estimated },
                F("PHResp", "pH response coefficient") with { When = When.On("CalcKoRate"), AfterChange = Estimated },
                F("OptpH", "Optimal pH") with { When = When.On("CalcKoRate"), AfterChange = Estimated },
                F("ClayContResp", "Clay response coefficient") with { When = When.On("CalcKoRate"), AfterChange = Estimated },
                F("CNratioRespCoeff", "C/N response coefficient") with { When = When.On("CalcKoRate"), AfterChange = Estimated },
                F("OptCNratio", "Optimal C/N") with { When = When.On("CalcKoRate"), AfterChange = Estimated },
                F("CNSlope", "Slope of the C/N response") with { When = When.On("CalcKoRate"), AfterChange = Estimated },
                F("CNintercept", "Intercept of the C/N response") with { When = When.On("CalcKoRate"), AfterChange = Estimated },
                F("CaCO3resp", "CaCO₃ response coefficient") with { When = When.On("CalcKoRate"), AfterChange = Estimated },
                F("PrecRapeseed", "Previous-rapeseed coefficient") with { When = When.On("CalcKoRate") },
                F("PrecLegume", "Previous-legume coefficient") with { When = When.On("CalcKoRate") }),

            new GroupSpec("Nitrification",
                F("Fnx", "Fraction of NH₄⁺ nitrified", "mgN/kg/d"),
                F("AmmoniumMin", "Minimum NH₄⁺", "mgN/kg"),
                F("PHminNit", "Minimum pH"),
                F("PHmaxNit", "Maximum pH"),
                F("TNitOpt", "Optimal temperature", "°C"),
                F("ScaleTnitOpt", "Temperature scale factor"),
                F("Hminn", "Moisture at which it stops", "fraction of field capacity"),
                F("Hoptn", "Optimal moisture", "fraction of field capacity"),
                F("ParticleDensity", "Particle density", "Mg/m³")),

            new GroupSpec("Denitrification",
                F("MinCDenit", "Organic carbon, minimum denitrification", "%vol"),
                F("MaxCDenit", "Organic carbon, maximum denitrification", "%vol"),
                F("MinDenitPot", "Minimum potential", "mgN/kg/d"),
                F("MaxDenitPot", "Maximum potential", "mgN/kg/d"),
                F("HalfSatFNO3denit", "NO₃⁻ half-saturation constant", "mgN/L"),
                F("TDenitOpt", "Optimal temperature", "°C"),
                F("ScaleTdenitOpt", "Temperature scale factor"),
                F("Wfpsc", "Saturation threshold"),
                F("PHminDenit", "pH below which only N₂O is produced"),
                F("PHmaxDenit", "pH above which only N₂ is produced"),
                F("MaxDepthDenit", "Maximum depth", "m")),

            new GroupSpec("Daily water potentials",
                F("IsDailyWPotUsed", "Read daily potentials"),
                F("wPotFileName", "File") with { IsFile = true, Absolute = true, When = When.On("IsDailyWPotUsed") }))
        {
            NewName = "new soil",
            Hidden = new HashSet<string>(
                typeof(SoilItem).GetProperties().Select(p => p.Name).Where(n => n.EndsWith("User") || n.EndsWith("Est") || n.EndsWith("Static"))
                    .Concat(new[] { "EstimateHydraulicProperties" })),
        };

        // ------------------------------------------------------------------ envirotyping

        public static readonly FormSpec Envirotyping = new(
            FileContainer.EnvirotypingID, "Envirotyping",
            "",
            new GroupSpec("Unlimited resources",
                F("DoInteractions", "Step by step"),
                F("LiftedStresses", "Stresses lifted over the whole season"),
                // the model reads them whatever the resources: always shown, their bounds said
                F("WCompensationLevel", "Water deficit compensation", "%", "0 – 100"),
                F("NCompensationLevel", "Nitrogen deficit compensation", "%", "0 – 100"),
                F("MaxTempThreshold", "Daily maximum temperature threshold", "°C")))
        {
            NewName = "new envirotyping",
        };

        // ------------------------------------------------------------------ observations

        private static readonly (string Property, string Label, string Extension)[] ObservationFiles =
        {
            ("SummaryObservationFile", "Summary", ObservationKind.ExtensionOf(ObservationKind.Summary)),
            ("CanopyObservationFile", "Crop, step by step", ObservationKind.ExtensionOf(ObservationKind.Canopy)),
            ("CanopyLayerObservationFile", "Leaf layers", ObservationKind.ExtensionOf(ObservationKind.CanopyLayers)),
            ("SoilLayerObservationFile", "Soil layers", ObservationKind.ExtensionOf(ObservationKind.SoilLayers)),
            ("RootLayerObservationFile", "Root layers", ObservationKind.ExtensionOf(ObservationKind.RootLayers)),
        };

        public static readonly FormSpec Observation = new(
            FileContainer.ObservationID, "Observations",
            "",
            new GroupSpec("Files", ObservationFiles.Select(o => F(o.Property, o.Label, o.Extension) with { IsFile = true }).ToArray()),
            new CustomSpec("Preview", ObservationPreview))
        {
            NewName = "new observations",
        };

        private static FrameworkElement ObservationPreview(object item, ItemHost host)
        {
            var panel = new WrapPanel();
            var folder = Path.GetDirectoryName(ProjectFile.This?.Path ?? "") ?? "";
            foreach (var (property, label, _) in ObservationFiles)
            {
                var named = When.Read(item, property) as string;
                if (string.IsNullOrWhiteSpace(named) || named.Trim() == "?") continue;

                var path = Path.IsPathRooted(named) ? named : Path.GetFullPath(Path.Combine(folder, named));
                var button = new Button
                {
                    Content = File.Exists(path) ? label : label + " (not found)",
                    IsEnabled = File.Exists(path), Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 6, 0),
                    ToolTip = path,
                };
                button.Click += (_, _) => host.OpenTable(path);
                panel.Children.Add(button);
            }

            if (panel.Children.Count == 0)
                panel.Children.Add(new TextBlock { Text = "No file named.", Foreground = Brushes.DimGray });

            // the summary's days after sowing, worked out again from the stages' dates (the former application's « Compute Date »)
            var summary = When.Read(item, "SummaryObservationFile") as string;
            if (string.IsNullOrWhiteSpace(summary) || summary.Trim() == "?") return panel;
            var summaryPath = Path.IsPathRooted(summary) ? summary : Path.GetFullPath(Path.Combine(folder, summary));
            if (!File.Exists(summaryPath)) return panel;

            var outcome = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            var compute = new Button
            {
                Content = "Compute days after sowing", Padding = new Thickness(10, 2, 10, 2),
                ToolTip = "Rewrites in the summary, for each observed stage, its days after sowing from its date (-999 if it is not observed).",
            };
            compute.Click += (_, _) =>
            {
                try
                {
                    int treatments = ObservationDates.ComputeDaysAfterSowing(summaryPath);
                    outcome.Text = treatments + (treatments > 1 ? " treatments recomputed" : " treatment recomputed");
                    outcome.Foreground = Brushes.DimGray;
                }
                catch (Exception ex) when (ex is FormatException || ex is IOException || ex is UnauthorizedAccessException)
                {
                    outcome.Text = ex.Message;
                    outcome.Foreground = Brushes.Firebrick;
                }
            };
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            actions.Children.Add(compute);
            actions.Children.Add(outcome);
            var both = new StackPanel();
            both.Children.Add(panel);
            both.Children.Add(actions);
            return both;
        }
    }
}
