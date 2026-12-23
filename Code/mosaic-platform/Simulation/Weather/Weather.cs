using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Mosaic.Project;

using WeatherFormat = Mosaic.Simulation.Reader.WeatherFormat;
using WeatherInput = Mosaic.Simulation.Reader.WeatherInput;
using WeatherFormatID = Mosaic.Simulation.Reader.WeatherFormatID;
using Cache = Mosaic.Simulation.Reader.Cache;
using System.IO;
using System.Globalization;

namespace Mosaic.Simulation
{
    /// <summary>
    /// The weather file. It used to derive from <c>RunConfiguration</c> and took a whole simulation to be
    /// built. Of that whole base it used exactly three values — a sowing window, a temperature cap and
    /// the resolved sowing date — and it now takes them as what they are: the site is already handed to
    /// the method that needs its window, the management is kept from <see cref="Init"/>, and the
    /// envirotyping definitions come in through the constructor. A file reader, and nothing more.
    ///
    /// <para><b>Its sowing date is read live from the crop calendar</b> (<see cref="SowingDateFrom"/>): settled once
    /// before the sowing date is searched and again when it is found, and the mean temperature before sowing follows
    /// it day after day.</para>
    /// </summary>
    public class Weather
    {
        #region Constants

        ///The number of first days needed by DeepLayer (for calculating the initial temperature).
       public const int NumberOfFirstDays = 10;

        public bool isUnlimitedTemperature;

        #endregion
        #region Fields

        private static readonly WeatherFormat NoWindVp;
        private static readonly WeatherFormat WindVp;
        private static readonly WeatherFormat NoWindVpDay;
        private static readonly WeatherFormat WindVpDay;
        private static readonly WeatherFormat WindVpHourly;
        private static readonly WeatherFormat TRSWindVpHourly;

        private Cache cache;
        private WeatherFormat format;

        /// <summary>The envirotyping definitions, for <see cref="MaxTempThreshold"/> alone.</summary>
        private readonly EnvirotypingItem envirotyping;

        /// <summary>Where the sowing date the run settled on is read: the crop calendar's.</summary>
        private Func<DateTime> finalSowingDate_;

        /// <summary>The cap applied to a day's maximum temperature; the whole day shifts down with it.</summary>
        private double MaxTempThreshold => envirotyping.MaxTempThreshold;

        /// <summary>The sowing date the run settled on, which is not the one the management was given.</summary>
        private DateTime FinalSowingDate => finalSowingDate_();

        /// <summary>The crop calendar hands the weather its sowing date, read again each time it is asked.</summary>
        public void SowingDateFrom(Func<DateTime> finalSowingDate) => finalSowingDate_ = finalSowingDate;

        #endregion

        #region Constructors

        static Weather()
        {
            NoWindVp = new WeatherFormat 
            { 
                WeatherFormatID.Year,
                WeatherFormatID.DayOfYear,
                WeatherFormatID.TempMin,
                WeatherFormatID.TempMax,
                WeatherFormatID.Rain,
                WeatherFormatID.Radiation
            };
            WindVp = new WeatherFormat
            {
                WeatherFormatID.Year,
                WeatherFormatID.DayOfYear,
                WeatherFormatID.TempMin,
                WeatherFormatID.TempMax,
                WeatherFormatID.Rain,
                WeatherFormatID.Radiation,
                WeatherFormatID.Wind,
                WeatherFormatID.VapourPresure
            };
            NoWindVpDay = new WeatherFormat
            {
                WeatherFormatID.Year,
                WeatherFormatID.DayOfYear,
                WeatherFormatID.TempMin,
                WeatherFormatID.TempMax,
                WeatherFormatID.Rain,
                WeatherFormatID.Radiation,
                WeatherFormatID.DayLength
            };
            WindVpDay = new WeatherFormat
            {
                WeatherFormatID.Year,
                WeatherFormatID.DayOfYear,
                WeatherFormatID.TempMin,
                WeatherFormatID.TempMax,
                WeatherFormatID.Rain,
                WeatherFormatID.Radiation,
                WeatherFormatID.Wind,
                WeatherFormatID.VapourPresure,
                WeatherFormatID.DayLength
            };
            WindVpHourly = new WeatherFormat
            {
                WeatherFormatID.Year,
                WeatherFormatID.DayOfYear,
                WeatherFormatID.TempH0,
                WeatherFormatID.TempH1,
                WeatherFormatID.TempH2,
                WeatherFormatID.TempH3,
                WeatherFormatID.TempH4,
                WeatherFormatID.TempH5,
                WeatherFormatID.TempH6,
                WeatherFormatID.TempH7,
                WeatherFormatID.TempH8,
                WeatherFormatID.TempH9,
                WeatherFormatID.TempH10,
                WeatherFormatID.TempH11,
                WeatherFormatID.TempH12,
                WeatherFormatID.TempH13,
                WeatherFormatID.TempH14,
                WeatherFormatID.TempH15,
                WeatherFormatID.TempH16,
                WeatherFormatID.TempH17,
                WeatherFormatID.TempH18,
                WeatherFormatID.TempH19,
                WeatherFormatID.TempH20,
                WeatherFormatID.TempH21,
                WeatherFormatID.TempH22,
                WeatherFormatID.TempH23,
                WeatherFormatID.Rain,
                WeatherFormatID.Radiation,
                WeatherFormatID.Wind,
                WeatherFormatID.VapourPresure
            };

            TRSWindVpHourly = new WeatherFormat
            {
                WeatherFormatID.YearHourly,
                WeatherFormatID.DayOfYearHourly,
                WeatherFormatID.TempHourly,
                WeatherFormatID.RainHourly,
                WeatherFormatID.RadiationHourly,
                WeatherFormatID.WindHourly,
                WeatherFormatID.VapourPressureHourly
            };
        }

