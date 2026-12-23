using System;

namespace Mosaic.Simulation
{
    /// <summary>
    /// The rain the site's file holds over a few days from a date, forward (the forecast a postponed dose waits on) or
    /// backward (the rain the irrigation at sowing checks): read in the file, not on the board — a rule of the management
    /// looks ahead, which no day's weather can. No day to sum: 0; a window the file does not cover: NaN, as published.
    /// </summary>
    internal static class FileRain
    {
        public static double Over(Weather file, DateTime date, int days, bool backward)
        {
            if (days <= 0) return 0;
            try { return file.CumRainMM(date, days, backward); }
            catch (Exception) { return double.NaN; }
        }
    }
}
