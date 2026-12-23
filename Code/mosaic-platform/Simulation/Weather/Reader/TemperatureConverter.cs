using System;
using System.Linq;

namespace Mosaic.Simulation.Reader
{
    /// <summary>
    /// The hourly air temperature from the day's minimum and maximum, and back.
    ///
    /// <para>Campbell (1985)'s curve, as Stöckle's ClimGen (2002) uses it: a weight Γ(t) = 0.44 − 0.46 sin(ωt + 0.9)
    /// + 0.11 sin(2ωt + 0.9), ω = 2π/24, between the maximum (1) and the minimum (0) — the day before's maximum until the
    /// morning's minimum, the day's from there to the afternoon, then down to the next day's minimum. t is the end of
    /// the hour.</para>
    /// </summary>
    internal static class TemperatureConverter
    {
        private const int MorningMinimum = 5, AfternoonMaximum = 14;

        /// <summary>The 24 temperatures of the day (°C), one an hour.</summary>
        public static double[] Hourly(double minimum, double maximum, double previousMaximum, double nextMinimum)
        {
            var hourly = new double[24];
            for (int hour = 0; hour < 24; hour++)
            {
                double t = hour + 1;
                double weight = 0.44 - 0.46 * Math.Sin(Math.PI * t / 12 + 0.9) + 0.11 * Math.Sin(2 * Math.PI * t / 12 + 0.9);
                double high = hour < MorningMinimum ? previousMaximum : maximum;
                double low = hour < AfternoonMaximum ? minimum : nextMinimum;
                hourly[hour] = high * weight + low * (1 - weight);
            }
            return hourly;
        }

        /// <summary>The day's minimum; 999 without hourly temperatures.</summary>
        public static double HourlyToMin(double[] hourly) => hourly == null ? 999 : hourly.Aggregate(Math.Min);

        public static double HourlyToMax(double[] hourly) => hourly.Aggregate(Math.Max);
    }
}
