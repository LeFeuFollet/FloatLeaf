using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FloatLeaf
{
    internal sealed class ExcerptLocation
    {
        internal readonly int Chapter, Paragraph, Offset, Length, EndParagraph, EndOffset;

        private ExcerptLocation(int chapter, int paragraph, int offset, string[] lines)
        {
            Chapter = chapter;
            Paragraph = paragraph;
            Offset = offset;
            Length = lines[0].Length;
            EndParagraph = paragraph + lines.Length - 1;
            EndOffset = lines.Length == 1 ? offset + Length : lines[lines.Length - 1].Length;
        }

        internal static ExcerptLocation Find(EpubBook book, ExcerptStore.Entry entry)
        {
            if (String.IsNullOrWhiteSpace(entry.Text)) return null;
            string[] lines = entry.Text.Trim('\r', '\n').Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            int saved = entry.ChapterIndex;
            if (saved >= 0 && saved < book.Chapters.Count && SameTitle(book, saved, entry.ChapterTitle) &&
                MatchesAt(book.Chapters[saved].Paragraphs, entry.ParagraphIndex, entry.Offset, lines))
                return new ExcerptLocation(saved, entry.ParagraphIndex, entry.Offset, lines);

            // Older entries contain a chapter title and text only. A repeated
            // passage cannot be distinguished unless its saved position checks out.
            var all = Enumerable.Range(0, book.Chapters.Count);
            var named = all.Where(c => SameTitle(book, c, entry.ChapterTitle)).ToList();
            IEnumerable<int> chapters = named.Count == 0 ? all : named;
            var matches = chapters.SelectMany(c => FindInChapter(book.Chapters[c].Paragraphs, c, lines)).Take(2).ToList();
            return matches.Count == 1 ? matches[0] : null;
        }

        private static bool SameTitle(EpubBook book, int chapter, string saved)
        {
            string current = book.Chapters[chapter].Title;
            if (current == saved) return true;
            // The reader supplies localized labels for untitled chapters.
            string number = (chapter + 1).ToString(CultureInfo.InvariantCulture);
            string chinese = "第 " + number + " 节", english = "Section " + number;
            return (current == chinese && saved == english) || (current == english && saved == chinese);
        }

        private static IEnumerable<ExcerptLocation> FindInChapter(List<string> paragraphs, int chapter, string[] lines)
        {
            for (int p = 0; p <= paragraphs.Count - lines.Length; p++) {
                string text = paragraphs[p];
                if (lines.Length > 1) {
                    // A selection crossing a paragraph break must include the
                    // entire suffix of its first paragraph.
                    int start = text.Length - lines[0].Length;
                    if (MatchesAt(paragraphs, p, start, lines))
                        yield return new ExcerptLocation(chapter, p, start, lines);
                } else {
                    int offset = text.IndexOf(lines[0], StringComparison.Ordinal);
                    while (offset >= 0) {
                        yield return new ExcerptLocation(chapter, p, offset, lines);
                        offset = text.IndexOf(lines[0], offset + 1, StringComparison.Ordinal);
                    }
                }
            }
        }

        private static bool MatchesAt(List<string> paragraphs, int paragraph, int offset, string[] lines)
        {
            if (paragraph < 0 || paragraph > paragraphs.Count - lines.Length || offset < 0) return false;
            for (int i = 0; i < lines.Length; i++) {
                string text = paragraphs[paragraph + i];
                int start = i == 0 ? offset : 0;
                int available = text.Length - start;
                if (available < lines[i].Length || (i + 1 < lines.Length && available != lines[i].Length) ||
                    String.CompareOrdinal(text, start, lines[i], 0, lines[i].Length) != 0) return false;
            }
            return true;
        }
    }
}
