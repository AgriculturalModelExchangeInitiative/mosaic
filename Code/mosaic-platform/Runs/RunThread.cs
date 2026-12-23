using System;

namespace Mosaic.Runs
{
    /// <summary>
    /// The thread a run works on. A treatment changes some of the project's items as it goes — the sowing window it
    /// finds, the overrides it applies —: that is the run's doing, not an edit, and it does not make a file
    /// « modified, not saved ». What the user changes meanwhile, on the window's thread, still does.
    /// </summary>
    public static class RunThread
    {
        [ThreadStatic] private static bool _current;

        /// <summary>Whether the calling thread is running the model.</summary>
        public static bool IsCurrent => _current;

        /// <summary>Marks the calling thread as running the model until the returned scope ends.</summary>
        public static IDisposable Enter()
        {
            bool before = _current;
            _current = true;
            return new Scope(before);
        }

        private sealed class Scope : IDisposable
        {
            private readonly bool _before;
            public Scope(bool before) => _before = before;
            public void Dispose() => _current = _before;
        }
    }
}
