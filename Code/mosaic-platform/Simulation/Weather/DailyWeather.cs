using System;

namespace Mosaic.Simulation
{
    /// <summary>
    /// The day's weather, a step of the simulation (APSIM's Weather, PCSE's weather data provider, DSSAT's .WTH reader): the
    /// host reads the site's file; this works out what the file does not state and puts the day on the board. Not a
    /// component of the model: it reads a file (weather.components.xml). The rain of the days to come or just past, which
    /// the management's rules look at, they read in the file themselves (Management/FileRain).
    ///
    /// <para><b>Vapour pressure</b>: the file's when it states it (an hourly file: each hour's as the file states it, the
    /// day's their mean, as published); otherwise estimated, Murray's saturation vapour
    /// pressure at a dew point <see cref="dewPointDepression"/> below the minimum temperature (0 as published; FAO 56,
    /// annex 6, suggests 2 to 3 °C at arid sites), in hectopascals, zero when the minimum is missing. <b>Wind</b>: the
    /// file's, in m/day; <see cref="defaultWind"/> (240 km/day, as published) when the file states none. Each estimate
    /// is said (weather.is_vapour_pressure_estimated, weather.is_wind_estimated): the gap filling is the host's, as in
    /// APSIM, DSSAT and PCSE (review of the five teams, 17 Dec. 2026). A stated wind is floored at
    /// <see cref="minimumWind"/> (100 km/day), as published. <b>Hourly profiles</b>: the file's, wind in km/h and rain in g/m²; otherwise none:
    /// the hourly air temperature, radiation, vapour pressure and wind empty (the meteorology's "not given",
    /// Meteorology), no PAR nor rain (0).</para>
    ///
    /// <para><b>CO2</b>: the project's, with its yearly trend from mid-year of the base year when it applies.</para>
    ///
    /// <para>Before the first day, what the file says is not read: zero, and no day length.</para>
    /// </summary>
    public class DailyWeather
    {
        private const double FileSaysAbsent = 999;
        private const double NotMeasured = -999;

        /// <summary>The site's weather file, as the run read it.</summary>
        public Weather file { get; set; }
        public double millimetresToGrams { get; set; }
        public double carbonDioxide { get; set; }
        public bool carbonDioxideTrends { get; set; }
        public int trendBaseYear { get; set; }
        public double trendSlope { get; set; }
        /// <summary>The wind of a file that states none (km/day).</summary>
        public double defaultWind { get; set; } = 240;
        /// <summary>The least wind of a file that states one (km/day), as published.</summary>
        public double minimumWind { get; set; } = 100;
        /// <summary>How far below the minimum temperature the dew point is, for a file without vapour pressure (°C).</summary>
        public double dewPointDepression { get; set; }

        public void Init(DailyWeatherState w)
        {
            w.isHourlyDefined = file.IsHourlyDefined();
            w.isWindAndVapourPressureDefined = file.IsWindAndVpDefined();
            w.meanTemperatureBeforeSowing = file.GetMeanTemperatureBeforeSowing();
            w.dayLength = NotMeasured;
            Publish(w);
        }

        public void Estimate(DailyWeatherState w)
        {
            var date = w.date;
            w.minTemperature = file.MinTemp(date);
            w.maxTemperature = file.MaxTemp(date);
            w.meanTemperature = file.MeanTemp(date);
            w.radiation = file.Rad(date);
            w.par = file.PAR(date);
            w.rain = file.Rain(date);
            w.dayLength = file.DL(date);
            w.meanTemperatureBeforeSowing = file.GetMeanTemperatureBeforeSowing();

            bool stated = w.isWindAndVapourPressureDefined || w.isHourlyDefined;
            double dewPoint = w.minTemperature - dewPointDepression;
            w.vapourPressure = stated ? file.Vp(date)
                : w.minTemperature == FileSaysAbsent ? 0
                // Murray gives kilopascals; the slot carries hectopascals
                : 0.6108 * Math.Exp(17.27 * dewPoint / (dewPoint + 237.3)) * 10;
            w.isVapourPressureEstimated = !stated;
            w.wind = stated ? Math.Max(file.Wind(date), minimumWind) * 1000 : defaultWind * 1000;
            w.isWindEstimated = !stated;

            if (w.isHourlyDefined)
            {
                w.hourlyPar = file.HourlyPAR(date);
                w.hourlyRadiation = file.HourlyRad(date);
                w.hourlyAirTemperature = file.HourlyTemp(date);
                w.hourlyVapourPressure = file.HourlyVp(date);
                var wind = file.HourlyWind(date);
                var rain = file.HourlyRain(date);
                w.hourlyWind = new double[24];
                w.hourlyRain = new double[24];
                for (int hour = 0; hour < 24; hour++)
                {
                    w.hourlyWind[hour] = wind[hour] * 3600 / 1000;   // m/s -> km/h
                    w.hourlyRain[hour] = rain[hour] * millimetresToGrams;
                }
            }
            else
            {
                // a daily file states no hour: the meteorology (Meteorology) reads an empty list as "not given"
                // and makes the day's hours itself, as the published did on null
                w.hourlyVapourPressure = new double[0];
                w.hourlyRadiation = new double[0];
                w.hourlyAirTemperature = new double[0];
                w.hourlyWind = new double[0];
                w.hourlyPar = new double[24];
                w.hourlyRain = new double[24];
            }
            Publish(w);
        }

