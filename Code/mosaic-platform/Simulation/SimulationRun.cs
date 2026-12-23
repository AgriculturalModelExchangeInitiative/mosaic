using Mosaic.Kiosk;
using Mosaic.Orchestration;
using Mosaic.Project;

using System;
using System.Collections.Generic;
using System.Linq;

namespace Mosaic.Simulation
{
    /// <summary>
    /// The step: the declared step's calls, in its order.
    ///
    /// <para><b>It holds no model state.</b> A weather file — the weather component reads the step off it
    /// — and the run state the step loop owns, which lives on the blackboard behind the properties
    /// below. Everything else is a component, and what used to be a method call here is a step in the
    /// step.</para>
    ///
    /// <para><b>It names no pass and no step.</b> Both come from the declared step — the project's
    /// .model.xml, or its species' model — so a step that stops at phenology runs here and nothing complains.</para>
    /// </summary>
    public class SimulationRun
    {
        /// <summary>
        /// The weather file. Private: the sowing pass was the last outside caller and holds its own
        /// reference now.
        /// </summary>
        private Weather Weather_ { get; set; }


        /// <summary>
        /// The model: an ordered set of adapters over the blackboard, not an object with getters.
        /// Everything it produces travels through <see cref="_modelKiosk"/> and stays there.
        /// </summary>
        private Orchestrator _orchestrator;

        /// <summary>
        /// The model's blackboard. It started as the soil's and is no longer: the crop's factory
        /// targets it too, and the output extractor will read it rather than the legacy kiosk.
        /// </summary>
        private DictionaryKiosk _modelKiosk = new DictionaryKiosk();

        /// <summary>
        /// The blackboard, for whoever needs to freeze a step of it. Exposed rather than reached
        /// through the bridge because a snapshot must be taken from the source: going through the
        /// bridge would only capture the subset the legacy kiosk mirrors.
        /// </summary>
        public DictionaryKiosk ModelKiosk => _modelKiosk;

        /// <summary>The step's calls, in their order; null before the model is built.</summary>
        public IReadOnlyList<ComponentCall> Calls => _orchestrator?.Calls;

        /// <summary>The step just run, call by call: null for a call that ran, otherwise why it waited.</summary>
        public IReadOnlyList<string> CallsThisStep => _orchestrator?.ThisStep;

        /// <summary>The run this is a step of. Never null.</summary>
        public Run Run { get; private set; }

        // The step, the step count, the sowing date and the three unlimited-stress switches. Written by
        // the step loop, read by the orchestrator -- so they live on the BLACKBOARD and not in fields.
        // SimStartDate is the exception: nobody outside this class asks for it.

        public DateTime CurrentDate
        {
            get => _modelKiosk.TryGet<DateTime>(SimulationVariables.Time.CurrentDate, out var d)
                ? d : default;
            set
            {
                _modelKiosk.Set(SimulationVariables.Time.CurrentDate, value);
                _modelKiosk.Set(SimulationVariables.Time.CalendarDayOfYear, value.DayOfYear);
            }
        }

        public int GrowthDay
        {
            get => _modelKiosk.TryGet<int>(SimulationVariables.Time.GrowthDay, out var g) ? g : 0;
            set => _modelKiosk.Set(SimulationVariables.Time.GrowthDay, value);
        }

        public DateTime SowingDate
        {
            get => _modelKiosk.TryGet<DateTime>(SimulationVariables.Phenology.SowingDate, out var d)
                ? d : default;
            set => _modelKiosk.Set(SimulationVariables.Phenology.SowingDate, value);
        }

        public DateTime SimStartDate { get; set; }

        public bool IsUnlimitedWater
        {
            get => _modelKiosk.TryGet<bool>(SimulationVariables.Stress.IsUnlimitedWater, out var f) && f;
            set => _modelKiosk.Set(SimulationVariables.Stress.IsUnlimitedWater, value);
        }

