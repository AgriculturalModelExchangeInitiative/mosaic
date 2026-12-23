using System;
using System.Collections.Generic;
using Mosaic.Simulation;

namespace Mosaic.Outputs
{
    /// <summary>
    /// The bands a table reports the soil on: a thickness its outputs file gives (« by soil layer of 10 cm »), over the
    /// model's sub-layers. The one file of the outputs that knows what a soil layer is; everything else works on
    /// <see cref="ReportingBand"/>, a window over a stack of equal sub-units that names no quantity.
    /// </summary>
    public static class SoilBands
    {
        /// <summary>Bands of one thickness, in metres, from the surface down.</summary>
        public static IReadOnlyList<ReportingBand> OfThickness(double thickness, int subLayerCount) => Constant(thickness, subLayerCount);

        private static List<ReportingBand> Constant(double bandThickness, int subLayerCount)
        {
            if (bandThickness <= 0) return Classic(subLayerCount);

            var bands = new List<ReportingBand>();
            double maxDepth = Math.Round(subLayerCount * SoilLayering.Thickness, 5);

            for (double top = 0; top < maxDepth; top += bandThickness)
            {
                double bottom = top + bandThickness <= maxDepth ? top + bandThickness : maxDepth;
                bands.Add(new ReportingBand(top, bottom, SoilLayering.Thickness, subLayerCount));
            }

            return bands;
        }

        /// <summary>One band per model sub-layer.</summary>
        private static List<ReportingBand> Classic(int subLayerCount)
        {
            var bands = new List<ReportingBand>();
            for (int i = 0; i < subLayerCount; i++)
                bands.Add(new ReportingBand(
                    i * SoilLayering.Thickness, (i + 1) * SoilLayering.Thickness,
                    SoilLayering.Thickness, subLayerCount));
            return bands;
        }
    }
}