        private void Publish(DailyWeatherState w)
        {
            // past the end of its file the weather cache gives an empty day: minimum 999, maximum -999
            w.isDefined = !(w.minTemperature == FileSaysAbsent && w.maxTemperature == NotMeasured);
            w.dailyCarbonDioxide = carbonDioxide * (carbonDioxideTrends
                ? 1 + (w.date - new DateTime(trendBaseYear, 6, 30)).TotalDays * trendSlope / 100 / 365.25
                : 1);
        }
    }

    /// <summary>
    /// The day's weather: what the file says, and what had to be worked out because it does not.
    /// </summary>
    public class DailyWeatherState
    {
        private DateTime _date;
        private double _minTemperature;
        private double _maxTemperature;
        private double _meanTemperature;
        private double _radiation;
        private double _par;
        private double _rain;
        private double _dayLength;
        private double _meanTemperatureBeforeSowing;
        private double _vapourPressure;
        private double _wind;
        private bool _isHourlyDefined;
        private bool _isWindAndVapourPressureDefined;
        private double[] _hourlyVapourPressure = new double[24];
        private double[] _hourlyPar = new double[24];
        private double[] _hourlyRadiation = new double[24];
        private double[] _hourlyWind = new double[24];
        private double[] _hourlyRain = new double[24];
        private double[] _hourlyAirTemperature = new double[24];
        private double _dailyCarbonDioxide;

        /// <summary>
        /// Constructor of the DailyWeatherState.
        /// </summary>
        public DailyWeatherState() { }

        public DailyWeatherState(DailyWeatherState toCopy, bool copyAll) // copy constructor
        {
            if (copyAll)
            {
                date = toCopy.date;
                minTemperature = toCopy.minTemperature;
                maxTemperature = toCopy.maxTemperature;
                meanTemperature = toCopy.meanTemperature;
                radiation = toCopy.radiation;
                par = toCopy.par;
                rain = toCopy.rain;
                dayLength = toCopy.dayLength;
                meanTemperatureBeforeSowing = toCopy.meanTemperatureBeforeSowing;
                vapourPressure = toCopy.vapourPressure;
                wind = toCopy.wind;
                isHourlyDefined = toCopy.isHourlyDefined;
                isWindAndVapourPressureDefined = toCopy.isWindAndVapourPressureDefined;
                isVapourPressureEstimated = toCopy.isVapourPressureEstimated;
                isWindEstimated = toCopy.isWindEstimated;
                hourlyVapourPressure = toCopy.hourlyVapourPressure == null ? null : (double[])toCopy.hourlyVapourPressure.Clone();
                hourlyPar = toCopy.hourlyPar == null ? null : (double[])toCopy.hourlyPar.Clone();
                hourlyRadiation = toCopy.hourlyRadiation == null ? null : (double[])toCopy.hourlyRadiation.Clone();
                hourlyWind = toCopy.hourlyWind == null ? null : (double[])toCopy.hourlyWind.Clone();
                hourlyRain = toCopy.hourlyRain == null ? null : (double[])toCopy.hourlyRain.Clone();
                hourlyAirTemperature = toCopy.hourlyAirTemperature == null ? null : (double[])toCopy.hourlyAirTemperature.Clone();
                dailyCarbonDioxide = toCopy.dailyCarbonDioxide;
            isDefined = toCopy.isDefined;
            }
        }

