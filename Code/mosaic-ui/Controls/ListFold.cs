using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;

namespace Mosaic.Ui
{
    /// <summary>
    /// A variable to tick, in a list where an expanded list (<see cref="OutputTable.ExpandLists"/>) shows one row — its
    /// head, with an arrow — and its elements only once unfolded: a component table has some 300 lists, 20 to 24 elements
    /// each.
    /// </summary>
    public abstract class FoldedChoice : INotifyPropertyChanged
    {
        private bool _expanded;

        /// <summary>The head of the list this element belongs to; null for a head or a plain variable.</summary>
        public FoldedChoice Head { get; private set; }

        public bool IsHead { get; private set; }

        public abstract bool Ticked { get; }

        /// <summary>Called when a head folds or unfolds: the list's view filters again.</summary>
        public Action Refold { get; set; }

        public bool Expanded
        {
            get => _expanded;
            set
            {
                if (_expanded == value) return;
                _expanded = value;
                Raise(nameof(Expanded));
                Raise(nameof(Arrow));
                Refold?.Invoke();
            }
        }

        public string Arrow => IsHead ? (_expanded ? "▾" : "▸") : "";

        public Visibility ArrowShown => IsHead ? Visibility.Visible : Visibility.Hidden;

        public Thickness Indent => Head != null ? new Thickness(16, 0, 0, 0) : new Thickness(0);

        /// <summary>
        /// Shown under a search: a variable that matches, an element only while its list is unfolded — or when the search
        /// names the element itself (« leaf_length [10] »), the head not matching. A ticked one always.
        /// </summary>
        public static bool Shown(FoldedChoice choice, Func<FoldedChoice, bool> matches) =>
            choice.Ticked
            || matches(choice) && (choice.Head == null || choice.Head.Expanded || !matches(choice.Head));

        /// <summary>Ties each element to its head, through the columns the choices stand for.</summary>
        public static void Link<T>(IReadOnlyList<T> choices, Func<T, TableColumn> column, Action refold) where T : FoldedChoice
        {
            var heads = new Dictionary<int, T>();
            foreach (var choice in choices)
            {
                choice.Refold = refold;
                if (column(choice) is { IsListHead: true } head) { choice.IsHead = true; heads[head.ListOf] = choice; }
            }
            foreach (var choice in choices)
                if (column(choice) is { FromList: true, IsListHead: false } element && heads.TryGetValue(element.ListOf, out var owner))
                    choice.Head = owner;
        }

        protected void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        public event PropertyChangedEventHandler PropertyChanged;
    }
}
