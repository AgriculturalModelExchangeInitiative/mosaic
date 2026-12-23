using System;
using Mosaic.Project;

namespace Mosaic.Simulation
{
    /// <summary>
    /// WHERE the sowing window is. <see cref="SowingDecision"/> then decides where inside it to sow.
    ///
    /// <para><b>The other half of the sowing pass, and the half that runs first.</b> Four methods of
    /// placing a window — a fixed one, the JRC winter and spring rules, and the original model's own, based
    /// on the nominal date — each of which asks the weather file for an earliest and a latest date.
    /// Only the choice between them was ever configuration; the windows themselves are computed from
    /// the climate.</para>
    ///
    /// <para><b>It writes nothing.</b> It used to write the final window and sowing date back into the site and
    /// the management, the items the user edits — a result of the run living in the run's data, shared by every
    /// treatment naming them. The window is returned; the crop calendar keeps it
    /// (<see cref="CropCalendar"/>).</para>
    ///
    /// <para><b>The no-search branch</b> takes the site's nominal window as the final one, as it always did. It is
    /// also the ONLY branch the reference project takes — see the note on <see cref="SowingDecision"/>: the four
    /// window rules above are untested here.</para>
    /// </summary>
    public readonly struct SowingWindow
    {
        /// <summary>Earliest day the window allows, already backed off by the skipped days.</summary>
        public DateTime FirstDay { get; }

        /// <summary>
        /// Latest day the window allows; the search ends when the run passes it.
        ///
        /// <para><b>Left at <c>default</c> when no search is on</b>, which is what the run's
        /// <c>MaxSowDate</c> held in that case. It is read only by <see cref="SowingDecision"/>, which
        /// runs only while searching — so the value is unreachable rather than wrong, and it is kept
        /// unreachable rather than quietly given a plausible one.</para>
        /// </summary>
        public DateTime LastDay { get; }

        /// <summary>
        /// Whether a search is on at all. False when the sowing date was given rather than sought —
        /// the seed of <see cref="SowingDecision.MustKeepLooking"/>.
        /// </summary>
        public bool MustKeepLooking { get; }

        /// <summary>The window's first and last day as placed, before the skipped days: the final window.</summary>
        public DateTime Opens { get; }
        public DateTime Closes { get; }

        private SowingWindow(DateTime firstDay, DateTime lastDay, bool mustKeepLooking, DateTime opens, DateTime closes)
        {
            FirstDay = firstDay;
            LastDay = lastDay;
            MustKeepLooking = mustKeepLooking;
            Opens = opens;
            Closes = closes;
        }

        /// <summary>Places the window.</summary>
        /// <param name="nominalSowingDate">The date the management asked for; only its YEAR is used
        /// when a window is searched for, as the year to place the window in.</param>
        public static SowingWindow Resolve(
            ClimateSowingWindow weather, SiteItem site,
            bool isSowDateEstimate, int sowingWindowType,
            DateTime nominalSowingDate, double skipDays)
        {
            if (!isSowDateEstimate)
                return new SowingWindow(nominalSowingDate, default, false, site.MinSowingDate, site.MaxSowingDate);

            var year1 = nominalSowingDate.Year;
            DateTime opens = default, closes = default;

            switch (sowingWindowType)
            {
                case 0: // Fixed sowing window
                    opens = weather.ESD_Fixed(year1, site);
                    closes = weather.LSD_Fixed(year1, site);
                    break;
                case 1: // JRC winter sowing window
                    opens = weather.ESD_Winter(year1);
                    closes = weather.LSD_Winter(year1);
                    break;
                case 2: // JRC spring sowing window
                    opens = weather.ESD_Spring(year1, site);
                    closes = weather.LSD_Spring(year1, site);
                    break;
                case 3: // the original model method (based on nominal sowing date)
                    opens = weather.ESD_Nominal(year1, site);
                    closes = weather.LSD_Nominal(year1, site);
                    break;
            }

            // The search starts BEFORE the window opens, by the days the management asks to skip.
            var firstDay = opens.AddDays(-skipDays);
            return new SowingWindow(firstDay, closes, true, opens, closes);
        }
    }
}