        public bool IsUnlimitedNitrogen
        {
            get => _modelKiosk.TryGet<bool>(SimulationVariables.Stress.IsUnlimitedNitrogen, out var f) && f;
            set
            {
                _modelKiosk.Set(SimulationVariables.Stress.IsUnlimitedNitrogen, value);
                _modelKiosk.Set(SimulationVariables.Stress.NitrogenCompensation, value ? NitrogenCompensationLevel : 0.0);
            }
        }

        /// <summary>
        /// The share of the soil's nitrogen shortfall made up from outside the plant when nitrogen is unlimited: the
        /// treatment's envirotyping (NCompensationLevel, in %, here as a share). Published as
        /// <c>stress.nitrogen_compensation</c> while nitrogen is unlimited, 0 otherwise; set before the flag.
        /// </summary>
        public double NitrogenCompensationLevel { get; set; }

        /// <summary>
        /// A stress lifted or not, by the variable the model's <c>&lt;lifts&gt;</c> names: the switches the platform has always
        /// set by their own properties (nitrogen sets its compensation with it), any other on the board as it is.
        /// </summary>
        public void Lift(string key, bool lifted)
        {
            if (key == SimulationVariables.Stress.IsUnlimitedWater.Key) IsUnlimitedWater = lifted;
            else if (key == SimulationVariables.Stress.IsUnlimitedNitrogen.Key) IsUnlimitedNitrogen = lifted;
            else if (key == SimulationVariables.Stress.IsUnlimitedTemperature.Key) IsUnlimitedTemperature = lifted;
            else _modelKiosk.Set(key, lifted);
        }

        public bool IsUnlimitedTemperature
        {
            get => _modelKiosk.TryGet<bool>(SimulationVariables.Stress.IsUnlimitedTemperature, out var f) && f;
            set => _modelKiosk.Set(SimulationVariables.Stress.IsUnlimitedTemperature, value);
        }

        /// <summary>A crop is in the ground this step: the condition every component of the crop runs under.</summary>
        public bool CropIsSown
        {
            get => _modelKiosk.TryGet<bool>(SimulationVariables.Crop.IsSown, out var f) && f;
            set => _modelKiosk.Set(SimulationVariables.Crop.IsSown, value);
        }

        public bool RootsMayBeGrown
        {
            get => _modelKiosk.TryGet<bool>(SimulationVariables.Crop.RootGrowthEnabled, out var f) && f;
            set => _modelKiosk.Set(SimulationVariables.Crop.RootGrowthEnabled, value);
        }

        public SimulationRun(Run runOld)
        {
            Run = runOld;
            Weather_ = null;
        }

        /// <summary>A copy is a run put on another's state — see <see cref="ResyncFrom"/>.</summary>
        public SimulationRun(Run runOld, SimulationRun toCopy, bool copyAll)
        {
            Run = runOld;

            if (copyAll) Weather_ = toCopy.Weather_;

            // Everything else IS the resync: a copy is a run that has been put on another's state, and
            // a probe puts the same object back on it before every measurement. One path, so the two
            // cannot drift -- and they did: the reused copy skipped a step the constructor performed
            // and the envirotyping columns moved.
            if (toCopy._orchestrator != null) ResyncFrom(toCopy);
        }
        /// <summary>
        /// Init the universe for a new run.
        /// </summary>
        public void Init(ManagementItem management, Weather weather)
        {

            CreateComponents(weather);
            // the clock: the day before the first step, and the first step when the simulation starts before sowing
            var (dayBefore, firstDay) = SimulationClock.Start(management, Run.Calendar.FinalSowingDate);
            if (dayBefore is { } before) CurrentDate = before;
            if (firstDay is { } first) SimStartDate = first;

            // BEFORE InitialiseModel, and a real date rather than a default. The phenology adapter
            // reads this key inside its own Initialize -- which InitialiseModel runs -- and hands it
            // straight to the component as THE sowing date. Assigned after, the component registered
            // 0001-01-01 and every days-after-sowing column became the day number since year one.
            //
            // The rest must merely EXIST before the pipeline is built: an adapter reads them while
            // loading its parameters, and RootGrowthEnabled gates a whole phase of the first step.
            //
            // THE CROP CALENDAR'S DATE, not the day after the step before: the two are the same when the simulation
            // starts at sowing, and they are not when it starts earlier -- the phenology registered the first simulated
            // step as the sowing date.
            SowingDate = Run.SowingDate;

            // The step-zero values the simulation declares (SimulationContract): the step count, the stress switches,
            // the roots allowed -- TRUE, because UniverseKiosk.areRootsToBeGrown was declared `= true`; seeded false it
            // skipped the Roots phase on the first step, so the root never took its sowing-depth start and MRL opened
            // at zero instead of 0.0107 m -- and four carriers no producer publishes at its Init yet: the deep layer
            // temperature (0), the hourly canopy and soil profiles (null; nothing writes the soil one at all, and it
            // stays null, which is what the thermal time has always read).
            SimulationContract.PutStepZero(_modelKiosk);

            InitialiseModel();

            ResetGrowthDay();
        }

