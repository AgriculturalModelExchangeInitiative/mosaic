using System;
using System.Collections.Generic;
using System.Linq;
using Mosaic.Project;

using Cache = Mosaic.Simulation.Reader.Cache;

namespace Mosaic.Simulation
{
    /// <summary>
    /// The sowing windows placed from the climate of the site's file — the JRC winter and spring rules, the original model's
    /// own around the nominal date, and the fixed one — each giving an earliest and a latest date for a year. Moved out of
    /// the weather file on 16 Dec. 2026, unchanged: a sowing rule reads the climate, it is not the weather.
    /// </summary>
    public sealed class ClimateSowingWindow
    {
        private readonly Weather _weather;

        private int lsd_W;
        private int esd_W;
        private int lsd_S;
        private int esd_S;
        private int lsd_Sir;
        private int esd_Sir;

        /// <summary>
        /// The sowing window of the site's method, estimated from the climate of the file, which
        /// <see cref="SowingWindow"/> asks. Nothing is written into the site, which every treatment naming it shares.
        /// </summary>
        public ClimateSowingWindow(Weather weather, SiteItem site, ManagementItem management)
        {
            _weather = weather;
            var cache = weather.Days;
            if (site.SowingWindowType == 1) // JRC winter sowing window
            {
                EstimateSowingWindow_JRC_Winter(cache, site);
            }
            if (site.SowingWindowType == 2) // JRC spring sowing window
            {
                EstimateSowingWindow_JRC_Spring(cache, site);

            }
            if (site.SowingWindowType == 3) // the original model method (based on nominal sowing date)
            {
                EstimateSowingWindow_Nominal(cache, site, management);
            }
        }

        public DateTime LSD_Fixed(int year, SiteItem site)
        {
            var yy = site.MaxSowingDate.Year - site.MinSowingDate.Year;
            DateTime datex = new DateTime(year + yy, site.MaxSowingDate.Month, site.MaxSowingDate.Day);
            return datex;
        }

        public DateTime ESD_Fixed(int year, SiteItem site)
        {
            DateTime datex = new DateTime(year, site.MinSowingDate.Month, site.MinSowingDate.Day);
            return datex;
        }

        private void EstimateSowingWindow_Nominal(Cache cache, SiteItem site, ManagementItem management)
        {
            DateTime date1;
            DateTime date2;
            DateTime datex;
            int daynx;
            int ndays;
            double tav10d;
            double pcp3d;
            int HalfSowWindow = (int)(site.InitSowWindow / 2);
            List<int> esd = new List<int>();
            List<int> lsd = new List<int>();

            var TempThr = site.TempThr;
            var TempSum = site.TempSum;
            var PcpSum = site.PcpSum;
            var CheckDaysPcp = site.CheckDaysPcp;
            var CheckDaysTemp = site.CheckDaysTemp;

            var year1 = cache.Start.Value.Year;
            var year2 = cache.End.Value.Year;
            var yy = management.SowingDate.AddDays(HalfSowWindow).Year - management.SowingDate.AddDays(-HalfSowWindow).Year;

            date1 = new DateTime(year1, management.SowingDate.Month, management.SowingDate.Day);
            esd_Sir = date1.DayOfYear;
            lsd_Sir = date1.DayOfYear;
            esd.Add(esd_Sir);
            lsd.Add(lsd_Sir);

            for (var year = year1; year <= year2; ++year)
            {
                date1 = new DateTime(year, management.SowingDate.Month, management.SowingDate.Day);
                date2 = date1.AddDays(HalfSowWindow);
                ndays = (int)(date2 - date1).TotalDays;

                if (date2 <= cache.End.Value && date1 >= cache.Start.Value)
                {
                    for (var dayn = 1; dayn <= ndays; ++dayn)
                    {
                        datex = date1.AddDays(dayn - 1);
                        daynx = datex.DayOfYear;
                        if(!_weather.IsHourlyDefined()) tav10d = cache.TemperatureMean(datex.AddDays(-1), CheckDaysTemp);
                        else tav10d = cache.TemperatureMeanHourly(datex.AddDays(-1), CheckDaysTemp);

                        if (tav10d >= TempThr)
                        {
                            if (!_weather.IsHourlyDefined()) pcp3d = cache.Rain(datex.AddDays(-1), CheckDaysPcp);
                            else pcp3d = cache.RainHourly(datex.AddDays(-1), CheckDaysPcp).Sum();

                            if (pcp3d >= PcpSum)
                            {
                                var xx = datex.Year - year;
                                lsd.Add(xx * 365 + daynx);
                                break;
                            }
                        }
                    }
                }

                date2 = new DateTime(year, management.SowingDate.Month, management.SowingDate.Day);
                date1 = date2.AddDays(-HalfSowWindow);
                if (date1 < cache.Start.Value)
                {
                    date1 = cache.Start.Value;
                }
                ndays = (int)(date2 - date1).TotalDays;

                if (date2 <= cache.End.Value)
                {
                    for (var dayn = 1; dayn <= ndays; ++dayn)
                    {
                        datex = date2.AddDays(-dayn + 1);
                        daynx = datex.DayOfYear;
                        if(!_weather.IsHourlyDefined()) tav10d = cache.TemperatureMean(datex.AddDays(-1), CheckDaysTemp);
                        else tav10d = cache.TemperatureMeanHourly(datex.AddDays(-1), CheckDaysTemp);

                        if (tav10d >= TempThr)
                        {
                            
                            if (!_weather.IsHourlyDefined()) pcp3d = cache.Rain(datex.AddDays(-1), CheckDaysPcp);
                            else pcp3d = cache.RainHourly(datex.AddDays(-1), CheckDaysPcp).Sum();

                            if (pcp3d >= PcpSum)
                            {
                                var xx = datex.Year - year;
                                esd.Add(xx * 365 + daynx);
                                break;
                            }
                        }
                    }
                }
            }
            esd_Sir = (int)Percentile(esd, 0.25);
            lsd_Sir = (int)Percentile(lsd, 0.75);
        }

