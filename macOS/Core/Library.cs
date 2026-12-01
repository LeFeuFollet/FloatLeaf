#nullable enable
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FloatLeaf;

public sealed record LibraryBook(string Id, string Title, string FileName);
public sealed record BookExcerpt(string Id, string BookId, string ChapterTitle, BookPosition Position, string Text);

public sealed class Library
{
    private sealed class Catalog
    {
        public List<LibraryBook> Books { get; init; } = [];
        public Dictionary<string, BookPosition> Positions { get; init; } = [];
        public string? LastBookId { get; set; }
    }

    private sealed record LoadedBook(string Id, EpubBook Book);
    private readonly string root;
    private readonly string mutexName;
    private volatile LoadedBook? loaded;

    static Library() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static bool English
    {
        get => ReaderText.English;
        set => ReaderText.English = value;
    }

    public Library(string? root = null)
    {
        this.root = Path.GetFullPath(root ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FloatLeaf"));
        Directory.CreateDirectory(this.root);
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(this.root)));
        mutexName = "FloatLeaf.Library." + key;
    }

    public IReadOnlyList<LibraryBook> Books => Read<Catalog>("library.json").Books;
    public string? LastBookId => Read<Catalog>("library.json").LastBookId;
    public IReadOnlyList<BookExcerpt> Excerpts => Read<List<BookExcerpt>>("excerpts.json");
    public BookPosition PositionFor(string id) => Read<Catalog>("library.json").Positions.GetValueOrDefault(id);

    public LibraryBook Import(string path)
    {
        using var input = File.OpenRead(path);
        string id = Convert.ToHexString(SHA256.HashData(input));
        var existing = Books.FirstOrDefault(book => book.Id == id);
        if (existing != null) return existing;

        var parsed = EpubBook.Load(path);
        var entry = new LibraryBook(id, parsed.Title, Path.GetFileName(path));
        using var write = Lock();
        var catalog = Read<Catalog>("library.json");
        existing = catalog.Books.FirstOrDefault(book => book.Id == id);
        if (existing != null) return existing;

        string destination = BookPath(entry);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        input.Position = 0;
        WriteAtomically(destination, input.CopyTo);
        catalog.Books.Add(entry);
        catalog.Books.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Title, b.Title));
        Save("library.json", catalog);
        loaded = new LoadedBook(id, parsed);
        return entry;
    }

    public EpubBook Open(LibraryBook entry)
    {
        var book = Load(entry);
        using var write = Lock();
        var catalog = Read<Catalog>("library.json");
        if (catalog.LastBookId != entry.Id)
        {
            catalog.LastBookId = entry.Id;
            Save("library.json", catalog);
        }
        return book;
    }

    public void SavePosition(BookPosition position, string id)
    {
        using var write = Lock();
        var catalog = Read<Catalog>("library.json");
        if (catalog.Positions.GetValueOrDefault(id) == position) return;
        catalog.Positions[id] = position;
        Save("library.json", catalog);
    }

    public void AddExcerpt(LibraryBook book, BookPosition position, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException(ReaderText.Get("请选择要摘抄的文字。", "Select a passage first."), nameof(text));
        string chapterTitle = Load(book).Chapters[position.Chapter].Title;
        var entry = new BookExcerpt(Guid.NewGuid().ToString("N"), book.Id, chapterTitle, position, text);
        using var write = Lock();
        var excerpts = Read<List<BookExcerpt>>("excerpts.json");
        excerpts.Insert(0, entry);
        Save("excerpts.json", excerpts);
    }

    public BookPosition? Locate(EpubBook book, BookExcerpt excerpt)
    {
        var location = ExcerptLocation.Find(book, new ExcerptStore.Entry
        {
            ChapterTitle = excerpt.ChapterTitle,
            Text = excerpt.Text,
            ChapterIndex = excerpt.Position.Chapter,
            ParagraphIndex = excerpt.Position.Paragraph,
            Offset = excerpt.Position.Offset
        });
        return location == null ? null : new BookPosition(location.Chapter, location.Paragraph, location.Offset);
    }

    private EpubBook Load(LibraryBook entry)
    {
        var previous = loaded;
        if (previous?.Id == entry.Id) return previous.Book;
        var book = EpubBook.Load(BookPath(entry));
        loaded = new LoadedBook(entry.Id, book);
        return book;
    }

    private string BookPath(LibraryBook entry) => Path.Combine(root, "Books", entry.Id, entry.FileName);

    private T Read<T>(string name) where T : new()
    {
        try
        {
            using var file = new FileStream(Path.Combine(root, name), FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete);
            return JsonSerializer.Deserialize<T>(file) ?? throw new InvalidDataException(name);
        }
        catch (FileNotFoundException) { return new T(); }
    }

    private void Save<T>(string name, T data) =>
        WriteAtomically(Path.Combine(root, name), file => JsonSerializer.Serialize(file, data));

    private static void WriteAtomically(string path, Action<Stream> write)
    {
        string temporary = path + ".tmp";
        try
        {
            using (var output = File.Create(temporary)) write(output);
            File.Move(temporary, path, true);
        }
        finally { File.Delete(temporary); }
    }

    private WriteLock Lock() => new(mutexName);

    private sealed class WriteLock : IDisposable
    {
        private readonly Mutex mutex;
        internal WriteLock(string name)
        {
            mutex = new Mutex(false, name);
            try { mutex.WaitOne(); }
            catch (AbandonedMutexException) { /* This caller owns the abandoned mutex. */ }
        }

        public void Dispose()
        {
            mutex.ReleaseMutex();
            mutex.Dispose();
        }
    }
}
