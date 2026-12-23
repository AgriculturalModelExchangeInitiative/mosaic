using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Mosaic.Registry
{
    /// <summary>
    /// The moments every calendar and every model share (<c>registry/moments.txt</c>, shipped with the platform): Sowing,
    /// Emergence, Anthesis, Maturity, Harvest. A moment says when, never how: a calendar's stage carries it
    /// (<see cref="Mosaic.Orchestration.StageCalendarRegistry"/>), and a calendar adds the moments only its species have.
    ///
    /// <para>The file follows the contract <c>moments 1</c>: a
    /// version it does not know, a word given twice, a line it cannot read are refused.</para>
    /// </summary>
    public sealed class MomentRegistry
    {
        public const string Contract = "moments", FileName = "moments.txt";
        public const int Version = 1;

        /// <summary>One moment: its word, the ICASA code of its date (empty when none), what it means.</summary>
        public sealed record Moment(string Name, string Icasa, string Definition);

        private readonly List<Moment> _moments = new();
        private readonly Dictionary<string, Moment> _byName = new(StringComparer.Ordinal);

        public IReadOnlyList<Moment> Moments => _moments;

        public bool Has(string name) => name != null && _byName.ContainsKey(name);

        public Moment Of(string name) => name != null && _byName.TryGetValue(name, out var moment) ? moment : null;

        public string Path { get; private set; } = "";

        /// <summary>The one shipped with the platform, beside its executable.</summary>
        public static MomentRegistry Shipped => Load(System.IO.Path.Combine(AppContext.BaseDirectory, "registry", FileName));

        private static readonly Regex Line = new(@"^moment\s+(?<name>[A-Za-z][A-Za-z0-9]*)(\s+icasa\s+(?<icasa>[A-Z0-9#]+))?\s+""(?<definition>[^""]*)""\s*$");
        private static readonly Regex ContractLine = new(@"^contract\s+(?<name>\S+)\s+(?<version>\d+)\s*$");

        private static readonly Dictionary<string, (DateTime Written, MomentRegistry Registry)> Cache = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The moments of that file, read again only when it has changed. A missing or unreadable file is an error.</summary>
        public static MomentRegistry Load(string path)
        {
            if (!File.Exists(path)) throw new FileNotFoundException($"The registry of the moments is not found: {path}.");
            var written = File.GetLastWriteTimeUtc(path);
            lock (Cache)
            {
                if (Cache.TryGetValue(path, out var cached) && cached.Written == written) return cached.Registry;
                var registry = Read(path, File.ReadAllLines(path));
                Cache[path] = (written, registry);
                return registry;
            }
        }

        /// <summary>The moments of those lines; <paramref name="path"/> only says where, in what is refused.</summary>
        public static MomentRegistry Read(string path, IReadOnlyList<string> lines)
        {
            var registry = new MomentRegistry { Path = path };
            var problems = new List<string>();
            bool contracted = false;
            for (int i = 0; i < lines.Count; i++)
            {
                var text = lines[i].Trim().TrimStart('\uFEFF');
                if (text.Length == 0 || text.StartsWith("#")) continue;
                string Where() => $"{System.IO.Path.GetFileName(path)}, line {i + 1}";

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

                var match = Line.Match(text);
                if (!match.Success)
                {
                    problems.Add($"{Where()}: not a moment — “moment Word [icasa CODE] \"definition\"”.");
                    continue;
                }
                var moment = new Moment(match.Groups["name"].Value, match.Groups["icasa"].Value, match.Groups["definition"].Value.Trim());
                if (registry._byName.ContainsKey(moment.Name))
                {
                    problems.Add($"{Where()}: the moment “{moment.Name}” is given twice.");
                    continue;
                }
                registry._moments.Add(moment);
                registry._byName[moment.Name] = moment;
            }
            if (!contracted) throw new InvalidDataException($"{System.IO.Path.GetFileName(path)}: no “contract {Contract} {Version}” line.");
            if (problems.Count > 0) throw new InvalidDataException(string.Join(Environment.NewLine, problems));
            return registry;
        }
    }
}