        ///<summary>
        ///Create a new Weather. It must be linked to a Element.
        ///</summary>
        public Weather(EnvirotypingItem envirotyping)
        {
            this.envirotyping = envirotyping;
        }

        #endregion

// #region methods

        ///<summary>
        ///Read the weather file and compute weekTemp, threeDayRain and weekRain.
        ///</summary>
        public void Init(SiteItem site, ManagementItem management)
        {
            // until the crop calendar opens: the date the management was given
            finalSowingDate_ = () => management.SowingDate;
            isUnlimitedTemperature = false;

            var weatherFiles = site.WeatherFiles;

            if (site.Format == WeatherFileFormat.YearJdayMinMaxRainRad)
            {
                format=  NoWindVp;
            }
            else if (site.Format == WeatherFileFormat.YearJdayMinMaxRainRadDay)
            {
                format = NoWindVpDay;
            }
            else
            {
                if (site.Format == WeatherFileFormat.YearJdayMinMaxRainRadWindVp)
                {
                    format=  WindVp;
                }
                else if (site.Format == WeatherFileFormat.YearJdayMinMaxRainRadWindVpDay)
                {
                    format = WindVpDay;
                }
                else if(site.Format == WeatherFileFormat.YearJdayTempRainRadWindVpHourly)
                {
                    format = TRSWindVpHourly;
                }
                else
                {
                    format = WindVpHourly;
                }
            }

            var input = new WeatherInput{Files = new List<string>(), Format = format, MaxConsecutiveMissingValuesAllowed = 5};
            foreach (var file in weatherFiles) input.Files.Add(file.AbsoluteFile);

            // the cache lives as long as the process — MOSAIC's, across runs: a weather file corrected in between
            // must be read again, not simulated as it was
            var key = string.Join("|", input.Files) + "|" + site.Format;
            var stamp = string.Join("|", input.Files.Select(f => System.IO.File.Exists(f) ? System.IO.File.GetLastWriteTimeUtc(f).Ticks.ToString() : "absent"));
            lock (Stamps)
            {
                if (Stamps.TryGetValue(key, out var read) && read != stamp) Cache.Remove(site.GeoPosition, input);
                Stamps[key] = stamp;
            }

            cache = Cache.Get(site.GeoPosition, input);
            if (!cache.Start.HasValue) throw new InvalidOperationException("Weather has no starting date.");
            if (cache.Start.Value > management.SowingDate.AddDays(-(NumberOfFirstDays + 1)))
            {
                throw new InvalidOperationException("Sowing date - number of first days needed by DeepLayer "  + management.SowingDate.ToString("u").Split()[0] +" - (" + NumberOfFirstDays + ")"+ " is before the first daily weather data " + cache.Start.Value.ToString("u").Split()[0] + ".");
            }
            if (cache.Start.Value.AddDays(cache.Count) <= management.SowingDate)
            {
                throw new InvalidOperationException("Sowing date " + management.SowingDate.ToString("u").Split()[0] + " is after the last daily weather data " + cache.Start.Value.AddDays(cache.Count).ToString("u").Split()[0] + ".");
            }

            ///<Behnam>
            if (management.IsSowDateEstimate & site.SowingWindowType != 1 & site.SowingWindowType != 3 &
                site.MinSowingDate > site.MaxSowingDate)
            {
                throw new InvalidOperationException("Minimum sowing date " +
                    site.MinSowingDate.ToString("u").Split()[0] +
                    " is after maximum sowing date " + site.MaxSowingDate.ToString("u").Split()[0] + ".");
            }
            if (management.IsSowDateEstimate & site.SowingWindowType != 1 & site.SowingWindowType != 3 &
                site.MinSowingDate.AddDays(-management.SkipDays - NumberOfFirstDays - 1) < cache.Start.Value)
            {
                throw new InvalidOperationException("First date of simulation " +
                    site.MinSowingDate.AddDays(-management.SkipDays - NumberOfFirstDays - 1).ToString("u").Split()[0] +
                    " is before the first daily weather data " + cache.Start.Value.ToString("u").Split()[0] + ".");
            }
            if (management.IsSowDateEstimate & site.SowingWindowType != 1 & site.SowingWindowType != 3 &
                site.MaxSowingDate >= cache.Start.Value.AddDays(cache.Count))
            {
                throw new InvalidOperationException("Maximum sowing date " + site.MaxSowingDate.ToString("u").Split()[0] +
                    " is after the last daily weather data " +
                    cache.Start.Value.AddDays(cache.Count).ToString("u").Split()[0] + ".");
            }

            /**********************************************************************
           * ********************************************************************
           * *******************************************************************/
            //TR - if coupled with Min3p, it transfers the rain (in m/s) from weather file to min3p.bcvs
            /**********************************************************************
             * ********************************************************************
             * *******************************************************************/

        }