        /// <summary>
        /// Put this run back on another's state, WITHOUT rebuilding anything.
        ///
        /// <para><b>Initialize is NOT skipped, and skipping it was a real mistake.</b>
        /// <c>ComponentStateCopy.Of</c> ends with <c>return fallback</c>: anything it does not
        /// recognise as state, the TARGET keeps — which is written against a freshly initialised
        /// target. Reusing without re-initialising leaves the PREVIOUS probe's leftovers in exactly
        /// those fields, and it showed: the seven envirotyping columns went from 48 differing rows to
        /// 192, while every other column stayed put.</para>
        ///
        /// <para>The kiosk is cloned LAST and wholesale, so the source's values win over the initial
        /// ones Initialize just wrote.</para>
        /// </summary>
        /// <summary>Whether a component shares a list with the published envirotyping probes (G6b).</summary>
        internal bool SharesWithProbes => _orchestrator?.SharesWithProbes ?? false;

        /// <summary>A probe's copy, as the published copy of the universe made it: the states it did not copy are 0 (G6).</summary>
        internal void ForgetAsPublishedProbe() => _orchestrator.ForgetAsPublishedProbe();

        /// <summary>What a probe's step left in the lists the published code shared with it (G6b).</summary>
        internal void TakeFromProbe(SimulationRun probe) => _orchestrator.TakeFromProbe(probe._orchestrator);

        public void ResyncFrom(SimulationRun source)
        {
            // A FRESH blackboard first. On a new instance this is empty when Initialize runs, and
            // sixteen adapters READ the kiosk while initialising -- the soil temperatures take the
            // step's air temperatures off it, the water and nitrogen components take the profile. Reused
            // without this they read the PREVIOUS probe's board instead of the seeded profile, which is
            // why re-running Initialize alone did not put the envirotyping columns back.
            _modelKiosk = new DictionaryKiosk();

            CurrentDate = source.CurrentDate;
            GrowthDay = source.GrowthDay;
            SowingDate = source.SowingDate;
            SimStartDate = source.SimStartDate;
            NitrogenCompensationLevel = source.NitrogenCompensationLevel;
            IsUnlimitedWater = source.IsUnlimitedWater;
            IsUnlimitedNitrogen = source.IsUnlimitedNitrogen;
            IsUnlimitedTemperature = source.IsUnlimitedTemperature;
            RootsMayBeGrown = source.RootsMayBeGrown;

            // Timed part by part -- see ProbeCost. Building the orchestrator here rather than inside
            // InitialiseModel changes nothing: InitialiseModel starts with `_orchestrator ??=
            // BuildOrchestrator()`, and on a fresh copy the field is null, so this is the same call at
            // the same moment, merely timed apart from the seeding and initialising that follow it.
            var t = Mosaic.Runs.ProbeCost.Now;
            bool kept = _orchestrator != null;
            if (!kept) _orchestrator = BuildOrchestrator();
            Mosaic.Runs.ProbeCost.Add(Mosaic.Runs.ProbeCost.Part.Build, t);

            // A COPY KEPT FROM YESTERDAY IS NOT INITIALISED AGAIN: what an Init writes, the state its component's call takes
            // and the board, the next two lines overwrite whole; what they leave -- the strategies, code and parameters --
            // the Init does not change. In the adapters' time the Init was what put a reused copy right (see above): the
            // adapters kept state outside their call's objects. Judged at the bit on the envirotyping columns.
            t = Mosaic.Runs.ProbeCost.Now;
            if (!kept) InitialiseModel();
            Mosaic.Runs.ProbeCost.Add(Mosaic.Runs.ProbeCost.Part.Initialise, t);

            t = Mosaic.Runs.ProbeCost.Now;
            _orchestrator.TakeStateFrom(source._orchestrator);
            Mosaic.Runs.ProbeCost.Add(Mosaic.Runs.ProbeCost.Part.Transplant, t);

            t = Mosaic.Runs.ProbeCost.Now;
            _modelKiosk = source._modelKiosk.Clone();
            Mosaic.Runs.ProbeCost.Add(Mosaic.Runs.ProbeCost.Part.KioskClone, t);
        }

