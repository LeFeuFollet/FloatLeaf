using System.IO.Compression;
using System.Text;
using FloatLeaf;

if (args is ["--write-epub", var fixturePath])
{
    WriteBook(fixturePath);
    return;
}

string root = Directory.CreateTempSubdirectory("FloatLeaf.Core.").FullName;
try
{
    string source = Path.Combine(root, "样书.epub");
    string shelf = Path.Combine(root, "Library");
    WriteBook(source);
    var library = new Library(shelf);
    var entry = library.Import(source);
    Require(library.Import(source).Id == entry.Id && library.Books.Count == 1, "重复导入");
    File.Delete(source);

    var book = library.Open(entry);
    Require(book.Title == "浮页" && book.Chapters[0].Title == "从目录来的章名", "EPUB 目录");
    var note = book.Chapters[0].NotesFor(0).Single();
    Require(note.Start == "🌿前文".Length && note.Length == 1 && note.Text == "注释内容", "跨文件脚注");

    var position = new BookPosition(0, 0, "🌿前文①，界".Length);
    var search = new BookSearch(book, position);
    Require(search.Find("界线", false).Count == 0, "横跨当前位置的命中应算作未读");
    var later = search.Find("界线", true, limit: 1).Single();
    Require(later.Position.Offset == "🌿前文①，".Length, "UTF-16 搜索偏移");
    Require(search.Find("界线", true, later).Single().Position.Paragraph == 1, "搜索翻页");
    var earlier = search.Find("前文", false).Single();
    Require(!search.Describe(earlier, false).Contains("线"), "已读预览边界");

    var selection = new BookPosition(0, 0, later.Position.Offset);
    library.AddExcerpt(entry, selection, "界线之后。\n第二段");
    library.SavePosition(position, entry.Id);
    library = new Library(shelf);
    book = library.Open(entry);
    var excerpt = library.Excerpts.Single();
    Require(library.LastBookId == entry.Id && library.PositionFor(entry.Id) == position, "恢复阅读进度");
    Require(excerpt.BookId == entry.Id && library.Locate(book, excerpt) == selection, "跨段摘抄回跳");
    Require(library.Locate(book, excerpt with { Text = "无对应原文" }) == null, "摘抄原文校验");
    Console.WriteLine("EPUB、脚注、搜索、书库、进度和摘抄通过。");
}
finally
{
    Directory.Delete(root, recursive: true);
}

static void Require(bool value, string check)
{
    if (!value) throw new InvalidOperationException("检查失败：" + check);
}

static void WriteBook(string path)
{
    using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
    void Part(string name, string value)
    {
        using var writer = new StreamWriter(archive.CreateEntry(name).Open(), new UTF8Encoding(false));
        writer.Write(value);
    }
    Part("mimetype", "application/epub+zip");
    Part("META-INF/container.xml", """
        <container><rootfiles><rootfile full-path="EPUB/book.opf" media-type="application/oebps-package+xml"/></rootfiles></container>
        """);
    Part("EPUB/book.opf", """
        <package><metadata><title>浮页</title></metadata><manifest>
          <item id="nav" href="nav.xhtml" properties="nav" media-type="application/xhtml+xml"/>
          <item id="c" href="chapter.xhtml" media-type="application/xhtml+xml"/>
          <item id="n" href="notes.xhtml" media-type="application/xhtml+xml"/>
        </manifest><spine><itemref idref="c"/></spine></package>
        """);
    Part("EPUB/nav.xhtml", """<html><body><nav role="doc-toc"><a href="chapter.xhtml">从目录来的章名</a></nav></body></html>""");
    Part("EPUB/chapter.xhtml", """
        <html><body><p>🌿前文<a href="notes.xhtml#fn1" role="doc-noteref">①</a>，界线之后。</p><p>第二段也有界线。</p></body></html>
        """);
    Part("EPUB/notes.xhtml", """<html><body><aside id="fn1" role="doc-footnote">注释内容</aside></body></html>""");
}
