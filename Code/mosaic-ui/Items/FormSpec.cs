using System;
using System.Collections.Generic;
using System.Linq;

namespace Mosaic.Ui
{
    /// <summary>
    /// One field of an item: the property it edits, what a reader calls it, its unit, a hint. The editor
    /// follows the property's type — a box for a number or a text, a tick for a yes/no, a calendar for a
    /// date, a list for an enumeration — unless the field names its own choices or says it is a file.
    /// </summary>
    public sealed record FieldSpec(string Property, string Label, string Unit = "", string Hint = "")
    {
        /// <summary>
        /// The values a text can take, typing another still allowed — or, for a whole number, the names
        /// of the values 0, 1, 2…, which is how the former application's lists stored an index.
        /// </summary>
        public string[] Choices { get; init; }

        /// <summary>A text's values in words, worked out from the item: chosen from that list, by name.</summary>
        public Func<object, IReadOnlyList<KeyValuePair<string, string>>> LabelsOf { get; init; }

        /// <summary>A path, with a button to look for it.</summary>
        public bool IsFile { get; init; }

        /// <summary>A file named by its full path — as the former application wrote it — rather than from the project's folder.</summary>
        public bool Absolute { get; init; }

        /// <summary>Shown only when this says so of the item.</summary>
        public Func<object, bool> When { get; init; }

        /// <summary>Read, never written — a value the item computes.</summary>
        public bool ReadOnly { get; init; }

        /// <summary>
        /// What follows a change of this field — the model's own reaction, a residue's values say. True asks
        /// for the form to be drawn again, when the change alters what other fields offer; false, for its
        /// values to be read again where they are.
        /// </summary>
        public Func<object, bool> AfterChange { get; init; }

        /// <summary>An enumeration's values in words, by their name in the code; a value without one shows its name.</summary>
        public IReadOnlyDictionary<string, string> Labels { get; init; }

        /// <summary>The values the field offers, worked out from the item — for an enumeration, all of them when null.</summary>
        public Func<object, System.Collections.IEnumerable> ChoicesOf { get; init; }
    }

    /// <summary>A column of a table of an item's children.</summary>
    public sealed record ColumnSpec(string Property, string Label, string Unit = "")
    {
        /// <summary>The row's own property that lists the values this column can take.</summary>
        public string ChoicesFrom { get; init; }

        /// <summary>The values this column can take, worked out from the item when the form opens; typing another is allowed.</summary>
        public Func<object, IEnumerable<string>> ChoicesOf { get; init; }

        /// <summary>
        /// A column worked out from the row and shown only — what kind of parameter a name is, say: never edited, and
        /// worked out again after every edit of the table.
        /// </summary>
        public Func<object, string> Shown { get; init; }

        public string[] Choices { get; init; }
        public bool ReadOnly { get; init; }

        /// <summary>Rows whose cell in this column is fixed: shown faint, not editable.</summary>
        public Func<object, bool> ReadOnlyWhen { get; init; }

        /// <summary>Shown only when this says so of the item — a soil's van Genuchten columns, under van Genuchten.</summary>
        public Func<object, bool> When { get; init; }

        /// <summary>
        /// The column is worked out from the item when this says so — a layer's moisture points under the class PTFs:
        /// shown faint, not editable, since whatever is typed there would be computed over.
        /// </summary>
        public Func<object, bool> ComputedWhen { get; init; }

        /// <summary>An enumeration's values in words, by their name in the code; the list follows the dictionary's order.</summary>
        public IReadOnlyList<KeyValuePair<string, string>> Labels { get; init; }

        /// <summary>A text's values in words, worked out from the item when the form opens: chosen from that list, by name.</summary>
        public Func<object, IReadOnlyList<KeyValuePair<string, string>>> LabelsOf { get; init; }

        /// <summary>The unit, worked out from the item — « gN/m² » or « % » as the item counts its nitrogen.</summary>
        public Func<object, string> UnitOf { get; init; }
    }