        /// <summary>Instantiates the step components and loads their parameters.</summary>
        private void CreateComponents(Weather weather)
        {
            // Handed in already read, not built here. The sowing pass needs the file BEFORE the run
            // can be initialised — it is what places the sowing window, and the window is what the
            // initialisation starts from. Building it here is what forced two Init calls.
            Weather_ = weather;

            // AFTER the weather file has been read, and that is not a tidy-up. An adapter's parameter
            // record is built here, once, and some of them ask the file what it contains --
            // IsWindAndVpDefined, in the energy balance. That answer comes from `format`, which
            // Weather.Init is what sets, so a record built one line earlier is told the file holds
            // nothing and substitutes values the file actually has.
            //
            // The thermal time was the expensive case: told DAILY on an hourly project it integrated
            // the temperature response once over the step's mean instead of twenty-four times over the
            // hours, about ten percent on the air thermal time every day from sowing. It no longer
            // captures the answer -- it reads Weather.IsHourlyDefined from the kiosk, so the plan
            // checks the ordering. The records that still capture are the reason this line stays here.
            _orchestrator = BuildOrchestrator();
        }

        /// <summary>Resets the step counter and all seasonal output accumulators.</summary>
        /// <summary>
        /// Back to step zero. What used to sit here — twenty lines zeroing Output.Accum* on the legacy
        /// kiosk — went with the accumulators themselves: the output totals are built with the
        /// orchestrator, once per SimulationRun, so a fresh universe already starts its sums at zero.
        /// </summary>
        private void ResetGrowthDay() => GrowthDay = 0;


        /// <summary>
        /// Element a step on this universe.
        /// </summary>
        public void RunStep()
        {
            // The flag applies to CANOPY temperature now, not air. Kept as an explicit false rather
            // than deleted: the weather file is the one object in the step that is not the blackboard,
            // and leaving its state unsaid is how it would drift.
            Weather_.isUnlimitedTemperature = false;

            // THE DAY, in the structure's own order -- one call, because there is nothing left to
            // interleave. It was four passes run one by one with a line of this method between two of
            // them; that line is gone: nothing read the day of year.
            long since = Mosaic.Runs.StepCost.Now;
            _orchestrator.Run(_modelKiosk);
            Mosaic.Runs.StepCost.Add("step (orchestrator)", since);

            WarnIfPastTheWeather();
        }

        /// <summary>
        /// The run went past the weather file: WARNMET on the summary page, a report of the run, not a part of
        /// the model. The thermal time once said it by a cumul plunged below zero.
        /// </summary>
        private void WarnIfPastTheWeather()
        {
            if (PastTheWeather && Warning.warningsCatched.ContainsKey("warning_meteo"))
                Warning.warningsCatched["warning_meteo"] = true;
        }

