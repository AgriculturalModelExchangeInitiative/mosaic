namespace Mosaic.Kiosk
{
    /// <summary>
    /// The variables the platform's own code names on the kiosk: what the simulation puts there itself (its clock, its crop
    /// calendar, its stage calendar, the envirotyping probes), each with its unit and description; and, as names only, what
    /// it reads of a component, which says itself what it writes (<see cref="KioskDefinitions"/>).
    /// </summary>
    public static class SimulationVariables
    {
        public static class Time
        {
            public static readonly VariableInfo CurrentDate = new("time.current_date", "Date being simulated");
            public static readonly VariableInfo GrowthDay = new("time.growth_day", "Days since sowing (0 before sowing)", "d");
            public static readonly VariableInfo CalendarDayOfYear = new("time.calendar_day_of_year", "Day of the year of the date simulated, known from the start of the step", "d");
        }

        public static class Weather
        {
            public static readonly VariableInfo MinAirTemperature = new("weather.min_air_temperature", "");
            public static readonly VariableInfo MaxAirTemperature = new("weather.max_air_temperature", "");
            public static readonly VariableInfo IsHourlyDefined = new("weather.is_hourly_defined", "");
        }

        public static class Soil
        {
            public static readonly VariableInfo LayerCount = new("soil.layer_count", "");
            public static readonly VariableInfo MaxAvailableWater = new("soil.max_available_water", "");
            public static readonly VariableInfo AvailableWater = new("soil.available_water", "");
            public static readonly VariableInfo ExcessWater = new("soil.excess_water", "");
        }

        public static class Crop
        {
            public static readonly VariableInfo Species = new("crop.species", "The species running: its name in the registry of the species");
            public static readonly VariableInfo RootGrowthEnabled = new("crop.root_growth_enabled", "The run allows roots to extend at all");
            public static readonly VariableInfo IsSown = new("crop.is_sown", "A crop is in the ground: false before the sowing date, true from sowing and on each step of the search for the sowing date, whose crop is thrown away at its end");
            public static readonly VariableInfo IsThrownAway = new("crop.is_thrown_away", "The step's crop is thrown away at its end: a step of the search for the sowing date");
        }

        public static class Stages
        {
            public static readonly VariableInfo Calendar = new("stages.calendar", "The simulation's stage calendar, by its name in registry/calendars.txt");
            public static readonly VariableInfo Dates = new("stages.dates", "The date each stage of the simulation's calendar was reached, by the stage's name; a stage not reached is not in it");
        }

        public static class Phenology
        {
            public static readonly VariableInfo MaturityReached = new("phenology.maturity_reached", "");
            public static readonly VariableInfo SowingDate = new("phenology.sowing_date", "The sowing date actually resolved for this run");
        }

        public static class Stress
        {
            public static readonly VariableInfo IsUnlimitedTemperature = new("stress.is_unlimited_temperature", "Temperature stress disabled flag");
            public static readonly VariableInfo IsUnlimitedWater = new("stress.is_unlimited_water", "Water stress disabled flag");
            public static readonly VariableInfo IsUnlimitedNitrogen = new("stress.is_unlimited_nitrogen", "Nitrogen stress disabled flag");
            public static readonly VariableInfo NitrogenCompensation = new("stress.nitrogen_compensation", "Share of the soil's nitrogen shortfall made up from outside the plant: the treatment's compensation level under unlimited nitrogen, 0 otherwise");
        }
    }
}
