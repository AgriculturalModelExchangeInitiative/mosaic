using Mosaic.Kiosk;
using System;
using System.Collections.Generic;
using System.Linq;
using Mosaic.Outputs;
using Mosaic.Project;
using Mosaic.Runs;
using System.Diagnostics;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Formatters.Binary;

namespace Mosaic.Simulation
{
    ///<summary>
    ///The run class contains the definition of a single run simulation.
    ///</summary>
    [Serializable]
    public class Run
    {

        #region Constants

        public static readonly double MMwaterToGwater = 1000.0;
        public static readonly double GwaterToMMwater = 0.001;
        public static readonly double CMToM = 0.01;
        public static readonly double gm2dToWm2 = 0.6783/24;

        /// <summary>
        /// The sowing date, as the crop calendar holds it: the treatment's, or — while it is searched — tomorrow.
        /// Read by the configuration the components are built from (<c>run.Run.SowingDate</c>).
        /// </summary>
        public DateTime SowingDate => _calendar?.SowingDate ?? default;

        /// <summary>The crop calendar of the last simulation: its final sowing date and window. Null before one opens.</summary>
        public CropCalendar Calendar => _calendar;

        /// <summary>When the crop is sown, and which moment the step is in. One per run, opened when the run starts.</summary>
        [NonSerialized]
        private CropCalendar _calendar;

        #endregion

        #region Fields

        ///<summary>
        ///Dictionary (paramKey, paramValue). All parameters are record here 
        ///</summary>
        private Dictionary<string, double> parameters;

        ///<summary>
        ///The genotypeDef value used for this run.
        ///</summary>
        private CropParameterItem varietyDef;

        ///<summary>
        ///The soilDef value used for this run.
        ///</summary>
        private SoilItem soilDef;

        ///<summary>
        ///The siteDef value used for this run.
        ///</summary>
        private SiteItem siteDef;

        ///<summary>
        ///The managementDef used for this run.
        ///</summary>
        private ManagementItem managementDef;

        ///<summary>
        ///The parameter set used for this run.
        ///</summary>
        private CropParameterItem parametersDef;

        ///<summary>
        ///The run options set used for this run.
        ///</summary>

        ///<summary>
        ///The envirotyping set used for this run.
        ///</summary>
        private EnvirotypingItem envirotypingDef;

        ///<summary>
        ///The run set used for this run.
        ///</summary>
        private RunItem runDef;

        ///<summary>
        ///The current SimulationRun of the simulation. This SimulationRun is saved every step.
        ///</summary>
        private SimulationRun simulation;

        ///<summary>
        ///The collection of copy of kiosk made every step.
        ///</summary>

        /// <summary>
        /// One frozen blackboard per simulated step.
        ///
        /// <para><b>Null unless asked for.</b> Freezing every step costs about a quarter of the run —
        /// 87s against 107s on the reference project. Null rather than empty on purpose: a consumer
        /// that forgets to ask fails at once instead of reporting a season with no steps in it.</para>
        /// </summary>
        private RawData<Mosaic.Kiosk.DictionaryKiosk> savedSnapshots;

        /// <summary>
        /// Freeze the blackboard every step, so the outputs can be built from it afterwards. Read once,
        /// when the run starts.
        ///
        /// <para>Defaults to whatever the kiosk extractor needs — it is the only thing that reads the
        /// snapshots, so letting it answer for itself is what keeps the cost off every other run. Set
        /// it explicitly before starting to override.</para>
        /// </summary>
        public bool KeepDailySnapshots { get; set; }

        /// <summary>
        /// Whether this run will freeze its blackboard. Asked when the run starts rather than when it
        /// is constructed: the output version is not chosen until the output format has been read, and
        /// by then the run instance already exists.
        /// </summary>
        private bool WantsDailySnapshots =>
            KeepDailySnapshots || OutputTree.Enabled;

        #endregion



        #region Parameters

        ///<summary>
        ///Get the parameters Dictionary for this run
        ///</summary>
        public Dictionary<string, double> Parameters => parameters;

        ///<summary>
        ///Get the genotypeDef definition for this run.
        ///</summary>
        public CropParameterItem VarietyDef => varietyDef;

        ///<summary>
        ///Get the soilDef definition for this run.
        ///</summary>
        public SoilItem SoilDef => soilDef;