        /// <summary>The step just run had no weather: the clock's rule.</summary>
        private bool PastTheWeather => SimulationClock.PastTheWeather(_modelKiosk);

        // SeasonIsOver went to the clock (SimulationClock.IsOver): when the simulation is over is
        // the simulation's to say, not the step's.

        /// <summary>
        /// Rebuilds the soil from scratch. Called once the sowing date has been resolved, because the
        /// profile's initial water and nitrogen depend on it.
        /// </summary>
        /// <summary>
        /// Builds the whole model again, from the sowing date as it has finally been settled.
        ///
        /// <para><b>It was called <c>ReinitialiseSoil</c>, and it re-initialises EVERY adapter</b> —
        /// climate, soil and crop alike. The name dated from when only the soil had moved onto the
        /// blackboard, and it made a caller believe it was asking for far less than it gets.</para>
        /// </summary>
        public void ReinitialiseModel() => InitialiseModel();

        /// <summary>The crop's components alone, again: the first step of a crop whose sowing date was searched, without
        /// probes (<see cref="Orchestrator.InitializeCrop"/>). The soil keeps its steps, as the original model's did.</summary>
        public void ReinitialiseCrop() => _orchestrator.InitializeCrop(_modelKiosk);

        private RunConfiguration _link;

        /// <summary>The soil as the components read it — what the sowing search needs of it too.</summary>
        internal SoilProfileDescription SoilProfile => _link?.SoilProfile;

        /// <summary>
        /// The step: the .model.xml the project names, or the model of its species when it names none. Every
        /// run is a declared step.
        /// </summary>
        private DeclaredStep _declared;


        /// <summary>
        /// Assembles the step. One orchestrator holds every domain, so its diagnostics see across domain
        /// boundaries.
        ///
        /// <para>Called from <c>CreateComponents</c>, BEFORE the clock places the first step — the adapters'
        /// parameter records are built here and several read the sowing date, so moving this later
        /// silently changes them.</para>
        /// </summary>
        private Orchestrator BuildOrchestrator()
        {
            _link = new RunConfiguration(Run, Weather_);

            // the project says which model it runs: naming none, it runs nothing
            _declared = DeclaredStep.ForLoadedProject()
                        ?? throw new InvalidOperationException(DeclaredStep.NoModel);

            var built = _declared.Build(_link);
            DeclaredStep.Running = _declared;

            // Once per RUN, and the plan itself is the guard: OutputTree.Restart() nulls it when a run
            // starts, so the next Describe() happens then and not before.
            if (Mosaic.Outputs.OutputTree.Plan is null)
            {
                Console.WriteLine("[plan] " + built.Calls.Count + " calls, "
                    + built.Components.Count + " components");

                // The step itself: every call, what each reads and writes -- and what the
                // orchestrator can check before running a single step. ALWAYS written, beside the output
                // tree: the one artefact that says what the run actually did. To the console only on
                // request, because there it is pages of it.
                var plan = _declared.Describe() + built.Describe();

                Mosaic.Outputs.OutputTree.Plan = plan;

                if (System.Environment.GetEnvironmentVariable("MOSAIC_PLAN") == "1")
                    Console.WriteLine(plan);
            }

            return built;
        }

        /// <summary>
        /// Brings the model into existence: the orchestrator, the step's configuration, and
        /// <c>Initialize</c> on every adapter.
        ///
        /// <para>The order is forced: an adapter reads configuration inside its <c>Initialize</c> — the
        /// soil ones slice the horizons into layers there — so the step's seeds have to be on the board
        /// before any of them run.</para>
        /// </summary>
        private void InitialiseModel()
        {
            _orchestrator ??= BuildOrchestrator();

            // the species the crop calendar grows, which the outputs read off the step (SimulationContract); the soil
            // profile is no longer put here: the soil components read it from the project (run.SoilProfile)
            _modelKiosk.Set(SimulationVariables.Crop.Species, _link.Species);
            _declared.Seed(_modelKiosk, _link);

            _orchestrator.Initialize(_modelKiosk);
        }


    }
}


                          