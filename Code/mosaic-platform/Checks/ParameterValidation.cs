using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Mosaic.Project;
using Mosaic.Registry;

namespace Mosaic.Checks
{
    /// <summary>
    /// The parameters a treatment's components read from its parameter files (<c>&lt;param … /&gt;</c> of the file), against
    /// the two items it names — the species' and the variety's — as the run merges them: a key in neither stops it, a key
    /// in both with two values stops it, a value outside its bounds is said — those of the package that reads it, narrowed by
    /// the model's for the species (<see cref="ParameterDefinitions"/>). PCSE's ParameterProvider, which every model reads its parameters through, checks the same at the start.
    /// </summary>
    public static class ParameterValidation
    {
        public static List<Finding> Check(IReadOnlyList<ComponentDeclaration> components, string speciesName, CropParameterItem species,
                                          CropParameterItem variety, ModelParameters model)
        {
            var findings = new List<Finding>();
            foreach (var component in components)
                foreach (var parameter in component.Parameters.Where(p => p.Source == ParameterSource.File))
                {
                    var key = parameter.FileName;
                    bool inVariety = variety?.ParamValue.ContainsKey(key) == true;
                    bool inSpecies = species?.ParamValue.ContainsKey(key) == true;
                    // bounds and default as defined: the package's, narrowed by the model's (ParameterDefinitions)
                    var entry = ParameterDefinitions.Of(component, parameter, model, speciesName);

                    string problem = null;
                    bool stops = false;
                    if (!inVariety && !inSpecies)
                    {
                        if (parameter.Optional) continue;
                        problem = "in neither file" + (entry?.Default is double d ? $" — default {Format(d)} ({entry.DefaultSource})" : "");
                        stops = true;
                    }
                    else if (inVariety && inSpecies && !variety.ParamValue[key].Equals(species.ParamValue[key]))
                    {
                        problem = $"two values, {Format(species.ParamValue[key])} for the species and {Format(variety.ParamValue[key])} "
                                  + "for the variety: the run will stop";
                        stops = true;
                    }
                    else if (entry?.Min is double min && entry.Max is double max && min <= max)
                    {
                        // the value the run reads: the variety's when both have it, as the run's union keeps it first
                        var value = inVariety ? variety.ParamValue[key] : species.ParamValue[key];
                        var seen = parameter.Link.IsNone ? value : Convert.ToDouble(parameter.Link.Apply(value), CultureInfo.InvariantCulture);
                        if (seen < min || seen > max)
                            problem = $"outside the bounds of {(entry.Definer == ParameterDefiner.None ? "the model" : entry.By)} "
                                      + $"for {speciesName} ({Format(min)} … {Format(max)})";
                    }
                    if (problem == null) continue;

                    bool inTheSpecies = inSpecies && !inVariety || !inSpecies && !inVariety;
                    findings.Add(new Finding(stops ? Severity.Error : Severity.Warning,
                        $"Parameter {key}", $"{problem} (read by {component.Name}).",
                        inTheSpecies ? FileContainer.NonVarietyID : FileContainer.VarietyID,
                        inTheSpecies ? species?.Name : variety?.Name));
                }

            // a parameter several components read is one line
            return findings.GroupBy(f => (f.Severity, f.What)).Select(g => g.First() with
            {
                Detail = g.Count() == 1 ? g.First().Detail
                    : g.First().Detail.Split(" (read by")[0] + $" (read by {g.Count()} components).",
            }).ToList();
        }

        private static string Format(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// What the project's items say is wrong with their values as they are typed or read — the model's own checks
    /// (<see cref="WarningList"/>: a value below zero, a name given twice…), in plain words where the model says it in short.
    /// </summary>
    public static class InputWarnings
    {
        private static readonly Dictionary<string, string> Titles = new(StringComparer.Ordinal)
        {
            [FileContainer.RunID] = "Run",
            [FileContainer.NonVarietyID] = "Species",
            [FileContainer.VarietyID] = "Variety",
            [FileContainer.ManagementID] = "Management",
            [FileContainer.SiteID] = "Site",
            [FileContainer.SoilID] = "Soil",
            [FileContainer.EnvirotypingID] = "Envirotyping",
            [FileContainer.ObservationID] = "Observations",
            [FileContainer.OptimizationID] = "Optimisation",
            [FileContainer.GraphID] = "Graphs",
        };

        public static string FileTitle(string fileId) =>
            fileId != null && Titles.TryGetValue(fileId, out var title) ? title : fileId ?? "?";

        /// <summary>The warnings of one item of one file — its own, and its rows' (a site's weather files, a soil's layers).</summary>
        public static IEnumerable<WarningItem> Of(string fileId, string itemName) =>
            fileId == null || string.IsNullOrWhiteSpace(itemName)
                ? Enumerable.Empty<WarningItem>()
                : WarningList.This.Snapshot().Where(w => Owner(w) == (fileId, itemName)).ToList();

        /// <summary>
        /// The item of a project file a warning is about: the item itself, or the one that holds the row it is on — a
        /// weather file's warning is its site's, a layer's its soil's.
        /// </summary>
        public static (string FileId, string Item) Owner(WarningItem warning)
        {
            object at = warning.ProjectItem;
            for (int depth = 0; depth < 8 && at != null; depth++)
            {
                if (at is IProjectDataFileItem item && at is IProjectItem project)
                    return (project.WarningFileID, item.Name);
                at = at.GetType().GetProperty("Parent")?.GetValue(at);
            }
            return (warning.FileID, warning.ItemName);
        }

        /// <summary>Whether a warning is about a row of an item rather than the item itself.</summary>
        public static bool OnRow(WarningItem warning) => warning.ProjectItem is not IProjectDataFileItem;

        /// <summary>
        /// The model's constraint in words: « >=0 and &lt;=100 » is « must be ≥ 0 and ≤ 100 »; a sentence stays as it is.
        /// </summary>
        public static string Text(WarningItem warning)
        {
            var text = (warning.Text ?? "").Trim();
            if (text.Contains("defined only once")) return "name given more than once";
            if (text == "valid file system") return "file not found";
            if (text.Length == 0 || char.IsLetter(text[0])) return text;

            text = text.Replace("&& d", "and").Replace("=>", ">=")
                       .Replace(">=", "≥ ").Replace("<=", "≤ ").Replace("==", "= ")
                       .Replace(">", "> ").Replace("<", "< ").Replace("  ", " ");
            return "must be " + text.Trim();
        }

        /// <summary>A treatment's items, said: each check failed on several rows (a soil's layers) is one line.</summary>
        public static IEnumerable<Finding> For(params (string FileId, string Item)[] items)
        {
            foreach (var (id, name) in items)
                foreach (var g in Of(id, name).GroupBy(w => (w.PropertyName, Text: Text(w), Row: OnRow(w))))
                    yield return new Finding(Severity.Warning,
                        $"{FileTitle(id)} “{name}”: "
                        + (!g.Key.Row ? "" : g.Count() == 1 ? g.First().ItemName + " · " : $"{g.Count()} rows · ") + g.Key.PropertyName,
                        g.Key.Text, id, name);
        }
    }
}
