using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Mosaic.Project
{
    /// <summary>
    /// Writing a file without ever leaving it half written: into <c>name.tmp</c> beside it, then swapped in, the
    /// previous version kept as <c>name.bak</c>. A crash, a full disk or a locked file mid-write leaves the old file as
    /// it was.
    ///
    /// <para><b>Several files at once</b> (<see cref="Begin"/>): each is written to its .tmp, and only when all are is
    /// any of them swapped in — the registry's files and the project's selection go together, or not at all.</para>
    /// </summary>
    public static class SafeFile
    {
        public const string TempExtension = ".tmp";
        public const string BackupExtension = ".bak";

        [ThreadStatic] private static Transaction _current;

        /// <summary>The file written by <paramref name="write"/>, safely; inside a transaction, swapped in at its commit.</summary>
        public static void Write(string path, Action<Stream> write)
        {
            var full = Path.GetFullPath(path);
            var folder = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

            var temp = full + TempExtension;
            try
            {
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                    write(stream);
            }
            catch
            {
                TryDelete(temp);
                throw;
            }

            if (_current != null) _current.Stage(temp, full);
            else Swap(temp, full);
        }

        public static void Save(XDocument document, string path, SaveOptions options = SaveOptions.None) =>
            Write(path, stream => document.Save(stream, options));

        public static void WriteBytes(string path, byte[] bytes) => Write(path, stream => stream.Write(bytes, 0, bytes.Length));

        /// <summary>The written .tmp in place of the file, the file kept as .bak.</summary>
        private static void Swap(string temp, string path)
        {
            if (!File.Exists(path))
            {
                File.Move(temp, path);
                return;
            }

            try
            {
                File.Replace(temp, path, path + BackupExtension, ignoreMetadataErrors: true);
            }
            catch (Exception e) when (e is IOException or PlatformNotSupportedException or UnauthorizedAccessException)
            {
                // a volume that does not replace (some network shares): the same steps, one by one
                File.Copy(path, path + BackupExtension, overwrite: true);
                File.Copy(temp, path, overwrite: true);
                TryDelete(temp);
            }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (Exception) { }
        }

        /// <summary>Files written from now on are swapped in together, at <see cref="Transaction.Commit"/>; none if it is not reached.</summary>
        public static Transaction Begin() => _current = new Transaction(_current);

        public sealed class Transaction : IDisposable
        {
            private readonly Transaction _outer;
            private readonly List<(string Temp, string Path)> _staged = new();
            private bool _done;

            internal Transaction(Transaction outer) => _outer = outer;

            internal void Stage(string temp, string path)
            {
                _staged.RemoveAll(s => string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase));
                _staged.Add((temp, path));
            }

            /// <summary>
            /// Every staged file swapped in — or, inside another transaction, handed to it: they are swapped in with its
            /// own. A swap that fails stops there and says which: the others before it are in.
            /// </summary>
            public void Commit()
            {
                _done = true;
                _current = _outer;
                if (_outer != null)
                {
                    foreach (var (temp, path) in _staged) _outer.Stage(temp, path);
                    return;
                }

                foreach (var (temp, path) in _staged)
                {
                    try { Swap(temp, path); }
                    catch (Exception e)
                    {
                        foreach (var (rest, _) in _staged.SkipWhile(s => s.Temp != temp)) TryDelete(rest);
                        throw new IOException($"{Path.GetFileName(path)} could not be replaced: {e.Message}", e);
                    }
                }
            }

            public void Dispose()
            {
                if (_done) return;
                _done = true;
                _current = _outer;
                foreach (var (temp, _) in _staged) TryDelete(temp);
            }
        }
    }

    /// <summary>
    /// What a file holds that the code writing it back does not know — a comment, an attribute or an element added by
    /// hand, a field the model no longer reads — carried into the new version rather than dropped.
    /// </summary>
    public static class XmlCarry
    {
        /// <summary>
        /// Into <paramref name="written"/>, from <paramref name="previous"/>: for each item (matched by <paramref name="key"/>),
        /// the attributes and child elements whose names the writer does not know, and the comments just before it or
        /// inside it; at the root, the elements and comments the new root does not have. True when anything was carried.
        /// </summary>
        public static bool Carry(XElement written, XElement previous, string itemName, Func<XElement, string> key,
                                 ISet<string> knownAttributes, ISet<string> knownChildren, ISet<string> knownRootChildren)
        {
            if (written == null || previous == null) return false;
            bool carried = false;
            var news = written.Elements(itemName).GroupBy(key).ToDictionary(g => g.Key ?? "", g => g.First());
            var newComments = new HashSet<string>(written.DescendantNodes().OfType<XComment>().Select(c => c.Value.Trim()));
            // the header the writer puts first is its own: an older wording of it is not carried
            if (written.FirstNode is XComment && previous.FirstNode is XComment header) newComments.Add(header.Value.Trim());

            foreach (var old in previous.Elements(itemName))
            {
                if (!news.TryGetValue(key(old) ?? "", out var now)) continue;   // removed: nothing of it is kept

                foreach (var attribute in old.Attributes().Where(a => !a.IsNamespaceDeclaration && !knownAttributes.Contains(a.Name.LocalName)))
                    if (now.Attribute(attribute.Name) == null) { now.SetAttributeValue(attribute.Name, attribute.Value); carried = true; }

                foreach (var child in old.Elements().Where(c => !knownChildren.Contains(c.Name.LocalName)))
                    if (!now.Elements(child.Name).Any()) { now.Add(new XElement(child)); carried = true; }

                foreach (var comment in old.Nodes().OfType<XComment>().Where(c => !newComments.Contains(c.Value.Trim())))
                {
                    now.AddFirst(new XComment(comment));
                    newComments.Add(comment.Value.Trim());
                    carried = true;
                }

                // the comments that stood just before it, kept just before it
                var before = new List<XComment>();
                for (var node = old.PreviousNode; node is XComment comment; node = node.PreviousNode) before.Insert(0, comment);
                foreach (var comment in before.Where(c => !newComments.Contains(c.Value.Trim())))
                {
                    now.AddBeforeSelf(new XComment(comment));
                    newComments.Add(comment.Value.Trim());
                    carried = true;
                }
            }

            // at the root: what is neither an item nor known, and the comments not placed yet
            foreach (var element in previous.Elements().Where(e => e.Name.LocalName != itemName && !knownRootChildren.Contains(e.Name.LocalName)))
                if (!written.Elements(element.Name).Any()) { written.Add(new XElement(element)); carried = true; }
            foreach (var comment in previous.Nodes().OfType<XComment>().Where(c => !newComments.Contains(c.Value.Trim())))
            {
                written.Add(new XComment(comment));
                newComments.Add(comment.Value.Trim());
                carried = true;
            }

            return carried;
        }

        /// <summary>The previous version of a file, when there is one and it reads; null otherwise.</summary>
        public static XDocument Previous(string path)
        {
            try { return File.Exists(path) ? XDocument.Load(path) : null; }
            catch (Exception) { return null; }
        }
    }
}
