using System;
using System.Collections.Generic;
using System.Linq;
using Mosaic.Registry;

namespace Mosaic.Ui
{
    /// <summary>
    /// The variants of a process, read from the registry as it is: two components are variants of each other when they
    /// write a same key — the kiosk takes one writer per key, so choosing one puts the other out. A variant written as
    /// several components (“LeafArea.MaizeV2.*”, “*.ArbitratedFirst”) is a family: the name says how to go from one
    /// to the other — one word replaced, or a last word added or taken off — and the same goes for its other components.
    /// </summary>
    public static class ComponentVariants
    {
        public const string AllSpecies = "All species";

        /// <summary>All species, then each species of the registry of the species, by its label (“Wheat”, “Maize”).</summary>
        public static IReadOnlyList<string> SpeciesChoices =>
            new[] { AllSpecies }.Concat(ComponentBench.Species.Crops.Select(Label)).ToList();

        private static string Label(SpeciesRegistry.Crop crop) =>
            crop.Label.Length == 0 ? crop.Name : char.ToUpper(crop.Label[0]) + crop.Label[1..];

        /// <summary>The species a component's name says — a species' name (“Wheat…”, “Maize…”) among its words — or null for all.</summary>
        public static string SpeciesOf(string component)
        {
            foreach (var word in (component ?? "").Split('.'))
                foreach (var crop in ComponentBench.Species.Crops)
                    if (word.StartsWith(crop.Name, StringComparison.Ordinal)) return Label(crop);
            return null;
        }

        /// <summary>The project's species, from its components: the one they name, else all.</summary>
        public static string ProjectSpecies(IEnumerable<string> active)
        {
            var named = active.Select(SpeciesOf).Where(s => s != null).Distinct().ToList();
            return named.Count == 1 ? named[0] : AllSpecies;
        }

        public static bool Fits(string component, string species) =>
            species == AllSpecies || SpeciesOf(component) is not { } own || own == species;

        /// <summary>Two components writing a same key: one only can run.</summary>
        public static bool Rivals(ComponentDeclaration a, ComponentDeclaration b) =>
            a != null && b != null && a.Name != b.Name && a.Outputs.Intersect(b.Outputs, StringComparer.Ordinal).Any();

        /// <summary>A change the family proposes: <see cref="Off"/> put out, <see cref="On"/> put in; ticked or only offered.</summary>
        public sealed record Change(string Off, string On, bool Ticked, string Why);

