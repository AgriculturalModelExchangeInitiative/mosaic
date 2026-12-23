using System;
using System.Diagnostics;
using System.Threading;

namespace Mosaic.Runs
{
    /// <summary>
    /// Where a relaxed probe spends its time, summed over the whole process.
    ///
    /// <para><b>Why this exists.</b> A probe is a whole <see cref="SimulationRun"/> built, initialised,
    /// put on the real run's state and stepped one step -- seven of them per simulated step. Which of
    /// those four costs dominates decides what is worth optimising, and it is not something to keep
    /// inferring from the code: the one attempt so far (reusing the copy) was reverted, and it had
    /// been chosen by reading.</para>
    ///
    /// <para><b>Always counting, printing only when asked.</b> Counting is two timestamps per part,
    /// nothing next to a probe that builds an orchestrator. The summary prints once, when the process
    /// ends, and only under <c>MOSAIC_PERF=1</c> -- not under <c>MOSAIC_TRACE</c>, because turning a
    /// trace tag on can wake other traces and the measurement would then measure them.</para>
    /// </summary>
    public static class ProbeCost
    {
        public enum Part { Build, Initialise, Transplant, KioskClone, Step }

        private static readonly long[] _ticks = new long[5];
        private static long _probes;

        static ProbeCost()
        {
            if (Environment.GetEnvironmentVariable("MOSAIC_PERF") == "1")
                AppDomain.CurrentDomain.ProcessExit += (_, _) => Report();
        }

        /// <summary>A timestamp to hand back to <see cref="Add"/>.</summary>
        public static long Now => Stopwatch.GetTimestamp();

        /// <summary>Charge the time since <paramref name="since"/> to one part.</summary>
        public static void Add(Part part, long since) =>
            Interlocked.Add(ref _ticks[(int)part], Stopwatch.GetTimestamp() - since);

        /// <summary>One more relaxed run.</summary>
        public static void CountProbe() => Interlocked.Increment(ref _probes);

        private static void Report()
        {
            var process = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalSeconds;
            double Seconds(Part p) => (double)_ticks[(int)p] / Stopwatch.Frequency;

            var total = 0.0;
            foreach (Part p in Enum.GetValues(typeof(Part))) total += Seconds(p);

            Console.WriteLine($"[perf] {_probes} probes, {process:F1} s of process");
            foreach (Part p in Enum.GetValues(typeof(Part)))
            {
                var s = Seconds(p);
                Console.WriteLine(
                    $"[perf]   {p,-11} {s,8:F2} s  {(_probes > 0 ? 1000 * s / _probes : 0),8:F3} ms/probe"
                    + $"  {(total > 0 ? 100 * s / total : 0),5:F1} % of probes");
            }
            Console.WriteLine($"[perf]   probes      {total,8:F2} s  = {(process > 0 ? 100 * total / process : 0):F1} % of process");
            // what the memory cost the whole process: copies kept for the season age into the oldest generation
            Console.WriteLine($"[perf]   GC          gen0 {GC.CollectionCount(0)}, gen1 {GC.CollectionCount(1)}, gen2 {GC.CollectionCount(2)}"
                              + $", paused {GC.GetTotalPauseDuration().TotalSeconds:F2} s, allocated {GC.GetTotalAllocatedBytes() / 1e9:F1} GB");
        }
    }
}
