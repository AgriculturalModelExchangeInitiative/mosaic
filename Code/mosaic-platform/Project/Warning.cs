using System.Collections.Generic;


namespace Mosaic.Project
{
    public class Warning
    {
        public string name;
        public string description;
        public string code;
        public static List<Warning> listWarning = new List<Warning>();
        public static Dictionary<string,bool> warningsCatched = new Dictionary<string,bool>();

        public Warning()
        {

        }

        public Warning(string name, string description, string code)
        {
            this.name = name;
            this.description = description;
            this.code = code;
            listWarning.Add(this);
            warningsCatched.Add(name, false);
        }

        public static void fillWarnings()
        {
            listWarning.Clear(); warningsCatched.Clear();
            new Warning("warning_meteo", "The simulation goes beyond the meteorologic data", "WARNMET");
            new Warning("warning_cut_grain", "A convergence problem occured at least 1 time, cut on C/N supply was not/fully applied", "WARNGRAIN"); 
            new Warning("warning_climate", "Annual mean temperature and amplitude temeprature of the site have not been filled, " +
                "the model calculated thos values using the temperature from the meteo cache", "WARNCLIMATE"); 
        }

    }
}
