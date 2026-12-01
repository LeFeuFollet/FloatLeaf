using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Platform;

namespace FloatLeaf;

internal sealed record PageStyle
{
    public double FontSize { get; init; } = 19;
    public string ChineseFont { get; init; } = "Songti SC";
    public string EnglishFont { get; init; } = "Georgia";
    public string Ink { get; init; } = "#e4e6e3";
    public string Paper { get; init; } = "#202421";
    public double TextOpacity { get; init; } = .8;
    public double PaperOpacity { get; init; } = .18;
    public bool Paged { get; init; }
    public bool English { get; init; }
}

internal sealed class ReaderPage : NativeControlHost
{
    private const string Library = "FloatLeafReader";
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void MessageCallback(IntPtr context, IntPtr json);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr FLReaderCreate([MarshalAs(UnmanagedType.LPUTF8Str)] string resources,
        IntPtr context, MessageCallback callback);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern void FLReaderRun(IntPtr view, [MarshalAs(UnmanagedType.LPUTF8Str)] string json);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern void FLReaderDestroy(IntPtr view);

    internal event Action<int, int, int, int>? PositionChanged;
    internal event Action<int>? Boundary;
    internal event Action<int, int, string>? Excerpt;
    internal event Action<string>? Shortcut;
    internal event Action<string>? BookDropped;

    private static readonly MessageCallback Callback = ReceiveMessage;
    private GCHandle context;
    private IntPtr view;
    private bool ready;
    private (MacShortcut Previous, MacShortcut Next)? pageKeys;
    private PageStyle style = new();
    private EpubChapter? chapter;
    private string bookTitle = "";
    private int revision, paragraph, offset;
    private bool atEnd;
    private string? highlight;

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        string resources = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Resources"));
        context = GCHandle.Alloc(this);
        view = FLReaderCreate(resources, GCHandle.ToIntPtr(context), Callback);
        return new PlatformHandle(view, "NSView");
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        ready = false;
        FLReaderDestroy(control.Handle);
        view = IntPtr.Zero;
        context.Free();
    }

    internal void Show(string bookTitle, EpubChapter chapter, int paragraph = 0, int offset = 0,
        bool atEnd = false, string? highlight = null)
    {
        this.bookTitle = bookTitle;
        this.chapter = chapter;
        revision++;
        Remember(paragraph, offset, atEnd, highlight);
        if (ready) SendChapter();
    }

    internal void Go(int paragraph, int offset, string? highlight = null)
    {
        revision++;
        Remember(paragraph, offset, false, highlight);
        Send(new { kind = "go", revision, paragraph, offset, highlight });
    }

    internal void Turn(int direction) => Send(new { kind = "turn", direction });

    internal void SetPageKeys(MacShortcut previous, MacShortcut next)
    {
        if (pageKeys == (previous, next)) return;
        pageKeys = (previous, next);
        SendPageKeys();
    }

    private void SendPageKeys()
    {
        if (pageKeys is not { } keys) return;
        Send(new { kind = "pageKeys",
            previous = new { code = keys.Previous.WebCode, modifiers = keys.Previous.Modifiers },
            next = new { code = keys.Next.WebCode, modifiers = keys.Next.Modifiers } });
    }

    internal void Apply(PageStyle style)
    {
        if (style == this.style) return;
        this.style = style;
        Send(new { kind = "style", style });
    }

    private void Remember(int paragraph, int offset, bool atEnd, string? highlight)
    {
        this.paragraph = paragraph;
        this.offset = offset;
        this.atEnd = atEnd;
        this.highlight = highlight;
    }

    private void SendChapter()
    {
        if (chapter is null) return;
        var paragraphs = chapter.Paragraphs.Select((text, index) => new
        {
            text,
            notes = chapter.NotesFor(index).Select(note => new { note.Start, note.Length, note.Text })
        });
        Send(new { kind = "show", revision, bookTitle, chapterTitle = chapter.Title,
            paragraphs, paragraph, offset, atEnd, highlight });
    }

    private void Send<T>(T command)
    {
        if (ready) FLReaderRun(view, JsonSerializer.Serialize(command, JsonOptions));
    }

    private static void ReceiveMessage(IntPtr context, IntPtr json)
    {
        var page = (ReaderPage)GCHandle.FromIntPtr(context).Target!;
        using var message = JsonDocument.Parse(Marshal.PtrToStringUTF8(json)!);
        page.OnMessage(message.RootElement);
    }

    private void OnMessage(JsonElement message)
    {
        string? kind = message.GetProperty("kind").GetString();
        if (kind == "ready")
        {
            ready = true;
            Send(new { kind = "style", style });
            SendPageKeys();
            SendChapter();
            return;
        }
        if (kind == "bookDropped")
        {
            BookDropped?.Invoke(message.GetProperty("path").GetString()!);
            return;
        }
        if (message.GetProperty("revision").GetInt32() != revision) return;
        switch (kind)
        {
            case "position":
                paragraph = message.GetProperty("paragraph").GetInt32();
                offset = message.GetProperty("offset").GetInt32();
                atEnd = false;
                PositionChanged?.Invoke(paragraph, offset, message.GetProperty("page").GetInt32(),
                    message.GetProperty("pages").GetInt32());
                break;
            case "boundary":
                Boundary?.Invoke(message.GetProperty("direction").GetInt32());
                break;
            case "excerpt":
                Excerpt?.Invoke(message.GetProperty("paragraph").GetInt32(), message.GetProperty("offset").GetInt32(),
                    message.GetProperty("text").GetString()!);
                break;
            case "shortcut":
                Shortcut?.Invoke(message.GetProperty("name").GetString()!);
                break;
        }
    }
}