        public DateTime LSD_Nominal(int year, SiteItem site)
        {
            var xx = 0;
            if (lsd_Sir - esd_Sir < site.MinSowWinLength) xx = (int)(site.MinSowWinLength - lsd_Sir + esd_Sir + 0.5) / 2;
            DateTime date1 = new DateTime(year, 1, 1).AddDays(lsd_Sir - 1 + xx);
            return date1;
        }

        public DateTime ESD_Nominal(int year, SiteItem site)
        {
            var xx = 0;
            if (lsd_Sir - esd_Sir < site.MinSowWinLength) xx = (int)(site.MinSowWinLength - lsd_Sir + esd_Sir + 0.5) / 2;
            DateTime date1 = new DateTime(year, 1, 1).AddDays(esd_Sir - 1 - xx);
            return date1;
        }

        private void EstimateSowingWindow_JRC_Spring(Cache cache, SiteItem site)
        {
            DateTime date1;
            DateTime date2;
            DateTime datex;
            int daynx;
            int ndays;
            double tav10d;
            double pcp3d;
            esd_S = 366;
            lsd_S = 0;
            List<int> esd = new List<int>();
            List<int> lsd = new List<int>();

            var year1 = cache.Start.Value.Year;
            var year2 = cache.End.Value.Year;
            var yy = site.MaxSowingDate.Year - site.MinSowingDate.Year;

            var TempThr = site.TempThr;
            var TempSum = site.TempSum;
            var PcpSum = site.PcpSum;
            var CheckDaysPcp = site.CheckDaysPcp;
            var CheckDaysTemp = site.CheckDaysTemp;

            for (var year = year1; year <= year2; ++year)
            {
                date1 = new DateTime(year, site.MinSowingDate.Month, site.MinSowingDate.Day);
                date2 = new DateTime(year + yy, site.MaxSowingDate.Month, site.MaxSowingDate.Day);
                ndays = (int)(date2 - date1).TotalDays;

                if (date2 <= cache.End && date1 >= cache.Start.Value.AddDays(-CheckDaysTemp))
                {
                    for (var dayn = 1; dayn <= ndays; ++dayn)
                    {
                        datex = date1.AddDays(dayn - 1);
                        daynx = datex.DayOfYear;
                        if (!_weather.IsHourlyDefined()) tav10d = cache.TemperatureMean(datex.AddDays(-1), CheckDaysTemp);
                        else tav10d = cache.TemperatureMeanHourly(datex.AddDays(-1), CheckDaysTemp);

                        if (tav10d >= TempThr)
                        {
                            if(!_weather.IsHourlyDefined()) pcp3d = cache.Rain(datex.AddDays(-1), CheckDaysPcp);
                            else pcp3d = cache.RainHourly(datex.AddDays(-1), CheckDaysPcp).Sum();

                            if (pcp3d >= PcpSum)
                            {
                                var xx = datex.Year - year;
                                esd.Add(xx * 365 + daynx);
                                lsd.Add(xx * 365 + daynx);
                                break;
                            }
                        }
                    }
                }
            }

            if (esd.Count == 0)
            {
                date1 = new DateTime(year1, site.MinSowingDate.Month, site.MinSowingDate.Day);
                date2 = new DateTime(year1 + yy, site.MaxSowingDate.Month, site.MaxSowingDate.Day);
                esd_S = (int)(date1.DayOfYear + date2.DayOfYear - 0.5) / 2;
            }
            else esd_S = (int)Percentile(esd, 0.25);

            if (lsd.Count == 0)
            {
                date1 = new DateTime(year1, site.MinSowingDate.Month, site.MinSowingDate.Day);
                date2 = new DateTime(year1 + yy, site.MaxSowingDate.Month, site.MaxSowingDate.Day);
                lsd_S = (int)(date1.DayOfYear + date2.DayOfYear + 0.5) / 2;
            }
            else lsd_S = (int)Percentile(lsd, 0.75);
        }