        ///<summary>
        ///Get the siteDef defintion for this run.
        ///</summary>
        public SiteItem SiteDef => siteDef;

        ///<summary>
        ///Get the managementDef defintion for this run.
        ///</summary>
        public ManagementItem ManagementDef => managementDef;

        ///<summary>
        ///Get the parameter definition for this run.
        ///</summary>
        public CropParameterItem ParameterDef => parametersDef;

        ///<summary>
        ///The conditions of this run: the stresses lifted over the season.
        ///</summary>
        public EnvirotypingItem EnvirotypingDef => envirotypingDef;

        private IReadOnlyDictionary<string, object> options = new Dictionary<string, object>();

        /// <summary>The value of each option of the model in this run (<see cref="Mosaic.Orchestration.DeclaredStep.Configure"/>).</summary>
        public IReadOnlyDictionary<string, object> Options => options;

        ///<summary>
        ///Get the run defintion for this run.
        ///</summary>
        public RunItem RunDef => runDef;

        #endregion

        public RawData<Mosaic.Kiosk.DictionaryKiosk> SavedSnapshots => savedSnapshots;

        ///<summary>
        ///Freeze the step. Counting it is the clock's (<see cref="SimulationCourse.EndStep"/>). It used to clone a whole <c>UniverseKiosk</c> beside the
        ///snapshot, for a <c>SavedKiosks</c> list whose last reader has gone.
        ///</summary>
        private void SaveKiosk()
        {
            // the same step, frozen off the blackboard. A snapshot rather than a clone: the adapters
            // republish their arrays in place, so anything less would leave every step of the season
            // pointing at the last step's numbers.
            //
            // The bridge is re-read first: it seeds the blackboard at the top of the step, so without
            // this the snapshot would carry the previous step's figure for everything the legacy still owns.
            long since = StepCost.Now;
            if (savedSnapshots != null)
            {
                savedSnapshots.Add(simulation.ModelKiosk.Snapshot());
            }
            StepCost.Add("kiosk copy (Snapshot)", since);

            // a project that declares its step gets the outputs of its components, one row a step
            since = StepCost.Now;
            Mosaic.Orchestration.DeclaredStep.Record(simulation.ModelKiosk);
            StepCost.Add("output-modules.csv row", since);

            // which components ran this step, and why the others waited
            Mosaic.Orchestration.StepTrace.Record(simulation.Calls, simulation.CallsThisStep, simulation.ModelKiosk);
        }

        /// <summary>
        /// The blackboard as it stood on a given step. Indexed by whole days since the first snapshot,
        /// and verified against the date the snapshot itself carries — so it no longer depends on
        /// <see cref="savedKiosks"/> being filled together, and returns null rather than a wrong step if
        /// the one-a-step assumption ever breaks.
        /// </summary>
        public Mosaic.Kiosk.DictionaryKiosk GetSnapshot(DateTime theDate)
        {
            if (savedSnapshots == null || savedSnapshots.Count == 0) return null;

            var first = DateOf(savedSnapshots[0]);
            if (first == null) return null;

            var index = (int)(theDate.Date - first.Value.Date).TotalDays;
            if (index < 0 || index >= savedSnapshots.Count) return null;

            // Trust, but check: the index assumes one blackboard a step. If that ever stops being true
            // the answer would be silently the wrong step, so confirm the step we landed on is the one
            // asked for before returning it.
            var candidate = savedSnapshots[index];
            return DateOf(candidate)?.Date == theDate.Date ? candidate : null;
        }

        private static DateTime? DateOf(Mosaic.Kiosk.DictionaryKiosk snapshot) =>
            snapshot != null
            && snapshot.TryGet<DateTime>(SimulationVariables.Time.CurrentDate, out var date)
                ? date
                : null;

        /// <summary>
        /// The season. Resolves the sowing window, builds the simulation on it, then loops a step at a
        /// time until the crop is done — re-sowing for as long as the criteria say to keep looking.
        /// </summary>
        public void Start(
            CropParameterItem variety,
            SoilItem soil,
            SiteItem site,
            ManagementItem management,
            CropParameterItem Inparameters,
            RunItem run, EnvirotypingItem env)
        {
            // the components' tables stay open while the steps run, and are closed however the run ends
            Mosaic.Orchestration.DeclaredStep.NewRun();
            Mosaic.Orchestration.StepTrace.NewRun();
            Mosaic.Outputs.ResolvedRun.Begin();
            try { RunSteps(variety, soil, site, management, Inparameters, run, env); }
            finally
            {
                Mosaic.Orchestration.DeclaredStep.EndRun();
                Mosaic.Orchestration.StepTrace.EndRun();
            }
        }

