using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PharaohGameTools.Core
{
    /// <summary>
    /// Reads and writes .sg3 sprite libraries and their .555 pixel files the way the game does
    /// (LostTomb game/assets/SpriteLibraryRead.c and web/js/assets/sg3.js).
    /// </summary>
    internal static class SgArchive
    {
        private const string SystemBitmapName = "system.bmp";

        public static SgContainer LoadFromSg3(string sg3Path, string sourceDirectory)
        {
            var bytes = File.ReadAllBytes(sg3Path);
            var directory = string.IsNullOrEmpty(sourceDirectory) ? Path.GetDirectoryName(sg3Path) : sourceDirectory;
            return LoadFromSg3Bytes(bytes, sg3Path, directory);
        }

        internal static SgContainer LoadFromSg3Bytes(byte[] bytes, string sg3Path, string sourceDirectory)
        {
            var container = new SgContainer
            {
                DisplayName = Path.GetFileName(sg3Path),
                SourcePath = sg3Path,
                SourceDirectory = sourceDirectory,
                Sg3Bytes = bytes
            };

            container.Header = ReadHeader(bytes);
            ReadBitmapRecords(container);
            ReadImageRecords(container);
            ReadTrailingGroupNames(container);
            Index555Files(container, sourceDirectory);
            ApplyGameReadOrder(container);
            IdentifyLibrary(container);
            BuildGroups(container);
            BuildImageEntries(container);
            return container;
        }

        public static SgContainer LoadLoose555(string filePath)
        {
            var bytes = File.ReadAllBytes(filePath);
            var size = GuessRaw555Dimensions(bytes.Length);
            var container = new SgContainer
            {
                DisplayName = Path.GetFileName(filePath),
                SourcePath = filePath,
                SourceDirectory = Path.GetDirectoryName(filePath),
                IsLoose555 = true,
                Loose555Bytes = bytes,
                LooseWidth = size.Item1,
                LooseHeight = size.Item2
            };

            var bitmap = new BitmapRecord
            {
                Id = 0,
                FileName = Path.GetFileNameWithoutExtension(filePath),
                FolderName = BinaryHelpers.SanitizeFolderName(Path.GetFileNameWithoutExtension(filePath)),
                Source555Name = Path.GetFileName(filePath),
                Width = (uint)size.Item1,
                Height = (uint)size.Item2
            };
            container.Bitmaps.Add(bitmap);
            var record = new ImageRecord
            {
                Index = 0,
                Offset = 0,
                Length = (uint)bytes.Length,
                UncompressedLength = (uint)bytes.Length,
                Width = (short)size.Item1,
                Height = (short)size.Item2,
                DrawType = 1,
                BitmapId = 0
            };
            container.Records.Add(record);
            container.BitmapByRecordIndex[0] = bitmap;
            container.SourceBytes[filePath] = bytes;
            container.Images.Add(new ImageEntry(container, record, bitmap)
            {
                SourcePath = filePath,
                Expected555Name = Path.GetFileName(filePath)
            });
            return container;
        }

        internal static byte[] GetSourceBytes(SgContainer container, string sourcePath)
        {
            if (container == null)
            {
                throw new ArgumentNullException(nameof(container));
            }

            if (string.IsNullOrEmpty(sourcePath))
            {
                throw new ArgumentException("Source path is required.", nameof(sourcePath));
            }

            byte[] bytes;
            if (!container.SourceBytes.TryGetValue(sourcePath, out bytes) || bytes == null)
            {
                bytes = File.ReadAllBytes(sourcePath);
                container.SourceBytes[sourcePath] = bytes;
            }

            return bytes;
        }

        /// <summary>Path of the .555 file that holds the pixels the record draws (the linked image's for a mirrored record).</summary>
        internal static string GetResolvedSourcePath(SgContainer container, int recordIndex)
        {
            var data = GetDataRecord(container, container.Records[recordIndex]);
            return data == null ? null : GetOwnSourcePath(container, data);
        }

        /// <summary>Byte offset of a record's pixels in its .555 file: external offsets are stored plus one.</summary>
        public static long DataStart(ImageRecord record)
        {
            if (record == null)
            {
                throw new ArgumentNullException(nameof(record));
            }

            return record.IsExternal ? (long)Math.Max(record.Offset, 1u) - 1 : record.Offset;
        }

        /// <summary>The record whose pixels a record draws: itself, or the image a mirrored record links to.</summary>
        public static ImageRecord GetDataRecord(SgContainer container, ImageRecord record)
        {
            if (container == null || record == null)
            {
                return null;
            }

            if (!record.IsMirror)
            {
                return record;
            }

            var linked = record.MirrorOfIndex;
            if (!linked.HasValue || linked.Value <= 0 || linked.Value >= container.Records.Count)
            {
                return null;
            }

            var target = container.Records[linked.Value];
            return target.IsMirror ? null : target;
        }

        /// <summary>Decodes an image as the game draws it (mirrored records follow their link and are flipped).</summary>
        public static SgDecodedImage DecodeOriginal(SgContainer container, int recordIndex)
        {
            var record = container.Records[recordIndex];
            var data = GetDataRecord(container, record);
            if (data == null)
            {
                throw new InvalidOperationException(string.Format(
                    "Image {0} is mirrored from image {1}, which does not exist.",
                    record.Index,
                    record.Index + record.InvertOffset));
            }

            SgDecodedImage decoded;
            if (data.Kind == SgImageKind.Empty)
            {
                decoded = SgImageCodec.Decode(data, new byte[0], 0);
            }
            else
            {
                var path = container.IsLoose555 ? container.SourcePath : GetOwnSourcePath(container, data);
                if (string.IsNullOrEmpty(path))
                {
                    throw new InvalidOperationException(string.Format(
                        "The pixel file {0} was not found next to the SG3 file.",
                        Get555Name(container, data) ?? "(unknown)"));
                }

                var bytes = GetSourceBytes(container, path);
                var start = DataStart(data);
                if (start >= bytes.Length && data.Length > 0)
                {
                    throw new InvalidDataException(string.Format(
                        "The pixels of image {0} start at byte {1}, past the end of {2}.",
                        data.Index,
                        start,
                        Path.GetFileName(path)));
                }

                decoded = SgImageCodec.Decode(data, bytes, (int)Math.Min(start, bytes.Length), !container.IsLoose555);
            }

            return ReferenceEquals(data, record) ? decoded : SgImageCodec.Mirror(decoded);
        }

        /// <summary>Why an image cannot be replaced, or null when it can.</summary>
        public static string GetReplaceBlocker(SgContainer container, ImageEntry entry)
        {
            if (container == null || entry == null || entry.Record == null)
            {
                return "No image is selected.";
            }

            var record = entry.Record;
            if (record.IsMirror)
            {
                return string.Format(
                    "Image {0} draws image {1} mirrored. Replace image {1} instead.",
                    record.Index,
                    record.Index + record.InvertOffset);
            }

            if (record.Kind == SgImageKind.Empty)
            {
                return "The game does not draw this image, so it has no pixels to replace.";
            }

            if (container.GameSkipsSystemImages && entry.IsSystemImage)
            {
                return "The game skips the system images of this library (and the first 0x992E bytes of its .555 file), so they cannot be changed here.";
            }

            if (!container.IsLoose555 && string.IsNullOrEmpty(GetOwnSourcePath(container, record)))
            {
                return string.Format("The pixel file {0} was not found next to the SG3 file.", Get555Name(container, record) ?? "(unknown)");
            }

            return null;
        }

        /// <summary>Width and height a replacement for the image must have (the decoded size).</summary>
        public static Tuple<int, int> GetImageSize(SgContainer container, ImageRecord record)
        {
            var data = GetDataRecord(container, record) ?? record;
            var width = SgImageLayout.DecodedWidth(data) + (ReferenceEquals(data, record) ? 0 : 1);
            return Tuple.Create(width, SgImageLayout.DecodedHeight(data));
        }

        /// <summary>
        /// Encodes a replacement of an image; null when the replacement looks the same as the stored image.
        /// </summary>
        public static SgEncodedImage EncodeReplacement(SgContainer container, ImageEntry entry, SgPixels replacement)
        {
            var blocker = GetReplaceBlocker(container, entry);
            if (blocker != null)
            {
                throw new InvalidOperationException(blocker);
            }

            SgDecodedImage original = null;
            try
            {
                original = DecodeOriginal(container, entry.Record.Index);
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is InvalidOperationException || ex is IOException)
            {
                original = null;
            }

            if (original != null && entry.Record.AlphaLength == 0 && SgImageCodec.LookTheSame(original.Composite, replacement))
            {
                return null;
            }

            return SgImageCodec.Encode(entry.Record, replacement, original, !container.IsLoose555);
        }

        public static SaveResult SaveContainer(SgContainer container, string outputDirectory)
        {
            return SaveContainer(container, outputDirectory, x => x.ReplacementPixels);
        }

        /// <summary>Saves with the replacement pixels <paramref name="replacementPixels"/> gives (null keeps an image).</summary>
        internal static SaveResult SaveContainer(SgContainer container, string outputDirectory, Func<ImageEntry, SgPixels> replacementPixels)
        {
            if (container.IsLoose555)
            {
                return SaveLoose555(container, outputDirectory, replacementPixels);
            }

            return SaveSg3(container, outputDirectory, replacementPixels);
        }

        private static SaveResult SaveLoose555(SgContainer container, string outputDirectory, Func<ImageEntry, SgPixels> replacementPixels)
        {
            Directory.CreateDirectory(outputDirectory);
            var result = new SaveResult();
            var entry = container.Images[0];
            var bytes = container.Loose555Bytes;
            var replacement = replacementPixels(entry);
            if (replacement != null)
            {
                var original = SgImageCodec.Decode(entry.Record, container.Loose555Bytes, 0, false).Composite;
                if (replacement.Width != original.Width || replacement.Height != original.Height)
                {
                    throw new InvalidOperationException(string.Format("Image size must be {0}x{1}.", original.Width, original.Height));
                }

                bytes = SgImageCodec.EncodeRaw(replacement, original, false);
            }

            var outPath = Path.Combine(outputDirectory, Path.GetFileName(container.SourcePath));
            WriteFiles(new List<PendingFile> { new PendingFile { Path = outPath, Bytes = bytes } }, result);
            container.HasPendingChanges = false;
            return result;
        }

        /// <summary>
        /// Writes the .sg3 file and the .555 files of a library. The game ignores the stored offsets of internal
        /// images and reads them one after another from byte 4 of the library's .555 file in record order
        /// (SpriteLibraryRead), so an internal .555 file laid out that way is rebuilt in that order. External
        /// images, and an internal file with any other layout, keep every other image's bytes in place: a
        /// replacement that fits is written over its old bytes, a larger one is appended.
        /// </summary>
        private static SaveResult SaveSg3(SgContainer container, string outputDirectory, Func<ImageEntry, SgPixels> replacementPixels)
        {
            Directory.CreateDirectory(outputDirectory);
            var result = new SaveResult();

            var replacements = new Dictionary<int, SgEncodedImage>();
            foreach (var entry in container.Images)
            {
                var pixels = entry == null || entry.Record == null ? null : replacementPixels(entry);
                if (pixels == null)
                {
                    continue;
                }

                var encoded = EncodeReplacement(container, entry, pixels);
                if (encoded != null)
                {
                    replacements[entry.Record.Index] = encoded;
                }
            }

            // What the .sg3 file stores for every record. Only what a rebuilt or patched .555 file changes is written back.
            var updated = container.Records.Select(StoredCopy).ToList();
            var recordsByFile = new Dictionary<string, List<ImageRecord>>(StringComparer.OrdinalIgnoreCase);
            for (var i = 1; i < container.Records.Count; i++)
            {
                var record = container.Records[i];
                var path = GetOwnSourcePath(container, record);
                if (string.IsNullOrEmpty(path))
                {
                    continue;
                }

                List<ImageRecord> list;
                if (!recordsByFile.TryGetValue(path, out list))
                {
                    list = new List<ImageRecord>();
                    recordsByFile[path] = list;
                }

                list.Add(record);
            }

            var internalPath = Resolve555(container, Internal555Name(container));
            var outputs = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in recordsByFile)
            {
                var path = pair.Key;
                var records = pair.Value;
                if (!records.Any(x => replacements.ContainsKey(x.Index)))
                {
                    outputs[path] = null;
                    continue;
                }

                var original = GetSourceBytes(container, path);
                var isInternal = internalPath != null && string.Equals(path, internalPath, StringComparison.OrdinalIgnoreCase);
                if (isInternal && !records.Any(x => x.IsExternal) && IsSequentialLayout(records, original.Length))
                {
                    outputs[path] = RebuildSequential(original, records, replacements, updated);
                }
                else
                {
                    outputs[path] = RelocateInPlace(original, records, replacements, updated);
                }
            }

            var updatedSg3 = (byte[])container.Sg3Bytes.Clone();
            var recordSize = RecordSize(container.Header);
            var hasAlpha = recordSize == SgConstants.AlphaImageRecordSize;
            for (var i = 1; i < updated.Count; i++)
            {
                var before = container.Records[i];
                var rec = updated[i];
                if (before.StoredOffset == rec.Offset && before.Length == rec.Length && before.UncompressedLength == rec.UncompressedLength
                    && before.AlphaOffset == rec.AlphaOffset && before.AlphaLength == rec.AlphaLength)
                {
                    continue;
                }

                var pos = RecordTableOffset + (i * recordSize);
                WriteUInt32(updatedSg3, pos + 0x00, rec.Offset);
                WriteUInt32(updatedSg3, pos + 0x04, rec.Length);
                WriteUInt32(updatedSg3, pos + 0x08, rec.UncompressedLength);
                if (hasAlpha)
                {
                    WriteUInt32(updatedSg3, pos + 0x40, rec.AlphaOffset);
                    WriteUInt32(updatedSg3, pos + 0x44, rec.AlphaLength);
                }
            }

            byte[] rebuiltInternal;
            if (internalPath != null && outputs.TryGetValue(internalPath, out rebuiltInternal) && rebuiltInternal != null)
            {
                UpdateHeaderSizes(updatedSg3, container.Header, GetSourceBytes(container, internalPath).Length, rebuiltInternal.Length);
            }

            var files = new List<PendingFile>
            {
                new PendingFile { Path = Path.Combine(outputDirectory, Path.GetFileName(container.SourcePath)), Bytes = updatedSg3 }
            };
            foreach (var pair in outputs)
            {
                var outPath = Path.Combine(outputDirectory, Path.GetFileName(pair.Key));
                if (pair.Value != null)
                {
                    files.Add(new PendingFile { Path = outPath, Bytes = pair.Value });
                }
                else if (!SamePath(outPath, pair.Key) && File.Exists(pair.Key))
                {
                    files.Add(new PendingFile { Path = outPath, CopyFrom = pair.Key });
                }
            }

            WriteFiles(files, result);
            container.HasPendingChanges = false;
            return result;
        }

        /// <summary>
        /// The header counts the bytes of the library's own .555 file (offset 32, with or without the 4 bytes
        /// before the first image) and of all pixel data (offset 28); both follow the new size of that file.
        /// </summary>
        private static void UpdateHeaderSizes(byte[] sg3, SgHeader header, long oldLength, long newLength)
        {
            var delta = newLength - oldLength;
            if (delta == 0)
            {
                return;
            }

            if (header.FileSize555 != oldLength && header.FileSize555 != oldLength - SgConstants.PixelDataStart)
            {
                return;
            }

            WriteUInt32(sg3, 32, (uint)(header.FileSize555 + delta));
            if ((long)header.TotalFileSize == (long)header.FileSize555 + header.FileSizeExternal)
            {
                WriteUInt32(sg3, 28, (uint)(header.TotalFileSize + delta));
            }
        }

        private sealed class PendingFile
        {
            public string Path { get; set; }
            /// <summary>Content to write, or null when the file is a copy of <see cref="CopyFrom"/>.</summary>
            public byte[] Bytes { get; set; }
            public string CopyFrom { get; set; }
            public string TemporaryPath { get; set; }
        }

        private const string TemporarySuffix = ".saving";

        /// <summary>
        /// Writes the files of a save so that a failure does not leave an .sg3 file behind that no longer fits
        /// its .555 files: nothing is written when a file to replace is read-only, every file is first written
        /// under a temporary name, and the files take their names only when all of them are complete. A copy of
        /// a read-only game file is made writable, so the same folder can be saved into again.
        /// </summary>
        private static void WriteFiles(List<PendingFile> files, SaveResult result)
        {
            foreach (var file in files)
            {
                if (File.Exists(file.Path) && (File.GetAttributes(file.Path) & FileAttributes.ReadOnly) != 0)
                {
                    throw new IOException(string.Format(
                        "{0} in the output folder is read-only, so nothing was saved. Remove its read-only attribute or choose another folder.",
                        Path.GetFileName(file.Path)));
                }
            }

            try
            {
                foreach (var file in files)
                {
                    var temporary = file.Path + TemporarySuffix;
                    DeleteWritable(temporary);
                    file.TemporaryPath = temporary;
                    if (file.Bytes != null)
                    {
                        File.WriteAllBytes(temporary, file.Bytes);
                    }
                    else
                    {
                        File.Copy(file.CopyFrom, temporary, true);
                        File.SetAttributes(temporary, File.GetAttributes(temporary) & ~FileAttributes.ReadOnly);
                    }
                }

                foreach (var file in files)
                {
                    File.Move(file.TemporaryPath, file.Path, true);
                    file.TemporaryPath = null;
                    result.WrittenFiles.Add(file.Path);
                }
            }
            finally
            {
                foreach (var file in files)
                {
                    if (file.TemporaryPath == null)
                    {
                        continue;
                    }

                    try
                    {
                        DeleteWritable(file.TemporaryPath);
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        // The save already failed; a leftover temporary file does not belong to the library.
                    }
                }
            }
        }

        private static void DeleteWritable(string path)
        {
            if (!File.Exists(path))
            {
                return;
            }

            File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
            File.Delete(path);
        }

        private static ImageRecord StoredCopy(ImageRecord source)
        {
            var copy = CloneRecord(source);
            copy.Offset = source.StoredOffset;
            return copy;
        }

        /// <summary>True when every internal record with pixels starts where the game's running cursor puts it.</summary>
        internal static bool IsSequentialLayout(List<ImageRecord> records, int fileLength)
        {
            long cursor = SgConstants.PixelDataStart;
            foreach (var record in records)
            {
                if (record.IsExternal)
                {
                    continue;
                }

                var span = (long)record.Length + record.AlphaLength;
                if (span > 0 && record.Offset != cursor)
                {
                    return false;
                }

                cursor += span;
            }

            return cursor <= fileLength;
        }

        private static byte[] RebuildSequential(byte[] original, List<ImageRecord> records, Dictionary<int, SgEncodedImage> replacements, List<ImageRecord> updated)
        {
            var output = new MemoryStream(original.Length + 1024);
            output.Write(original, 0, Math.Min(original.Length, SgConstants.PixelDataStart));
            long oldCursor = SgConstants.PixelDataStart;
            foreach (var record in records)
            {
                if (record.IsExternal)
                {
                    continue;
                }

                var oldSpan = (long)record.Length + record.AlphaLength;
                var newOffset = output.Length;
                var target = updated[record.Index];
                SgEncodedImage encoded;
                if (replacements.TryGetValue(record.Index, out encoded))
                {
                    WriteReplacement(output, encoded, target);
                }
                else
                {
                    output.Write(original, (int)oldCursor, (int)oldSpan);
                }

                // A record with pixels stores the offset the game reads it at; one without any keeps what it stores.
                if (oldSpan > 0 || output.Length > newOffset)
                {
                    target.Offset = (uint)newOffset;
                }

                if (record.AlphaLength > 0 && record.AlphaOffset == record.Offset + record.Length)
                {
                    target.AlphaOffset = target.Offset + target.Length;
                }

                oldCursor += oldSpan;
            }

            if (oldCursor < original.Length)
            {
                output.Write(original, (int)oldCursor, (int)(original.Length - oldCursor));
            }

            return output.ToArray();
        }

        private static byte[] RelocateInPlace(byte[] original, List<ImageRecord> records, Dictionary<int, SgEncodedImage> replacements, List<ImageRecord> updated)
        {
            var output = new MemoryStream(original.Length + 1024);
            output.Write(original, 0, original.Length);
            foreach (var record in records)
            {
                SgEncodedImage encoded;
                if (!replacements.TryGetValue(record.Index, out encoded))
                {
                    continue;
                }

                var start = DataStart(record);
                var oldSpan = (long)record.Length + record.AlphaLength;
                var newSpan = (long)encoded.Pixels.Length + (encoded.Alpha == null ? 0 : encoded.Alpha.Length);
                var shared = records.Any(other => other.Index != record.Index && Overlaps(other, start, oldSpan));
                var target = updated[record.Index];
                long position;
                if (!shared && newSpan <= oldSpan && start + oldSpan <= original.Length)
                {
                    position = start;
                    output.Position = start;
                    WriteReplacement(output, encoded, target);
                    var padding = new byte[oldSpan - newSpan];
                    output.Write(padding, 0, padding.Length);
                }
                else
                {
                    position = output.Length;
                    output.Position = position;
                    WriteReplacement(output, encoded, target);
                }

                target.Offset = (uint)(position + (record.IsExternal ? 1 : 0));
                if (target.AlphaLength > 0)
                {
                    target.AlphaOffset = target.Offset + target.Length;
                }
            }

            return output.ToArray();
        }

        private static void WriteReplacement(Stream output, SgEncodedImage encoded, ImageRecord target)
        {
            output.Write(encoded.Pixels, 0, encoded.Pixels.Length);
            target.Length = (uint)encoded.Pixels.Length;
            if (encoded.IsometricTopBytes.HasValue)
            {
                target.UncompressedLength = encoded.IsometricTopBytes.Value;
            }

            if (encoded.Alpha != null)
            {
                output.Write(encoded.Alpha, 0, encoded.Alpha.Length);
                target.AlphaLength = (uint)encoded.Alpha.Length;
            }
        }

        private static bool Overlaps(ImageRecord record, long start, long length)
        {
            var otherLength = (long)record.Length + record.AlphaLength;
            if (otherLength <= 0 || length <= 0)
            {
                return false;
            }

            var otherStart = DataStart(record);
            return otherStart < start + length && start < otherStart + otherLength;
        }

        private static bool SamePath(string left, string right)
        {
            try
            {
                return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                return false;
            }
        }

        private static string Internal555Name(SgContainer container)
        {
            return ChangeExtension(Path.GetFileName(container.SourcePath), ".555");
        }

        /// <summary>File name of the .555 file the record's own pixels live in.</summary>
        internal static string Get555Name(SgContainer container, ImageRecord record)
        {
            if (container == null || record == null)
            {
                return null;
            }

            if (container.IsLoose555)
            {
                return Path.GetFileName(container.SourcePath);
            }

            if (!record.IsExternal)
            {
                return Internal555Name(container);
            }

            return record.BitmapId < container.Bitmaps.Count
                ? ChangeExtension(container.Bitmaps[record.BitmapId].FileName, ".555")
                : null;
        }

        private static string GetOwnSourcePath(SgContainer container, ImageRecord record)
        {
            if (container.IsLoose555)
            {
                return container.SourcePath;
            }

            return Resolve555(container, Get555Name(container, record));
        }

        private static string Resolve555(SgContainer container, string fileName)
        {
            if (container == null || string.IsNullOrEmpty(fileName))
            {
                return null;
            }

            string path;
            return container.Available555Files.TryGetValue(fileName, out path) ? path : null;
        }

        private static void BuildImageEntries(SgContainer container)
        {
            for (var i = 1; i < container.Records.Count; i++)
            {
                var record = container.Records[i];
                var bitmap = record.BitmapId < container.Bitmaps.Count
                    ? container.Bitmaps[record.BitmapId]
                    : CreateMissingBitmap(record);
                container.BitmapByRecordIndex[record.Index] = bitmap;

                var data = GetDataRecord(container, record);
                var entry = new ImageEntry(container, record, bitmap)
                {
                    Group = FindGroup(container, record.Index),
                    Expected555Name = data == null ? null : Get555Name(container, data),
                    SourcePath = data == null ? null : GetOwnSourcePath(container, data)
                };
                entry.IsSystemImage = entry.Group != null && entry.Group.IsSystemBlock;
                entry.Resolution = ResolveImageName(container, entry);
                container.Images.Add(entry);
            }
        }

        private static BitmapRecord CreateMissingBitmap(ImageRecord record)
        {
            var name = "bitmap_" + record.BitmapId.ToString("D3");
            return new BitmapRecord
            {
                Id = record.BitmapId,
                FileName = name,
                FolderName = name,
                UseDefaultSource555 = true
            };
        }

        private static StructuralSubgroup FindGroup(SgContainer container, int imageIndex)
        {
            StructuralSubgroup matched = null;
            foreach (var group in container.StructuralSubgroups)
            {
                if (imageIndex < group.StartImage)
                {
                    break;
                }

                matched = group;
            }

            return matched != null && imageIndex <= matched.EndImage ? matched : null;
        }

        /// <summary>
        /// Names an image: the tail name table, the hand-made profiles of SprMain, SprMain2 and SprAmbient, the
        /// game's image tag of the group (when the library defines exactly the tags of its slot), the enemy
        /// library layout, and finally the source bitmap and the group number.
        /// </summary>
        private static ImageNameResolution ResolveImageName(SgContainer container, ImageEntry entry)
        {
            var record = entry.Record;
            var group = entry.Group;
            var bitmapName = entry.Bitmap?.FileName ?? string.Empty;
            var resolution = new ImageNameResolution
            {
                ImageId = record.Index,
                StructuralGroupId = group?.PhysicalOrder ?? 0,
                StructuralGroupIndex = group == null ? 0 : Math.Max(0, record.Index - group.StartImage),
                GroupNumber = group?.GroupNumber ?? -1,
                StructuralSubgroupStart = group?.StartImage ?? 0,
                StructuralSubgroupEnd = group?.EndImage ?? 0,
                TagId = group?.TagId,
                TagName = group?.TagName,
                RuntimeImageId = GetRuntimeImageId(container, record.Index),
                BmpGroupId = record.BmpGroupId,
                BmpNameRaw = bitmapName,
                FinalGroupName = string.IsNullOrWhiteSpace(bitmapName) ? "ungrouped" : bitmapName,
                FinalSubgroupName = string.Empty,
                NameSource = "bitmap"
            };

            if (group == null)
            {
                return resolution;
            }

            var groupLabel = "group_" + group.GroupNumber.ToString("D3");
            if (group.IsSystemBlock)
            {
                resolution.FinalGroupName = string.IsNullOrWhiteSpace(bitmapName) ? SystemBitmapName : bitmapName;
                resolution.NameSource = "system_block";
                return resolution;
            }

            if (!string.IsNullOrWhiteSpace(group.ExplicitTailName))
            {
                resolution.FinalGroupName = group.ExplicitTailName;
                resolution.FinalSubgroupName = group.ExplicitTailName;
                resolution.NameSource = "tail_name_table";
                return resolution;
            }

            StringGroupProfileEntry stringEntry;
            if (StringGroupProfile.TryResolve(container, record, group, out stringEntry))
            {
                resolution.FinalGroupName = stringEntry.GroupName;
                resolution.FinalSubgroupName = StringGroupProfile.GetSubgroupName(stringEntry, group, record);
                resolution.NameSource = "profile";
                return resolution;
            }

            var ambientEntry = SprAmbientProfile.FindEntry(container, record, group);
            if (ambientEntry != null)
            {
                resolution.FinalGroupName = ambientEntry.GroupName;
                resolution.FinalSubgroupName = SprAmbientProfile.GetSubgroupName(ambientEntry, record);
                resolution.NameSource = "profile";
                return resolution;
            }

            if (container.TagsMatchSlot && group.TagId.HasValue)
            {
                resolution.FinalSubgroupName = group.TagName ?? "tag_" + group.TagId.Value.ToString("D3");
                if (string.IsNullOrWhiteSpace(bitmapName))
                {
                    resolution.FinalGroupName = Path.GetFileNameWithoutExtension(container.SourcePath);
                }

                resolution.NameSource = group.TagName != null ? "image_tag" : "image_tag_number";
                return resolution;
            }

            if (TryApplyEnemyMacroRule(container, resolution, group))
            {
                return resolution;
            }

            resolution.FinalSubgroupName = groupLabel;
            resolution.NameSource = string.IsNullOrWhiteSpace(bitmapName) ? "group_number" : "bitmap";
            if (string.IsNullOrWhiteSpace(bitmapName))
            {
                resolution.FinalGroupName = groupLabel;
            }

            return resolution;
        }

        private static int? GetRuntimeImageId(SgContainer container, int imageIndex)
        {
            if (!container.FirstRuntimeImage.HasValue)
            {
                return null;
            }

            var local = imageIndex - (container.GameSkipsSystemImages ? SgConstants.SystemImageCount : 0);
            return local >= 1 ? container.FirstRuntimeImage.Value + local - 1 : (int?)null;
        }

        /// <summary>
        /// Finds the library's load slot from its name, the system images the game skips, the number of image
        /// tags it defines and, when the boot libraries before it are in the same folder, its first runtime image id.
        /// </summary>
        private static void IdentifyLibrary(SgContainer container)
        {
            var stem = Path.GetFileNameWithoutExtension(container.SourcePath) ?? string.Empty;
            var candidates = SgLibraryCatalog.GetCandidateSlots(stem);
            container.LibrarySlotCandidates = candidates;
            var firstIsSystem = container.Bitmaps.Count > 0
                && string.Equals(container.Bitmaps[0].FileName, SystemBitmapName, StringComparison.OrdinalIgnoreCase);
            var slotZero = candidates.Length > 0
                ? candidates.All(x => x == 0)
                : string.Equals(stem, SgLibraryCatalog.BootLibraries[0], StringComparison.OrdinalIgnoreCase);
            container.GameSkipsSystemImages = firstIsSystem && !slotZero;

            var skip = container.GameSkipsSystemImages ? SgConstants.SystemImageCount : 0;
            var tagCount = 0;
            foreach (var first in container.Header.GroupFirstImages)
            {
                if (first - skip > 0)
                {
                    tagCount++;
                }
            }

            container.TagCount = tagCount;
            if (candidates.Length == 0)
            {
                return;
            }

            var slot = candidates.FirstOrDefault(x => SgLibraryCatalog.ExpectedTagCount(x) == tagCount);
            if (SgLibraryCatalog.ExpectedTagCount(slot) != tagCount || !candidates.Contains(slot))
            {
                slot = candidates[0];
            }

            container.LibrarySlot = slot;
            container.FirstTag = SgLibraryCatalog.FirstTag(slot);
            container.ExpectedTagCount = SgLibraryCatalog.ExpectedTagCount(slot);
            container.FirstRuntimeImage = ComputeFirstRuntimeImage(container.SourceDirectory, slot);
        }

        /// <summary>
        /// First runtime image id of a slot: 1 plus the images of every boot library before it (without the
        /// system images they skip), read from the .sg3 files of the same folder; null when one is missing.
        /// </summary>
        private static int? ComputeFirstRuntimeImage(string directory, int slot)
        {
            if (slot == 0)
            {
                return 1;
            }

            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                return null;
            }

            var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.GetFiles(directory, "*.sg3"))
            {
                files[Path.GetFileNameWithoutExtension(file)] = file;
            }

            var first = 1;
            for (var i = 0; i < slot; i++)
            {
                string path;
                if (!files.TryGetValue(SgLibraryCatalog.BootLibraries[i], out path))
                {
                    return null;
                }

                var count = ReadLibraryImageCount(path, i);
                if (!count.HasValue)
                {
                    return null;
                }

                first += count.Value;
            }

            return first;
        }

        private static int? ReadLibraryImageCount(string path, int slot)
        {
            try
            {
                var buffer = new byte[SgConstants.HeaderSize + SgConstants.BitmapRecordSize];
                int read;
                using (var stream = File.OpenRead(path))
                {
                    read = stream.Read(buffer, 0, buffer.Length);
                }

                if (read < SgConstants.HeaderSize + 16)
                {
                    return null;
                }

                var imageCount = ReadInt32(buffer, 0x10);
                var firstBitmap = BinaryHelpers.ReadCString(buffer, SgConstants.HeaderSize, 65);
                var skip = slot != 0 && string.Equals(firstBitmap, SystemBitmapName, StringComparison.OrdinalIgnoreCase)
                    ? SgConstants.SystemImageCount
                    : 0;
                return Math.Max(0, imageCount - skip);
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>
        /// Builds the image groups from the 300-entry group table (ordered by first image; each runs to the image
        /// before the next one), with the system images first when the library starts with system.bmp, and gives
        /// every group the image tag the game assigns it: groups in group-number order whose first image lies past
        /// the skipped system images take the slot's tags one by one.
        /// </summary>
        private static void BuildGroups(SgContainer container)
        {
            container.StructuralSubgroups.Clear();
            var lastImage = container.Records.Count - 1;
            var table = container.Header.GroupFirstImages;
            var groups = new List<StructuralSubgroup>();
            var byNumber = new Dictionary<int, StructuralSubgroup>();
            for (var number = 0; number < table.Length; number++)
            {
                var first = (int)table[number];
                if (first <= 0 || first > lastImage)
                {
                    continue;
                }

                string tailName;
                container.TrailingGroupNames.TryGetValue(number, out tailName);
                var group = new StructuralSubgroup
                {
                    GroupNumber = number,
                    StartImage = first,
                    ExplicitTailName = tailName
                };
                groups.Add(group);
                byNumber[number] = group;
            }

            groups = groups.OrderBy(x => x.StartImage).ThenBy(x => x.GroupNumber).ToList();

            var firstIsSystem = container.Bitmaps.Count > 0
                && string.Equals(container.Bitmaps[0].FileName, SystemBitmapName, StringComparison.OrdinalIgnoreCase);
            if (firstIsSystem && lastImage >= 1 && (groups.Count == 0 || groups[0].StartImage > 1))
            {
                groups.Insert(0, new StructuralSubgroup
                {
                    GroupNumber = -1,
                    IsSystemBlock = true,
                    StartImage = 1
                });
                container.HasSystemBlock = true;
            }

            for (var i = 0; i < groups.Count; i++)
            {
                groups[i].PhysicalOrder = i + 1;
                groups[i].EndImage = i + 1 < groups.Count ? groups[i + 1].StartImage - 1 : lastImage;
            }

            var skip = container.GameSkipsSystemImages ? SgConstants.SystemImageCount : 0;
            var ordinal = 0;
            for (var number = 0; number < table.Length; number++)
            {
                if (table[number] - skip <= 0)
                {
                    continue;
                }

                StructuralSubgroup group;
                if (byNumber.TryGetValue(number, out group))
                {
                    group.TagOrdinal = ordinal;
                    if (container.FirstTag.HasValue)
                    {
                        group.TagId = container.FirstTag.Value + ordinal;
                        group.TagName = SgLibraryCatalog.GetTagName(group.TagId.Value);
                    }
                }

                ordinal++;
            }

            container.StructuralSubgroups.AddRange(groups);
        }

        private static bool TryApplyEnemyMacroRule(SgContainer container, ImageNameResolution resolution, StructuralSubgroup subgroup)
        {
            string macroName;
            if (!TryResolveEnemyMacroName(container, subgroup, out macroName))
            {
                return false;
            }

            resolution.FinalGroupName = macroName;
            resolution.FinalSubgroupName = GetEnemySubgroupName(
                macroName,
                subgroup.PhysicalOrder,
                resolution.StructuralGroupIndex,
                container.StructuralSubgroups.Count,
                subgroup.Count);
            resolution.NameSource = "enemy_layout";
            return true;
        }

        /// <summary>Old naming of the enemy libraries by their group layout, used when their tags do not match slot 2.</summary>
        private static bool TryResolveEnemyMacroName(SgContainer container, StructuralSubgroup subgroup, out string macroName)
        {
            macroName = null;
            if (container == null || subgroup == null)
            {
                return false;
            }

            var enemyRoles = TryGetEnemyRoleNames(container);
            var subgroupCount = container.StructuralSubgroups.Count;
            if (enemyRoles == null || (subgroupCount != 17 && subgroupCount != 10))
            {
                return false;
            }

            if (subgroupCount == 10)
            {
                macroName = GetCompactEnemyMacroName(container, subgroup, enemyRoles)
                    ?? GetClosestEnemyMacroName(container, subgroup, enemyRoles)
                    ?? enemyRoles.Missile;
                return !string.IsNullOrWhiteSpace(macroName);
            }

            if (subgroup.PhysicalOrder <= 4)
            {
                macroName = enemyRoles.Missile;
            }
            else if (subgroup.PhysicalOrder <= 7)
            {
                macroName = enemyRoles.Aux;
            }
            else if (subgroup.PhysicalOrder <= 10)
            {
                macroName = enemyRoles.Transport;
            }
            else if (subgroup.PhysicalOrder <= 13)
            {
                macroName = enemyRoles.Warship;
            }
            else
            {
                macroName = enemyRoles.Chariot;
            }

            return !string.IsNullOrWhiteSpace(macroName);
        }

        private static string GetCompactEnemyMacroName(SgContainer container, StructuralSubgroup subgroup, EnemyRoleNames enemyRoles)
        {
            var lengths = container.StructuralSubgroups.OrderBy(x => x.PhysicalOrder).Select(x => x.Count).ToArray();
            if (lengths.Length != 10 || !(lengths[1] <= 12 && lengths[4] <= 12))
            {
                return null;
            }

            if (subgroup.PhysicalOrder <= 3)
            {
                return enemyRoles.Missile;
            }

            if (subgroup.PhysicalOrder <= 6)
            {
                return enemyRoles.Aux;
            }

            return subgroup.PhysicalOrder == 7 ? enemyRoles.Transport : enemyRoles.Warship;
        }

        private sealed class EnemyRoleNames
        {
            public string Missile { get; set; }
            public string Aux { get; set; }
            public string Transport { get; set; }
            public string Warship { get; set; }
            public string Chariot { get; set; }
        }

        private static EnemyRoleNames TryGetEnemyRoleNames(SgContainer container)
        {
            if (container?.Bitmaps == null || container.Bitmaps.Count < 4)
            {
                return null;
            }

            string missile = null;
            string aux = null;
            string transport = null;
            string warship = null;
            string chariot = null;
            foreach (var bitmap in container.Bitmaps)
            {
                var name = bitmap?.FileName ?? string.Empty;
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                var upper = name.ToUpperInvariant();
                if (missile == null && (upper.Contains("MISSILE") || upper.Contains("_MISS") || upper.EndsWith("MISS", StringComparison.Ordinal)))
                {
                    missile = name;
                }
                else if (aux == null && upper.Contains("AUX"))
                {
                    aux = name;
                }
                else if (transport == null && upper.Contains("TRANSPORT"))
                {
                    transport = name;
                }
                else if (warship == null && upper.Contains("WARSHIP"))
                {
                    warship = name;
                }
                else if (chariot == null && upper.Contains("CHARIOT"))
                {
                    chariot = name;
                }
            }

            if (missile == null || aux == null || transport == null || warship == null)
            {
                return null;
            }

            return new EnemyRoleNames
            {
                Missile = missile,
                Aux = aux,
                Transport = transport,
                Warship = warship,
                Chariot = chariot ?? warship
            };
        }

        private static string GetEnemySubgroupName(string macroName, int physicalOrder, int structuralGroupIndex, int subgroupCount, int subgroupLength)
        {
            var directions = SpriteProfileCommon.EightWayDirections;
            var direction = directions[Math.Abs(structuralGroupIndex) % directions.Length];
            if (subgroupCount == 10)
            {
                if (subgroupLength == 8)
                {
                    return "Die";
                }

                if (subgroupLength == 88)
                {
                    return "Die_" + direction;
                }

                if (subgroupLength == 128
                    && (macroName.IndexOf("TRANSPORT", StringComparison.OrdinalIgnoreCase) >= 0
                        || macroName.IndexOf("WARSHIP", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    return "Dir" + ((Math.Abs(structuralGroupIndex) % 32) + 1).ToString("D2");
                }

                return direction;
            }

            switch (physicalOrder)
            {
                case 2:
                case 6:
                case 9:
                case 12:
                case 15:
                    return "Die";
                case 10:
                case 13:
                    return "Idle_" + direction;
                default:
                    return direction;
            }
        }

        private static string GetClosestEnemyMacroName(SgContainer container, StructuralSubgroup subgroup, EnemyRoleNames enemyRoles)
        {
            var frames = container.Records
                .Where(x => x.Index >= subgroup.StartImage && x.Index <= subgroup.EndImage && x.Width > 0 && x.Height > 0)
                .ToList();
            if (frames.Count == 0)
            {
                return null;
            }

            var maxWidth = frames.Max(x => (int)x.Width);
            var maxHeight = frames.Max(x => (int)x.Height);
            string bestName = null;
            var bestDistance = int.MaxValue;
            foreach (var candidateName in new[] { enemyRoles.Missile, enemyRoles.Aux, enemyRoles.Transport, enemyRoles.Warship })
            {
                var bitmap = container.Bitmaps.FirstOrDefault(x => string.Equals(x.FileName, candidateName, StringComparison.OrdinalIgnoreCase));
                if (bitmap == null)
                {
                    continue;
                }

                var distance = Math.Abs((int)bitmap.Width - maxWidth) + Math.Abs((int)bitmap.Height - maxHeight);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestName = candidateName;
                }
            }

            return bestName;
        }

        private static void Index555Files(SgContainer container, string sourceDirectory)
        {
            if (container == null || string.IsNullOrEmpty(sourceDirectory))
            {
                return;
            }

            foreach (var directory in new[] { sourceDirectory, Path.Combine(sourceDirectory, "555") })
            {
                if (!Directory.Exists(directory))
                {
                    continue;
                }

                foreach (var file in Directory.GetFiles(directory, "*.555"))
                {
                    var fileName = Path.GetFileName(file);
                    if (!container.Available555Files.ContainsKey(fileName))
                    {
                        container.Available555Files[fileName] = file;
                    }
                }
            }
        }

        /// <summary>
        /// Gives the images of the library's own .555 file the offsets the game reads them at. The game ignores
        /// their stored offsets and reads them one after another from byte 4 in record order (SpriteLibraryRead),
        /// so a record whose stored offset is something else (0 in some records of the "Dummy" libraries) still
        /// has its pixels at that place. The stored offsets are kept when the file is too short to hold the
        /// images that way.
        /// </summary>
        private static void ApplyGameReadOrder(SgContainer container)
        {
            var path = Resolve555(container, Internal555Name(container));
            if (path == null || container.Records.Skip(1).Any(x => x.IsExternal && SameName(Get555Name(container, x), Path.GetFileName(path))))
            {
                return;
            }

            long fileLength;
            try
            {
                fileLength = new FileInfo(path).Length;
            }
            catch (IOException)
            {
                return;
            }

            long end = SgConstants.PixelDataStart;
            foreach (var record in container.Records.Skip(1))
            {
                if (!record.IsExternal)
                {
                    end += (long)record.Length + record.AlphaLength;
                }
            }

            if (end > fileLength || end > uint.MaxValue)
            {
                return;
            }

            long cursor = SgConstants.PixelDataStart;
            foreach (var record in container.Records.Skip(1))
            {
                if (record.IsExternal)
                {
                    continue;
                }

                record.Offset = (uint)cursor;
                cursor += (long)record.Length + record.AlphaLength;
            }
        }

        private static bool SameName(string left, string right)
        {
            return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }

        private static string ChangeExtension(string fileName, string extension)
        {
            return string.IsNullOrEmpty(fileName) ? string.Empty : Path.ChangeExtension(fileName, extension);
        }

        private static int RecordSize(SgHeader header)
        {
            return header.Version >= SgConstants.AlphaVersion ? SgConstants.AlphaImageRecordSize : SgConstants.ImageRecordSize;
        }

        /// <summary>Offset of image record 0 (the unused record before image 1, native Sg3File.unusedImage).</summary>
        private const int RecordTableOffset = SgConstants.HeaderSize + (SgConstants.MaxBitmapRecords * SgConstants.BitmapRecordSize);

        private static SgHeader ReadHeader(byte[] bytes)
        {
            if (bytes == null || bytes.Length < SgConstants.HeaderSize)
            {
                throw new InvalidDataException("The file is too short to be an SG3 file.");
            }

            var header = new SgHeader
            {
                SgFileSize = ReadUInt32(bytes, 0),
                Version = ReadUInt32(bytes, 4),
                Unknown1 = ReadUInt32(bytes, 8),
                MaxImageRecords = ReadInt32(bytes, 12),
                NumImageRecords = ReadInt32(bytes, 16),
                NumBitmapRecords = ReadInt32(bytes, 20),
                NumBitmapRecordsWithoutSystem = ReadInt32(bytes, 24),
                TotalFileSize = ReadUInt32(bytes, 28),
                FileSize555 = ReadUInt32(bytes, 32),
                FileSizeExternal = ReadUInt32(bytes, 36)
            };

            for (var i = 0; i < SgConstants.GroupCount; i++)
            {
                header.GroupFirstImages[i] = ReadInt16(bytes, SgConstants.GroupTableOffset + (i * 2));
            }

            return header;
        }

        private static void ReadBitmapRecords(SgContainer container)
        {
            var bytes = container.Sg3Bytes;
            var count = Math.Max(0, Math.Min(container.Header.NumBitmapRecords, SgConstants.MaxBitmapRecords));
            for (var i = 0; i < count; i++)
            {
                var offset = SgConstants.HeaderSize + (i * SgConstants.BitmapRecordSize);
                if (offset + SgConstants.BitmapRecordSize > bytes.Length)
                {
                    break;
                }

                var record = new BitmapRecord
                {
                    Id = i,
                    FileName = BinaryHelpers.ReadCString(bytes, offset + 0, 65),
                    Comment = BinaryHelpers.ReadCString(bytes, offset + 65, 51),
                    Width = ReadUInt32(bytes, offset + 116),
                    Height = ReadUInt32(bytes, offset + 120),
                    NumImages = ReadUInt32(bytes, offset + 124),
                    StartIndex = ReadUInt32(bytes, offset + 128),
                    EndIndex = ReadUInt32(bytes, offset + 132),
                };
                record.FolderName = BinaryHelpers.SanitizeFolderName(Path.GetFileNameWithoutExtension(record.FileName));
                if (string.IsNullOrWhiteSpace(record.FileName))
                {
                    record.FolderName = "Bitmap_" + i.ToString("D3");
                }

                container.Bitmaps.Add(record);
            }
        }

        private static void ReadImageRecords(SgContainer container)
        {
            var bytes = container.Sg3Bytes;
            var recordSize = RecordSize(container.Header);
            var fit = (bytes.Length - RecordTableOffset) / recordSize;
            if (fit < 1)
            {
                throw new InvalidDataException("The SG3 file ends before its image table.");
            }

            var count = Math.Max(0, Math.Min(container.Header.NumImageRecords, fit - 1));
            var hasAlpha = recordSize == SgConstants.AlphaImageRecordSize;
            for (var i = 0; i <= count; i++)
            {
                container.Records.Add(ReadImageRecord(bytes, RecordTableOffset + (i * recordSize), i, hasAlpha));
            }
        }

        private static ImageRecord ReadImageRecord(byte[] bytes, int offset, int index, bool hasAlpha)
        {
            return new ImageRecord
            {
                Index = index,
                Offset = ReadUInt32(bytes, offset + 0x00),
                StoredOffset = ReadUInt32(bytes, offset + 0x00),
                Length = ReadUInt32(bytes, offset + 0x04),
                UncompressedLength = ReadUInt32(bytes, offset + 0x08),
                LibraryIndex = ReadUInt32(bytes, offset + 0x0C),
                InvertOffset = ReadInt32(bytes, offset + 0x10),
                Width = ReadInt16(bytes, offset + 0x14),
                Height = ReadInt16(bytes, offset + 0x16),
                Reserved18 = ReadUInt32(bytes, offset + 0x18),
                TagId = ReadUInt16(bytes, offset + 0x1C),
                NumSprites = ReadInt16(bytes, offset + 0x1E),
                SpriteOffsetX = ReadInt16(bytes, offset + 0x22),
                SpriteOffsetY = ReadInt16(bytes, offset + 0x24),
                CanReverse = bytes[offset + 0x30] != 0,
                DrawType = bytes[offset + 0x32],
                IsFullyCompressed = bytes[offset + 0x33] != 0,
                IsExternal = bytes[offset + 0x34] != 0,
                HasIsometricTop = bytes[offset + 0x35] != 0,
                BitmapId = bytes[offset + 0x38],
                SpeedId = bytes[offset + 0x3A],
                PreviewAnimationFrame = bytes[offset + 0x3C],
                HasLinkedVariant = bytes[offset + 0x3E] != 0,
                AlphaOffset = hasAlpha ? ReadUInt32(bytes, offset + 0x40) : 0,
                AlphaLength = hasAlpha ? ReadUInt32(bytes, offset + 0x44) : 0,
            };
        }

        /// <summary>Reads the optional table of 48-byte group names after the image records (one per group number).</summary>
        private static void ReadTrailingGroupNames(SgContainer container)
        {
            if (container.Header.MaxImageRecords <= 0)
            {
                return;
            }

            var recordSize = RecordSize(container.Header);
            var trailingTableOffset = (long)RecordTableOffset + ((long)container.Header.MaxImageRecords * recordSize);
            var trailingTableSize = SgConstants.TrailingGroupNameCount * SgConstants.TrailingGroupNameSize;
            if (trailingTableOffset + trailingTableSize > container.Sg3Bytes.Length)
            {
                return;
            }

            for (var i = 0; i < SgConstants.TrailingGroupNameCount; i++)
            {
                var offset = (int)trailingTableOffset + (i * SgConstants.TrailingGroupNameSize);
                var name = BinaryHelpers.ReadCString(container.Sg3Bytes, offset, SgConstants.TrailingGroupNameSize);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    container.TrailingGroupNames[i] = name;
                }
            }
        }

        private static Tuple<int, int> GuessRaw555Dimensions(int byteLength)
        {
            if (byteLength == 640 * 480 * 2) return Tuple.Create(640, 480);
            if (byteLength == 800 * 600 * 2) return Tuple.Create(800, 600);
            if (byteLength == 1024 * 768 * 2) return Tuple.Create(1024, 768);
            if (byteLength % 2 != 0) throw new InvalidDataException("RAW .555 size must be even.");

            var pixels = byteLength / 2;
            Tuple<int, int> best = null;
            var bestScore = double.MaxValue;
            for (var w = 16; w * w <= pixels; w++)
            {
                if (pixels % w != 0) continue;
                var h = pixels / w;
                if (h < 16) continue;
                var score = Math.Abs(((double)h / w) - 1.0);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = Tuple.Create(w, h);
                }
            }

            if (best == null) throw new InvalidDataException("Could not infer RAW .555 dimensions.");
            return best;
        }

        private static ImageRecord CloneRecord(ImageRecord source)
        {
            return new ImageRecord
            {
                Index = source.Index,
                Offset = source.Offset,
                StoredOffset = source.StoredOffset,
                Length = source.Length,
                UncompressedLength = source.UncompressedLength,
                LibraryIndex = source.LibraryIndex,
                InvertOffset = source.InvertOffset,
                Width = source.Width,
                Height = source.Height,
                Reserved18 = source.Reserved18,
                TagId = source.TagId,
                NumSprites = source.NumSprites,
                SpriteOffsetX = source.SpriteOffsetX,
                SpriteOffsetY = source.SpriteOffsetY,
                CanReverse = source.CanReverse,
                DrawType = source.DrawType,
                IsFullyCompressed = source.IsFullyCompressed,
                IsExternal = source.IsExternal,
                HasIsometricTop = source.HasIsometricTop,
                BitmapId = source.BitmapId,
                SpeedId = source.SpeedId,
                PreviewAnimationFrame = source.PreviewAnimationFrame,
                HasLinkedVariant = source.HasLinkedVariant,
                AlphaOffset = source.AlphaOffset,
                AlphaLength = source.AlphaLength,
            };
        }

        private static ushort ReadUInt16(byte[] data, int offset)
        {
            return BitConverter.ToUInt16(data, offset);
        }

        private static short ReadInt16(byte[] data, int offset)
        {
            return BitConverter.ToInt16(data, offset);
        }

        private static uint ReadUInt32(byte[] data, int offset)
        {
            return BitConverter.ToUInt32(data, offset);
        }

        private static int ReadInt32(byte[] data, int offset)
        {
            return BitConverter.ToInt32(data, offset);
        }

        private static void WriteUInt32(byte[] data, int offset, uint value)
        {
            var bytes = BitConverter.GetBytes(value);
            Buffer.BlockCopy(bytes, 0, data, offset, 4);
        }
    }
}
