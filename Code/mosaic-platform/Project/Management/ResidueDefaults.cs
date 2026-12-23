using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Mosaic.Project
{
    /// <summary>
    /// The values a residue brings with it — its dry matter, carbon, isohumic coefficient, mineralisation
    /// rate and C/N — and the residues of each kind of added organic matter.
    ///
    /// <para><b>Moved out of the former application's management form</b> (<c>updateResiduesDefaultValues</c> and
    /// <c>GetResiduesValues</c>), the figures unchanged, so that every screen fills a management the same
    /// way. The form wrote them into its text boxes and let the binding carry them to the item; here
    /// they go to the item.</para>
    /// </summary>
    public static class ResidueDefaults
    {
        /// <summary>A residue's values, in the units the management keeps them in.</summary>
        public sealed record Values(double DryMatter, double CarbonContent, double IsohumicCoefficient, double MineralisationRate, double CarbonToNitrogen);

        private static readonly Dictionary<Residues, Values> Table = new()
        {
            [Residues.Cereal_Straw] = new(8, 42, 0.15, 0.001, 90),
            [Residues.Sugarbeet] = new(4, 42, 0.15, 0.001, 22),
            [Residues.Grain_maize] = new(9, 43, 0.15, 0.001, 60),
            [Residues.Soybean] = new(5, 44, 0.15, 0.001, 75),
            [Residues.Proteaginous_pea] = new(4, 42, 0.15, 0.001, 28),
            [Residues.Rapeseed] = new(5, 44, 0.15, 0.001, 45),
            [Residues.Wheat__Rye] = new(2, 42, 0.1, 0.0025, 15),
            [Residues.Mustard] = new(3, 42, 0.1, 0.0025, 15),
            [Residues.Phacelia] = new(3, 42, 0.1, 0.0025, 20),
            [Residues.Radish__Oil_seed] = new(2, 42, 0.1, 0.0025, 16),
            [Residues.Ryegrass] = new(4, 40, 0.1, 0.0025, 25),
            [Residues.Bovine_manure] = new(11, 32, 0.45, 0.01, 20),
            [Residues.Ovine_manure] = new(11, 45, 0.45, 0.01, 20),
        };

        public static Values Of(Residues residue) => Table.TryGetValue(residue, out var values) ? values : null;

        /// <summary>Writes the residue's values into the management; false for a residue without any.</summary>
        public static bool Apply(ManagementItem management, Residues residue)
        {
            if (management == null || Of(residue) is not { } values) return false;
            management.AverageDMaom = values.DryMatter;
            management.CarbonContentAOM = values.CarbonContent;
            management.IsohumicCoeff = values.IsohumicCoefficient;
            management.MinC = values.MineralisationRate;
            management.CtoNaom = values.CarbonToNitrogen;
            return true;
        }

        /// <summary>The residues of a kind of added organic matter, as the enumeration's attributes sort them.</summary>
        public static List<Residues> Of(AOMName kind)
        {
            var attribute = kind switch
            {
                AOMName.Catch_Crops => typeof(Catch_Crops),
                AOMName.Manure => typeof(Manure),
                _ => typeof(Mature_Crops),
            };

            return Enum.GetValues<Residues>()
                .Where(r => typeof(Residues).GetField(r.ToString())?.GetCustomAttributes(attribute, false).Length > 0)
                .ToList();
        }
    }
}
