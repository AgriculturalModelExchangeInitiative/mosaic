using System;
using System.Collections.Generic;
using System.Linq;
using Mosaic.Orchestration;
using Mosaic.Project;
using Mosaic.Kiosk;

namespace Mosaic.Simulation
{
    /// <summary>
    /// The simulation, run: the clock moves the step on, the crop calendar says which moment the step is in, and the
    /// declared step (<see cref="SimulationRun.RunStep"/>) runs it. What it puts on the board is
    /// <see cref="SimulationContract"/>'s list, and nothing else.
    ///
    /// <para><b>The three moments of a step.</b> Until sowing, there is no crop: the weather, the soil and the
    /// management run, every component of the crop waits (<c>crop.is_sown</c> false), the step count stays at 0. While the
    /// sowing date is searched, still no crop, every stress on and the roots held, and the crop calendar judges the step.
    /// From sowing, the crop's components run under the treatment's conditions — and what observes the crop's steps (the
    /// envirotyping probes, when the treatment asks for them) is called just before each and just after
    /// (<see cref="ICropStepObserver"/>). One way of running a step of the crop, with or without them.</para>
    ///
    /// <para><b>The loop <c>Run</c> held, moved</b>: the crop no longer lives before its sowing, except on the step just
    /// before it when the simulation starts before sowing, as the original model's kept crop did. A simulation that starts at
    /// sowing is unchanged, at the bit. The other known gaps are kept and said where they are.</para>
    /// </summary>
    public sealed class SimulationCourse
    {
        private readonly SimulationRun _step;
        private readonly CropCalendar _calendar;
        private readonly ManagementItem _management;
        // the treatment's stress conditions, read once when the simulation starts -- as the loop always did
        // the switches of the model's stresses (<lifts>), and those the treatment lifts over the whole season
        private readonly IReadOnlyList<string> _switches;
        private readonly HashSet<string> _liftedAllSeason;
        private readonly IReadOnlyList<ICropStepObserver> _observers;
        private readonly bool _reinitialiseAtSowing;
        private readonly Action _freezeStep;
        private readonly StageCalendar _stages;

        // Set while the sowing date is searched, acted on the first step of the crop (see CropStep).
        private bool _modelNeedsRebuilding;

        /// <param name="observers">What watches each step of the crop: the envirotyping probes, when the treatment
        /// asks for them; none otherwise.</param>
        /// <param name="reinitialiseAtSowing">Whether the first step of a crop whose sowing date was searched
        /// re-initialises the model: a known gap, see <see cref="CropStep"/>.</param>
        /// <param name="freezeStep">The step kept for the outputs: frozen off the board and recorded.</param>
        public SimulationCourse(
            SimulationRun step, CropCalendar calendar, ManagementItem management, EnvirotypingItem envirotyping,
            IReadOnlyList<ICropStepObserver> observers, bool reinitialiseAtSowing, Action freezeStep, StageCalendar stages)
        {
            _stages = stages;
            _step = step;
            _calendar = calendar;
            _management = management;
            var lifts = Mosaic.Orchestration.DeclaredStep.ForLoadedProject()?.Lifts ?? Array.Empty<Mosaic.Orchestration.StressLift>();
            var unknown = envirotyping.Lifted().Where(s => lifts.All(l => l.Stress != s)).ToList();
            if (unknown.Count > 0)
                throw new InvalidOperationException(
                    $"The envirotyping “{envirotyping.Name}” lifts {string.Join(", ", unknown.Select(s => $"“{s}”"))} over the whole season, "
                    + $"which the model does not lift: it lifts {(lifts.Count == 0 ? "no stress" : string.Join(", ", lifts.Select(l => l.Stress)))} (<lifts> of its .model.xml).");
            _switches = lifts.Select(l => l.Key).Distinct().ToList();
            _liftedAllSeason = lifts.Where(l => envirotyping.Lifted().Contains(l.Stress)).Select(l => l.Key).ToHashSet();
            _step.NitrogenCompensationLevel = envirotyping.NCompensationLevel / 100;
            _observers = observers;
            _reinitialiseAtSowing = reinitialiseAtSowing;
            _freezeStep = freezeStep;
        }

        /// <summary>
        /// The end of a step: frozen for the outputs, then counted — unless the sowing date is still searched, which
        /// holds the count.
        /// </summary>
        public void EndStep() => EndStep(!_calendar.Searching);

        private void EndStep(bool counted)
        {
            // the stages the step reached, before the step is kept: the outputs read them off it, the management tomorrow
            _stages?.EndStep(_step.ModelKiosk);
            _freezeStep();
            if (counted) _step.GrowthDay += 1;
        }

        /// <summary>How the simulation ended: null until <see cref="RunToTheEnd"/> returns.</summary>
        public Ending Ending { get; private set; }

        /// <summary>Day after day, until the clock says the simulation is over, and why.</summary>
        public void RunToTheEnd()
        {
            EndReason why;
            while ((why = SimulationClock.Why(_step.ModelKiosk, _management)) == EndReason.None)
            {
                if (_step.CurrentDate < _calendar.SowingDate) UntilSowing();
                else FromSowing();
            }
            // each step ends by moving the date on: the last step run is the one before
            Ending = new Ending(why, _step.CurrentDate.AddDays(-1));
        }

