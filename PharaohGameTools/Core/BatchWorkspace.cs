using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PharaohGameTools.Core
{
    internal static class BatchWorkspace
    {
        internal sealed class ImportResult
        {
            public int ChangedCount { get; set; }
            public int SizeMismatchCount { get; set; }
            public List<string> Messages { get; } = new List<string>();
        }

        public static void ExportContainer(
            SgContainer container,
            string outputFolder,
            bool skipSystemImages = false,
            Action<int, int, ImageEntry> progressCallback = null,
            Func<bool> continueCallback = null)
        {
            if (container == null)
            {
                throw new ArgumentNullException(nameof(container));
            }

            Directory.CreateDirectory(outputFolder);

            var exportImages = container.Images
                .Where(x => !(skipSystemImages && IsSystemImage(x)))
                .OrderBy(x => x.DisplayId)
                .ToList();

            for (var i = 0; i < exportImages.Count; i++)
            {
                if (continueCallback != null && !continueCallback())
                {
                    return;
                }

                var image = exportImages[i];
                progressCallback?.Invoke(i + 1, exportImages.Count, image);

                var groupFolderName = BinaryHelpers.SanitizeFolderName(image.GroupName);
                var fileName = GetSgImageId(image).ToString("D4") + ".png";
                var relativePath = Path.Combine(groupFolderName, fileName);
                var absolutePath = Path.Combine(outputFolder, relativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(absolutePath));

                try
                {
                    SgPng.Save(ImagingCodec.DecodeImage(container, image), absolutePath);
                }
                catch
                {
                    // Keep exporting the remaining images even if one decode fails.
                }
            }
        }

        internal static bool IsSystemImage(ImageEntry image)
        {
            if (image == null)
            {
                return false;
            }

            if (image.IsSystemImage)
            {
                return true;
            }

            var bitmapName = image.Resolution?.BmpNameRaw ?? image.Bitmap?.FileName;
            return string.Equals(bitmapName, "system.bmp", StringComparison.OrdinalIgnoreCase);
        }

        public static ImportResult ApplyImport(SgContainer container, string workspaceFolder)
        {
            if (container == null)
            {
                throw new ArgumentNullException(nameof(container));
            }

            if (!Directory.Exists(workspaceFolder))
            {
                throw new DirectoryNotFoundException("Workspace folder was not found: " + workspaceFolder);
            }

            var importedFilesById = Directory.GetFiles(workspaceFolder, "*.png", SearchOption.AllDirectories)
                .Select(path => new
                {
                    Path = path,
                    FileName = Path.GetFileNameWithoutExtension(path)
                })
                // The export names a file after its image id with at least four digits; ids from 10000 on have five.
                .Where(x => x.FileName.Length >= 4 && x.FileName.Length <= 9 && x.FileName.All(c => c >= '0' && c <= '9'))
                .GroupBy(x => int.Parse(x.FileName))
                .ToDictionary(g => g.Key, g => g.First().Path);

            var result = new ImportResult();
            foreach (var entry in container.Images.OrderBy(x => x.DisplayId))
            {
                string imagePath;
                if (!importedFilesById.TryGetValue(GetSgImageId(entry), out imagePath) || !File.Exists(imagePath))
                {
                    continue;
                }

                var blocker = SgArchive.GetReplaceBlocker(container, entry);
                if (blocker != null)
                {
                    continue;
                }

                var expected = SgArchive.GetImageSize(container, entry.Record);
                SgPixels source;
                try
                {
                    source = SgPng.Load(imagePath);
                }
                catch (Exception ex)
                {
                    result.Messages.Add(string.Format("{0}: {1} could not be read: {2}", Path.GetFileName(container.SourcePath), Path.GetFileName(imagePath), ex.Message));
                    continue;
                }

                if (source.Width != expected.Item1 || source.Height != expected.Item2)
                {
                    result.SizeMismatchCount++;
                    result.Messages.Add(string.Format(
                        "{0}: {1} has size {2}x{3}, expected {4}x{5}.",
                        Path.GetFileName(container.SourcePath),
                        Path.GetFileName(imagePath),
                        source.Width,
                        source.Height,
                        expected.Item1,
                        expected.Item2));
                    continue;
                }

                if (ImagingCodec.LookTheSame(source, ImagingCodec.DecodeImage(container, entry)))
                {
                    continue;
                }

                ImagingCodec.SetReplacement(entry, source);
                result.ChangedCount++;
            }

            return result;
        }

        private static int GetSgImageId(ImageEntry image)
        {
            return image == null || image.Record == null ? 0 : image.Record.Index + 1;
        }
    }
}
