using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Mosaic.Kiosk;
using Mosaic.Registry;
using Mosaic.Simulation;

namespace Mosaic.Checks
{
    /// <summary>A matter the model has its balance checked for (<c>&lt;check balance="nitrogen" unit="g/m2" /&gt;</c> in its .model.xml).</summary>
    public sealed record BalanceCheck(string Matter, string Unit);

    /// <summary>
    /// The books of a matter in a model: what its components, and its composites, say of their outputs
    /// (<see cref="MatterEntry"/>). A component added or taken off changes them; nobody writes the list.
    /// </summary>
    public sealed class MatterBooks
    {
        /// <summary>An output that counts, and the component whose sheet says so.</summary>
        public sealed record Line(string Key, string Component, MatterEntry Entry)
        {
            public double Amount(DictionaryKiosk board) => Entry.Amount(board, Key);
        }

        public string Matter { get; }
        public string Unit { get; }
        public IReadOnlyList<Line> Reserves { get; }
        public IReadOnlyList<Line> Gains { get; }
        public IReadOnlyList<Line> Losses { get; }

        private MatterBooks(BalanceCheck check, List<Line> lines)
        {
            Matter = check.Matter;
            Unit = check.Unit;
            List<Line> Of(MatterRole role) => lines.Where(l => l.Entry.Role == role).ToList();
            Reserves = Of(MatterRole.Reserve);
            Gains = Of(MatterRole.Gain);
            Losses = Of(MatterRole.Loss);
        }

        /// <summary>The books of each matter the model checks; a matter none of its components holds is refused.</summary>
        public static IReadOnlyList<MatterBooks> Of(IEnumerable<BalanceCheck> checks, IEnumerable<ComponentDeclaration> components,
            IEnumerable<(string Composite, string Key, MatterEntry Entry)> published, List<string> refused)
        {
            var lines = components.SelectMany(c => c.Called).SelectMany(c => c.Matters.Select(m => new Line(m.Key, c.Name, m.Value)))
                .Concat(published.Select(p => new Line(p.Key, p.Composite, p.Entry))).ToList();
            var books = checks.Select(c => new MatterBooks(c, lines.Where(l => l.Entry.Matter == c.Matter).ToList())).ToList();
            refused.AddRange(books.Where(b => b.Reserves.Count == 0)
                .Select(b => $"The model checks the balance of “{b.Matter}”, but no component of it says it holds any (<out … reserve=\"{b.Matter}\" />)."));
            return books;
        }

        /// <summary>What the model holds of it now.</summary>
        public double Held(DictionaryKiosk board) => Reserves.Sum(r => r.Amount(board));
    }

    /// <summary>
    /// The balance of a matter, checked at the end of every step of the crop: what the reserves hold changes by exactly what
    /// came in less what went out. Any other movement is a transfer between two reserves and cancels out.
    ///
    /// <para><b>It knows no model.</b> What counts is said by the components (<see cref="MatterBooks"/>), whether to check by the
    /// model.</para>
    ///
    /// <para><b>An observer, not a component</b>: it reads the board after the step and writes nothing. A broken balance stops
    /// the run and says the step, the gap and what each reserve did: a model that creates or loses matter is a bug, not
    /// an output. What a published model does create or lose is an output its package names, marked as a gain or a loss.</para>
    ///
    /// <para><b>A reserve below zero is said</b>, once a treatment: an organ gave more than it held. The balance still closes, so
    /// the run goes on.</para>
    ///
    /// <para>The first step of the crop is not checked: there is no step before it to compare with.</para>
    /// </summary>
    public sealed class MassBalance : ICropStepObserver
    {
        /// <summary>The largest gap accepted. Rounding leaves ~1e-14; a real leak is many orders above.</summary>
        public const double Tolerance = 1e-9;

        private readonly MatterBooks _books;
        private readonly string _treatment;
        private readonly HashSet<string> _belowZero = new(StringComparer.Ordinal);
        private double[] _previousStep;

        /// <param name="treatment">The treatment's name, for the journal.</param>
        public MassBalance(MatterBooks books, string treatment) { _books = books; _treatment = treatment; }

        public void BeforeStep(SimulationRun step) { }

        public void AfterStep(SimulationRun step)
        {
            var board = step.ModelKiosk;
            var now = _books.Reserves.Select(r => r.Amount(board)).ToArray();
            foreach (var reserve in _books.Reserves)
            {
                double lowest = MatterEntry.Lowest(board, reserve.Key);
                if (lowest < -Tolerance && _belowZero.Add(reserve.Key))
                    Console.WriteLine($"{_treatment}: the {_books.Matter} reserve {reserve.Key} ({reserve.Component}) is below zero on {Date(step)}: {G(lowest)}.");
            }
            if (_previousStep != null)
            {
                double change = now.Sum() - _previousStep.Sum();
                double moved = _books.Gains.Sum(g => g.Amount(board)) - _books.Losses.Sum(l => l.Amount(board));
                Trace.Say("balance", 2000, () => $"{Date(step)} {_books.Matter}: held {G(now.Sum())}, change {G(change)}, gap {G(change - moved)}");
                if (!(Math.Abs(change - moved) <= Tolerance))
                    throw new MassBalanceException(Explain(step, now, change, moved));
            }
            _previousStep = now;
        }

        private string Explain(SimulationRun step, double[] now, double change, double moved)
        {
            var board = step.ModelKiosk;
            string Lines(IEnumerable<MatterBooks.Line> lines) =>
                string.Concat(lines.Select(l => $"\n    {l.Key} ({l.Component}): {G(l.Amount(board))}"));
            return $"The balance of {_books.Matter} is broken on {Date(step)}: the reserves changed by {G(change)} {_books.Unit}, "
                   + $"but {G(moved)} came in, losses taken off; gap {G(change - moved)}."
                   + "\n  Change of each reserve:"
                   + string.Concat(_books.Reserves.Select((r, i) => $"\n    {r.Key} ({r.Component}): {G(now[i] - _previousStep[i])}"))
                   + "\n  Came in:" + Lines(_books.Gains)
                   + "\n  Lost:" + Lines(_books.Losses)
                   + $"\n  A reserve missing from this list is one its component does not mark (<out … reserve=\"{_books.Matter}\" />).";
        }

        private static string Date(SimulationRun step) => step.CurrentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        private static string G(double x) => x.ToString("G9", CultureInfo.InvariantCulture);
    }

    /// <summary>A balance that does not close: the model created or lost matter.</summary>
    public sealed class MassBalanceException : Exception
    {
        public MassBalanceException(string message) : base(message) { }
    }
}
