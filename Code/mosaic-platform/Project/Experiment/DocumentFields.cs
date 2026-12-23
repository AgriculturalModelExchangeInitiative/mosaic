using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;

namespace Mosaic.Project
{
    /// <summary>A field of the experiment document: its path there (<c>sowing.density</c>) and the property it fills.</summary>
    public readonly record struct DocumentField(string Path, string Property);

    /// <summary>
    /// The fields of the experiment document (contract <c>experiment 1</c>),
    /// section by section: the document's names, and the properties of the platform's items they stand for. The packages'
    /// connections read the project by these names (<c>project="soil.albedo"</c>), never by the properties'.
    ///
    /// <para>A field is written only when it differs from the item's default, the value a new item has; those whose default
    /// depends on the registry (<see cref="AlwaysWritten"/>) are always written.</para>
    /// </summary>
    public static class DocumentFields
    {
        public static readonly DocumentField[] Management =
        {
            new("experiment", "ExperimentName"),
            new("species", "Species"),
            new("stageCalendar", "StageCalendar"),
            new("comment", "Comments"),
            new("sowing.date", "SowingDate"),
            new("sowing.density", "SowingDensity"),
            new("sowing.targetFertileShoots", "TargetFertileShootNumber"),
            new("sowing.depth", "SowingDepth"),
            new("start.beforeSowing", "StartBefSow"),
            new("start.definedBy", "OptionStartSimulation"),
            new("start.daysBeforeSowing", "NbDays2SowWin"),
            new("start.date", "DateStartSimulation"),
            new("end.atHarvest", "StopAtHarvest"),
            new("end.atMaturityToo", "StopAtMaturityToo"),
            new("end.harvestDate", "HarvestDate"),
            new("end.maxDaysFromSowing", "MaxDurationDays"),
            new("sowingDateEstimation.enabled", "IsSowDateEstimate"),
            new("sowingDateEstimation.relax", "DoRelax"),
            new("sowingDateEstimation.soilDepthChecked", "CheckDepth"),
            new("sowingDateEstimation.lowerMoistureThreshold", "SoilMoistThr"),
            new("sowingDateEstimation.upperMoistureThreshold", "SoilWorkabThr"),
            new("sowingDateEstimation.daysBeforeStart", "SkipDays"),
            new("sowingDateEstimation.rainDaysChecked", "CheckDaysPcp"),
            new("sowingDateEstimation.rainThreshold", "CumPcpThr"),
            new("sowingDateEstimation.temperatureDaysChecked", "CheckDaysTemp"),
            new("sowingDateEstimation.minTemperatureThreshold", "TMinThr"),
            new("sowingDateEstimation.meanTemperatureThreshold", "TAveThr"),
            new("initial.waterDeficitInPercent", "IsWDinPerc"),
            new("initial.waterDeficit", "SoilWaterDeficit"),
            new("initial.mineralNitrogen", "TotalNi"),
            new("initial.topThirdShare", "TopNi"),
            new("initial.middleThirdShare", "MidNi"),
            new("initial.nitrateFraction", "NitrateFrac"),
            new("co2.reference", "CO2"),
            new("co2.trend.enabled", "IsCO2TrendApplied"),
            new("co2.trend.baseYear", "CO2TrendBaseYear"),
            new("co2.trend.annualChange", "CO2TrendSlope"),
            new("residues.defined", "PrecedingCrops"),
            new("residues.previousCrop", "PreceedingCropName"),
            new("residues.cropBeforePrevious", "AntePrecCropName"),
            new("residues.type", "AOMName"),
            new("residues.residue", "Residues"),
            new("residues.organicMatterAdded", "OMAdded"),
            new("residues.dryMatter", "AverageDMaom"),
            new("residues.carbonContent", "CarbonContentAOM"),
            new("residues.isohumicCoefficient", "IsohumicCoeff"),
            new("residues.mineralisationRate", "MinC"),
            new("residues.carbonToNitrogen", "CtoNaom"),
            new("autoIrrigationAtSowing.enabled", "AutoIrrigAtSow"),
            new("autoIrrigationAtSowing.onCumulativeRain", "CumPrecipitationIrrSow"),
            new("autoIrrigationAtSowing.daysChecked", "NumberCheckDays"),
            new("autoIrrigationAtSowing.rainThreshold", "CumulativePrec"),
            new("autoIrrigationAtSowing.amount", "AmountIrrigationSow"),
            new("autoIrrigationAtSowing.waterDeficitThreshold", "SoilWatDefThrSow"),
            new("autoIrrigationAtSowing.soilDepth", "SoilDepthSow"),
            new("autoIrrigationAtSowing.targetDeficit", "TargetWatDefSow"),
            new("autoIrrigation.enabled", "AutoIrrigAfterEmergence"),
            new("autoIrrigation.byStages", "GSIrrEme"),
            new("autoIrrigation.startStage", "StartIrrigGS"),
            new("autoIrrigation.endStage", "EndIrrigGS"),
            new("autoIrrigation.startDate", "StartIrrigDate"),
            new("autoIrrigation.endDate", "EndIrrigDate"),
            new("autoIrrigation.onTranspirationRatio", "PotTranspIrrEme"),
            new("autoIrrigation.transpirationRatioThreshold", "TranspRatioThr"),
            new("autoIrrigation.waterDeficitThreshold", "SoilWatDefThrEme"),
            new("autoIrrigation.deficitDepth", "SoilDepthThrEme"),
            new("autoIrrigation.targetDeficit", "TargetWatDefEme"),
            new("autoIrrigation.fillRootZone", "RootingZoneIrrEme"),
            new("autoIrrigation.depthToFill", "SoilDepthEme"),
            new("autoIrrigation.minAmount", "MinIrrigation"),
            new("autoIrrigation.maxAmount", "MaxIrrigation"),
            new("fertilisation.checkRain", "IsCheckPcpN"),
            new("fertilisation.rainDaysChecked", "CheckDaysPcpN"),
            new("fertilisation.maxPostponement", "MaxPostponeN"),
            new("fertilisation.rainThreshold", "CumPcpThrN"),
            new("fertilisation.inPercentOfTotal", "IsTotalNitrogen"),
            new("fertilisation.totalDose", "TotalNApplication"),
            new("fertilisation.byNni", "IsNNIUsed"),
            new("fertilisation.nniThreshold", "NNIThreshold"),
            new("fertilisation.nniMultiplier", "NNIMultiplier"),
            new("fertilisation.trend.enabled", "IsNTrendApplied"),
            new("fertilisation.trend.baseYear", "NTrendBaseYear"),
            new("fertilisation.trend.annualChange", "NTrendSlope"),
            new("observedGrainNumber", "ObservedGrainNumber"),
        };

