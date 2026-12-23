using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mosaic.Registry;

namespace Mosaic.Import.Icasa
{
    /// <summary>
    /// What the user chooses: the workbook, where the project goes, and how it starts. The parameters are not the
    /// workbook's — an ICASA workbook describes the experiment, not the model — so they are optional: the model's own
    /// values (<see cref="ModelParameters"/>), or the user's own crop library, the model filling what it lacks.
    /// </summary>
    public sealed class ImportOptions
    {
        public string Workbook { get; set; } = "";
        /// <summary>The folder the project's own folder is made in, named after the project (<see cref="ImportPlan.ProjectFolder"/>).</summary>
        public string Folder { get; set; } = "";
        /// <summary>The project's name; empty: the suite's (Dataset_description.SUITEID), else the workbook's. Kept to letters, digits, - and _.</summary>
        public string Name { get; set; } = "";
        /// <summary>The model the project starts from, by its name; a workbook does not say it, and there is none by default.</summary>
        public string Model { get; set; } = "";
        /// <summary>The user's own parameters (<c>.crop.json</c>), optional; empty: the model's values.</summary>
        public string CropLibrary { get; set; } = "";
        /// <summary>The parameter set of that library the project takes.</summary>
        public string ParameterSet { get; set; } = "";
        /// <summary>The variety of that library a cultivar it lacks starts from — to be calibrated.</summary>
        public string ReferenceVariety { get; set; } = "";
        public string EnvirotypingItem { get; set; } = "ActualConditions";
    }

    public sealed record Application(DateTime Date, double? Nitrogen, double Water, string Fertilizer);

    public sealed class ManagementPlan
    {
        public string Name { get; init; } = "";
        public string Species { get; set; } = "Wheat";
        public string Experiment { get; set; } = "";
        public DateTime SowingDate { get; set; }
        public double? SowingDensity { get; set; }
        public double? SowingDepth { get; set; }
        public bool StartBeforeSowing { get; set; }
        public int DaysBeforeSowing { get; set; }
        public double? CO2 { get; set; }
        public List<Application> Applications { get; } = new();
        public string Comments { get; set; } = "";

        /// <summary>The first day simulated: the sowing, or the days before it the simulation starts.</summary>
        public DateTime Start => StartBeforeSowing ? SowingDate.AddDays(-DaysBeforeSowing) : SowingDate;
    }

    public sealed record WeatherDay(DateTime Date, double TMin, double TMax, double Rain, double Radiation, double? Wind, double? VapourPressure);

    public sealed class SitePlan
    {
        public string Name { get; init; } = "";
        public double Latitude { get; set; }
        public double Longitude { get; set; }
        public double Elevation { get; set; }
        public bool WindAndVapourPressure { get; set; }
        public List<WeatherDay> Days { get; } = new();
        public string Comments { get; set; } = "";
    }

    public sealed class LayerPlan
    {
        public double Depth { get; set; }
        public double SSAT { get; set; }
        public double SDUL { get; set; }
        public double SLL { get; set; }
        public double? Clay { get; set; }
        public double? Silt { get; set; }
        public double? Sand { get; set; }
        public double? OrganicCarbon { get; set; }
        public double? Gravel { get; set; }
        public double? BulkDensity { get; set; }
    }

    public sealed class SoilPlan
    {
        public string Name { get; init; } = "";
        public string TextureSystem { get; set; } = "";
        public string TextureClass { get; set; } = "";
        public double? OrganicNitrogen { get; set; }
        public double? PH { get; set; }
        public double CtoN { get; set; } = 10;
        public double? Albedo { get; set; }
        public List<LayerPlan> Layers { get; } = new();
        public string Comments { get; set; } = "";
    }

    public sealed record RunPlan(string RunId, string Management, string Cultivar, string Site, string Soil);

    /// <summary>A cultivar of the workbook as the project's crop library holds it: under its own name, its parameters taken from
    /// <see cref="Source"/> — its own entry, the reference variety, or the registry's defaults; then to be calibrated.</summary>
    public sealed record VarietyPlan(string Cultivar, string Source, bool ToCalibrate, IReadOnlyDictionary<string, double> Values, string Comments);

    /// <summary>An observation page: long names, units, ICASA codes, then the rows — the identifier first.</summary>
    public sealed class ObservationTable
    {
        public List<string> Codes { get; } = new();
        public List<string> Units { get; } = new();
        public List<string> LongNames { get; } = new();
        public List<List<string>> Rows { get; } = new();
        public bool IsEmpty => Rows.Count == 0;
    }

    /// <summary>Everything the import will write, decided and reported before anything is.</summary>
    public sealed class ImportPlan
    {
        public ImportOptions Options { get; init; } = new();
        public string Name { get; set; } = "";
        /// <summary>The project's folder, named after it: 1-Project, 2-WeatherData, 3-Output, 6-Observations.</summary>
        public string ProjectFolder => Path.Combine(Options.Folder, Name);
        public ImportReport Report { get; } = new();
        public List<ManagementPlan> Managements { get; } = new();
        public List<SitePlan> Sites { get; } = new();
        public List<SoilPlan> Soils { get; } = new();
        public List<RunPlan> Runs { get; } = new();
        public List<VarietyPlan> Varieties { get; } = new();
        public ObservationTable SummaryObservations { get; set; } = new();
        public ObservationTable DailyObservations { get; set; } = new();
        /// <summary>The soil layers' observations: date, layer top and base (cm), run, then the measures.</summary>
        public ObservationTable SoilLayerObservations { get; set; } = new();
        /// <summary>The layers the soil observations are made on, top and base in cm: the bands the soil page is written on.</summary>
        public List<(double Top, double Base)> SoilLayerBands { get; } = new();

        /// <summary>The species the workbook grows, as the model grows it (registry/species.txt and its <grows>), and the registry it is one of: its files and its day.</summary>
        public SpeciesRegistry.Crop Crop { get; set; }
        public SpeciesRegistry Species { get; set; }

        /// <summary>The parameter set the project's crop library holds and its runs name, with its values and where they come from.</summary>
        public string SpeciesItem { get; set; } = "";
        public Dictionary<string, double> SpeciesValues { get; } = new(StringComparer.Ordinal);
        public string SpeciesSource { get; set; } = "";
        public string SpeciesComments { get; set; } = "";

        public bool CanWrite => !Report.HasErrors && Runs.Count > 0 && Crop != null;
    }
}
