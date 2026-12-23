using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Mosaic.Components
{
    /// <summary>
    /// The kiosk key a package's variable most likely is. A proposal, to be confirmed on screen —
    /// never a decision.
    ///
    /// <para><b>Matched by name, letters and digits only</b>: <c>cumulTT</c> is
    /// <c>thermal_time.cumul_tt</c>. Several keys can end the same way — <c>leaf_number</c> lives under
    /// phenology and under shoot — and the one under the package's own domain wins. No key at all
    /// means a NEW variable, named under that domain: variables emerge from the components that declare
    /// them.</para>
    /// </summary>
    public static class KioskKeys
    {
        public static (string Key, bool Known) Propose(string variable, string domain, IEnumerable<string> known)
        {
            var wanted = Flat(variable);
            var candidates = known.Where(k => Flat(Last(k)) == wanted).OrderBy(k => k, StringComparer.Ordinal).ToList();

            if (candidates.Count == 1) return (candidates[0], true);
            if (candidates.Count > 1)
            {
                var home = Flat(domain);
                var preferred = candidates.FirstOrDefault(k => Flat(First(k)) == home)
                                ?? candidates.FirstOrDefault(k => home.Contains(Flat(First(k))) || Flat(First(k)).Contains(home));
                return (preferred ?? candidates[0], true);
            }

            return ($"{Snake(domain)}.{Snake(variable)}", false);
        }

        /// <summary><c>ThermalTime</c> → <c>thermal_time</c>, <c>cumulTT</c> → <c>cumul_tt</c>.</summary>
        public static string Snake(string name) =>
            Regex.Replace(name ?? "", @"(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", "_").ToLowerInvariant();

        private static string Flat(string text) =>
            new string((text ?? "").Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

        private static string Last(string key) => key.Contains('.') ? key.Substring(key.LastIndexOf('.') + 1) : key;
        private static string First(string key) => key.Contains('.') ? key.Substring(0, key.IndexOf('.')) : "";
    }
}
