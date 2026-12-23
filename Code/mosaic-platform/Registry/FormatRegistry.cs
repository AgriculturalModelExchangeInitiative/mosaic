using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Mosaic.Kiosk;

namespace Mosaic.Registry
{
    /// <summary>
    /// The norms of output (<c>registry/formats/*.txt</c>, shipped with the platform): AgMIP, AMEI — the columns a file must
    /// have to be read by the other models of an intercomparison. A norm says what each column is (its code, its unit or
    /// the moment it dates, its definition), never how to compute it: a model says that in its own outputs file.
    ///
    /// <para>Each file follows the contract <c>format 1</c>. Refused:
    /// a version it does not know, a line it cannot read, a column given twice in a table, a unit it cannot read, a date of
    /// a moment that is not shared (<see cref="MomentRegistry"/>: a norm is between models, it can only name what they all
    /// have), two norms of one name.</para>
    ///
    /// <para>The writers (Parquet, CSV) are not norms: they are the platform's, never overridden.</para>
    /// </summary>
    public sealed class FormatRegistry
    {
        public const string Contract = "format", Folder = "formats";
        public const int Version = 1;

        /// <summary>What a column of a norm holds.</summary>
        public enum ColumnKind { Text, Number, Date, DateOf, Measured }

        /// <summary>
        /// A column of a norm: its code, its ICASA code when it has one, what it holds — text, a number without unit, a
        /// date, the date of a moment (<see cref="Moment"/>), a quantity in a unit (<see cref="Unit"/>) — and its definition.
        /// </summary>
        public sealed record Column(string Code, string Icasa, ColumnKind Kind, string Moment, string Unit, string Definition)
        {
            public override string ToString() => Kind switch
            {
                ColumnKind.DateOf => $"{Code}: date of {Moment}",
                ColumnKind.Measured => $"{Code}: in {Unit}",
                _ => $"{Code}: {Kind.ToString().ToLowerInvariant()}",
            };
        }

        /// <summary>A table of a norm: one row per run (<see cref="EveryStep"/> false) or per step.</summary>
        public sealed record Table(string Name, bool EveryStep, IReadOnlyList<Column> Columns);

        /// <summary>A norm: its name, its version, what it is for, its tables, and the file it was read from.</summary>
        public sealed record Norm(string Name, int Version, string Description, IReadOnlyList<Table> Tables, string Path)
        {
            public override string ToString() => $"{Name} {Version}";
        }

        private readonly List<Norm> _norms = new();

        public IReadOnlyList<Norm> Norms => _norms;

        /// <summary>The norm of that name; null when there is none.</summary>
        public Norm Of(string name) => _norms.FirstOrDefault(n => string.Equals(n.Name, name, StringComparison.Ordinal));

        /// <summary>The norms shipped with the platform, beside its executable (<c>registry/formats</c>).</summary>
        public static FormatRegistry Shipped =>
            Load(System.IO.Path.Combine(AppContext.BaseDirectory, "registry", Folder), MomentRegistry.Shipped);

        private static readonly Dictionary<string, (string Stamp, FormatRegistry Registry)> Cache = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The norms of the files of that folder, read again only when one has changed. A missing folder holds none.</summary>
        public static FormatRegistry Load(string folder, MomentRegistry moments)
        {
            var files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.txt").OrderBy(f => f, StringComparer.Ordinal).ToList() : new List<string>();
            var stamp = string.Join("|", files.Select(f => f + File.GetLastWriteTimeUtc(f).Ticks)) + "|" + moments.Path;
            lock (Cache)
            {
                if (Cache.TryGetValue(folder, out var cached) && cached.Stamp == stamp) return cached.Registry;
                var registry = new FormatRegistry();
                var problems = new List<string>();
                foreach (var file in files)
                {
                    try
                    {
                        var norm = Read(file, File.ReadAllLines(file), moments);
                        if (registry.Of(norm.Name) is { } twice)
                            problems.Add($"{System.IO.Path.GetFileName(file)}: the norm “{norm.Name}” is also given by {System.IO.Path.GetFileName(twice.Path)}.");
                        else registry._norms.Add(norm);
                    }
                    catch (InvalidDataException e) { problems.Add(e.Message); }
                }
                if (problems.Count > 0) throw new InvalidDataException(string.Join(Environment.NewLine, problems));
                Cache[folder] = (stamp, registry);
                return registry;
            }
        }

        private static readonly Regex ContractLine = new(@"^contract\s+(?<name>\S+)\s+(?<version>\d+)$");
        private static readonly Regex FormatLine = new(@"^format\s+""(?<name>[^""]+)""\s+version\s+(?<version>\d+)(\s+""(?<description>[^""]*)"")?$");
        private static readonly Regex TableLine = new(@"^table\s+""(?<name>[^""]+)""\s*,\s*(?:(?<once>once)|every step)$");
        private static readonly Regex ColumnLine = new(
            @"^(?<code>[A-Za-z][A-Za-z0-9._#-]*)(\s+icasa\s+(?<icasa>[A-Za-z0-9_#]+))?\s+(?<kind>text|number|date of\s+(?<moment>[A-Za-z][A-Za-z0-9]*)|date|in\s+(?<unit>[^""]+?))\s+""(?<definition>[^""]*)""$");

