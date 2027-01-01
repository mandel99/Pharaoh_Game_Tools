using System;
using System.IO;

namespace PharaohGameTools.Core
{
    /// <summary>
    /// The picture of the Kingdom Map, which the objects of an empire file are placed on. The game keeps it in
    /// Data\Empire.sg3 (1200 x 1600 pixels). It is looked for from the folder of the empire file, so it is found
    /// for the game's own file; an empire file from another place is shown without the picture.
    /// </summary>
    internal static class EmpireMapPicture
    {
        public const int Width = 1200;
        public const int Height = 1600;

        private const string LibraryName = "Empire.sg3";
        private const string DataFolder = "Data";
        private const int SmallestSide = 400;

        /// <summary>The Empire.sg3 that belongs to an empire file, or null when there is none near it.</summary>
        public static string FindLibrary(string empirePath)
        {
            try
            {
                var folder = Path.GetDirectoryName(Path.GetFullPath(empirePath));
                if (string.IsNullOrEmpty(folder))
                {
                    return null;
                }

                return FindIn(FindEntry(folder, DataFolder, true))
                    ?? FindIn(folder)
                    ?? FindIn(FindEntry(Path.GetDirectoryName(folder), DataFolder, true));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
            {
                return null;
            }
        }

        /// <summary>
        /// Reads the map picture from an Empire.sg3: the image of 1200 x 1600 pixels, or else the largest one.
        /// Null when the library holds no picture of a map's size.
        /// </summary>
        public static SgPixels Load(string libraryPath)
        {
            var container = SgArchive.LoadFromSg3(libraryPath, null);
            var best = -1;
            long bestArea = 0;
            for (var i = 0; i < container.Records.Count; i++)
            {
                var size = SgArchive.GetImageSize(container, container.Records[i]);
                if (size == null || size.Item1 < SmallestSide || size.Item2 < SmallestSide)
                {
                    continue;
                }

                if (size.Item1 == Width && size.Item2 == Height)
                {
                    best = i;
                    break;
                }

                var area = (long)size.Item1 * size.Item2;
                if (area > bestArea)
                {
                    best = i;
                    bestArea = area;
                }
            }

            return best < 0 ? null : SgArchive.DecodeOriginal(container, best).Composite;
        }

        private static string FindIn(string folder)
        {
            return folder == null ? null : FindEntry(folder, LibraryName, false);
        }

        /// <summary>Finds a file or a folder by name whatever the case of its letters, as the game does on Windows.</summary>
        private static string FindEntry(string folder, string name, bool wantFolder)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                return null;
            }

            var entries = wantFolder ? Directory.EnumerateDirectories(folder) : Directory.EnumerateFiles(folder);
            foreach (var entry in entries)
            {
                if (string.Equals(Path.GetFileName(entry), name, StringComparison.OrdinalIgnoreCase))
                {
                    return entry;
                }
            }

            return null;
        }
    }
}
