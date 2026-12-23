using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace Mosaic.Project
{
    /// <summary>
    /// A crop library (<c>&lt;name&gt;.crop.json</c>, contract <c>crop 1</c>): parameter sets (the species' parameters)
    /// and varieties (the genotypic parameters), each by name, with a comment and its values. An experiment document
    /// names the libraries it takes them from (<c>crops</c>); several documents can share one.
    /// </summary>
    public static class CropLibrary
    {
        public const string Contract = "crop 1";
        public const string Extension = ".crop.json";

        /// <summary>Adds the library's parameter sets and varieties to those lists; a name already there is refused.</summary>
        public static void Read(string path, List<CropParameterItem> parameterSets, List<CropParameterItem> varieties) =>
            Read(ExperimentDocument.Parse(path, Contract), path, parameterSets, varieties);

        /// <summary>The same, of a library already parsed; its comment is returned.</summary>
        internal static string Read(JsonObject root, string path, List<CropParameterItem> parameterSets, List<CropParameterItem> varieties)
        {
            var file = Path.GetFileName(path);
            ExperimentDocument.Known(root, file, "contract", "comment", "parameterSets", "varieties");
            Add(root, "parameterSets", file, path, parameterSets);
            Add(root, "varieties", file, path, varieties);
            return ExperimentDocument.Text(root["comment"]) ?? "";
        }

        private static void Add(JsonObject root, string section, string file, string path, List<CropParameterItem> into)
        {
            if (root[section] == null) return;
            if (root[section] is not JsonObject items) throw new FormatException($"{file}: “{section}” is an object of named items.");
            foreach (var (name, node) in items)
            {
                var where = $"{file}: {section}.{name}";
                if (node is not JsonObject o) throw new FormatException($"{where}: an object was expected.");
                ExperimentDocument.Known(o, where, "comment", "parameters");
                if (into.Any(i => i.Name == name)) throw new FormatException($"{where}: a {section[..^1]} of that name is already read.");
                var item = new CropParameterItem(name) { Library = path };
                if (o["comment"] != null) item.Comments = ExperimentDocument.Text(o["comment"]);
                var values = new SerializableDictionary<string, double>();
                foreach (var (key, value) in o["parameters"] as JsonObject ?? new JsonObject())
                    values[key] = (double)DocumentFields.Convert(value, typeof(double), $"{where}: {key}");
                item.ParamValue = values;
                into.Add(item);
            }
        }

        /// <summary>The library that holds those parameter sets and varieties.</summary>
        internal static JsonObject Document(string comment, IEnumerable<CropParameterItem> parameterSets, IEnumerable<CropParameterItem> varieties)
        {
            var root = new JsonObject { ["contract"] = Contract };
            if (!string.IsNullOrWhiteSpace(comment)) root["comment"] = DocumentFields.Lines(comment);
            root["parameterSets"] = Section(parameterSets);
            root["varieties"] = Section(varieties);
            return root;
        }

        private static JsonObject Section(IEnumerable<CropParameterItem> items)
        {
            var o = new JsonObject();
            foreach (var item in items)
            {
                var entry = new JsonObject();
                if (!string.IsNullOrWhiteSpace(item.Comments)) entry["comment"] = DocumentFields.Lines(item.Comments);
                var values = new JsonObject();
                foreach (var (key, value) in item.ParamValue) values[key] = value;
                entry["parameters"] = values;
                if (o.ContainsKey(item.Name)) throw new InvalidOperationException($"Two items are named “{item.Name}”.");
                o[item.Name] = entry;
            }
            return o;
        }
    }
}
