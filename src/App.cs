using System;
using System.Windows;

[assembly: System.Reflection.AssemblyVersion("1.3.1.0")]

namespace FloatLeaf
{
    internal static class App
    {
        [STAThread]
        private static void Main(string[] args)
        {
            var application = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            var prefs = ReaderStore.Load();
            ReaderText.English = prefs.English;
            var window = new ReaderWindow(prefs);
            application.MainWindow = window;
            if (args.Length > 0 && !String.IsNullOrWhiteSpace(args[0]))
                window.Loaded += delegate { window.OpenBook(args[0]); };
            application.Run(window);
        }
    }
}