        public DateTime LSD_Spring(int year, SiteItem site)
        {
            var xx = 0;
            if (lsd_S - esd_S < site.MinSowWinLength) xx = (int)(site.MinSowWinLength - lsd_S + esd_S + 0.5) / 2;
            var yy = site.MaxSowingDate.Year - site.MinSowingDate.Year;
            DateTime date1 = new DateTime(year, 1, 1).AddDays(lsd_S - 1 + xx);
            DateTime datex = new DateTime(year + yy, site.MaxSowingDate.Month, site.MaxSowingDate.Day);
            return (date1 < datex) ? date1 : datex;
        }

        public DateTime ESD_Spring(int year, SiteItem site)
        {
            var xx = 0;
            if (lsd_S - esd_S < site.MinSowWinLength) xx = (int)(site.MinSowWinLength - lsd_S + esd_S + 0.5) / 2;
            DateTime date1 = new DateTime(year, 1, 1).AddDays(esd_S - 1 - xx);
            DateTime datex = new DateTime(year, site.MinSowingDate.Month, site.MinSowingDate.Day);
            return (date1 > datex) ? date1 : datex;
        }

        private void EstimateSowingWindow_JRC_Winter(Cache cache, SiteItem site)
        {
            DateTime date1;
            DateTime date2;
            DateTime datex;
            int dayn1;
            int dayn2;
            int daynx;
            int ndays;
            double tempsum;
            esd_W = 366;
            lsd_W = 0;

            var MinLength = site.MinSowWinLength;
            var TempThr = site.TempThr;
            var TempSum = site.TempSum;
            var PcpSum = site.PcpSum;
            var CheckDaysPcp = site.CheckDaysPcp;
            var CheckDaysTemp = site.CheckDaysTemp;

            var year1 = cache.Start.Value.Year;
            var year2 = cache.End.Value.Year;

            for (var year = year1; year <= year2; ++year)
            {
                date1 = new DateTime(year, 12, 30);
                date2 = new DateTime(year, 09, 01);
                dayn1 = date1.DayOfYear;
                dayn2 = date2.DayOfYear;
                ndays = dayn1 - dayn2 + 1;

                if (date1 <= cache.End && date2 >= cache.Start)
                {
                    tempsum = 0;

                    for (var dayn = 1; dayn <= ndays; ++dayn)
                    {
                        datex = date1.AddDays(-dayn+1);
                        daynx = datex.DayOfYear;

                        tempsum += Math.Max(0, cache.TemperatureMean(datex) - TempThr);

                        if (tempsum >= TempSum || dayn == ndays)
                        {
                            if (datex.DayOfYear > lsd_W) lsd_W = datex.DayOfYear;
                            break;
                        }
                    }
                }
            }
            esd_W = lsd_W - MinLength;
        }

        public DateTime LSD_Winter(int year)
        {
            return new DateTime(year, 1, 1).AddDays(lsd_W - 1);
        }

        public DateTime ESD_Winter(int year)
        {
            return new DateTime(year, 1, 1).AddDays(esd_W - 1);
        }

        private static double Percentile(List<int> sequence, double percentile)
        {
            sequence.Sort();
            int N = sequence.Count;
            double n = (N - 1) * percentile + 1;
            // Another method: double n = (N + 1) * excelPercentile;
            if (n == 1d) return sequence[0];
            else if (n == N) return sequence[N - 1];
            else
            {
                int k = (int)n;
                double d = n - k;
                return sequence[k - 1] + d * (sequence[k] - sequence[k - 1]);
            }
        }
    }
}
