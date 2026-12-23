namespace Mosaic.Simulation
{
    /// <summary>
    /// What watches a step of the crop without being part of it: called just before the step runs and just after,
    /// by <see cref="SimulationCourse"/>, on every step the crop is in the ground.
    ///
    /// <para><b>An observer, not a component.</b> It reads the simulation as it stands and may write on the board
    /// after the step — the envirotyping probes measure what the crop would have grown without its stresses, and
    /// publish it beside what it did grow — but it is not in the step's order and the step does not know it is there.
    /// APSIM's start-of-step and end-of-step events, PCSE's signals: the same seam.</para>
    ///
    /// <para><b>Only the crop's steps.</b> Not the days before sowing, nor those of the search for the sowing date —
    /// and not the sowing step when the simulation starts on it: that step is run with the days before (see
    /// <see cref="SimulationCourse"/>), and the probes never measured it.</para>
    /// </summary>
    public interface ICropStepObserver
    {
        /// <summary>Before the step: the simulation as the previous step left it, the crop sown.</summary>
        void BeforeStep(SimulationRun step);

        /// <summary>After the step has run, before it is frozen for the outputs.</summary>
        void AfterStep(SimulationRun step);
    }
}
