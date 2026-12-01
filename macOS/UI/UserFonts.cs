using System.Security.Cryptography;

namespace FloatLeaf;

internal record UserFont(string Family, string Label);

internal static class UserFonts
{
    private static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FloatLeaf", "Fonts");

    public static IEnumerable<UserFont> List()
    {
        if (!Directory.Exists(Root)) return [];
        return Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories)
            .Select(file => new UserFont("FloatLeaf-" + Directory.GetParent(file)!.Name,
                                        Path.GetFileNameWithoutExtension(file)))
            .OrderBy(font => font.Label).ToList();
    }

    public static UserFont Import(string path)
    {
        using var source = File.OpenRead(path);
        var hash = Convert.ToHexStringLower(SHA256.HashData(source));
        var folder = Path.Combine(Root, hash);
        Directory.CreateDirectory(folder);
        var existing = Directory.EnumerateFiles(folder).FirstOrDefault();
        if (existing != null) return new UserFont("FloatLeaf-" + hash, Path.GetFileNameWithoutExtension(existing));
        string temporary = Path.Combine(Root, Path.GetRandomFileName());
        try
        {
            source.Position = 0;
            using (var copy = File.Create(temporary)) source.CopyTo(copy);
            File.Move(temporary, Path.Combine(folder, Path.GetFileName(path)), true);
        }
        finally { File.Delete(temporary); }
        return new UserFont("FloatLeaf-" + hash, Path.GetFileNameWithoutExtension(path));
    }
}
