using System;
using System.Collections.Generic;
using System.Linq;

namespace Mosaic.Checks
{
    /// <summary>
    /// A place to ask a component what it is holding, without leaving <c>Console.WriteLine</c> behind.
    ///
    /// <para><b>Why this exists.</b> Four times in a row on this migration, a cause worked out by
    /// reading the code turned out to be wrong and a measurement settled it in one run — a leaf pool
    /// starved of dry matter, a thermal time reset that reset nothing, a root array that was never
    /// filled, a per-layer light table that was the same number every step. Reading is cheap and often
    /// wrong; measuring costs one run and is never wrong. So measuring should be cheap too.</para>
    ///
    /// <para><b>Off unless asked.</b> <c>MOSAIC_TRACE</c> holds a comma-separated list of tags, or
    /// <c>all</c>. Nothing is formatted when the tag is off — the message is a lambda, so building the
    /// string costs nothing on a run that is not tracing.</para>
    ///
    /// <para><b>Capped per tag.</b> A simulation runs a hundred and forty steps across forty-eight
    /// treatments; a trace without a limit is not a trace, it is a second output file. Each tag prints
    /// its first <c>max</c> lines and then goes quiet, so the interesting part — the first steps, the
    /// first divergence — is at the top rather than buried.</para>
    /// </summary>
    public static class Trace
    {
        private static readonly HashSet<string> Tags = new(
            (Environment.GetEnvironmentVariable("MOSAIC_TRACE") ?? "")
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(t => t.Trim().ToLowerInvariant()),
            StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, int> Printed = new(StringComparer.OrdinalIgnoreCase);

        private static readonly bool Everything = Tags.Contains("all");

        /// <summary>Whether anything at all is being traced. Cheap enough to test in a hot loop.</summary>
        public static bool Enabled => Everything || Tags.Count > 0;

        /// <summary>
        /// Print one line under <paramref name="tag"/>, at most <paramref name="max"/> times.
        /// </summary>
        /// <param name="tag">What to switch it on with — the component's short name.</param>
        /// <param name="max">How many lines this tag may print over the whole run.</param>
        /// <param name="line">Built only if the tag is on and the budget is not spent.</param>
        public static void Say(string tag, int max, Func<string> line)
        {
            if (!Everything && !Tags.Contains(tag)) return;

            // the envirotyping probes say their lines from seven threads at once
            int already;
            lock (Printed)
            {
                Printed.TryGetValue(tag, out already);
                if (already >= max) return;
                Printed[tag] = already + 1;
            }

            Console.WriteLine($"[{tag}] {line()}");
            if (already + 1 == max) Console.WriteLine($"[{tag}] ... {max} lines, quiet from here");
        }

    }
}
