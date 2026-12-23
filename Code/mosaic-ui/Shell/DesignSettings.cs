using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Mosaic.Ui
{
    /// <summary>
    /// What MOSAIC remembers of the person using it, beside the recent projects: whether they build the model or
    /// use it.
    ///
    /// <para><b>The modeler's mode</b> shows the model's insides — components, the order of the step, groups, packages,
    /// the kiosk, the options, the messages. A biologist sees the project, the runs and the results. Unless chosen, it
    /// is on when MOSAIC runs from the repository (its sources are found), off when installed.</para>
    /// </summary>
    public static class DesignSettings
    {
        private static string Store => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MOSAIC", "settings.json");

        private static Dictionary<string, JsonElement> _values;

        private static Dictionary<string, JsonElement> Values
        {
            get
            {
                if (_values != null) return _values;
                try
                {
                    _values = File.Exists(Store)
                        ? JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(Store)) ?? new()
                        : new();
                }
                catch (Exception)
                {
                    _values = new();
                }
                return _values;
            }
        }

        /// <summary>The modeler's mode, as chosen — or, never chosen, <paramref name="fromSources"/>. A choice made when it
        /// was called the developer's mode (<c>developerMode</c>, before 11 Dec. 2026) still counts.</summary>
        public static bool ModelerMode(bool fromSources) =>
            (Values.TryGetValue("modelerMode", out var value) || Values.TryGetValue("developerMode", out value))
            && value.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? value.GetBoolean()
                : fromSources;

        public static void SetModelerMode(bool on)
        {
            Values["modelerMode"] = JsonSerializer.SerializeToElement(on);
            Write();
        }

        /// <summary>
        /// The modeller's library (<see cref="Mosaic.Registry.ModelLibrary"/>): its folder as chosen,
        /// else the proposed one, Documents\MOSAIC\Library. Empty when the modeller chose none.
        /// </summary>
        public static string Library =>
            Values.TryGetValue("library", out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? ""
                : Mosaic.Registry.ModelLibrary.Proposed;

        public static void SetLibrary(string folder)
        {
            Values["library"] = JsonSerializer.SerializeToElement(folder ?? "");
            Write();
        }

        private static void Write()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Store)!);
                File.WriteAllText(Store, JsonSerializer.Serialize(Values, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception)
            {
                // not remembered: chosen again next time
            }
        }

        /// <summary>The mode now — what the screens that change with it read.</summary>
        public static bool Modeler { get; set; } = true;
    }
}
