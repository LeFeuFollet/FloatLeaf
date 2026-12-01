using System.Text.Json;

namespace FloatLeaf;

internal sealed class WindowPreferences
{
    static readonly string PathName = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.ApplicationData), "FloatLeaf", "appearance.json");

    public PageStyle Page { get; set; } = new() { ChineseFont = "Noto Serif SC", EnglishFont = "Source Serif 4" };
    public bool Pinned { get; set; } = true;
    public bool HoverHide { get; set; }
    public MacReaderShortcuts Shortcuts { get; set; } = new();
    public bool ShowFuture { get; set; }
    public int? Left { get; set; }
    public int? Top { get; set; }
    public double Width { get; set; } = 490;
    public double Height { get; set; } = 480;

    internal static WindowPreferences Load()
    {
        if (!File.Exists(PathName)) return new();
        try {
            var prefs = JsonSerializer.Deserialize<WindowPreferences>(File.ReadAllText(PathName)) ?? new();
            if (prefs.Shortcuts == null || prefs.Shortcuts.Validate() != null) prefs.Shortcuts = new();
            return prefs;
        }
        catch (JsonException) { return new(); }
    }

    internal void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
        var temp = PathName + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try {
            File.WriteAllText(temp, JsonSerializer.Serialize(this));
            File.Move(temp, PathName, true);
        } finally { File.Delete(temp); }
    }
}