        public static readonly DocumentField[] Application =
        {
            new("nitrogen", "Nitrogen"),
            new("fertiliser", "FertilizerName"),
            new("irrigation", "WaterMM"),
        };

        public static readonly DocumentField[] Site =
        {
            new("comment", "Comments"),
            new("latitude", "Latitude"),
            new("longitude", "Longitude"),
            new("elevation", "Elevation"),
            new("meanAnnualTemperature", "AverageAnnualTemperature"),
            new("annualTemperatureAmplitude", "AmplitudeTemperature"),
            new("sowingWindow.type", "SowingWindowType"),
            new("sowingWindow.start", "MinSowingDate"),
            new("sowingWindow.end", "MaxSowingDate"),
            new("sowingWindow.initialLength", "InitSowWindow"),
            new("sowingWindow.minimumLength", "MinSowWinLength"),
            new("sowingWindow.temperatureSum", "TempSum"),
            new("sowingWindow.rainSum", "PcpSum"),
            new("sowingWindow.temperatureThreshold", "TempThr"),
            new("sowingWindow.temperatureDaysChecked", "CheckDaysTemp"),
            new("sowingWindow.rainDaysChecked", "CheckDaysPcp"),
            new("weather.windMeasurementHeight", "MeasurementHeight"),
        };