        /// <summary>
        /// What else changes when <paramref name="from"/> gives way to <paramref name="to"/>: the active components the same
        /// renaming turns into one of their variants, ticked; the new variant's components that replace nothing and
        /// whose keys nobody writes yet, or whose counterpart the click put out (<paramref name="putOut"/>), ticked; when a last word is taken off, the old variant's components left without
        /// a counterpart, offered only. Nothing when the two names are not one renaming apart.
        /// </summary>
        public static List<Change> Family(string from, string to, IReadOnlyList<ComponentDeclaration> registry,
                                          IReadOnlyCollection<string> active, string species, IEnumerable<string> putOut = null)
        {
            var out_ = new HashSet<string>(putOut ?? Enumerable.Empty<string>(), StringComparer.Ordinal) { from };
            var changes = new List<Change>();
            var rename = Renaming(from, to);
            if (rename == null) return changes;

            var byName = registry.GroupBy(m => m.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var now = new HashSet<string>(active, StringComparer.Ordinal) { to };
            now.Remove(from);

            // the others the same renaming turns into their variant
            foreach (var name in now.ToList())
            {
                if (name == to || rename.Apply(name) is not { } other || now.Contains(other)) continue;
                if (!byName.TryGetValue(other, out var variant) || !Fits(other, species)) continue;
                if (!Rivals(byName.GetValueOrDefault(name), variant)) continue;
                changes.Add(new Change(name, other, true, "same variant"));
            }
            foreach (var change in changes) { now.Remove(change.Off); now.Add(change.On); }

            // the new variant's other components, nothing active writing their keys: those of its own, and those whose
            // counterpart the project ran before the click — put out with it (“MaizeV2.State” writes what both
            // “Maize.PotentialGrowth” and “Maize.State” wrote, “MaizeV2.PotentialGrowth” goes with it)
            if (rename.Added != null)
                foreach (var component in registry.Where(m => !now.Contains(m.Name) && rename.Carries(m.Name, rename.Added) && Fits(m.Name, species)))
                {
                    var counterpart = rename.Undo(component.Name);
                    bool own = counterpart == null || !byName.ContainsKey(counterpart);
                    if (!own && !out_.Contains(counterpart)) continue;
                    if (now.Any(n => Rivals(byName.GetValueOrDefault(n), component))) continue;
                    changes.Add(new Change(null, component.Name, true, own ? "the variant's own" : $"in place of “{counterpart}”"));
                    now.Add(component.Name);
                }

            // a last word taken off: the old variant's components with no counterpart; ticked when no component left reads
            // what they write — the variant's own plumbing — offered only when another still reads it
            if (rename.Removed != null && rename.Added == null)
            {
                var leaving = now.Where(n => rename.Carries(n, rename.Removed) && n != to
                                             && (rename.Apply(n) is not { } back || !byName.ContainsKey(back))).ToList();
                var read = now.Except(leaving).Select(byName.GetValueOrDefault).Where(m => m != null)
                              .SelectMany(m => m.Inputs.Select(i => i.Key)).Where(k => !string.IsNullOrWhiteSpace(k))
                              .ToHashSet(StringComparer.Ordinal);
                foreach (var name in leaving)
                {
                    bool unread = byName.TryGetValue(name, out var component) && !component.Outputs.Any(read.Contains);
                    changes.Add(new Change(name, null, unread, unread ? "the old variant's own, no longer read" : "still read by other components"));
                }
            }

            return changes;
        }

        /// <summary>How one name becomes the other: one word replaced, a last word added, or a last word taken off.</summary>
        private sealed class Rename
        {
            public string Removed, Added;
            public bool Last;   // the word is the last one: added at the end, or taken from it

            public string Apply(string name)
            {
                var words = name.Split('.');
                if (Last && Removed == null) return name + "." + Added;
                if (Last && Added == null)
                    return words.Length > 1 && words[^1] == Removed ? string.Join(".", words[..^1]) : null;
                int at = Array.IndexOf(words, Removed);
                if (at < 0) return null;
                words[at] = Added;
                return string.Join(".", words);
            }

            public string Undo(string name)
            {
                var words = name.Split('.');
                if (Last && Removed == null)
                    return words.Length > 1 && words[^1] == Added ? string.Join(".", words[..^1]) : null;
                if (Last && Added == null) return name + "." + Removed;
                int at = Array.IndexOf(words, Added);
                if (at < 0) return null;
                words[at] = Removed;
                return string.Join(".", words);
            }

            /// <summary>Whether a name carries the word where the renaming puts it: last, or anywhere.</summary>
            public bool Carries(string name, string word)
            {
                var words = name.Split('.');
                return Last ? words.Length > 1 && words[^1] == word : words.Contains(word);
            }
        }

        private static Rename Renaming(string from, string to)
        {
            var f = (from ?? "").Split('.');
            var t = (to ?? "").Split('.');
            if (f.Length == t.Length)
            {
                var differ = Enumerable.Range(0, f.Length).Where(i => f[i] != t[i]).ToList();
                return differ.Count == 1 ? new Rename { Removed = f[differ[0]], Added = t[differ[0]] } : null;
            }
            if (t.Length == f.Length + 1 && t[..^1].SequenceEqual(f)) return new Rename { Added = t[^1], Last = true };
            if (f.Length == t.Length + 1 && f[..^1].SequenceEqual(t)) return new Rename { Removed = f[^1], Last = true };
            return null;
        }
    }
}
