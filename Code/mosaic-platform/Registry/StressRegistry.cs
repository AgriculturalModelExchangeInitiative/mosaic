using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Mosaic.Registry
{
    /// <summary>
    /// The stresses a model may lift (<c>registry/stresses.txt</c>, contract <c>stresses 1</c>): their names, and what
    /// each keeps non-limiting. The registry lists; a model says which it lifts and by which variable of its step
    /// (<c>&lt;lifts&gt;</c> of its .model.xml), and adds there a stress only it has — never under a name of this list.
    /// </summary>
    public static class StressRegistry
    {
        public const string FileName = "stresses.txt";
        public const string Contract = "stresses 1";

        /// <summary>A stress: its name, and what lifting it keeps non-limiting.</summary>
        public sealed record Stress(string Name, string Definition);

        public static string Shipped => Path.Combine(RegistryText.Folder, FileName);

        /// <summary>The stresses the platform knows, in the file's order; none when the file is missing.</summary>
        public static IReadOnlyList<Stress> Platform => File.Exists(Shipped) ? Load(Shipped) : Array.Empty<Stress>();

        public static IReadOnlyList<Stress> Load(string path) =>
            RegistryText.Read(path, Contract)
                .Where(l => l.Keyword == "stress" && l.Name.Length > 0)
                .Select(l => new Stress(l.Name, l.Text()))
                .GroupBy(s => s.Name, StringComparer.Ordinal).Select(g => g.First())
                .ToList();

        /// <summary>
        /// What is wrong with the stresses a model says it lifts: a name the registry does not list and the model does not
        /// add; a name of the registry the model adds again (it would say another thing under the same word); an added
        /// stress without its definition.
        /// </summary>
        public static IEnumerable<string> Refusals(IEnumerable<Mosaic.Orchestration.StressLift> lifts)
        {
            var known = Platform;
            var names = string.Join(", ", known.Select(s => s.Name));
            foreach (var lift in lifts)
            {
                bool listed = known.Any(s => s.Name == lift.Stress);
                if (lift.Added && listed)
                    yield return $"<lifts stress=\"{lift.Stress}\" added=\"true\">: “{lift.Stress}” is a stress of the registry ({FileName}); "
                                 + "lift it by its name alone, or add yours under another name.";
                else if (!lift.Added && !listed)
                    yield return $"<lifts stress=\"{lift.Stress}\">: the registry lists no such stress ({(names.Length == 0 ? "none" : names)}); "
                                 + "a stress only the model has is added: added=\"true\" definition=\"what it keeps non-limiting\".";
                else if (lift.Added && lift.Definition.Length == 0)
                    yield return $"<lifts stress=\"{lift.Stress}\" added=\"true\"> says no definition (definition=\"…\"): what lifting it keeps non-limiting.";
            }
        }
    }
}
