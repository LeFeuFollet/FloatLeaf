#nullable enable

namespace FloatLeaf;

public readonly record struct BookPosition(int Chapter, int Paragraph, int Offset);
public sealed record BookHit(BookPosition Position, int Length);

public sealed class BookSearch(EpubBook book, BookPosition position)
{
    private readonly ReaderSearch search = new(book, position.Chapter, position.Paragraph, position.Offset);

    public List<BookHit> Find(string query, bool later, BookHit? after = null,
        int limit = 60, CancellationToken token = default)
    {
        return search.Find(query, later, after is null ? null : ToHit(after), limit, token)
            .Select(hit => new BookHit(new BookPosition(hit.Chapter, hit.Paragraph, hit.Offset), hit.Length))
            .ToList();
    }

    public string Describe(BookHit hit, bool later, bool expanded = false) =>
        search.Describe(ToHit(hit), later, expanded);

    private static ReaderSearch.Hit ToHit(BookHit hit) => new()
    {
        Chapter = hit.Position.Chapter,
        Paragraph = hit.Position.Paragraph,
        Offset = hit.Position.Offset,
        Length = hit.Length
    };
}
