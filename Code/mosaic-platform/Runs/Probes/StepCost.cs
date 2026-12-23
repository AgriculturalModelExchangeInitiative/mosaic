using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace Mosaic.Runs
{
    /// <summary>
    /// Where a run's steps spend their time, summed over the whole process: each component of the step, the step's
    /// snapshot, the step's row of output-modules.csv, the run's export. Counting is two timestamps a part; the
    /// summary prints once, when the process ends, and only under <c>MOSAIC_PERF=1</c>, as <see cref="ProbeCost"/>.
    /// </summary>
    public static class StepCost
    {
        private static readonly ConcurrentDictionary<string, long[]> _parts = new(StringComparer.Ordinal);

        static StepCost()
        {
            if (Environment.GetEnvironmentVariable("MOSAIC_PERF") == "1")
                AppDomain.CurrentDomain.ProcessExit += (_, _) => Report();
        }

        /// <summary>A timestamp to hand back to <see cref="Add"/>.</summary>
        public static long Now => Stopwatch.GetTimestamp();

        /// <summary>Charge the time since <paramref name="since"/> to a part, and count one more of it.</summary>
        public static void Add(string part, long since)
        {
            var cell = _parts.GetOrAdd(part, _ => new long[2]);
            Interlocked.Add(ref cell[0], Stopwatch.GetTimestamp() - since);
            Interlocked.Increment(ref cell[1]);
        }

        private static void Report()
        {
            double total = _parts.Where(p => !p.Key.StartsWith("component ", StringComparison.Ordinal)).Sum(p => p.Value[0]);
            Console.WriteLine();
            Console.WriteLine("[perf] the step, item by item (s; number of calls; share):");
            foreach (var (part, cell) in _parts.OrderByDescending(p => p.Value[0]).Select(p => (p.Key, p.Value)))
                Console.WriteLine($"[perf]   {(double)cell[0] / Stopwatch.Frequency,9:F2}  {cell[1],8}  "
                                  + $"{(total > 0 ? 100.0 * cell[0] / total : 0),5:F1} %  {part}");
        }
    }
}