        public static readonly DocumentField[] Soil =
        {
            new("comment", "Comments"),
            new("pH", "PH"),
            new("carbonToNitrogen", "CtoN"),
            new("caco3", "Caco3"),
            new("organicNitrogen.computed", "IsOrgNCalc"),
            new("organicNitrogen.toMineralisationDepth", "NoUser"),
            new("organicNitrogen.mineralisationDepth", "MaxMineralizationDepth"),
            new("albedo", "Albedo"),
            new("percolation.perLayer", "IsKqlUsed"),
            new("percolation.fromTexture", "IsKqlCalc"),
            new("percolation.coefficient", "Kq"),
            new("hydraulic.strategy", "HydraulicStrategy"),
            new("hydraulic.classification", "TextureClassificationSystem"),
            new("hydraulic.textureClass", "TextureClass"),
            new("hydraulic.retentionCurve", "Swrc"),
            new("hydraulic.perLayer", "PropEachLayers"),
            new("hydraulic.estimated", "EstimateHydraulicProperties"),
            new("hydraulic.moisturePointsFromCurve", "MoisturePointsFromSwrc"),
            new("hydraulic.residualWater", "ResidualWatUser"),
            new("hydraulic.saturatedWater", "SaturatedWatUser"),
            new("hydraulic.alpha", "AlphaUser"),
            new("hydraulic.n", "NUser"),
            new("hydraulic.airEntryPotential", "AirEntryWatPotUser"),
            new("hydraulic.b", "BUser"),
            new("mineralisation.computed", "CalcKoRate"),
            new("mineralisation.potentialConstant", "Kopot"),
            new("mineralisation.microbialEfficiency", "MicrobialUseEfficiency"),
            new("mineralisation.referenceTemperature", "TRefMin"),
            new("mineralisation.temperatureAsymptote", "AsymTsoil"),
            new("mineralisation.temperatureCoefficient", "KTsoil"),
            new("mineralisation.wiltingPointFraction", "FracPotMinWP"),
            new("mineralisation.activeOrganicNitrogen", "ActOrgN"),
            new("mineralisation.pHResponse", "PHResp"),
            new("mineralisation.optimalPH", "OptpH"),
            new("mineralisation.clayResponse", "ClayContResp"),
            new("mineralisation.carbonToNitrogenResponse", "CNratioRespCoeff"),
            new("mineralisation.optimalCarbonToNitrogen", "OptCNratio"),
            new("mineralisation.carbonToNitrogenSlope", "CNSlope"),
            new("mineralisation.carbonToNitrogenIntercept", "CNintercept"),
            new("mineralisation.caco3Response", "CaCO3resp"),
            new("mineralisation.previousRapeseed", "PrecRapeseed"),
            new("mineralisation.previousLegume", "PrecLegume"),
            new("nitrification.fraction", "Fnx"),
            new("nitrification.minAmmonium", "AmmoniumMin"),
            new("nitrification.minPH", "PHminNit"),
            new("nitrification.maxPH", "PHmaxNit"),
            new("nitrification.optimalTemperature", "TNitOpt"),
            new("nitrification.temperatureScale", "ScaleTnitOpt"),
            new("nitrification.stopMoisture", "Hminn"),
            new("nitrification.optimalMoisture", "Hoptn"),
            new("particleDensity", "ParticleDensity"),
            new("denitrification.minCarbon", "MinCDenit"),
            new("denitrification.maxCarbon", "MaxCDenit"),
            new("denitrification.minPotential", "MinDenitPot"),
            new("denitrification.maxPotential", "MaxDenitPot"),
            new("denitrification.nitrateHalfSaturation", "HalfSatFNO3denit"),
            new("denitrification.optimalTemperature", "TDenitOpt"),
            new("denitrification.temperatureScale", "ScaleTdenitOpt"),
            new("denitrification.saturationThreshold", "Wfpsc"),
            new("denitrification.minPH", "PHminDenit"),
            new("denitrification.maxPH", "PHmaxDenit"),
            new("denitrification.maxDepth", "MaxDepthDenit"),
            new("dailyWaterPotentials.enabled", "IsDailyWPotUsed"),
            new("dailyWaterPotentials.file", "wPotFileName"),
        };

