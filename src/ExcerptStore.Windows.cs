using System.IO;

namespace FloatLeaf
{
    internal sealed partial class ExcerptStore
    {
        internal ExcerptStore()
        {
            string directory = ReaderStore.DataDirectory;
            if (directory != null) storagePath = Path.Combine(directory, "excerpts.xml");
        }
    }
}
