using System;
using System.Collections.Generic;

namespace PharaohGameTools.Core
{
    /// <summary>
    /// Decoded pixels in 0xAARRGGBB order, with the 16-bit value each pixel was read from
    /// (-1 where the image stores no pixel), so an unchanged pixel can be written back bit for bit.
    /// </summary>
    internal sealed class SgPixels
    {
        public SgPixels(int width, int height)
        {
            if (width <= 0 || height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(width), "An image needs a positive size.");
            }

            Width = width;
            Height = height;
            Argb = new uint[width * height];
            Source = new int[width * height];
            for (var i = 0; i < Source.Length; i++)
            {
                Source[i] = -1;
            }
        }

        public int Width { get; }
        public int Height { get; }
        public uint[] Argb { get; }
        public int[] Source { get; }

        public bool IsOpaque(int index)
        {
            return (Argb[index] >> 24) != 0;
        }

        public SgPixels Clone()
        {
            var copy = new SgPixels(Width, Height);
            Array.Copy(Argb, copy.Argb, Argb.Length);
            Array.Copy(Source, copy.Source, Source.Length);
            return copy;
        }
    }

    /// <summary>An image as the game draws it, and for isometric images also its two layers.</summary>
    internal sealed class SgDecodedImage
    {
        public SgImageKind Kind { get; set; }
        /// <summary>The whole image (footprint with the top drawn over it).</summary>
        public SgPixels Composite { get; set; }
        /// <summary>The terrain diamonds of a diamond, footprint or isometric image.</summary>
        public SgPixels Footprint { get; set; }
        /// <summary>The run-length top of an isometric image (only its own pixels).</summary>
        public SgPixels Top { get; set; }
        public bool Mirrored { get; set; }
    }

    internal sealed class SgEncodedImage
    {
        /// <summary>Pixel bytes of the record (without the alpha stream).</summary>
        public byte[] Pixels { get; set; }
        /// <summary>Bytes of the footprint before the run-length top (record +0x08) of an isometric image, otherwise null.</summary>
        public uint? IsometricTopBytes { get; set; }
        /// <summary>Alpha stream of records that carry one, otherwise null.</summary>
        public byte[] Alpha { get; set; }
    }

    /// <summary>
    /// Decoder and encoder of the .555 pixel data, without any dependency on System.Drawing.
    /// Follows the native draw paths of LostTomb: raw RGB555 (0xF81F is transparent), run-length rows
    /// (255 n skips n pixels, 1..16 copies that many), packed 58 x 30 diamonds, n x n footprints and
    /// the run-length top of isometric images.
    /// </summary>
    internal static class SgImageCodec
    {
        public static SgDecodedImage Decode(ImageRecord record, byte[] data, int start, bool transparentKey = true)
        {
            if (record == null)
            {
                throw new ArgumentNullException(nameof(record));
            }

            data = data ?? new byte[0];
            var kind = SgImageLayout.Classify(record);
            var width = SgImageLayout.DecodedWidth(record);
            var height = SgImageLayout.DecodedHeight(record);
            var end = (int)Math.Min((long)data.Length, (long)Math.Max(0, start) + record.Length);
            var result = new SgDecodedImage { Kind = kind };

            switch (kind)
            {
                case SgImageKind.Raw:
                    result.Composite = new SgPixels(width, height);
                    DecodeRaw(result.Composite, data, start, end, transparentKey);
                    break;
                case SgImageKind.Compressed:
                    result.Composite = new SgPixels(width, height);
                    DecodeRle(result.Composite, data, start, end, 0, height);
                    break;
                case SgImageKind.Diamond:
                    result.Footprint = new SgPixels(width, height);
                    DecodeDiamond(result.Footprint, data, start, end, 0, 0);
                    result.Composite = result.Footprint.Clone();
                    break;
                case SgImageKind.Footprint:
                case SgImageKind.Isometric:
                    var tiles = SgImageLayout.FootprintTiles(record.Width);
                    result.Footprint = new SgPixels(width, height);
                    DecodeFootprint(result.Footprint, data, start, end, tiles);
                    result.Composite = result.Footprint.Clone();
                    if (kind == SgImageKind.Isometric)
                    {
                        result.Top = new SgPixels(width, height);
                        var topStart = (long)start + record.UncompressedLength;
                        if (topStart <= end)
                        {
                            DecodeRle(result.Top, data, (int)topStart, end, 0, SgImageLayout.TopRows(height, tiles));
                        }

                        Overlay(result.Composite, result.Top);
                    }

                    break;
                default:
                    result.Composite = new SgPixels(width, height);
                    break;
            }

            if (record.AlphaLength > 0 && kind != SgImageKind.Empty)
            {
                var alphaStart = (long)start + record.Length;
                var alphaEnd = Math.Min((long)data.Length, alphaStart + record.AlphaLength);
                if (alphaStart < alphaEnd)
                {
                    ApplyAlpha(result.Composite, data, (int)alphaStart, (int)alphaEnd);
                }
            }

            return result;
        }

        /// <summary>
        /// Flips an image left to right as the native mirrored blits draw it (ImageBlitCompressedMirrored and
        /// SpriteRawBlitMirrored): every row starts one pixel right, so the result is one column wider and its
        /// first column stays empty.
        /// </summary>
        public static SgDecodedImage Mirror(SgDecodedImage image)
        {
            if (image == null)
            {
                return null;
            }

            return new SgDecodedImage
            {
                Kind = image.Kind,
                Composite = Mirror(image.Composite),
                Footprint = Mirror(image.Footprint),
                Top = Mirror(image.Top),
                Mirrored = !image.Mirrored
            };
        }

        public static SgPixels Mirror(SgPixels pixels)
        {
            if (pixels == null)
            {
                return null;
            }

            var wide = pixels.Width + 1;
            var result = new SgPixels(wide, pixels.Height);
            for (var y = 0; y < pixels.Height; y++)
            {
                for (var x = 0; x < pixels.Width; x++)
                {
                    var from = (y * pixels.Width) + x;
                    var to = (y * wide) + pixels.Width - x;
                    result.Argb[to] = pixels.Argb[from];
                    result.Source[to] = pixels.Source[from];
                }
            }

            return result;
        }

        /// <summary>
        /// Encodes a replacement for a record that holds its own pixels. Pixels that look the same as in
        /// <paramref name="original"/> keep their stored 16-bit value; a changed pixel takes the high bit the
        /// original pixels all share. The replacement must have the decoded size of the record.
        /// </summary>
        public static SgEncodedImage Encode(ImageRecord record, SgPixels replacement, SgDecodedImage original, bool transparentKey = true)
        {
            if (record == null)
            {
                throw new ArgumentNullException(nameof(record));
            }

            if (replacement == null)
            {
                throw new ArgumentNullException(nameof(replacement));
            }

            if (record.IsMirror)
            {
                throw new InvalidOperationException("A mirrored record draws another image. Replace the image it links to instead.");
            }

            var kind = SgImageLayout.Classify(record);
            if (kind == SgImageKind.Empty)
            {
                throw new NotSupportedException("The game does not draw this record, so it has no pixels to replace.");
            }

            var width = SgImageLayout.DecodedWidth(record);
            var height = SgImageLayout.DecodedHeight(record);
            if (replacement.Width != width || replacement.Height != height)
            {
                throw new InvalidOperationException(string.Format("Image size must be {0}x{1}.", width, height));
            }

            if (original != null && (original.Mirrored || original.Composite == null
                || original.Composite.Width != width || original.Composite.Height != height))
            {
                original = null;
            }

            var highBit = DetectHighBitMode(original);
            var encoded = new SgEncodedImage();
            var output = new List<byte>();
            switch (kind)
            {
                case SgImageKind.Raw:
                    for (var p = 0; p < replacement.Argb.Length; p++)
                    {
                        AddPixel(output, ResolveValue(replacement, original?.Composite, p, highBit, transparentKey, transparentKey));
                    }

                    break;
                case SgImageKind.Compressed:
                    EncodeRle(output, Plan(replacement, original?.Composite, 0, height), 0, height, highBit);
                    break;
                case SgImageKind.Diamond:
                    EncodeTile(output, replacement, original, 0, 0, highBit);
                    break;
                case SgImageKind.Footprint:
                case SgImageKind.Isometric:
                    var tiles = SgImageLayout.FootprintTiles(record.Width);
                    var firstRow = SgImageLayout.FootprintFirstRow(height, tiles);
                    for (var tile = 0; tile < tiles * tiles; tile++)
                    {
                        int x;
                        int y;
                        SgImageLayout.FootprintTileOrigin(tiles, tile, firstRow, out x, out y);
                        EncodeTile(output, replacement, original, x, y, highBit);
                    }

                    if (kind == SgImageKind.Isometric)
                    {
                        encoded.IsometricTopBytes = (uint)output.Count;
                        var topRows = SgImageLayout.TopRows(height, tiles);
                        if (topRows > 0)
                        {
                            var top = PlanTop(replacement, original, tiles, topRows);
                            EncodeRle(output, top, 0, topRows, highBit);
                        }
                    }

                    break;
            }

            encoded.Pixels = output.ToArray();
            if (record.AlphaLength > 0)
            {
                encoded.Alpha = EncodeAlpha(original?.Composite, replacement);
            }

            return encoded;
        }

        /// <summary>True when both images have the same size and every pixel looks the same once stored.</summary>
        public static bool LookTheSame(SgPixels left, SgPixels right)
        {
            if (left == null || right == null || left.Width != right.Width || left.Height != right.Height)
            {
                return false;
            }

            for (var i = 0; i < left.Argb.Length; i++)
            {
                if (!SameColor(left.Argb[i], right.Argb[i]))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Encodes raw RGB555 pixels (loose .555 files and raw images): 0xF81F for transparent pixels when
        /// <paramref name="transparentKey"/> is set, and unchanged pixels of <paramref name="original"/> kept as stored.
        /// </summary>
        public static byte[] EncodeRaw(SgPixels replacement, SgPixels original, bool transparentKey)
        {
            if (original != null && (original.Width != replacement.Width || original.Height != replacement.Height))
            {
                original = null;
            }

            var highBit = DetectHighBitMode(original == null ? null : new SgDecodedImage { Composite = original });
            var output = new List<byte>(replacement.Argb.Length * 2);
            for (var p = 0; p < replacement.Argb.Length; p++)
            {
                AddPixel(output, ResolveValue(replacement, original, p, highBit, transparentKey, transparentKey));
            }

            return output.ToArray();
        }

        public static void DecodeRaw(SgPixels target, byte[] data, int start, int end, bool transparentKey)
        {
            var count = Math.Min(target.Argb.Length, Math.Max(0, (end - start) / 2));
            var position = start;
            for (var p = 0; p < count; p++)
            {
                var value = (ushort)(data[position] | (data[position + 1] << 8));
                position += 2;
                target.Source[p] = value;
                if (!transparentKey || value != SgConstants.TransparentColor)
                {
                    target.Argb[p] = Rgb555ToArgb(value);
                }
            }
        }

        /// <summary>
        /// Decodes <paramref name="rows"/> run-length rows from image row <paramref name="firstRow"/>. Every row
        /// reads tokens until it reaches the image width (native RleBlit); pixels past the width are dropped.
        /// Truncated data ends the decode quietly.
        /// </summary>
        public static int DecodeRle(SgPixels target, byte[] data, int start, int end, int firstRow, int rows)
        {
            var width = target.Width;
            var position = start;
            for (var row = 0; row < rows; row++)
            {
                var y = firstRow + row;
                var x = 0;
                while (x < width)
                {
                    if (position >= end)
                    {
                        return position;
                    }

                    var token = data[position++];
                    if (token == SgImageLayout.RleSkipToken)
                    {
                        if (position >= end)
                        {
                            return position;
                        }

                        x += data[position++];
                        continue;
                    }

                    for (var run = 0; run < token; run++)
                    {
                        if (position + 1 >= end)
                        {
                            return end;
                        }

                        var value = (ushort)(data[position] | (data[position + 1] << 8));
                        position += 2;
                        if (x < width && y >= 0 && y < target.Height)
                        {
                            var p = (y * width) + x;
                            target.Argb[p] = Rgb555ToArgb(value);
                            target.Source[p] = value;
                        }

                        x++;
                    }
                }
            }

            return position;
        }

        /// <summary>Draws one packed 58 x 30 diamond with its top-left corner at (originX, originY).</summary>
        public static int DecodeDiamond(SgPixels target, byte[] data, int start, int end, int originX, int originY)
        {
            var position = start;
            for (var row = 0; row < SgImageLayout.DiamondHeight; row++)
            {
                int left;
                int rowWidth;
                SgImageLayout.DiamondRow(row, out left, out rowWidth);
                var y = originY + row;
                for (var column = 0; column < rowWidth; column++)
                {
                    if (position + 1 >= end)
                    {
                        return end;
                    }

                    var value = (ushort)(data[position] | (data[position + 1] << 8));
                    position += 2;
                    var x = originX + left + column;
                    if (y < 0 || y >= target.Height || x < 0 || x >= target.Width)
                    {
                        continue;
                    }

                    var p = (y * target.Width) + x;
                    target.Source[p] = value;
                    target.Argb[p] = value == SgConstants.TransparentColor ? 0u : Rgb555ToArgb(value);
                }
            }

            return position;
        }

        /// <summary>
        /// Draws the n x n diamonds of a footprint, stored one after another and laid out diagonal by diagonal
        /// from the top tile (TerrainFootprintDraw), into the bottom 30 * n rows of the image.
        /// </summary>
        public static void DecodeFootprint(SgPixels target, byte[] data, int start, int end, int tiles)
        {
            var firstRow = SgImageLayout.FootprintFirstRow(target.Height, tiles);
            for (var tile = 0; tile < tiles * tiles; tile++)
            {
                var tileStart = (long)start + ((long)tile * SgImageLayout.DiamondBytes);
                if (tileStart >= end)
                {
                    return;
                }

                int x;
                int y;
                SgImageLayout.FootprintTileOrigin(tiles, tile, firstRow, out x, out y);
                DecodeDiamond(target, data, (int)tileStart, end, x, y);
            }
        }

        /// <summary>
        /// Applies the alpha stream of records of version 0xD6 and later: 255 n skips n pixels (running on into
        /// the next rows), any other byte copies that many 5-bit alpha values.
        /// </summary>
        public static void ApplyAlpha(SgPixels target, byte[] data, int start, int end)
        {
            var x = 0;
            var y = 0;
            var i = start;
            while (i < end && y < target.Height)
            {
                var command = data[i++];
                if (command == 0xFF)
                {
                    if (i >= end)
                    {
                        break;
                    }

                    x += data[i++];
                    while (x >= target.Width && y < target.Height)
                    {
                        x -= target.Width;
                        y++;
                    }

                    continue;
                }

                for (var j = 0; j < command && y < target.Height; j++)
                {
                    if (i >= end)
                    {
                        break;
                    }

                    var a5 = data[i++] & 0x1F;
                    var alpha = (uint)((a5 << 3) | (a5 >> 2));
                    var p = (y * target.Width) + x;
                    target.Argb[p] = (alpha << 24) | (target.Argb[p] & 0x00FFFFFFu);
                    x++;
                    if (x >= target.Width)
                    {
                        x = 0;
                        y++;
                    }
                }
            }
        }

        /// <summary>Encodes the alpha values of the replacement that differ from the original ones.</summary>
        public static byte[] EncodeAlpha(SgPixels original, SgPixels replacement)
        {
            var output = new List<byte>();
            var width = replacement.Width;
            for (var y = 0; y < replacement.Height; y++)
            {
                var x = 0;
                while (x < width)
                {
                    if (SameAlpha(original, replacement, (y * width) + x))
                    {
                        var run = 1;
                        while (x + run < width && SameAlpha(original, replacement, (y * width) + x + run) && run < 255)
                        {
                            run++;
                        }

                        output.Add(0xFF);
                        output.Add((byte)run);
                        x += run;
                        continue;
                    }

                    var draw = 1;
                    while (x + draw < width && !SameAlpha(original, replacement, (y * width) + x + draw) && draw < 254)
                    {
                        draw++;
                    }

                    output.Add((byte)draw);
                    for (var j = 0; j < draw; j++)
                    {
                        output.Add((byte)((replacement.Argb[(y * width) + x + j] >> 27) & 0x1F));
                    }

                    x += draw;
                }
            }

            return output.ToArray();
        }

        /// <summary>1 when every stored opaque pixel has the high bit set, 0 when none has, otherwise null.</summary>
        public static int? DetectHighBitMode(SgDecodedImage image)
        {
            if (image == null)
            {
                return null;
            }

            var seen = false;
            var allSet = true;
            var allClear = true;
            foreach (var layer in new[] { image.Composite, image.Footprint, image.Top })
            {
                if (layer == null)
                {
                    continue;
                }

                foreach (var source in layer.Source)
                {
                    if (source < 0 || source == SgConstants.TransparentColor)
                    {
                        continue;
                    }

                    seen = true;
                    if ((source & 0x8000) != 0)
                    {
                        allClear = false;
                    }
                    else
                    {
                        allSet = false;
                    }
                }
            }

            if (!seen)
            {
                return null;
            }

            if (allSet)
            {
                return 1;
            }

            return allClear ? (int?)0 : null;
        }

        public static uint Rgb555ToArgb(ushort value)
        {
            var r5 = (value >> 10) & 0x1F;
            var g5 = (value >> 5) & 0x1F;
            var b5 = value & 0x1F;
            var r = (uint)((r5 << 3) | (r5 >> 2));
            var g = (uint)((g5 << 3) | (g5 >> 2));
            var b = (uint)((b5 << 3) | (b5 >> 2));
            return 0xFF000000u | (r << 16) | (g << 8) | b;
        }

        public static ushort ArgbToRgb555(uint argb)
        {
            var r = (argb >> 16) & 0xFF;
            var g = (argb >> 8) & 0xFF;
            var b = argb & 0xFF;
            return (ushort)(((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3));
        }

        /// <summary>Two pixels look the same once stored: both transparent, or both opaque with the same RGB555 colour.</summary>
        public static bool SameColor(uint left, uint right)
        {
            var leftTransparent = (left >> 24) == 0;
            var rightTransparent = (right >> 24) == 0;
            if (leftTransparent || rightTransparent)
            {
                return leftTransparent && rightTransparent;
            }

            return ArgbToRgb555(left) == ArgbToRgb555(right);
        }

        private static void Overlay(SgPixels target, SgPixels layer)
        {
            for (var p = 0; p < layer.Argb.Length; p++)
            {
                if (layer.IsOpaque(p))
                {
                    target.Argb[p] = layer.Argb[p];
                    target.Source[p] = layer.Source[p];
                }
            }
        }

        private static bool SameAlpha(SgPixels original, SgPixels replacement, int index)
        {
            var replacementAlpha = replacement.Argb[index] >> 24;
            var originalAlpha = original == null ? 0xFFu : original.Argb[index] >> 24;
            return (replacementAlpha >> 3) == (originalAlpha >> 3);
        }

        /// <summary>Value of a pixel to store: the original value when it looks the same, otherwise the new colour.</summary>
        private static ushort ResolveValue(SgPixels replacement, SgPixels original, int index, int? highBit, bool transparentKey, bool avoidKey)
        {
            var argb = replacement.Argb[index];
            if (original != null && original.Source[index] >= 0 && SameColor(original.Argb[index], argb))
            {
                return (ushort)original.Source[index];
            }

            if (transparentKey && (argb >> 24) == 0)
            {
                return SgConstants.TransparentColor;
            }

            return NewValue(argb, highBit, avoidKey);
        }

        private static ushort NewValue(uint argb, int? highBit, bool avoidKey)
        {
            var value = ArgbToRgb555(argb);
            if (highBit == 1)
            {
                value = (ushort)(value | 0x8000);
            }

            if (avoidKey && value == SgConstants.TransparentColor)
            {
                value ^= 1;
            }

            return value;
        }

        /// <summary>Pixels to store for run-length rows: the replacement colours and the original values of unchanged pixels.</summary>
        private static SgPixels Plan(SgPixels replacement, SgPixels original, int firstRow, int rows)
        {
            var plan = new SgPixels(replacement.Width, Math.Max(1, rows));
            for (var row = 0; row < rows; row++)
            {
                for (var x = 0; x < replacement.Width; x++)
                {
                    var from = ((firstRow + row) * replacement.Width) + x;
                    var to = (row * replacement.Width) + x;
                    var argb = replacement.Argb[from];
                    if ((argb >> 24) == 0)
                    {
                        continue;
                    }

                    plan.Argb[to] = argb;
                    if (original != null && original.Source[from] >= 0 && original.IsOpaque(from) && SameColor(original.Argb[from], argb))
                    {
                        plan.Source[to] = original.Source[from];
                    }
                }
            }

            return plan;
        }

        /// <summary>
        /// Pixels of the run-length top of an isometric image (rows 0 .. topRows - 1). Outside the diamonds the
        /// top holds what the replacement shows. Over the diamonds an unchanged pixel keeps the original top
        /// pixel (or none), and a changed pixel stays in the top only where the original top covered it.
        /// </summary>
        private static SgPixels PlanTop(SgPixels replacement, SgDecodedImage original, int tiles, int topRows)
        {
            var width = replacement.Width;
            var mask = SgImageLayout.FootprintMask(width, replacement.Height, tiles);
            var plan = new SgPixels(width, topRows);
            for (var p = 0; p < topRows * width; p++)
            {
                var argb = replacement.Argb[p];
                var unchanged = original != null && SameColor(original.Composite.Argb[p], argb);
                var originalTop = original != null && original.Top != null && original.Top.IsOpaque(p);
                if (unchanged)
                {
                    if (originalTop)
                    {
                        plan.Argb[p] = original.Top.Argb[p];
                        plan.Source[p] = original.Top.Source[p];
                    }
                    else if (!mask[p] && (argb >> 24) != 0)
                    {
                        plan.Argb[p] = argb;
                        plan.Source[p] = original.Composite.Source[p];
                    }

                    continue;
                }

                if ((argb >> 24) != 0 && (!mask[p] || originalTop))
                {
                    plan.Argb[p] = argb;
                }
            }

            return plan;
        }

        private static void EncodeRle(List<byte> output, SgPixels plan, int firstRow, int rows, int? highBit)
        {
            var width = plan.Width;
            for (var row = 0; row < rows; row++)
            {
                var rowStart = (firstRow + row) * width;
                var x = 0;
                while (x < width)
                {
                    if (!plan.IsOpaque(rowStart + x))
                    {
                        var skip = 1;
                        while (x + skip < width && skip < SgImageLayout.MaxRleSkip && !plan.IsOpaque(rowStart + x + skip))
                        {
                            skip++;
                        }

                        output.Add(SgImageLayout.RleSkipToken);
                        output.Add((byte)skip);
                        x += skip;
                        continue;
                    }

                    var run = 1;
                    while (x + run < width && run < SgImageLayout.MaxRleRun && plan.IsOpaque(rowStart + x + run))
                    {
                        run++;
                    }

                    output.Add((byte)run);
                    for (var i = 0; i < run; i++)
                    {
                        var p = rowStart + x + i;
                        var value = plan.Source[p] >= 0 ? (ushort)plan.Source[p] : NewValue(plan.Argb[p], highBit, false);
                        AddPixel(output, value);
                    }

                    x += run;
                }
            }
        }

        /// <summary>
        /// Encodes one packed diamond whose top-left corner is at (originX, originY). An unchanged pixel keeps the
        /// stored diamond value (also under an isometric top); pixels outside the image keep it too.
        /// </summary>
        private static void EncodeTile(List<byte> output, SgPixels replacement, SgDecodedImage original, int originX, int originY, int? highBit)
        {
            var footprint = original?.Footprint;
            for (var row = 0; row < SgImageLayout.DiamondHeight; row++)
            {
                int left;
                int rowWidth;
                SgImageLayout.DiamondRow(row, out left, out rowWidth);
                var y = originY + row;
                for (var column = 0; column < rowWidth; column++)
                {
                    var x = originX + left + column;
                    if (y < 0 || y >= replacement.Height || x < 0 || x >= replacement.Width)
                    {
                        AddPixel(output, SgConstants.TransparentColor);
                        continue;
                    }

                    var p = (y * replacement.Width) + x;
                    var argb = replacement.Argb[p];
                    if (original != null && footprint != null && SameColor(original.Composite.Argb[p], argb))
                    {
                        AddPixel(output, footprint.Source[p] >= 0 ? (ushort)footprint.Source[p] : SgConstants.TransparentColor);
                        continue;
                    }

                    AddPixel(output, (argb >> 24) == 0 ? SgConstants.TransparentColor : NewValue(argb, highBit, true));
                }
            }
        }

        private static void AddPixel(List<byte> output, ushort value)
        {
            output.Add((byte)(value & 0xFF));
            output.Add((byte)(value >> 8));
        }
    }
}
