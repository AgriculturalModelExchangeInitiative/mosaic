using System;
using System.Collections.Generic;
using System.Linq;

namespace Mosaic.Simulation
{
    /// <summary>
    /// The soil profile as the components read it: the soil file's horizons, and the same values repeated over the uniform
    /// layers the soil is sliced into. Worked out once per run from the run's definition (<c>run.SoilProfile.X</c>, a
    /// project definition a component's input names: <c>&lt;in var="…" project="run.SoilProfile.HorizonClay" /&gt;</c>).
    ///
    /// <para><b>The soil components' parameters, not the board's.</b> It was put on the blackboard before any Init (the
    /// « SoilProfile » seed of a step), as values no component writes — which every check read as inputs with no source. As
    /// in APSIM and PCSE, the soil description is the soil components' configuration: each reads what it needs from the
    /// project, as it reads its other parameters.</para>
    ///
    /// <para>Each value is worked out once and the same table handed to every component that names it, as the board
    /// handed the same one.</para>
    /// </summary>
    public sealed class SoilProfileDescription
    {
        private readonly RunConfiguration _link;
        private readonly Dictionary<string, double[]> _tables = new(StringComparer.Ordinal);

        public SoilProfileDescription(RunConfiguration link) => _link = link;

        private double[] Horizons(string name, Func<Mosaic.Project.SoilLayer, double> value) =>
            Table(name, () => _link.Soil.Layers.Select(value).ToArray());

        private double[] ByLayer(string name, Func<Mosaic.Project.SoilLayer, double> value) =>
            Table(name, () => LayersFromHorizons(value));

        private double[] Table(string name, Func<double[]> make)
        {
            if (!_tables.TryGetValue(name, out var table)) _tables[name] = table = make();
            return table;
        }

        // --- the soil file's horizons ---
        public int HorizonCount => _link.Soil.Layers.Count;
        public double[] HorizonDepth => Horizons(nameof(HorizonDepth), l => l.Depth);
        public double[] HorizonClay => Horizons(nameof(HorizonClay), l => l.Clay);
        public double[] HorizonHydraulicConductivity => Horizons(nameof(HorizonHydraulicConductivity), l => l.Kql);
        public double[] HorizonSaturatedWaterContent => Horizons(nameof(HorizonSaturatedWaterContent), l => l.SSAT);
        public double[] HorizonDrainedUpperLimit => Horizons(nameof(HorizonDrainedUpperLimit), l => l.SDUL);
        public double[] HorizonLowerLimit => Horizons(nameof(HorizonLowerLimit), l => l.SLL);
        public double[] HorizonMineralisationRate => Horizons(nameof(HorizonMineralisationRate), l => l.Ko);
        public double[] HorizonOrganicNitrogen => Horizons(nameof(HorizonOrganicNitrogen), l => l.NorgLayer);

        /// <summary>The thickness of the uniform layers the horizons are sliced into.</summary>
        public double LayerThickness => SoilLayering.Thickness;

        /// <summary>How many uniform layers the horizons are sliced into: what the soil water publishes as soil.layer_count.</summary>
        public int LayerCount => LayersFromHorizons(_ => 0).Length;

        // --- texture and density, per LAYER ---
        // In the legacy they reach the models through the Layer vector, which AddLayer fills by repeating each horizon's
        // value over its sub-layers; the same expansion is done here. The original soil temperature needs none of
        // them; every other soil-temperature variant does.
        public double[] LayerClay => ByLayer(nameof(LayerClay), l => l.Clay);
        public double[] LayerBulkDensity => ByLayer(nameof(LayerBulkDensity), l => l.Bd);
        public double[] LayerSilt => ByLayer(nameof(LayerSilt), l => l.Silt);

        /// <summary>
        /// Reproduces a legacy defect: AddLayer passes the silt value twice, so Layer.Sand has always held the silt
        /// content and the sand column of the soil file is dropped. Faithful on purpose — fixing it would change results
        /// for APSIM soil temperature.
        /// </summary>
        public double[] LayerSand => ByLayer(nameof(LayerSand), l => l.Silt);

        public double[] LayerOrganicCarbon => ByLayer(nameof(LayerOrganicCarbon), l => l.COrg);
        public double[] LayerSaturation => ByLayer(nameof(LayerSaturation), l => l.SSAT);

        /// <summary>Field-capacity water, in the same g/m² the Layer carries it.</summary>
        public double[] LayerFieldCapacityWater =>
            ByLayer(nameof(LayerFieldCapacityWater), l => 10000.0 * l.SDUL * SoilLayering.Thickness);

        /// <summary>
        /// Repeat each horizon's value over the uniform sub-layers it is sliced into, the way
        /// the former soil wrapper's AddLayer did: a horizon contributes
        /// <c>round(thickness / layering thickness)</c> layers, each carrying its value unchanged.
        /// </summary>
        private double[] LayersFromHorizons(Func<Mosaic.Project.SoilLayer, double> value)
        {
            double layeringThickness = SoilLayering.Thickness;
            var byLayer = new List<double>();
            double lastDepth = 0;

            foreach (var horizon in _link.Soil.Layers)
            {
                int subLayers = (int)Math.Round((horizon.Depth - lastDepth) / layeringThickness, 0);
                for (int i = 0; i < subLayers; i++) byLayer.Add(value(horizon));
                lastDepth = horizon.Depth;
            }
            return byLayer.ToArray();
        }
    }
}