    /// <summary>A part of the form: a group of fields, or a table of children.</summary>
    public abstract record SectionSpec(string Title)
    {
        public string Note { get; init; } = "";
        public Func<object, bool> When { get; init; }
    }

    public sealed record GroupSpec(string Title, params FieldSpec[] Fields) : SectionSpec(Title);

    /// <summary>
    /// The children an item keeps in a list — dated applications, soil layers, weather files — as a
    /// table. <see cref="NewRow"/> makes a row for « Add », given the item and the row chosen (or
    /// null); without it the row type's own constructor does.
    /// </summary>
    public sealed record TableSpec(string Title, string ListProperty, params ColumnSpec[] Columns) : SectionSpec(Title)
    {
        public Func<object, object, object> NewRow { get; init; }

        /// <summary>Rows can be duplicated; this sets a copy up — given the item, the copy and its place — when it needs to be.</summary>
        public Action<object, object, int> AfterDuplicate { get; init; }

        /// <summary>Rows come from files chosen on disk, one per file, through this property of the row.</summary>
        public string FilesInto { get; init; }

        public string FileFilter { get; init; } = "All files|*.*";

        /// <summary>The item's own sort for this list — <c>Sort1</c>, <c>Sort2</c> — behind « Sort ».</summary>
        public string SortMethod { get; init; }

        /// <summary>
        /// What the item works out again once a cell's value changed — given the item, the row and the
        /// property: a soil's estimated properties, an envirotyping index's other fields. The table, the
        /// fields and the custom sections then show the new values.
        /// </summary>
        public Action<object, object, string> AfterEdit { get; init; }
    }

    /// <summary>A part of the form the generic editor cannot draw — the output variables, say.</summary>
    public sealed record CustomSpec(string Title, Func<object, ItemHost, System.Windows.FrameworkElement> Build) : SectionSpec(Title);

    /// <summary>
    /// The form of one kind of project file: its sections in the order a modeller fills them.
    ///
    /// <para><b>Nothing is left out by omission.</b> Every writable simple property of the item that no
    /// section names, and that <see cref="Hidden"/> does not set aside on purpose, is shown in a last
    /// group, « Other fields » — the layout says what goes where, the item says what exists.</para>
    /// </summary>
    public sealed record FormSpec(string FileId, string Title, string Intro, params SectionSpec[] Sections)
    {
        /// <summary>Properties left out on purpose: computed, kept for the former application's own state, superseded.</summary>
        public HashSet<string> Hidden { get; init; } = new();

        /// <summary>What a new item is called before it is renamed.</summary>
        public string NewName { get; init; } = "New";

        /// <summary>The property the item list is grouped by — the experiment of a management.</summary>
        public string GroupBy { get; init; }

        public IEnumerable<string> Named =>
            Sections.OfType<GroupSpec>().SelectMany(g => g.Fields.Select(f => f.Property))
                .Concat(Sections.OfType<TableSpec>().Select(t => t.ListProperty));
    }

    /// <summary>Conditions on an item, by property name, for <see cref="FieldSpec.When"/> and <see cref="SectionSpec.When"/>.</summary>
    public static class When
    {
        public static Func<object, bool> On(string property) => item => Read(item, property) is true;
        public static Func<object, bool> Off(string property) => item => Read(item, property) is false;

        public static Func<object, bool> Is(string property, params object[] values) =>
            item => values.Any(v => Equals(Read(item, property)?.ToString(), v?.ToString()));

        public static Func<object, bool> Not(string property, params object[] values) =>
            item => !values.Any(v => Equals(Read(item, property)?.ToString(), v?.ToString()));

        public static Func<object, bool> All(params Func<object, bool>[] conditions) => item => conditions.All(c => c(item));

        public static object Read(object item, string property) =>
            item?.GetType().GetProperty(property)?.GetValue(item);
    }
}
