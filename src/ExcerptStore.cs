using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

namespace FloatLeaf
{
    internal sealed class ExcerptStore
    {
        internal sealed class BookGroup
        {
            internal string BookPath, Title;
            internal List<Entry> Entries;
        }

        internal sealed class Entry
        {
            public string ChapterTitle { get; internal set; }
            public string Text { get; internal set; }
            internal int ChapterIndex = -1, ParagraphIndex = -1, Offset = -1;
        }

        private readonly string storagePath;

        internal ExcerptStore()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!String.IsNullOrEmpty(local)) storagePath = Path.Combine(local, "FloatLeaf", "excerpts.xml");
        }

        internal ExcerptStore(string storagePath)
        {
            this.storagePath = Path.GetFullPath(storagePath);
        }

        internal List<BookGroup> Read()
        {
            return ReadDocument().Elements("book").Select(book => new BookGroup {
                BookPath = (string)book.Attribute("path"),
                Title = (string)book.Attribute("title"),
                Entries = book.Elements("excerpt").Select(excerpt => new Entry {
                    ChapterTitle = (string)excerpt.Attribute("chapter"),
                    Text = excerpt.Value,
                    ChapterIndex = ReadIndex(excerpt, "chapterIndex"),
                    ParagraphIndex = ReadIndex(excerpt, "paragraph"),
                    Offset = ReadIndex(excerpt, "offset")
                }).ToList()
            }).ToList();
        }

        private static int ReadIndex(XElement item, string name)
        {
            int index;
            return Int32.TryParse((string)item.Attribute(name), NumberStyles.None, CultureInfo.InvariantCulture, out index)
                ? index : -1;
        }

        internal void Add(string bookPath, string bookTitle, string chapterTitle, string text,
            int chapterIndex = -1, int paragraphIndex = -1, int offset = -1)
        {
            if (String.IsNullOrWhiteSpace(text)) throw new ArgumentException("Empty excerpt.", "text");
            var entry = new XElement("excerpt", new XAttribute("chapter", chapterTitle), text);
            if (chapterIndex != -1 || paragraphIndex != -1 || offset != -1) {
                if (chapterIndex < 0 || paragraphIndex < 0 || offset < 0)
                    throw new ArgumentOutOfRangeException("offset", "An excerpt location must contain all three coordinates.");
                entry.SetAttributeValue("chapterIndex", chapterIndex);
                entry.SetAttributeValue("paragraph", paragraphIndex);
                entry.SetAttributeValue("offset", offset);
            }
            string key = bookPath == null ? null : Path.GetFullPath(bookPath);
            using (var gate = new Mutex(false, @"Local\FloatLeaf.Excerpts"))
            {
                try {
                    if (!gate.WaitOne(600))
                        throw new IOException(ReaderText.Get("摘抄本正在使用，请稍后重试。", "The notebook is busy. Try again shortly."));
                }
                catch (AbandonedMutexException) { /* The previous writer exited. */ }
                try
                {
                    XElement root = ReadDocument();
                    XElement group = root.Elements("book").FirstOrDefault(book =>
                        String.Equals((string)book.Attribute("path"), key, StringComparison.OrdinalIgnoreCase));
                    if (group == null) {
                        group = new XElement("book");
                        group.SetAttributeValue("path", key);
                    }
                    else group.Remove();

                    group.SetAttributeValue("title", bookTitle);
                    group.AddFirst(entry);
                    root.AddFirst(group);
                    WriteDocument(root);
                }
                finally { gate.ReleaseMutex(); }
            }
        }

        private XElement ReadDocument()
        {
            if (storagePath == null)
                throw new IOException(ReaderText.Get("找不到本地应用数据目录。", "The local application data folder is unavailable."));
            var options = new XmlReaderSettings { XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit };
            try
            {
                using (var input = new FileStream(storagePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                using (var reader = XmlReader.Create(input, options))
                {
                    XElement root = XElement.Load(reader);
                    if (root.Name != "excerpts")
                        throw new InvalidDataException(ReaderText.Get("无法识别摘抄本格式。", "Unrecognized notebook format."));
                    return root;
                }
            }
            catch (FileNotFoundException) { return new XElement("excerpts"); }
            catch (DirectoryNotFoundException) { return new XElement("excerpts"); }
        }

        private void WriteDocument(XElement root)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(storagePath));
            string temp = storagePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    var options = new XmlWriterSettings { Indent = true, NewLineHandling = NewLineHandling.Entitize };
                    using (var writer = XmlWriter.Create(output, options)) root.Save(writer);
                    output.Flush(true);
                }
                if (File.Exists(storagePath)) File.Replace(temp, storagePath, null);
                else File.Move(temp, storagePath);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
