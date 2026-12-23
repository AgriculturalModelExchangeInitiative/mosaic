using System;
using System.Collections.Generic;
using Mosaic.Kiosk;
using Mosaic.Simulation;

namespace Mosaic.Outputs.Declared
{
    /// <summary>
    /// What a run was given and no component writes: its items, by the name the project gives them, and what the management
    /// says once for the season. An outputs file names them <c>run.…</c>.
    /// </summary>
    public static class RunFacts
    {
        public sealed record RunFactDefinition(MeasureUnit Unit, Type Holds, Func<Run, object> Of);

        public static IReadOnlyDictionary<string, RunFactDefinition> All { get; } = new Dictionary<string, RunFactDefinition>(StringComparer.Ordinal)
        {
            ["run.experiment"] = Text(run => run.ManagementDef?.ExperimentName),
            ["run.treatment"] = Text(run => run.ManagementDef?.Name),
            ["run.species"] = Text(run => run.ParameterDef?.Name),
            ["run.cultivar"] = Text(run => run.VarietyDef?.Name),
            ["run.site"] = Text(run => run.SiteDef?.Name),
            ["run.soil"] = Text(run => run.SoilDef?.Name),
            ["run.envirotyping"] = Text(run => run.EnvirotypingDef?.Name),
            ["run.sowing_density"] = Number("seed/m2", run => run.ManagementDef?.SowingDensity),
        };

        private static RunFactDefinition Text(Func<Run, string> of) => new(MeasureUnit.None, typeof(string), of);

        private static RunFactDefinition Number(string unit, Func<Run, double?> of) =>
            new(MeasureUnit.TryParse(unit, out var read) ? read : MeasureUnit.None, typeof(double), run => of(run));
    }
}