        /// <summary>The norm of those lines; <paramref name="path"/> only says where, in what is refused.</summary>
        public static Norm Read(string path, IReadOnlyList<string> lines, MomentRegistry moments)
        {
            var file = System.IO.Path.GetFileName(path);
            var problems = new List<string>();
            bool contracted = false;
            string name = null, description = "";
            int version = 0;
            var tables = new List<(string Name, bool EveryStep, List<Column> Columns)>();

            for (int i = 0; i < lines.Count; i++)
            {
                var text = lines[i].Trim().TrimStart('\uFEFF');
                if (text.Length == 0 || text.StartsWith("#")) continue;
                string Where() => $"{file}, line {i + 1}";

                if (!contracted)
                {
                    var contract = ContractLine.Match(text);
                    if (!contract.Success || contract.Groups["name"].Value != Contract)
                        throw new InvalidDataException($"{Where()}: the file must begin with “contract {Contract} {Version}”.");
                    if (int.Parse(contract.Groups["version"].Value) != Version)
                        throw new InvalidDataException($"{Where()}: contract {Contract} {contract.Groups["version"].Value} is not known; this platform reads version {Version}.");
                    contracted = true;
                    continue;
                }
                if (name == null)
                {
                    var format = FormatLine.Match(text);
                    if (!format.Success) throw new InvalidDataException($"{Where()}: the norm must be named next — format \"Name\" version 1 \"what it is for\".");
                    (name, version, description) = (format.Groups["name"].Value.Trim(), int.Parse(format.Groups["version"].Value), format.Groups["description"].Value.Trim());
                    continue;
                }

                var table = TableLine.Match(text);
                if (table.Success)
                {
                    var tableName = table.Groups["name"].Value.Trim();
                    if (tables.Any(t => t.Name == tableName)) problems.Add($"{Where()}: the table “{tableName}” is given twice.");
                    tables.Add((tableName, !table.Groups["once"].Success, new List<Column>()));
                    continue;
                }
                if (tables.Count == 0)
                {
                    problems.Add($"{Where()}: a column before any table — table \"Name\", once (or every step).");
                    continue;
                }

                var column = ColumnLine.Match(text);
                if (!column.Success)
                {
                    problems.Add($"{Where()}: not a column — Code [icasa CODE] text | number | date | date of Moment | in unit \"definition\".");
                    continue;
                }
                var kind = column.Groups["kind"].Value;
                var (columnKind, moment, unit) =
                    kind == "text" ? (ColumnKind.Text, "", "")
                    : kind == "number" ? (ColumnKind.Number, "", "")
                    : kind == "date" ? (ColumnKind.Date, "", "")
                    : column.Groups["moment"].Success ? (ColumnKind.DateOf, column.Groups["moment"].Value, "")
                    : (ColumnKind.Measured, "", column.Groups["unit"].Value.Trim());
                var read = new Column(column.Groups["code"].Value, column.Groups["icasa"].Value, columnKind, moment, unit, column.Groups["definition"].Value.Trim());

                var columns = tables[^1].Columns;
                if (columns.Any(c => c.Code == read.Code)) problems.Add($"{Where()}: the column “{read.Code}” is given twice in “{tables[^1].Name}”.");
                else if (columnKind == ColumnKind.DateOf && !moments.Has(moment))
                    problems.Add($"{Where()}: “{moment}” is not a shared moment ({string.Join(", ", moments.Moments.Select(m => m.Name))}): a norm names only what every model has.");
                else if (columnKind == ColumnKind.Measured && !MeasureUnit.TryParse(unit, out _))
                    problems.Add($"{Where()}: the unit “{unit}” cannot be read.");
                else columns.Add(read);
            }

            if (!contracted) throw new InvalidDataException($"{file}: no “contract {Contract} {Version}” line.");
            if (name == null) throw new InvalidDataException($"{file}: the norm is not named (format \"Name\" version 1).");
            if (tables.Count == 0) problems.Add($"{file}: the norm “{name}” has no table.");
            foreach (var empty in tables.Where(t => t.Columns.Count == 0)) problems.Add($"{file}: the table “{empty.Name}” has no column.");
            if (problems.Count > 0) throw new InvalidDataException(string.Join(Environment.NewLine, problems));
            return new Norm(name, version, description, tables.Select(t => new Table(t.Name, t.EveryStep, t.Columns)).ToList(), path);
        }
    }
}
