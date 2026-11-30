using System;
using System.Collections.Generic;
using System.Windows;

[assembly: System.Reflection.AssemblyVersion("1.0.2.0")]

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

        internal static EpubBook Sample()
        {
            const string quote = "“那些靠电运转的东西，也有自己的生命。”";
            const string marker = "[1]";
            var excerpt = new EpubChapter("小说摘句", new List<string> {
                quote + marker,
                "The electric things have their lives, too.",
                "菲利普·K. 迪克 著　｜　浮页试译"
            });
            excerpt.SetNotes(0, new List<EpubNote> {
                new EpubNote {
                    Start = quote.Length, Length = marker.Length,
                    Text = "里克刚得知自己带回来的蟾蜍是电动的。他称它们为 things（东西），却也用了 lives（生命）这个词。"
                }
            });

            var readingNote = new EpubChapter("浮页读书札记", new List<string> {
                "句尾的 too 很轻。把它从英文里遮住，再读一次，留意中文里那个“也”字。",
                "书名问的是电子羊会不会做梦。到了这句话，里克谈的已经是生命。"
            });
            return new EpubBook("仿生人会梦见电子羊吗？", new List<EpubChapter> { excerpt, readingNote });
        }
    }
}
