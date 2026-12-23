using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Mosaic.Registry
{
    /// <summary>
    /// The form of the registry's lists (<c>categories.txt</c>, <c>species.txt</c>), that of <c>moments.txt</c> and
    /// <c>formats/</c>: a first line <c>contract &lt;name&gt; &lt;version&gt;</c>, then one line per entry — a keyword, a
    /// name, <c>key value</c> pairs, a text between quotes —, what is in an entry indented under it, <c>#</c> a comment.
    /// A name or a value with spaces is said between quotes.
    /// </summary>
    public static class RegistryText
    {
        public sealed record Token(string Text, bool Quoted);

        /// <summary>A line of the file: its number, its indent, its words.</summary>
        public sealed record Line(string File, int Number, int Indent, IReadOnlyList<Token> Tokens)
        {
            public string Keyword => Tokens[0].Text;

            /// <summary>The name said after the keyword; empty when there is none.</summary>
            public string Name => Tokens.Count > 1 ? Tokens[1].Text.Trim() : "";

            /// <summary>Where the line is, for a message.</summary>
            public string Where => $"{File}, line {Number}";

            /// <summary>The value said after a key (<c>colour #7FB3D5</c>); empty when the line does not say it.</summary>
            public string Value(string key)
            {
                for (int i = 2; i + 1 < Tokens.Count; i++)
                    if (!Tokens[i].Quoted && Tokens[i].Text == key) return Tokens[i + 1].Text.Trim();
                return "";
            }

            /// <summary>The text between quotes said after the name, and not as the value of a key: its description.</summary>
            public string Text(params string[] keys)
            {
                var text = "";
                for (int i = 2; i < Tokens.Count; i++)
                {
                    if (!Tokens[i].Quoted && keys.Contains(Tokens[i].Text)) { i++; continue; }
                    if (Tokens[i].Quoted) text = Tokens[i].Text.Trim();
                }
                return text;
            }
        }

        private static readonly Regex Words = new("\"(?<text>[^\"]*)\"|(?<word>[^\\s\"]+)");

        /// <summary>
        /// The entries of a file of that contract (<c>categories 1</c>): a file that does not begin with it, or says another
        /// version, is refused.
        /// </summary>
        public static IEnumerable<Line> Read(string path, string contract)
        {
            var file = Path.GetFileName(path);
            bool contracted = false;
            var lines = File.ReadAllLines(path);
            for (int n = 0; n < lines.Length; n++)
            {
                var text = lines[n].Trim();
                if (text.Length == 0 || text.StartsWith("#")) continue;
                var tokens = Words.Matches(text)
                    .Select(m => m.Groups["text"].Success ? new Token(m.Groups["text"].Value, true) : new Token(m.Groups["word"].Value, false))
                    .ToList();
                if (!contracted)
                {
                    var said = string.Join(" ", tokens.Select(t => t.Text));
                    if (tokens.Count != 3 || tokens[0].Text != "contract")
                        throw new InvalidDataException($"{file}, line {n + 1}: the file must begin with “contract {contract}”.");
                    if (said != "contract " + contract)
                        throw new InvalidDataException($"{file}, line {n + 1}: “{said}” is not known; this platform reads “contract {contract}”.");
                    contracted = true;
                    continue;
                }
                yield return new Line(file, n + 1, lines[n].Length - lines[n].TrimStart().Length, tokens);
            }
            if (!contracted) throw new InvalidDataException($"{file}: no “contract {contract}” line.");
        }

        /// <summary>A text between quotes (a quote in it becomes an apostrophe).</summary>
        public static string Quoted(string text) => "\"" + (text ?? "").Replace("\"", "'") + "\"";

        /// <summary>A name, bare when it can be, between quotes otherwise.</summary>
        public static string Name(string name) =>
            !string.IsNullOrEmpty(name) && name.All(c => !char.IsWhiteSpace(c) && c != '"' && c != '#') ? name : Quoted(name);

        /// <summary>The comment a file begins with, to write it again; null when it has none.</summary>
        public static IReadOnlyList<string> Header(string path)
        {
            if (!File.Exists(path)) return null;
            var header = File.ReadLines(path).TakeWhile(l => l.TrimStart().StartsWith("#") || l.Trim().Length == 0)
                             .Where(l => l.Trim().Length > 0).ToList();
            return header.Count > 0 ? header : null;
        }

        /// <summary>A file written: its comment, its contract, its entries; UTF-8 without a mark, one line feed per line.</summary>
        public static void Write(string path, IEnumerable<string> header, string contract, string body)
        {
            var text = new StringBuilder();
            foreach (var line in header) text.Append(line).Append('\n');
            text.Append("contract ").Append(contract).Append('\n').Append(body);
            Mosaic.Project.SafeFile.WriteBytes(path, new UTF8Encoding(false).GetBytes(text.ToString()));
        }

        /// <summary>
        /// The folder of the platform's registry: the sources' (<c>Code/mosaic-platform/Registry</c>) when MOSAIC runs beside
        /// them, so that an edit is read — and kept — without a rebuild; else the one shipped beside the executable.
        /// </summary>
        public static string Folder => SourceFolder.Value ?? Path.Combine(AppContext.BaseDirectory, "registry");

        private static readonly Lazy<string> SourceFolder = new(() =>
        {
            for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
            {
                var candidate = Path.Combine(folder.FullName, "Code", "mosaic-platform", "Registry");
                if (Directory.Exists(candidate)) return candidate;
            }
            return null;
        });
    }
}
