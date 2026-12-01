using System.IO.Compression;
using System.Text;
using System.Text.Json;
using FloatLeaf;

if (args is ["--write-epub", var fixturePath])
{
    WriteBook(fixturePath);
    return;
}

CheckShortcuts();
string root = Directory.CreateTempSubdirectory("FloatLeaf.Core.").FullName;
try
{
    string source = Path.Combine(root, "样书.epub");
    string shelf = Path.Combine(root, "Library");
    WriteBook(source);
    var library = new Library(shelf);
    Require(library.Books.Count == 0 && library.LastBookId == null && library.Excerpts.Count == 0,
        "首次打开应是空书架和空摘抄本");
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

static void CheckShortcuts()
{
    var defaults = new MacReaderShortcuts();
    Require(!defaults.Enabled && !defaults.SingleMode, "旧版设置默认使用普通阅读");
    Require(defaults.Hold == new MacShortcut(12, 1) && defaults.Hold.WebCode == "KeyQ", "组合键默认 Option+Q");
    Require((defaults with { SingleMode = true }).Hold == new MacShortcut(8, 0), "单键默认 C");
    Require(defaults.Previous.WebCode == "KeyJ" && defaults.Next.WebCode == "KeyL", "默认 J/L 翻页");
    Require(defaults.Validate() == null, "默认键位有效");

    var custom = defaults with {
        Enabled = true, SingleMode = true, Combo = new(12, 2), Single = new(9, 0),
        Previous = new(40, 0), Next = new(38, 4)
    };
    Require(custom.Validate() == null, "录入自定义键位");
    var restored = JsonSerializer.Deserialize<MacReaderShortcuts>(JsonSerializer.Serialize(custom))!;
    Require(restored == custom && restored.Hold == custom.Single, "重启后保留单键和翻页键");
    var combo = restored with { SingleMode = false };
    Require(combo.Hold == custom.Combo && combo.Single == custom.Single, "切回组合键保留两种显示键");
    Require((combo with { Previous = custom.Next }).Validate() != null, "相同翻页键冲突");
    Require((combo with { Next = new(12, 0) }).Validate() != null, "翻页主键与显示主键冲突");
    Require((combo with { Previous = new(38, 0), Next = new(38, 2) }).Validate() != null,
        "按住 Ctrl 时两个翻页组合不能重叠");
    Console.WriteLine("Mac 快捷键默认值、切换模式、持久化和冲突校验通过。");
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