        private void RunSteps(
            CropParameterItem variety,
            SoilItem soil,
            SiteItem site,
            ManagementItem management,
            CropParameterItem Inparameters,
            RunItem run, EnvirotypingItem env)
        {

            // Initialisation
            createParameters(variety, Inparameters);
            this.varietyDef = variety;
            this.soilDef = soil;
            this.siteDef = site;
            this.managementDef = management;
            this.parametersDef = Inparameters;
            this.runDef = run;
            this.envirotypingDef = env;
            // the options of the model: its .model.xml's, else the defaults its packages declare
            this.options = Mosaic.Orchestration.DeclaredStep.ForLoadedProject()?.Configure() ?? new Dictionary<string, object>();

            if (siteDef.AverageAnnualTemperature == 0 && siteDef.AmplitudeTemperature == 0 &&
                Warning.warningsCatched.ContainsKey("warning_climate")) Warning.warningsCatched["warning_climate"] = true;

            if (variety == null || management == null || Inparameters == null || site == null
                || soil == null || env == null)
                throw new InvalidOperationException("Some input are null.");

            savedSnapshots = WantsDailySnapshots
                ? new RawData<Mosaic.Kiosk.DictionaryKiosk>(400)
                : null;

            // THE WEATHER FILE COMES FIRST, and on its own. It is not part of the run: the sowing
            // window is placed from the climate, and the run is initialised FROM that window. Building
            // the file inside SimulationRun.Init is what used to force two Init calls -- one to get a
            // file, then a real one -- with the second having to avoid undoing the first.
            var weather = new Weather(envirotypingDef);
            weather.Init(site, management);

            // THE SIMULATION: the crop calendar placed from the climate first -- it writes the final window and sowing
            // date back into the site and the management, which is what the model is initialised from.
            _calendar = CropCalendar.Open(weather, site, management);
            var probes = new EnvirotypingProbes(this, envirotypingDef);

            // Once, on a virgin blackboard, from the settled sowing date.
            simulation = new SimulationRun(this);
            simulation.Init(management, weather);
            // the components built: what the run was given, on disk before its first step — a run that fails leaves it
            Mosaic.Outputs.ResolvedRun.WriteBeforeSteps(this);

            // what watches the crop's steps: the balances the model has checked, always; the probes, when the treatment asks for them
            var observers = Mosaic.Orchestration.DeclaredStep.ForLoadedProject().Balances
                .Select(b => (ICropStepObserver)new Mosaic.Checks.MassBalance(b, management.Name)).ToList();
            if (probes.Enabled) observers.Add(probes);
            // the stage calendar the simulation chose, its species' when it chose none
            var stages = Mosaic.Orchestration.StageCalendar.Open(management.Species);
            stages.PutStepZero(simulation.ModelKiosk);
            var course = new SimulationCourse(
                simulation, _calendar, management, envirotypingDef, observers,
                reinitialiseAtSowing: probes.Enabled, SaveKiosk, stages);

            // step zero, frozen and counted like any other
            course.EndStep();

            // The search, if any, watches the simulation's own board: built AFTER the window, whose width sets the
            // relaxation of its criteria.
            _calendar.Watch(weather, management, simulation.ModelKiosk, simulation.SoilProfile.LayerFieldCapacityWater);

            course.RunToTheEnd();

            // the end said: in the journal when it is not the treatment's rule -- the weather ran out, or the guard
            Ending = course.Ending;
            if (Ending.IsWarning) Console.WriteLine($"{management.Name}: {Ending.Message}");
        }

        /// <summary>How the last simulation ended, and the last step it ran; null before one has run.</summary>
        public Ending Ending { get; private set; }

        ///<summary>
        ///Initialisation of the parameters Dictionary
        ///</summary>
        private void createParameters(CropParameterItem variety, CropParameterItem parameter)
        {
            parameters = new Dictionary<string, double>();
            parameters = variety.ParamValue.Union(parameter.ParamValue).ToDictionary(k => k.Key, v => v.Value);
        }

        // Functions to be used for relaxation of sowing date criteria

    }
}

