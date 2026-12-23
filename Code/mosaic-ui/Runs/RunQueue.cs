using System.Collections.Generic;
using System.ComponentModel;
using Mosaic.Runs;

namespace Mosaic.Ui
{
    /// <summary>
    /// The runs ticked to go one after the other, and where each is: what the list of runs shows beside each name.
    /// Kept by run, so that the list can be rebuilt — a run renamed, added — without losing it.
    /// </summary>
    public sealed class RunQueue
    {
        private readonly Dictionary<RunItem, QueueMark> _marks = new();

        /// <summary>A run ticked or unticked: the Run button under the list counts them again.</summary>
        public event System.Action Ticked;

        public QueueMark Of(RunItem run)
        {
            if (!_marks.TryGetValue(run, out var mark))
            {
                _marks[run] = mark = new QueueMark();
                mark.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(QueueMark.Queued)) Ticked?.Invoke(); };
            }
            return mark;
        }

        /// <summary>Another project: nothing ticked, nothing said.</summary>
        public void Clear() => _marks.Clear();
    }

    /// <summary>A run in the queue: ticked or not, and its state — empty, « waiting », « running », « done »…</summary>
    public sealed class QueueMark : INotifyPropertyChanged
    {
        private bool _queued;
        private string _state = "";

        public bool Queued
        {
            get => _queued;
            set { _queued = value; Changed(nameof(Queued)); }
        }

        public string State
        {
            get => _state;
            set { _state = value ?? ""; Changed(nameof(State)); Changed(nameof(HasState)); }
        }

        public bool HasState => _state.Length > 0;

        public event PropertyChangedEventHandler PropertyChanged;

        private void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