        /// <summary>The day's vapour pressure is not the file's: estimated from the minimum temperature.</summary>
        public bool isVapourPressureEstimated { get; set; }

        /// <summary>The day's wind is not the file's: the default wind.</summary>
        public bool isWindEstimated { get; set; }

        /// <summary>The date simulated.</summary>
        public DateTime date
        {
            get { return this._date; }
            set { this._date = value; }
        }

        /// <summary>Minimum air temperature.</summary>
        public double minTemperature
        {
            get { return this._minTemperature; }
            set { this._minTemperature = value; }
        }

        /// <summary>Maximum air temperature.</summary>
        public double maxTemperature
        {
            get { return this._maxTemperature; }
            set { this._maxTemperature = value; }
        }

        /// <summary>Mean air temperature.</summary>
        public double meanTemperature
        {
            get { return this._meanTemperature; }
            set { this._meanTemperature = value; }
        }

        /// <summary>Solar radiation.</summary>
        public double radiation
        {
            get { return this._radiation; }
            set { this._radiation = value; }
        }

        /// <summary>Photosynthetically active radiation.</summary>
        public double par
        {
            get { return this._par; }
            set { this._par = value; }
        }

        /// <summary>Rain (g/m²).</summary>
        public double rain
        {
            get { return this._rain; }
            set { this._rain = value; }
        }


        /// <summary>Day length the file states, -999 when none.</summary>
        public double dayLength
        {
            get { return this._dayLength; }
            set { this._dayLength = value; }
        }

        /// <summary>Mean air temperature over the days before sowing.</summary>
        public double meanTemperatureBeforeSowing
        {
            get { return this._meanTemperatureBeforeSowing; }
            set { this._meanTemperatureBeforeSowing = value; }
        }

        /// <summary>Vapour pressure (hPa).</summary>
        public double vapourPressure
        {
            get { return this._vapourPressure; }
            set { this._vapourPressure = value; }
        }

        /// <summary>Wind (m/day).</summary>
        public double wind
        {
            get { return this._wind; }
            set { this._wind = value; }
        }

        /// <summary>The file states hourly records.</summary>
        public bool isHourlyDefined
        {
            get { return this._isHourlyDefined; }
            set { this._isHourlyDefined = value; }
        }

        /// <summary>The file is the daily format with wind and vapour pressure.</summary>
        public bool isWindAndVapourPressureDefined
        {
            get { return this._isWindAndVapourPressureDefined; }
            set { this._isWindAndVapourPressureDefined = value; }
        }

        /// <summary>Vapour pressure by hour.</summary>
        public double[] hourlyVapourPressure
        {
            get { return this._hourlyVapourPressure; }
            set { this._hourlyVapourPressure = value; }
        }

        /// <summary>PAR by hour.</summary>
        public double[] hourlyPar
        {
            get { return this._hourlyPar; }
            set { this._hourlyPar = value; }
        }

        /// <summary>Radiation by hour.</summary>
        public double[] hourlyRadiation
        {
            get { return this._hourlyRadiation; }
            set { this._hourlyRadiation = value; }
        }

        /// <summary>Wind by hour (km/h).</summary>
        public double[] hourlyWind
        {
            get { return this._hourlyWind; }
            set { this._hourlyWind = value; }
        }

        /// <summary>Rain by hour (g/m²).</summary>
        public double[] hourlyRain
        {
            get { return this._hourlyRain; }
            set { this._hourlyRain = value; }
        }

        /// <summary>Air temperature by hour: none when the file is not hourly.</summary>
        public double[] hourlyAirTemperature
        {
            get { return this._hourlyAirTemperature; }
            set { this._hourlyAirTemperature = value; }
        }

        /// <summary>Atmospheric CO2 today (ppm).</summary>
        public double dailyCarbonDioxide
        {
            get { return this._dailyCarbonDioxide; }
            set { this._dailyCarbonDioxide = value; }
        }

        /// <summary>The day has its weather: false past the end of the file.</summary>
        public bool isDefined { get; set; } = true;
    }
}
