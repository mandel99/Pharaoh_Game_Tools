using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace PharaohGameTools.Core
{
    internal sealed class SgHeader
    {
        public uint SgFileSize { get; set; }
        public uint Version { get; set; }
        public uint Unknown1 { get; set; }
        public int MaxImageRecords { get; set; }
        public int NumImageRecords { get; set; }
        public int NumBitmapRecords { get; set; }
        public int NumBitmapRecordsWithoutSystem { get; set; }
        public uint TotalFileSize { get; set; }
        public uint FileSize555 { get; set; }
        public uint FileSizeExternal { get; set; }

        /// <summary>
        /// First image (1-based image number) of each of the 300 image groups (offset 0x50 of the file).
        /// 0 marks an unused group. Every used group takes one image tag when the game loads the library.
        /// </summary>
        public short[] GroupFirstImages { get; set; } = new short[SgConstants.GroupCount];
    }

    internal sealed class BitmapRecord
    {
        public int Id { get; set; }
        public string FileName { get; set; }
        public string Comment { get; set; }
        public uint Width { get; set; }
        public uint Height { get; set; }
        public uint NumImages { get; set; }
        public uint StartIndex { get; set; }
        public uint EndIndex { get; set; }
        public string FolderName { get; set; }
        public string Source555Name { get; set; }
        public bool IsExternal { get; set; }
        public bool UseDefaultSource555 { get; set; }
    }

    /// <summary>
    /// Kind of pixel data of an image record, decided the way the game's image draw dispatches it
    /// (LostTomb game/rendering/ImageDraw.c and web/js/assets/sg3.js).
    /// </summary>
    internal enum SgImageKind
    {
        /// <summary>No size, or an isometric width the game never draws (10 and 26 pixels).</summary>
        Empty,
        /// <summary>Raw RGB555 pixels, width * height * 2 bytes, 0xF81F is transparent.</summary>
        Raw,
        /// <summary>Run-length rows: 255 n skips n pixels, 1..16 copies that many pixels.</summary>
        Compressed,
        /// <summary>One packed 58 x 30 terrain diamond (draw type 30, width 58, no top); drawn 30 rows high.</summary>
        Diamond,
        /// <summary>n x n packed terrain diamonds of a 2..6 tile footprint (draw type 30) without a top.</summary>
        Footprint,
        /// <summary>Footprint diamonds followed by a run-length top that is drawn again above the neighbours.</summary>
        Isometric
    }

    /// <summary>
    /// One 64-byte (72 with alpha) image record of an .sg3 file. Field offsets follow the native
    /// SpriteImageRecordContext of LostTomb (game/assets/SpriteLibraries.h).
    /// </summary>
    internal sealed class ImageRecord
    {
        public int Index { get; set; }
        /// <summary>
        /// +0x00 offset of the pixels in the .555 file; for external images the stored value is the offset plus one.
        /// For an image of the library's own .555 file this is where the game reads it, which is not always
        /// the stored value (see SgArchive.ApplyGameReadOrder).
        /// </summary>
        public uint Offset { get; set; }
        /// <summary>The value of +0x00 as the .sg3 file stores it.</summary>
        public uint StoredOffset { get; set; }
        /// <summary>+0x04 bytes of pixel data.</summary>
        public uint Length { get; set; }
        /// <summary>+0x08 bytes of the footprint diamonds before the run-length top of an isometric image.</summary>
        public uint UncompressedLength { get; set; }
        /// <summary>+0x0C library index (set by the game at load time).</summary>
        public uint LibraryIndex { get; set; }
        /// <summary>+0x10 offset of the linked image whose pixels a mirrored record draws.</summary>
        public int InvertOffset { get; set; }
        /// <summary>+0x14</summary>
        public short Width { get; set; }
        /// <summary>+0x16</summary>
        public short Height { get; set; }
        /// <summary>+0x18 (unused by the game).</summary>
        public uint Reserved18 { get; set; }
        /// <summary>+0x1C image tag (written by the game at load time).</summary>
        public ushort TagId { get; set; }
        /// <summary>+0x1E number of animation frames that follow this image.</summary>
        public short NumSprites { get; set; }
        /// <summary>+0x22</summary>
        public short SpriteOffsetX { get; set; }
        /// <summary>+0x24</summary>
        public short SpriteOffsetY { get; set; }
        /// <summary>+0x30 the animation runs forward and then backward.</summary>
        public bool CanReverse { get; set; }
        /// <summary>+0x32 draw type: 0 plain, 1 raw, 2 L pixel, 10/12/13 raw squares, 20 compressed colour, 30 isometric.</summary>
        public byte DrawType { get; set; }
        /// <summary>+0x33</summary>
        public bool IsFullyCompressed { get; set; }
        /// <summary>+0x34 the pixels live in the .555 file named after the record's bitmap.</summary>
        public bool IsExternal { get; set; }
        /// <summary>+0x35</summary>
        public bool HasIsometricTop { get; set; }
        /// <summary>+0x38 index into the bitmap table (names the source bitmap and the external .555 file).</summary>
        public byte BitmapId { get; set; }
        /// <summary>+0x3A animation speed slot.</summary>
        public byte SpeedId { get; set; }
        /// <summary>+0x3C</summary>
        public byte PreviewAnimationFrame { get; set; }
        /// <summary>+0x3E the record draws the image at Index + InvertOffset mirrored horizontally.</summary>
        public bool HasLinkedVariant { get; set; }
        public uint AlphaOffset { get; set; }
        public uint AlphaLength { get; set; }

        public byte BmpGroupId => BitmapId;

        /// <summary>Draw type in the low byte and the compressed flag in the high byte (the old 16-bit view of +0x32).</summary>
        public ushort Type => (ushort)(DrawType | (IsFullyCompressed ? 0x100 : 0));

        public int AnimationFrames => Math.Max(0, (int)NumSprites);

        public SgImageKind Kind => SgImageLayout.Classify(this);

        public bool IsMirror => HasLinkedVariant;

        public bool HasData => Length > 0;

        public int? MirrorOfIndex
        {
            get
            {
                if (!IsMirror || InvertOffset == 0)
                {
                    return null;
                }

                var value = Index + InvertOffset;
                return value >= 1 ? (int?)value : null;
            }
        }
    }

    /// <summary>
    /// One image group of the group table, or the block of 200 system images that precedes the groups of a
    /// library whose first bitmap is system.bmp.
    /// </summary>
    internal sealed class StructuralSubgroup
    {
        /// <summary>Slot in the 300-entry group table, or -1 for the system block.</summary>
        public int GroupNumber { get; set; } = -1;
        public bool IsSystemBlock { get; set; }
        public int StartImage { get; set; }
        public int EndImage { get; set; }
        /// <summary>1-based position among all groups ordered by their first image (the system block first).</summary>
        public int PhysicalOrder { get; set; }
        /// <summary>0-based position among the groups that take an image tag when the game loads the library.</summary>
        public int TagOrdinal { get; set; } = -1;
        /// <summary>Global image tag (ImageGroups.h numbering), when the library's load slot is known.</summary>
        public int? TagId { get; set; }
        public string TagName { get; set; }
        public string ExplicitTailName { get; set; }

        public int Count => EndImage >= StartImage ? EndImage - StartImage + 1 : 0;
    }

    internal sealed class ImageNameResolution
    {
        public int ImageId { get; set; }
        public int StructuralGroupId { get; set; }
        public int StructuralGroupIndex { get; set; }
        public int GroupNumber { get; set; } = -1;
        public int StructuralSubgroupStart { get; set; }
        public int StructuralSubgroupEnd { get; set; }
        public int? TagId { get; set; }
        public string TagName { get; set; }
        public int? RuntimeImageId { get; set; }
        public int BmpGroupId { get; set; }
        public string BmpNameRaw { get; set; }
        public string FinalGroupName { get; set; }
        public string FinalSubgroupName { get; set; }
        public string NameSource { get; set; }
    }

    internal sealed class ImageEntry
    {
        public ImageEntry(SgContainer container, ImageRecord record, BitmapRecord bitmap)
        {
            Container = container;
            Record = record;
            Bitmap = bitmap;
            DisplayId = record.Index;
        }

        public SgContainer Container { get; }
        public ImageRecord Record { get; }
        public BitmapRecord Bitmap { get; }
        public int DisplayId { get; }
        public ImageNameResolution Resolution { get; set; }
        /// <summary>The image group (or system block) that holds the image, null when the library has no groups.</summary>
        public StructuralSubgroup Group { get; set; }
        /// <summary>Full path of the .555 file that holds the pixels, null when it was not found.</summary>
        public string SourcePath { get; set; }
        /// <summary>File name of the .555 file the game reads the pixels from (found or not).</summary>
        public string Expected555Name { get; set; }
        public bool IsSystemImage { get; set; }
        public string Name
        {
            get
            {
                if (Resolution != null
                    && !string.IsNullOrWhiteSpace(Resolution.BmpNameRaw)
                    && (Resolution.BmpGroupId != 0 || string.Equals(Resolution.BmpNameRaw, "system.bmp", StringComparison.OrdinalIgnoreCase)))
                {
                    return Resolution.BmpNameRaw;
                }

                if (!string.IsNullOrWhiteSpace(Source555Name))
                {
                    return Path.GetFileNameWithoutExtension(Source555Name);
                }

                if (!string.IsNullOrWhiteSpace(Expected555Name))
                {
                    return Path.GetFileNameWithoutExtension(Expected555Name);
                }

                return Container != null && !string.IsNullOrWhiteSpace(Container.SourcePath)
                    ? Path.GetFileNameWithoutExtension(Container.SourcePath)
                    : GroupName;
            }
        }
        public string GroupName
        {
            get
            {
                if (Resolution != null && !string.IsNullOrWhiteSpace(Resolution.FinalGroupName))
                {
                    return Resolution.FinalGroupName;
                }

                return Bitmap?.FileName ?? "Unknown";
            }
        }
        public string SubgroupName
        {
            get
            {
                var subgroupName = Resolution?.FinalSubgroupName ?? string.Empty;
                if (string.IsNullOrWhiteSpace(subgroupName))
                {
                    return string.Empty;
                }

                var groupName = GroupName;
                if (!string.IsNullOrWhiteSpace(groupName))
                {
                    if (string.Equals(subgroupName, groupName, StringComparison.OrdinalIgnoreCase))
                    {
                        return string.Empty;
                    }

                    var prefix = groupName + "__";
                    if (subgroupName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        subgroupName = subgroupName.Substring(prefix.Length);
                    }
                }

                var separatorIndex = subgroupName.IndexOf("__", StringComparison.Ordinal);
                if (separatorIndex >= 0)
                {
                    subgroupName = subgroupName.Substring(0, separatorIndex);
                }

                return subgroupName;
            }
        }
        public string NameSource => Resolution?.NameSource ?? string.Empty;
        public string Source555Name => string.IsNullOrEmpty(SourcePath) ? string.Empty : Path.GetFileName(SourcePath);
        public bool IsModified { get; set; }
        /// <summary>Pixels that replace the image when the container is saved, or null.</summary>
        public SgPixels ReplacementPixels { get; set; }
        /// <summary>Decoded original pixels, kept after the first decode.</summary>
        public SgPixels CachedPixels { get; set; }

        public override string ToString()
        {
            return string.Format("{0:D4} - {1}", DisplayId, GroupName);
        }
    }

    internal sealed class SgContainer
    {
        public string DisplayName { get; set; }
        public string SourcePath { get; set; }
        public string SourceDirectory { get; set; }
        public bool IsLoose555 { get; set; }
        public bool HasPendingChanges { get; set; }
        public List<BitmapRecord> Bitmaps { get; } = new List<BitmapRecord>();
        public List<ImageRecord> Records { get; } = new List<ImageRecord>();
        public List<ImageEntry> Images { get; } = new List<ImageEntry>();
        /// <summary>Groups ordered by their first image; the system block, when present, comes first.</summary>
        public List<StructuralSubgroup> StructuralSubgroups { get; } = new List<StructuralSubgroup>();
        public Dictionary<int, BitmapRecord> BitmapByRecordIndex { get; } = new Dictionary<int, BitmapRecord>();
        public Dictionary<int, string> TrailingGroupNames { get; } = new Dictionary<int, string>();
        /// <summary>Library slot the game loads this file into (SpriteLibraryLoadFile index), when known.</summary>
        public int? LibrarySlot { get; set; }
        /// <summary>Every slot a library of this name can be loaded into; more than one leaves the choice open.</summary>
        public int[] LibrarySlotCandidates { get; set; } = new int[0];
        /// <summary>First image tag of the library's slot, when known.</summary>
        public int? FirstTag { get; set; }
        /// <summary>Number of tags the game expects in the library's slot (tag sync check), when known.</summary>
        public int? ExpectedTagCount { get; set; }
        /// <summary>Number of groups that take a tag in this file.</summary>
        public int TagCount { get; set; }
        /// <summary>The library defines exactly the tags of its slot, so the tag ids name its groups.</summary>
        public bool TagsMatchSlot => LibrarySlot.HasValue && ExpectedTagCount == TagCount;
        /// <summary>First runtime image id of the library when every boot library before it is the standard one.</summary>
        public int? FirstRuntimeImage { get; set; }
        /// <summary>The first 200 images are system images (first bitmap is system.bmp and the first group starts after them).</summary>
        public bool HasSystemBlock { get; set; }
        /// <summary>The game skips the system images of this library and the first 0x992E bytes of its .555 file.</summary>
        public bool GameSkipsSystemImages { get; set; }
        public Dictionary<string, byte[]> SourceBytes { get; } = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Available555Files { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public byte[] Sg3Bytes { get; set; }
        public SgHeader Header { get; set; }
        public int LooseWidth { get; set; }
        public int LooseHeight { get; set; }
        public byte[] Loose555Bytes { get; set; }
    }

    internal sealed class ArchiveItem
    {
        public string Path { get; set; }
        public string SourceDirectory { get; set; }
        public bool IsLoose555 { get; set; }
        public bool IsLoaded { get; set; }
        public bool WasSaved { get; set; }
        public string LoadError { get; set; }
        public SgContainer Container { get; set; }
        public Task<SgContainer> LoadingTask { get; set; }

        public string DisplayName => System.IO.Path.GetFileName(Path);
    }

    internal sealed class SaveResult
    {
        public List<string> WrittenFiles { get; } = new List<string>();
    }

    internal sealed class ScanResult
    {
        public List<SgContainer> Containers { get; } = new List<SgContainer>();
        public List<string> Errors { get; } = new List<string>();
    }

    internal static class SgConstants
    {
        public const int HeaderSize = 680;
        /// <summary>Offset of the 300 group first-image numbers (native Sg3File.groupFirstImages).</summary>
        public const int GroupTableOffset = 0x50;
        public const int GroupCount = 300;
        public const int BitmapRecordSize = 200;
        public const int MaxBitmapRecords = 200;
        public const int ImageRecordSize = 64;
        public const int AlphaImageRecordSize = 72;
        /// <summary>Version from which records carry an alpha stream (72-byte records).</summary>
        public const uint AlphaVersion = 0xD6;
        public const int TrailingGroupNameCount = 300;
        public const int TrailingGroupNameSize = 48;
        /// <summary>System images at the start of a library whose first bitmap is system.bmp.</summary>
        public const int SystemImageCount = 200;
        /// <summary>Bytes of the system images that the game skips in the .555 file of such a library (not the first one).</summary>
        public const int SystemPixelBytes = 0x992E;
        /// <summary>The first image of an .555 file starts after this many bytes.</summary>
        public const int PixelDataStart = 4;
        public const ushort TransparentColor = 0xF81F;
        public const byte DrawTypeIsometric = 30;
        public const byte DrawTypeCompressedColor = 20;
    }
}
