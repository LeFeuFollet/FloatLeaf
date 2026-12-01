using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Avalonia.Themes.Fluent;

namespace FloatLeaf;

internal class MacApp : Application
{
    private readonly List<string> startupFiles = new();
    private ReaderWindow? reader;
    private static readonly Action ToggleReader = () =>
        ((MacApp)Current!).reader?.ToggleVisibility();

    [STAThread]
    public static int Main(string[] args) =>
        AppBuilder.Configure<MacApp>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime lifetime)
            lifetime.Activated += OnActivated;
    }

    private void OnActivated(object? sender, ActivatedEventArgs args)
    {
        if (args is FileActivatedEventArgs files)
        {
            foreach (var item in files.Files.OfType<IStorageFile>())
                if (item.TryGetLocalPath() is { } path)
                    Open(path);
        }
        else if (args.Kind == ActivationKind.Reopen)
            reader?.Reveal();
    }

    private void Open(string path)
    {
        if (reader == null)
            startupFiles.Add(path);
        else
        {
            reader.Reveal();
            reader.OpenBook(path);
        }
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new ReaderWindow();
            desktop.MainWindow = window;
            window.Opened += (_, _) =>
            {
                reader = window;
                FLInstallHotKey(ToggleReader);
                foreach (string path in startupFiles.Concat(desktop.Args ?? []).Distinct())
                    if (string.Equals(Path.GetExtension(path), ".epub", StringComparison.OrdinalIgnoreCase))
                        window.OpenBook(path);
                startupFiles.Clear();
            };
            desktop.Exit += (_, _) => FLRemoveHotKey();
        }
        base.OnFrameworkInitializationCompleted();
    }

    [DllImport("FloatLeafReader")]
    private static extern int FLInstallHotKey(Action callback);

    [DllImport("FloatLeafReader")]
    private static extern void FLRemoveHotKey();
}