        ///</Behnam>

        ///<Behnam 92015.10.29)>
        ///<Comment>
        ///Whenever isUnlimitedTemperature is TRUE, temperature values are first 
        ///checked against the threshold value, updated if needed, and then returned.
        ///</Comment>
        ///</Behnam>

        /// <summary>The file's days, for what reads the climate rather than a day: the sowing window.</summary>
        internal Cache Days => cache;

        public bool IsWindAndVpDefined()
        {
            return format == WindVp;
        }

        public bool IsDLDefined()
        {
            return format == WindVpDay || format == NoWindVpDay;
        }

        public bool IsHourlyDefined()
        {
            return format == TRSWindVpHourly;
        }

        public List<double> CheckTemperatures(DateTime theDate)
        {
            double tmax = cache.TemperatureMax(theDate);
            double tmin = cache.TemperatureMin(theDate);
            double tmean = (tmin + tmax) / 2;
            double cut = tmax - MaxTempThreshold;
            if (cut > 0)
            {
                tmin = tmin - cut;
                tmax = tmax - cut;
                tmean = (tmin + tmax) / 2;
            }
            List<double> Temps = new List<double>();
            Temps.Add(tmin); Temps.Add(tmax); Temps.Add(tmean);
            return Temps;
        }

        public List<double> CheckTemperaturesHourly(DateTime theDate)
        {
            double tmax = cache.TemperatureHourly(theDate).Max();
            double tmin = cache.TemperatureHourly(theDate).Min();
            double tmean = (tmin + tmax) / 2;
            double cut = tmax - MaxTempThreshold;
            if (cut > 0)
            {
                tmin = tmin - cut;
                tmax = tmax - cut;
                tmean = (tmin + tmax) / 2;
            }
            List<double> Temps = new List<double>();
            Temps.Add(tmin); Temps.Add(tmax); Temps.Add(tmean);
            return Temps;
        }

        ///<summary>
        ///Acces to daily minTemp.
        ///</summary>
        ///<param name="theDate">The date to get infos.</param>
        ///<returns>minTemp</returns>
        public double MinTemp(DateTime theDate)
        {
            if (isUnlimitedTemperature)
            {
                if (!IsHourlyDefined()) return CheckTemperatures(theDate)[0];
                else return CheckTemperaturesHourly(theDate)[0];
            }
            else
            {
                if (!IsHourlyDefined()) return cache.TemperatureMin(theDate);
                else
                {
                    double t = cache.TemperatureHourly(theDate).Min();
                    if (t != -999 && t != 999) return t;
                    else return 999;
                }
            }
        }