        public static readonly DocumentField[] Layer =
        {
            new("depth", "Depth"),
            new("saturation", "SSATUser"),
            new("fieldCapacity", "SDULUser"),
            new("wiltingPoint", "SLLUser"),
            new("texture", "Texture"),
            new("bulkDensity", "BdUser"),
            new("bulkDensityReference", "Bd0"),
            new("gravel", "Gravel"),
            new("clay", "ClayUser"),
            new("silt", "SiltUser"),
            new("sand", "SandUser"),
            new("organicCarbon", "COrg"),
            new("residualWater", "ResidualUser"),
            new("saturatedWater", "SaturatedUser"),
            new("alpha", "AlphaUser"),
            new("n", "NUser"),
            new("airEntryPotential", "AirEntryUser"),
            new("b", "BUser"),
            new("percolationCoefficient", "KqlUser"),
            new("mineralisationRate", "KoUser"),
            new("roots.growth", "Growth"),
            new("roots.branching", "Ramif"),
            new("roots.iCMeca", "ICMeca"),
            new("roots.oCMeca", "OCMeca"),
        };

        public static readonly DocumentField[] Conditions =
        {
            new("comment", "Comments"),
            new("liftedStresses", "LiftedStresses"),
            new("stepByStep", "DoInteractions"),
            new("waterDeficitCompensation", "WCompensationLevel"),
            new("nitrogenDeficitCompensation", "NCompensationLevel"),
            new("maxTemperatureThreshold", "MaxTempThreshold"),
        };

        /// <summary>The fields always written: those whose default comes from the species registry (so from the model loaded), and a layer's depth.</summary>
        public static readonly IReadOnlySet<string> AlwaysWritten = new HashSet<string> { "StartIrrigGS", "EndIrrigGS", "Depth" };

        /// <summary>
        /// What the platform works out from the document and a connection may read like a field (<c>soil.averageBulkDensity</c>):
        /// never written, the document has it through the fields it is worked out from.
        /// </summary>
        public static readonly DocumentField[] SoilDerived =
        {
            new("averageBulkDensity", "Bd"),
            new("averageGravel", "Gravel"),
        };

        /// <summary>What the platform works out from a management: the irrigation window in the simulation's calendar, the applications by date and by stage.</summary>
        public static readonly DocumentField[] ManagementDerived =
        {
            new("autoIrrigation.startStageInSimulation", "StartIrrigationStage"),
            new("autoIrrigation.endStageInSimulation", "EndIrrigationStage"),
            new("applicationsOnDates", "DateApplications"),
            new("applicationsAtStages", "GrowthStageApplications"),
        };

        /// <summary>An application as a connection reads it: the document's fields, and what is worked out from them.</summary>
        public static readonly DocumentField[] ApplicationRecord = Application.Concat(new DocumentField[]
        {
            new("date", "Date"), new("stage", "GrowthStage"), new("stageInSimulation", "SimulationStage"),
            new("ammoniumFraction", "AmmoniumFraction"), new("water", "Water"),
        }).ToArray();

        /// <summary>The prefixes a connection reads the project by (<c>project="soil.albedo"</c>), with the fields of each.</summary>
        public static readonly IReadOnlyList<(string Prefix, DocumentField[] Fields)> Definitions = new[]
        {
            ("management", Management.Concat(ManagementDerived).ToArray()), ("site", Site), ("soil", Soil.Concat(SoilDerived).Append(new DocumentField("layers", "Layers")).ToArray()),
            ("conditions", Conditions),
        };

