using System;

namespace Mosaic.Outputs
{
    /// <summary>
    /// One slice the output reports on, and which of the model's sub-units it is made of.
    ///
    /// <para><b>The output does not report the model's own divisions.</b> The model works in uniform
    /// sub-units — five-centimetre soil sub-layers, this step — while the output format lets the user ask
    /// for slices of their own: a constant thickness, or a list of explicit ranges. Each band therefore
    /// covers a run of sub-units, with a partial weight at each end when the boundaries do not fall on
    /// a sub-unit edge.</para>
    ///
    /// <para><b>Nothing here is soil.</b> Top, bottom, a count and a thickness — the arithmetic is a
    /// stack of equal slices and the weights of a window over it. Soil is the only thing that builds
    /// bands this step and it does so in <see cref="SoilBands"/>, which is the one file in this folder that
    /// knows what a soil layer is. A page over some other stacked quantity would write its own factory
    /// and reuse this whole.</para>
    ///
    /// <para><b>Named <c>SoilOutputLayer</c> until 9 Sept. 2026</b>, which said the two things this
    /// comment spends its length denying: that it is soil, and that it is a layer. Everything around it
    /// already said band — <see cref="OutputRow.Band"/>, <c>OutputColumn.InBand</c>,
    /// <c>InBandDerived</c>, <c>BandsOf</c>.</para>
    /// </summary>
    public sealed class ReportingBand
    {
        /// <summary>Where the band starts and ends, in the sub-units' own unit of depth or length.</summary>
        public double Top { get; }
        public double Bottom { get; }

        /// <summary>The first and last model sub-unit this band draws from, inclusive.</summary>
        public int FirstSubLayer { get; }
        public int LastSubLayer { get; }

        private readonly double _firstWeight;
        private readonly double _lastWeight;

        public ReportingBand(double top, double bottom, double thickness, int subLayerCount)
        {
            Top = Math.Round(top, 2);
            Bottom = Math.Round(bottom, 2);

            FirstSubLayer = 0;
            LastSubLayer = subLayerCount - 1;

            for (int i = 0; i < subLayerCount; i++)
            {
                if (top >= i * thickness) FirstSubLayer = i;
                if (bottom <= i * thickness)
                {
                    LastSubLayer = i - 1;
                    break;
                }
            }

            if (FirstSubLayer == LastSubLayer)
            {
                _firstWeight = (bottom - top) / thickness;
                _lastWeight = 0;
            }
            else
            {
                _firstWeight = 1 - ((top - FirstSubLayer * thickness) / thickness);
                _lastWeight = (bottom - LastSubLayer * thickness) / thickness;
            }
        }

        /// <summary>
        /// How much of a sub-unit this band takes. One in the middle, a fraction at each end.
        ///
        /// <para>The first test wins when a band lies inside a single sub-unit, which is what the
        /// legacy's <c>if (j == layerStart) … else if (j == layerEnd)</c> does — and it is correct
        /// there, because the constructor sets the first weight to the band's whole share in that
        /// case.</para>
        /// </summary>
        public double WeightOf(int subLayer) =>
            subLayer == FirstSubLayer ? _firstWeight
            : subLayer == LastSubLayer ? _lastWeight
            : 1.0;
    }
}
