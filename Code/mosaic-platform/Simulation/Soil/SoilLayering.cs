namespace Mosaic.Simulation
{
    /// <summary>
    /// How the soil profile is sliced. One number, and it decides the resolution of every soil
    /// model in the original model: the horizons the user describes are cut into sub-layers of this
    /// thickness, and every per-layer array in the simulation has that many entries.
    ///
    /// <para><b>All that is left of the old <c>SoilModel.Layer</c>.</b> That class carried the whole
    /// state of a soil slice — water, nitrogen, temperatures, texture — in one mutable object, and was
    /// the only thing that knew a column as a column, which is why it became the bottleneck the whole
    /// refactor set out to remove. Its state now lives as named kiosk variables with declared
    /// producers. What survived the dissolution is this constant, which the class also happened to
    /// hold: twenty-seven call sites, every one of them reading <c>Layer.Thickness</c> statically and
    /// nothing else.</para>
    ///
    /// <para>A constant, because the components' parameters are read before any kiosk exists.</para>
    /// </summary>
    public static class SoilLayering
    {
        /// <summary>Thickness of one soil sub-layer, in metres.</summary>
        public const double Thickness = 0.05;
    }
}