        /// <summary>Every path a connection can read the project by: <c>management.sowing.density</c>, <c>soil.layers</c>…</summary>
        public static IReadOnlyList<string> DefinitionPaths { get; } = Definitions
            .SelectMany(d => d.Fields.Where(f => f.Property != "Comments").Select(f => $"{d.Prefix}.{f.Path}")).ToList();

        /// <summary>
        /// The value at that path (after the prefix) of an item of the project: a field as the document names it, a
        /// value worked out from them, or the soil's layers, each as its fields named by the document
        /// (<c>project="soil.layers" field="organicCarbon"</c>). Null when the path names nothing.
        /// </summary>
        public static bool TryValue(string prefix, object item, string path, out object value)
        {
            value = null;
            var fields = Definitions.FirstOrDefault(d => d.Prefix == prefix).Fields;
            var property = fields == null ? null : PropertyOf(fields, path);
            if (property == null || item == null) return false;
            var raw = item.GetType().GetProperty(InEffect(item, property), BindingFlags.Public | BindingFlags.Instance)?.GetValue(item);
            value = raw;
            // a list of records: each as its fields are named
            var record = property == "Layers" ? Layer : property is "DateApplications" or "GrowthStageApplications" ? ApplicationRecord : null;
            if (record != null && raw is System.Collections.IEnumerable rows)
            {
                var named = new List<IReadOnlyDictionary<string, object>>();
                foreach (var row in rows) named.Add(Named(row, record));
                value = named;
            }
            return true;
        }

        // the document keeps the value typed (AlphaUser); a connection reads the value in effect (Alpha: the estimate when estimated)
        private static string InEffect(object item, string property) =>
            property.EndsWith("User", StringComparison.Ordinal) && item.GetType().GetProperty(property[..^4]) != null ? property[..^4] : property;

        // a record (a layer, an application) as the document names its fields
        private static IReadOnlyDictionary<string, object> Named(object row, DocumentField[] fields)
        {
            var named = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var f in fields)
                if (row.GetType().GetProperty(InEffect(row, f.Property)) is PropertyInfo p) named[f.Path] = p.GetValue(row);
            return named;
        }

        /// <summary>The section of the document an item of that type is written in, with its fields.</summary>
        public static DocumentField[] Of(Type type) =>
            type == typeof(ManagementItem) ? Management
            : type == typeof(SiteItem) ? Site
            : type == typeof(SoilItem) ? Soil
            : type == typeof(SoilLayer) ? Layer
            : type == typeof(EnvirotypingItem) ? Conditions
            : typeof(Application<DateTime>).IsAssignableFrom(type) || typeof(Application<string>).IsAssignableFrom(type) ? Application
            : throw new ArgumentException($"No section of the experiment document holds a {type.Name}.");

        /// <summary>The property a path of the section stands for (<c>sowing.density</c> → <c>SowingDensity</c>); null when none.</summary>
        public static string PropertyOf(DocumentField[] section, string path) =>
            section.FirstOrDefault(f => f.Path == path).Property;

        /// <summary>The path a property is written under; null when the document does not keep it.</summary>
        public static string PathOf(DocumentField[] section, string property) =>
            section.FirstOrDefault(f => f.Property == property).Path;

        // ------------------------------------------------------------------ reading

