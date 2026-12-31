using System;

namespace PharaohGameTools.Core
{
    /// <summary>Pixels of an image entry as the tools show and export them (replacement or decoded original).</summary>
    internal static class ImagingCodec
    {
        /// <summary>Returns a copy of the image the caller owns: the replacement if any, else the decoded original (cached).</summary>
        public static SgPixels DecodeImage(SgContainer container, ImageEntry entry)
        {
            if (entry == null)
            {
                throw new ArgumentNullException(nameof(entry));
            }

            lock (entry)
            {
                if (entry.ReplacementPixels != null)
                {
                    return entry.ReplacementPixels.Clone();
                }

                if (entry.CachedPixels == null)
                {
                    entry.CachedPixels = DecodeOriginalImage(container, entry.Record.Index);
                }

                return entry.CachedPixels.Clone();
            }
        }

        /// <summary>Decodes an image as the game draws it, ignoring any replacement.</summary>
        public static SgPixels DecodeOriginalImage(SgContainer container, int recordIndex)
        {
            return SgArchive.DecodeOriginal(container, recordIndex).Composite;
        }

        /// <summary>Sets the replacement of an image and marks its container as changed.</summary>
        public static void SetReplacement(ImageEntry entry, SgPixels pixels)
        {
            lock (entry)
            {
                entry.ReplacementPixels = pixels;
                entry.CachedPixels = null;
            }

            entry.IsModified = true;
            entry.Container.HasPendingChanges = true;
        }

        public static bool LookTheSame(SgPixels left, SgPixels right)
        {
            return SgImageCodec.LookTheSame(left, right);
        }
    }
}