        /// <summary>
        /// A step before the sowing date — and, when the simulation starts at sowing, the sowing step itself: the run
        /// opens on the step before, and the first step moves it on.
        /// </summary>
        private void UntilSowing()
        {
            // the first step only: from the step before onto the first step
            if (_management.StartBefSow ? _step.CurrentDate < _step.SimStartDate : true)
                _step.CurrentDate = _step.CurrentDate.AddDays(1);

            _step.SowingDate = _management.StartBefSow ? _step.CurrentDate.AddDays(1) : _step.CurrentDate;
            _step.GrowthDay = 0;

            // a crop only from its sowing date: the sowing step itself when the simulation starts at sowing. When the
            // date is searched, that first step is the first of the search, not a sowing: no crop yet (the original model ran a
            // crop that step and threw it away, Run.cs:537-563 and 802-816; kept, it started 13-17 °Cd ahead)
            // When the simulation starts before sowing, the original model re-creates its crop every day before sowing and
            // keeps the last one, which ran the day before sowing (Run.cs:537-563): the crop lives that step too
            _step.CropIsSown = !_calendar.Searching && (_step.CurrentDate >= _calendar.SowingDate
                || (_management.StartBefSow && _step.CurrentDate == _calendar.SowingDate.AddDays(-1)));
            // KNOWN GAP: a re-sow does NOT reset the thermal time. The legacy call that was meant to was inert -- it
            // reset a component that never ran -- so this is not a regression, but it is a rule the model was meant
            // to have.

            _step.RunStep();
            EndStep();
            _step.CurrentDate = _step.CurrentDate.AddDays(1);
        }

        /// <summary>A day from the sowing date on: of the crop, or of the search for its sowing date.</summary>
        private void FromSowing()
        {
            // a step of the search is not counted, except the one that finds the date. the original model records that step
            // as the sowing date and counts it as step 0, its crop growing from tomorrow as step 1 (Run.cs:802-816: the
            // crop of the search is initialised on the step itself); the crop starts tomorrow all the same
            bool cropStep = _calendar.CropIsSown;
            bool foundThisStep = false;
            if (cropStep) CropStep();
            else SearchStep();

            if (_calendar.Searching)
            {
                _calendar.Judge(_step.ModelKiosk);

                // at least one day before sowing must be simulated: tomorrow, at the earliest
                _calendar.SowTomorrow(_step.CurrentDate);
                _modelNeedsRebuilding = true;
                _step.SowingDate = _calendar.SowingDate;

                if (!_calendar.MustKeepLooking)
                {
                    _calendar.Found();
                    foundThisStep = true;
                    _step.SowingDate = _step.CurrentDate;
                }
            }

            EndStep(cropStep || foundThisStep);
            _step.CurrentDate = _step.CurrentDate.AddDays(1);
        }

        /// <summary>
        /// A step of the crop, under the treatment's conditions — with what observes it (<see cref="ICropStepObserver"/>)
        /// called just before and just after.
        /// </summary>
        private void CropStep()
        {
            _step.CropIsSown = true;
            _step.ModelKiosk.Set(SimulationVariables.Crop.IsThrownAway, false);

            // the step as the previous step left it: the probes measure the step the crop is about to live
            foreach (var observer in _observers) observer.BeforeStep(_step);

            foreach (var key in _switches) _step.Lift(key, _liftedAllSeason.Contains(key));
            _step.RootsMayBeGrown = true;

            // KNOWN GAP, KEPT AS IT WAS: on the first step of a crop whose sowing date was searched, EVERY component is
            // re-initialised (the soil with it) when the treatment probes, and NOTHING is when it does not -- sdueri:
            // "soil does not need to be reinitialized". It is the treatment's choice of probing that decides, which
            // no rule of the model would. Which one is right is a question for the crop modellers.
            // Whatever that choice, the crop starts from the date found: without the probes its components Init again
            // (they have not run: the search steps are not the crop's), and the soil keeps its steps.
            if (_modelNeedsRebuilding)
            {
                if (_reinitialiseAtSowing) _step.ReinitialiseModel();
                else _step.ReinitialiseCrop();
            }
            _modelNeedsRebuilding = false;

            _step.RunStep();

            foreach (var observer in _observers) observer.AfterStep(_step);
        }

        /// <summary>
        /// A step of the search for the sowing date: every stress on, the roots held. the original model runs a new crop on
        /// each step of the search and throws it away at the end of the step (Run.cs:802-816: a new Crop, Init, and the
        /// thermal time's Init): what the step kept of it are its rates -- the shoot temperatures, the light the leafless
        /// canopy lets through -- which the step the date is found prints.
        /// </summary>
        private void SearchStep()
        {
            _step.CropIsSown = true;
            foreach (var key in _switches) _step.Lift(key, false);
            _step.RootsMayBeGrown = false;
            _step.RunStep();
            _step.ReinitialiseCrop();
            _step.ModelKiosk.Set(SimulationVariables.Crop.IsThrownAway, true);
        }
    }
}