        /// <summary>
        /// Fills the item's properties from the document's object, in the order the item declares them (their setters may
        /// read one another: the order an item was always filled in). A path the section does not know is refused.
        /// </summary>
        public static void Read(JsonObject node, object item, DocumentField[] section, string where)
        {
            var given = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
            Collect(node, "", section, given, where);
            foreach (var property in item.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
                if (given.TryGetValue(property.Name, out var value))
                    property.SetValue(item, Convert(value, property.PropertyType, $"{where}: {PathOf(section, property.Name)}"));
        }

        private static void Collect(JsonObject node, string prefix, DocumentField[] section, Dictionary<string, JsonNode> given, string where)
        {
            foreach (var (key, value) in node)
            {
                var path = prefix + key;
                var property = PropertyOf(section, path);
                if (property != null) { given[property] = value; continue; }
                if (value is JsonObject inner && section.Any(f => f.Path.StartsWith(path + ".", StringComparison.Ordinal)))
                {
                    Collect(inner, path + ".", section, given, where);
                    continue;
                }
                throw new FormatException($"{where}: “{path}” is no field of the experiment document.");
            }
        }

        /// <summary>A value of the document as the property's type: number, text, yes/no, date (<c>yyyy-mm-dd</c>), named value.</summary>
        public static object Convert(JsonNode value, Type type, string where)
        {
            try
            {
                if (value == null) return type.IsValueType ? Activator.CreateInstance(type) : null;
                if (type == typeof(string)) return value.GetValue<string>();
                if (type == typeof(double)) return value.GetValue<double>();
                if (type == typeof(int)) return value.GetValue<int>();
                if (type == typeof(bool)) return value.GetValue<bool>();
                if (type == typeof(DateTime))
                    return DateTime.ParseExact(value.GetValue<string>(), "yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (type.IsEnum) return Enum.Parse(type, value.GetValue<string>());
            }
            catch (Exception e) when (e is not FormatException || e.Message.Length > 0)
            {
                throw new FormatException($"{where}: “{value?.ToJsonString()}” is not a {Word(type)}.", e);
            }
            throw new FormatException($"{where}: a {type.Name} has no form in the experiment document.");
        }

        private static string Word(Type type) =>
            type == typeof(double) || type == typeof(int) ? "number" : type == typeof(bool) ? "true or false"
            : type == typeof(DateTime) ? "date (yyyy-mm-dd)" : type.IsEnum ? "one of " + string.Join(", ", Enum.GetNames(type)) : "text";

        // ------------------------------------------------------------------ writing

        /// <summary>
        /// The item's fields that differ from those of a new item of its type (<paramref name="fresh"/>), nested as their
        /// paths say; those of <see cref="AlwaysWritten"/> whatever their value. Comments are written when not empty.
        /// </summary>
        public static JsonObject Write(object item, object fresh, DocumentField[] section)
        {
            var node = new JsonObject();
            var type = item.GetType();
            foreach (var field in section)
            {
                var property = type.GetProperty(field.Property, BindingFlags.Public | BindingFlags.Instance);
                if (property == null) continue;
                var value = property.GetValue(item);
                if (field.Property == "Comments")
                {
                    if (!string.IsNullOrWhiteSpace(value as string)) Put(node, field.Path, JsonValue.Create(Lines((string)value)));
                    continue;
                }
                if (!AlwaysWritten.Contains(field.Property) && Equals(value, property.GetValue(fresh))) continue;
                Put(node, field.Path, ToJson(value));
            }
            return node;
        }

        /// <summary>A text as the document writes it: lines end with \n, whatever the item holds.</summary>
        public static string Lines(string text) => text?.Replace("\r\n", "\n");

        /// <summary>A property's value as the document writes it.</summary>
        public static JsonNode ToJson(object value) => value switch
        {
            null => null,
            DateTime d => JsonValue.Create(d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            Enum e => JsonValue.Create(e.ToString()),
            double d => JsonValue.Create(d),
            int i => JsonValue.Create(i),
            bool b => JsonValue.Create(b),
            string s => JsonValue.Create(s),
            _ => throw new ArgumentException($"A {value.GetType().Name} has no form in the experiment document."),
        };

        private static void Put(JsonObject node, string path, JsonNode value)
        {
            var parts = path.Split('.');
            for (int i = 0; i < parts.Length - 1; i++)
            {
                if (node[parts[i]] is not JsonObject inner) node[parts[i]] = inner = new JsonObject();
                node = inner;
            }
            node[parts[^1]] = value;
        }
    }
}