        ///<summary>
        ///Acces to daily maxTemp.
        ///</summary>
        ///<param name="theDate">The date to get infos.</param>
        ///<returns>maxTemp</returns>
        public double MaxTemp(DateTime theDate)
        {
            if (isUnlimitedTemperature)
            {
                if (!IsHourlyDefined()) return CheckTemperatures(theDate)[1];
                else return CheckTemperaturesHourly(theDate)[1];
            }
            else
            {
                if (!IsHourlyDefined()) return cache.TemperatureMax(theDate);
                else
                { 
                    double t= cache.TemperatureHourly(theDate).Max();
                    if (t != -999 && t != 999) return t;
                    else return -999;
                }

            }
        }

        //TR - 04/24

        ///<summary>
        ///Acces to daily hourly temperatures. UnlimitedTemperature is not implemented for hourly temp yet
        ///</summary>
        ///<param name="theDate">The date to get infos.</param>
        ///<returns>hourlyTemp</returns>
        public double[] HourlyTemp(DateTime theDate)
        {
            if (!IsHourlyDefined()) return cache.HourlyTemperature(theDate);
            else return cache.TemperatureHourly(theDate);

        }

        ///<summary>
        ///Acces to daily hourly rain falls.
        ///</summary>
        ///<param name="theDate">The date to get infos.</param>
        ///<returns>hourlyTemp</returns>
        public double[] HourlyRain(DateTime theDate)
        {
            return cache.RainHourly(theDate);
        }

        ///<summary>
        ///Acces to daily hourly radiations.
        ///</summary>
        ///<param name="theDate">The date to get infos.</param>
        ///<returns>hourlyTemp</returns>
        public double[] HourlyRad(DateTime theDate)
        {
            return cache.RadiationHourly(theDate);
        }

        ///<summary>
        ///Acces to daily hourly PAR.
        ///</summary>
        ///<param name="theDate">The date to get infos.</param>
        ///<returns>hourlyTemp</returns>
        public double[] HourlyPAR(DateTime theDate)
        {
            double[] arr = new double[24];

            for(int ihour=0;ihour<24;ihour++) arr[ihour]= cache.RadiationHourly(theDate)[ihour]*0.48;

            return arr;
                
        }

        ///<summary>
        ///Acces to daily hourly wind speed.
        ///</summary>
        ///<param name="theDate">The date to get infos.</param>
        ///<returns>hourlyTemp</returns>
        public double[] HourlyWind(DateTime theDate)
        {
            return cache.WindHourly(theDate);

        }

        ///<summary>
        ///Acces to daily hourly vapor pressure.
        ///</summary>
        ///<param name="theDate">The date to get infos.</param>
        ///<returns>hourlyTemp</returns>
        public double[] HourlyVp(DateTime theDate)
        {
            return cache.VapourPresureHourly(theDate);

        }

        ///<summary>
        ///Acces to daily meanTemp.
        ///</summary>
        ///<param name="theDate">The date to get infos.</param>
        ///<returns>meanTemp</returns>
        public double MeanTemp(DateTime theDate)
        {
            if (isUnlimitedTemperature)
            {
                if (!IsHourlyDefined()) return CheckTemperatures(theDate)[2];
                else return CheckTemperaturesHourly(theDate)[2];
            }
            else
            {
                if (!IsHourlyDefined()) return cache.TemperatureMean(theDate);
                else return cache.TemperatureMeanHourly(theDate);
            }
        }

        ///<summary>
        ///Acces to average mean air temperature between two specified dates.
        public double MeanTemp(DateTime theDate1, DateTime theDate2)
        {
            int dayn = (int)(theDate2 - theDate1).TotalDays;
            return MeanTemp(theDate2.AddDays(1), dayn);
        }

        ///<summary>
        ///Acces to average mean air temperature between an specified date and a number of days before.
        public double MeanTemp(DateTime theDate, int dayn)
        {
            if (!IsHourlyDefined()) return cache.TemperatureMean(theDate.AddDays(1), dayn);
            else return cache.TemperatureMeanHourly(theDate.AddDays(1), dayn);

        }

        ///<summary>
        ///Get the mean temperature during NumberOfFirstDays before sowing
        ///</summary>
        ///<param name="theDate">The end date of the period.</param>
        ///<param name="nbDays">The number of days in the perdiod</param>
        ///<returns>The mean temperature for the period</returns>

