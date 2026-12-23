using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

namespace Mosaic.Orchestration
{
    /// <summary>
    /// How a model's phenology reaches the stages of a calendar: for a species and a calendar of the registry
    /// (<see cref="StageCalendarRegistry"/>), the word its phenology publishes when each stage is reached
    /// (<c>phenology.calendar_stages</c>). The calendar stays neutral — names, labels, moments —; the word is the model's,
    /// said in its .model.xml, species by species:
    /// <code>
    /// &lt;calendar species="Wheat" name="Zadoks"&gt;
    ///   &lt;stage name="ZC_65_Anthesis" phenology="Anthesis" /&gt;
    /// &lt;/calendar&gt;
    /// </code>
    /// A stage the model gives no word is never reached. A project that starts from a model takes its bridges, and may
    /// say one again (it replaces the model's for that species and calendar) or switch one off (<c>off="true"</c>).
    /// </summary>
    public sealed class PhenologyBridge
    {
        /// <summary>For one species and one calendar: the phenology's word of each stage, by the stage's name.</summary>
        public sealed record Entry(string Species, string Calendar, IReadOnlyDictionary<string, string> Words);

        public static readonly PhenologyBridge None = new(Array.Empty<Entry>(), Array.Empty<string>());

        private PhenologyBridge(IReadOnlyList<Entry> entries, IReadOnlyList<string> problems) => (Entries, Problems) = (entries, problems);

        public IReadOnlyList<Entry> Entries { get; }

        /// <summary>What the elements say wrong, whatever the calendars: a species or a calendar not said, a stage given twice, a word twice.</summary>
        public IReadOnlyList<string> Problems { get; }

        /// <summary>The bridges of a .model.xml's <c>&lt;calendar&gt;</c> elements.</summary>
        public static PhenologyBridge Read(IEnumerable<XElement> elements)
        {
            var entries = new List<Entry>();
            var problems = new List<string>();
            foreach (var element in elements)
            {
                var species = ((string)element.Attribute("species") ?? "").Trim();
                var calendar = ((string)element.Attribute("name") ?? "").Trim();
                if (species.Length == 0 || calendar.Length == 0)
                {
                    problems.Add("A <calendar> of the model says no species or no calendar: <calendar species=\"Wheat\" name=\"…\">.");
                    continue;
                }
                var words = new Dictionary<string, string>(StringComparer.Ordinal);
                var used = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var stage in element.Elements("stage"))
                {
                    var name = ((string)stage.Attribute("name") ?? "").Trim();
                    var word = ((string)stage.Attribute("phenology") ?? "").Trim();
                    if (name.Length == 0 || word.Length == 0)
                        problems.Add($"The bridge of {species} to “{calendar}”: a stage without a name or without a word (<stage name=\"…\" phenology=\"…\" />).");
                    else if (words.ContainsKey(name))
                        problems.Add($"The bridge of {species} to “{calendar}”: the stage “{name}” is given twice.");
                    else if (used.TryGetValue(word, out var other))
                        problems.Add($"The bridge of {species} to “{calendar}”: “{name}” and “{other}” are reached on the same word “{word}”.");
                    else
                    {
                        words[name] = word;
                        used[word] = name;
                    }
                }
                entries.Add(new Entry(species, calendar, words));
            }
            return new PhenologyBridge(entries, problems);
        }

        /// <summary>
        /// The bridge to that calendar for that species; the calendar's only bridge when the species is not said or has none
        /// of its own; null when the model has none.
        /// </summary>
        public Entry For(string calendar, string species)
        {
            var toCalendar = Entries.Where(e => string.Equals(e.Calendar, calendar, StringComparison.OrdinalIgnoreCase)).ToList();
            return toCalendar.FirstOrDefault(e => string.Equals(e.Species, (species ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
                   ?? (toCalendar.Count == 1 ? toCalendar[0] : null);
        }

        /// <summary>The calendar with the model's word on each stage it reaches; unchanged when the model has no bridge to it.</summary>
        public StageCalendarRegistry.Calendar Bind(StageCalendarRegistry.Calendar calendar, string species)
        {
            if (calendar == null || For(calendar.Name, species) is not { } entry) return calendar;
            return calendar with
            {
                Stages = calendar.Stages.Select(s => s with { Phenology = entry.Words.TryGetValue(s.Name, out var word) ? word : "" }).ToList(),
            };
        }

        /// <summary>What is wrong against the registry: a calendar it does not have, a stage the calendar does not have.</summary>
        public IEnumerable<string> Checked(StageCalendarRegistry registry)
        {
            foreach (var problem in Problems) yield return problem;
            foreach (var group in Entries.GroupBy(e => (Species: e.Species.ToLowerInvariant(), Calendar: e.Calendar.ToLowerInvariant())).Where(g => g.Count() > 1))
                yield return $"The model bridges {group.First().Species} to “{group.First().Calendar}” twice.";
            foreach (var entry in Entries)
            {
                var calendar = registry.Of(entry.Calendar);
                if (calendar == null)
                {
                    yield return $"The model bridges {entry.Species} to the calendar “{entry.Calendar}”, which {StageCalendarRegistry.FileName} does not have.";
                    continue;
                }
                foreach (var stage in entry.Words.Keys.Where(s => calendar.Named(s) == null))
                    yield return $"The bridge of {entry.Species} to “{entry.Calendar}” names the stage “{stage}”, which the calendar does not have.";
            }
        }
    }
}
