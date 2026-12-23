using System;
using Mosaic.Kiosk;
using Mosaic.Project;

namespace Mosaic.Simulation
{
    /// <summary>
    /// The crop calendar of the simulation: when the crop is sown — on the treatment's date, or searched day after day
    /// in the site's sowing window — and so which of its three moments the day is in: until sowing, while searching,
    /// from sowing.
    ///
    /// <para><b>It owns the sowing date and the window.</b> Everything that asks for them — the run
    /// (<see cref="Run.SowingDate"/>), the components (<c>run.Run.Calendar.FinalSowingDate</c>), the weather — reads this
    /// one. The management and the site keep only what was typed: the calendar used to write its results into them,
    /// items shared by every treatment that names them.</para>
    /// </summary>
    public sealed class CropCalendar
    {
        private readonly DateTime _lastSowingDate;
        private SowingDecision _decision;

        private CropCalendar(SowingWindow window, bool searching)
        {
            SowingDate = window.FirstDay;
            FinalSowingDate = window.FirstDay;
            _lastSowingDate = window.LastDay;
            WindowOpens = window.Opens;
            WindowCloses = window.Closes;
            Searching = searching;
            MustKeepLooking = window.MustKeepLooking;
        }

        /// <summary>
        /// The sowing date as settled so far: the treatment's when it is fixed; while it is searched, the first day of
        /// the search, then the day found. What the components are built from, and the weather's « before sowing ».
        /// </summary>
        public DateTime FinalSowingDate { get; private set; }

        /// <summary>The sowing window as placed from the climate (the site's own when the date is fixed).</summary>
        public DateTime WindowOpens { get; }
        public DateTime WindowCloses { get; }

        /// <summary>The day the crop is sown. While the date is searched, tomorrow — moved on every day.</summary>
        public DateTime SowingDate { get; private set; }

        /// <summary>The sowing date is being searched: the treatment estimates it, and the criteria have not been met.</summary>
        public bool Searching { get; private set; }

        /// <summary>At least one sowing criterion is not met yet.</summary>
        public bool MustKeepLooking { get; private set; }

        /// <summary>The crop is there: its date was fixed, or found.</summary>
        public bool CropIsSown => !Searching && !MustKeepLooking;

        /// <summary>
        /// The calendar of a treatment: the sowing window placed from the climate, and the first sowing date in it.
        ///
        /// <para><b>The weather reads its sowing date from it</b>, day after day: the mean temperature before sowing
        /// follows the date as the search settles it.</para>
        /// </summary>
        public static CropCalendar Open(Weather weather, SiteItem site, ManagementItem management)
        {
            bool searching = management.IsSowDateEstimate;
            var climate = new ClimateSowingWindow(weather, site, management);

            double skipDays = Math.Max(1, management.SkipDays);
            var window = SowingWindow.Resolve(
                climate, site,
                searching, site.SowingWindowType, management.SowingDate, skipDays);

            var calendar = new CropCalendar(window, searching);
            weather.SowingDateFrom(() => calendar.FinalSowingDate);
            return calendar;
        }

        /// <summary>
        /// Readies the search on the simulation's board. Built once the simulation exists, because the criteria are
        /// read off its board; the width of the window sets their relaxation.
        /// </summary>
        public void Watch(Weather weather, ManagementItem management, DictionaryKiosk kiosk, double[] fieldCapacity)
        {
            _decision = new SowingDecision(weather, management, kiosk, WindowOpens, _lastSowingDate, fieldCapacity)
            {
                MustKeepLooking = MustKeepLooking,
            };
        }

        /// <summary>The day just run, judged against the sowing criteria.</summary>
        public void Judge(DictionaryKiosk kiosk)
        {
            _decision.Evaluate(kiosk);
            MustKeepLooking = _decision.MustKeepLooking;
        }

        /// <summary>Still searching: the crop would be sown tomorrow.</summary>
        public void SowTomorrow(DateTime today) => SowingDate = today.AddDays(1);

        /// <summary>The criteria are met: the search ends, and the sowing date it found is the final one.</summary>
        public void Found()
        {
            Searching = false;
            FinalSowingDate = SowingDate;
        }
    }
}