        ///<Behnam (2015.10.28)>
        ///<Comment>SowingDate was replaced by FinalSowingDate</Comment>
        public double GetMeanTemperatureBeforeSowing()
        {
            if (isUnlimitedTemperature)
            {
                double tmean = 0;
                for (var i = 0; i <= NumberOfFirstDays - 1; ++i)
                {
                    if (!IsHourlyDefined()) tmean += CheckTemperatures(FinalSowingDate.AddDays(-i))[2];
                    else tmean += CheckTemperaturesHourly(FinalSowingDate.AddDays(-i))[2];
                }
                return tmean / NumberOfFirstDays;
            }
            else
            {
                if (!IsHourlyDefined()) return cache.TemperatureMean(FinalSowingDate, NumberOfFirstDays);
                else return cache.TemperatureMeanHourly(FinalSowingDate, NumberOfFirstDays);
            }
        }
        ///</Behnam>

        public double GetMeanTemperatureBeforeSowing(DateTime FinalSowingDate)
        {
            if (isUnlimitedTemperature)
            {
                double tmean = 0;
                for (var i = 0; i <= NumberOfFirstDays - 1; ++i)
                {
                    if (!IsHourlyDefined()) tmean += CheckTemperatures(FinalSowingDate.AddDays(-i))[2];
                    else tmean += CheckTemperaturesHourly(FinalSowingDate.AddDays(-i))[2];
                }
                return tmean / NumberOfFirstDays;
            }
            else
            {
                if (!IsHourlyDefined()) return cache.TemperatureMean(FinalSowingDate, NumberOfFirstDays);
                else return cache.TemperatureMeanHourly(FinalSowingDate, NumberOfFirstDays);
            }
        }

        ///<summary>
        ///Acces to daily rain.
        ///</summary>
        ///<param name="theDate">The date to get infos.</param>
        ///<returns>rain</returns>
        public double Rain(DateTime theDate)
        {
            if (!IsHourlyDefined()) return cache.Rain(theDate) * Run.MMwaterToGwater;
            else return cache.RainHourly(theDate).Sum() * Run.MMwaterToGwater;
        }

        /// <summary>
        /// <Modification: Behnam (2015.11.03)>
        public double CumRainMM(DateTime theDate, int nbdays, bool isBackWard)
        {
            double cumpcp = 0;
            if (isBackWard) cumpcp = cache.Rain(theDate, nbdays);
            else
            {
                for (var i = 0; i < nbdays; ++i)
                {
                    if (!IsHourlyDefined()) cumpcp += cache.Rain(theDate.AddDays(i));
                    else cumpcp += cache.RainHourly(theDate.AddDays(i)).Sum();
                }
            }
            return cumpcp;
        }
        ///</Behnam>

        ///<summary>
        ///Acces to daily rad.
        ///</summary>
        ///<param name="theDate">The date to get infos.</param>
        ///<returns>rad</returns>
        public double Rad(DateTime theDate)
        {
            if (!IsHourlyDefined()) return cache.Radiation(theDate);
            else return cache.RadiationHourly(theDate).Sum();

        }

        ///<summary>
        ///Acces to daily daylength.
        ///</summary>
        ///<param name="theDate">The date to get infos.</param>
        ///<returns>rad</returns>
        public double DL(DateTime theDate)
        {
            if (IsDLDefined()) return cache.DayLength(theDate)*0.01;
            else return -999;

        }

        public double PAR(DateTime theDate)
        {
            if (!IsHourlyDefined()) return cache.Radiation(theDate) * 0.48;
            else return cache.RadiationHourly(theDate).Sum() * 0.48;
        }

        ///<summary>
        ///Acces to daily wind.
        ///</summary>
        ///<param name="theDate">The date to get infos.</param>
        ///<returns>wind</returns>
        public double Wind(DateTime theDate)
        {
            if (!IsHourlyDefined()) return cache.Wind(theDate);
            else return cache.WindHourly(theDate).Sum() * (3600.0 / 1000.0);//m/s->km/h->km/d
        }

        ///<summary>
        ///Acces to daily vp.
        ///</summary>
        ///<param name="theDate">The date to get infos.</param>
        ///<returns>vp</returns>
        public double Vp(DateTime theDate)
        {
            if (!IsHourlyDefined()) return cache.VapourPresure(theDate);
            else return cache.VapourPresureHourly(theDate).Sum()/24.0;
        }

        ///<summary>
        ///Get the mean temperature for a given period.
        ///</summary>
        ///<param name="theDate">The end date of the period.</param>
        ///<param name="nbDays">The number of days in the perdiod</param>
        ///<returns>The mean temperature for the period</returns>

//#endregion

        public static void Clear()
        {
            Cache.Clear();
            lock (Stamps) Stamps.Clear();
        }

        /// <summary>The files of each weather read, and when each was last written as it was read.</summary>
        private static readonly Dictionary<string, string> Stamps = new();

    }
}
