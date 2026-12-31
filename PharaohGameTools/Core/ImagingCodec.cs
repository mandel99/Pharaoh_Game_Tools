using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace PharaohGameTools.Core
{
    /// <summary>System.Drawing view of the pixel codec (<see cref="SgImageCodec"/>).</summary>
    internal static class ImagingCodec
    {
        /// <summary>Returns a copy of the image the caller owns: the replacement if any, else the decoded original (cached).</summary>
        public static Bitmap DecodeImage(SgContainer container, ImageEntry entry)
        {
            // GDI+ bitmaps must not be read by two threads at once; the preview decodes on worker threads.
            lock (entry)
            {
                if (entry.ReplacementBitmap != null)
                {
                    return CloneBitmap(entry.ReplacementBitmap);
                }

                if (entry.CachedPreview != null)
                {
                    return CloneBitmap(entry.CachedPreview);
                }

                var bitmap = DecodeOriginalImage(container, entry.Record.Index);
                entry.CachedPreview = CloneBitmap(bitmap);
                return bitmap;
            }
        }

        /// <summary>Decodes an image as the game draws it, ignoring any replacement.</summary>
        public static Bitmap DecodeOriginalImage(SgContainer container, int recordIndex)
        {
            return ToBitmap(SgArchive.DecodeOriginal(container, recordIndex).Composite);
        }

        public static Bitmap CloneBitmap(Bitmap source)
        {
            return new Bitmap(source);
        }

        public static Bitmap ToBitmap(SgPixels pixels)
        {
            if (pixels == null)
            {
                throw new ArgumentNullException(nameof(pixels));
            }

            var bitmap = new Bitmap(pixels.Width, pixels.Height, PixelFormat.Format32bppArgb);
            var data = bitmap.LockBits(new Rectangle(0, 0, pixels.Width, pixels.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                var row = new int[pixels.Width];
                for (var y = 0; y < pixels.Height; y++)
                {
                    Buffer.BlockCopy(pixels.Argb, y * pixels.Width * 4, row, 0, pixels.Width * 4);
                    Marshal.Copy(row, 0, IntPtr.Add(data.Scan0, y * data.Stride), pixels.Width);
                }
            }
            finally
            {
                bitmap.UnlockBits(data);
            }

            return bitmap;
        }

        public static SgPixels ToPixels(Bitmap bitmap)
        {
            if (bitmap == null)
            {
                throw new ArgumentNullException(nameof(bitmap));
            }

            var pixels = new SgPixels(bitmap.Width, bitmap.Height);
            var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var row = new int[bitmap.Width];
                for (var y = 0; y < bitmap.Height; y++)
                {
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, bitmap.Width);
                    Buffer.BlockCopy(row, 0, pixels.Argb, y * bitmap.Width * 4, bitmap.Width * 4);
                }
            }
            finally
            {
                bitmap.UnlockBits(data);
            }

            return pixels;
        }

        /// <summary>True when both bitmaps have the same size and every pixel looks the same once stored as RGB555.</summary>
        public static bool LookTheSame(Bitmap left, Bitmap right)
        {
            if (left == null || right == null || left.Width != right.Width || left.Height != right.Height)
            {
                return false;
            }

            return SgImageCodec.LookTheSame(ToPixels(left), ToPixels(right));
        }
    }
}
