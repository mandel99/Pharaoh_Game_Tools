using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using PharaohGameTools.Core;
using System.Runtime.InteropServices;

namespace PharaohGameTools.Desktop.Infrastructure;

/// <summary>
/// Conversions between the core pixel buffers and Avalonia bitmaps.
/// </summary>
internal static class BitmapInterop
{
    public static readonly string[] ImportExtensions = { ".png", ".bmp", ".jpg", ".jpeg", ".gif", ".webp" };

    /// <summary>
    /// Writes 0xAARRGGBB pixels (straight alpha) into a bitmap, reusing <paramref name="reuse"/> when it has the same size.
    /// </summary>
    public static WriteableBitmap ToBitmap(uint[] argb, int width, int height, WriteableBitmap? reuse = null)
    {
        WriteableBitmap bitmap = Ensure(reuse, width, height, AlphaFormat.Unpremul);
        using ILockedFramebuffer buffer = bitmap.Lock();
        int[] signed = MemoryMarshal.Cast<uint, int>(argb).ToArray();
        CopyRows(buffer, width, height, rowStart => Marshal.Copy(signed, rowStart * width, buffer.Address + rowStart * buffer.RowBytes, width));
        return bitmap;
    }

    /// <summary>
    /// Writes opaque BGRA bytes (four per pixel) into a bitmap.
    /// </summary>
    public static WriteableBitmap FromBgra(byte[] bgra, int width, int height, WriteableBitmap? reuse = null)
    {
        WriteableBitmap bitmap = Ensure(reuse, width, height, AlphaFormat.Opaque);
        using ILockedFramebuffer buffer = bitmap.Lock();
        int rowBytes = width * 4;
        CopyRows(buffer, width, height, y => Marshal.Copy(bgra, y * rowBytes, buffer.Address + y * buffer.RowBytes, rowBytes));
        return bitmap;
    }

    /// <summary>
    /// Loads an image file as straight-alpha pixels. PNG files use the exact core decoder;
    /// other formats go through the platform image decoder.
    /// </summary>
    public static SgPixels LoadImageFile(string path)
    {
        if (string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase))
        {
            return SgPng.Load(path);
        }

        using FileStream stream = File.OpenRead(path);
        using var decoded = new Bitmap(stream);
        int width = decoded.PixelSize.Width;
        int height = decoded.PixelSize.Height;

        // Draw into a straight-alpha BGRA buffer so the byte layout is known.
        using var target = new WriteableBitmap(decoded.PixelSize, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using (ILockedFramebuffer buffer = target.Lock())
        {
            decoded.CopyPixels(buffer, AlphaFormat.Unpremul);
        }

        var pixels = new SgPixels(width, height);
        using (ILockedFramebuffer buffer = target.Lock())
        {
            var row = new int[width];
            for (int y = 0; y < height; y++)
            {
                Marshal.Copy(buffer.Address + y * buffer.RowBytes, row, 0, width);
                for (int x = 0; x < width; x++)
                {
                    uint value = unchecked((uint)row[x]);
                    pixels.Argb[y * width + x] = (value >> 24) == 0 ? 0u : value;
                }
            }
        }

        return pixels;
    }

    private static WriteableBitmap Ensure(WriteableBitmap? reuse, int width, int height, AlphaFormat alphaFormat)
    {
        if (reuse != null && reuse.PixelSize.Width == width && reuse.PixelSize.Height == height)
        {
            return reuse;
        }

        return new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, alphaFormat);
    }

    private static void CopyRows(ILockedFramebuffer buffer, int width, int height, Action<int> copyRow)
    {
        if (buffer.Size.Width != width || buffer.Size.Height != height)
        {
            throw new InvalidOperationException("Bitmap size does not match the pixel data.");
        }

        for (int y = 0; y < height; y++)
        {
            copyRow(y);
        }
    }
}
