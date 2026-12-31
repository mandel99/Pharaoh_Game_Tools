using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace PharaohGameTools.Core
{
    /// <summary>
    /// PNG reader and writer for <see cref="SgPixels"/>, with no dependency on a graphics library, so the core runs on
    /// every platform. It reads every standard PNG (all colour types and bit depths, palettes, tRNS, Adam7
    /// interlacing) and writes 8-bit RGBA.
    /// </summary>
    internal static class SgPng
    {
        private static readonly byte[] Signature = { 137, 80, 78, 71, 13, 10, 26, 10 };
        private static readonly uint[] CrcTable = BuildCrcTable();

        public static SgPixels Load(string path)
        {
            return Decode(File.ReadAllBytes(path));
        }

        public static void Save(SgPixels pixels, string path)
        {
            File.WriteAllBytes(path, Encode(pixels));
        }

        /// <summary>Reads the size of a PNG without decoding it.</summary>
        public static Tuple<int, int> ReadSize(string path)
        {
            var header = new byte[24];
            using (var stream = File.OpenRead(path))
            {
                if (stream.Read(header, 0, header.Length) != header.Length || !HasSignature(header))
                {
                    throw new InvalidDataException(Path.GetFileName(path) + " is not a PNG image.");
                }
            }

            return Tuple.Create(ReadInt32(header, 16), ReadInt32(header, 20));
        }

        public static SgPixels Decode(byte[] png)
        {
            if (png == null || png.Length < 8 || !HasSignature(png))
            {
                throw new InvalidDataException("The file is not a PNG image.");
            }

            int width = 0, height = 0, bitDepth = 0, colorType = -1, interlace = 0;
            byte[] palette = null;
            byte[] transparency = null;
            var idat = new MemoryStream();
            var offset = 8;
            while (offset + 8 <= png.Length)
            {
                var length = ReadInt32(png, offset);
                var type = Encoding.ASCII.GetString(png, offset + 4, 4);
                var data = offset + 8;
                if (length < 0 || data + length > png.Length)
                {
                    throw new InvalidDataException("The PNG image is truncated.");
                }

                switch (type)
                {
                    case "IHDR":
                        width = ReadInt32(png, data);
                        height = ReadInt32(png, data + 4);
                        bitDepth = png[data + 8];
                        colorType = png[data + 9];
                        interlace = png[data + 12];
                        break;
                    case "PLTE":
                        palette = Slice(png, data, length);
                        break;
                    case "tRNS":
                        transparency = Slice(png, data, length);
                        break;
                    case "IDAT":
                        idat.Write(png, data, length);
                        break;
                }

                offset = data + length + 4;
                if (type == "IEND")
                {
                    break;
                }
            }

            if (width <= 0 || height <= 0 || colorType < 0)
            {
                throw new InvalidDataException("The PNG image has no valid header.");
            }

            var channels = Channels(colorType);
            if (channels == 0 || !ValidDepth(colorType, bitDepth))
            {
                throw new InvalidDataException(string.Format("Unsupported PNG format (colour type {0}, {1} bits).", colorType, bitDepth));
            }

            if (colorType == 3 && palette == null)
            {
                throw new InvalidDataException("The PNG image has no palette.");
            }

            byte[] raw;
            idat.Position = 0;
            using (var inflater = new ZLibStream(idat, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                inflater.CopyTo(output);
                raw = output.ToArray();
            }

            var pixels = new SgPixels(width, height);
            var bitsPerPixel = channels * bitDepth;
            var reader = new PixelReader(colorType, bitDepth, palette, transparency);
            if (interlace == 0)
            {
                var position = 0;
                Unfilter(raw, ref position, width, height, bitsPerPixel, (y, line) =>
                {
                    for (var x = 0; x < width; x++)
                    {
                        pixels.Argb[y * width + x] = reader.Read(line, x);
                    }
                });
            }
            else
            {
                int[] startX = { 0, 4, 0, 2, 0, 1, 0 };
                int[] startY = { 0, 0, 4, 0, 2, 0, 1 };
                int[] stepX = { 8, 8, 4, 4, 2, 2, 1 };
                int[] stepY = { 8, 8, 8, 4, 4, 2, 2 };
                var position = 0;
                for (var pass = 0; pass < 7; pass++)
                {
                    var passWidth = (width - startX[pass] + stepX[pass] - 1) / stepX[pass];
                    var passHeight = (height - startY[pass] + stepY[pass] - 1) / stepY[pass];
                    if (passWidth <= 0 || passHeight <= 0)
                    {
                        continue;
                    }

                    var p = pass;
                    Unfilter(raw, ref position, passWidth, passHeight, bitsPerPixel, (y, line) =>
                    {
                        var targetY = startY[p] + y * stepY[p];
                        for (var x = 0; x < passWidth; x++)
                        {
                            pixels.Argb[targetY * width + startX[p] + x * stepX[p]] = reader.Read(line, x);
                        }
                    });
                }
            }

            return pixels;
        }

        public static byte[] Encode(SgPixels pixels)
        {
            if (pixels == null)
            {
                throw new ArgumentNullException(nameof(pixels));
            }

            var width = pixels.Width;
            var height = pixels.Height;
            var stride = width * 4;
            var filtered = new byte[(stride + 1) * height];
            var previous = new byte[stride];
            var current = new byte[stride];
            var candidate = new byte[stride];
            var best = new byte[stride];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var argb = pixels.Argb[y * width + x];
                    var alpha = (byte)(argb >> 24);
                    var i = x * 4;
                    if (alpha == 0)
                    {
                        current[i] = current[i + 1] = current[i + 2] = current[i + 3] = 0;
                        continue;
                    }

                    current[i] = (byte)(argb >> 16);
                    current[i + 1] = (byte)(argb >> 8);
                    current[i + 2] = (byte)argb;
                    current[i + 3] = alpha;
                }

                // Pick the filter with the smallest sum of absolute values (the usual PNG heuristic).
                var bestFilter = 0;
                var bestScore = long.MaxValue;
                for (var filter = 0; filter <= 4; filter++)
                {
                    long score = 0;
                    for (var i = 0; i < stride; i++)
                    {
                        var left = i >= 4 ? current[i - 4] : 0;
                        var up = previous[i];
                        var upLeft = i >= 4 ? previous[i - 4] : 0;
                        int predicted;
                        switch (filter)
                        {
                            case 1: predicted = left; break;
                            case 2: predicted = up; break;
                            case 3: predicted = (left + up) >> 1; break;
                            case 4: predicted = Paeth(left, up, upLeft); break;
                            default: predicted = 0; break;
                        }

                        var value = (byte)(current[i] - predicted);
                        candidate[i] = value;
                        score += value < 128 ? value : 256 - value;
                    }

                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestFilter = filter;
                        Buffer.BlockCopy(candidate, 0, best, 0, stride);
                    }
                }

                filtered[y * (stride + 1)] = (byte)bestFilter;
                Buffer.BlockCopy(best, 0, filtered, y * (stride + 1) + 1, stride);
                var swap = previous;
                previous = current;
                current = swap;
            }

            byte[] compressed;
            using (var output = new MemoryStream())
            {
                using (var deflater = new ZLibStream(output, CompressionLevel.Optimal, true))
                {
                    deflater.Write(filtered, 0, filtered.Length);
                }

                compressed = output.ToArray();
            }

            using (var png = new MemoryStream())
            {
                png.Write(Signature, 0, Signature.Length);
                var header = new byte[13];
                WriteInt32(header, 0, width);
                WriteInt32(header, 4, height);
                header[8] = 8;
                header[9] = 6;
                WriteChunk(png, "IHDR", header);
                WriteChunk(png, "IDAT", compressed);
                WriteChunk(png, "IEND", new byte[0]);
                return png.ToArray();
            }
        }

        private sealed class PixelReader
        {
            private readonly int _colorType;
            private readonly int _bitDepth;
            private readonly byte[] _palette;
            private readonly byte[] _transparency;

            public PixelReader(int colorType, int bitDepth, byte[] palette, byte[] transparency)
            {
                _colorType = colorType;
                _bitDepth = bitDepth;
                _palette = palette;
                _transparency = transparency;
            }

            public uint Read(byte[] line, int x)
            {
                switch (_colorType)
                {
                    case 0:
                        {
                            var sample = Sample(line, x, 0, 1);
                            var gray = Scale(sample);
                            var alpha = _transparency != null && _transparency.Length >= 2 && sample == ((_transparency[0] << 8) | _transparency[1]) ? 0u : 255u;
                            return Argb(alpha, gray, gray, gray);
                        }
                    case 2:
                        {
                            var r = Sample(line, x, 0, 3);
                            var g = Sample(line, x, 1, 3);
                            var b = Sample(line, x, 2, 3);
                            var alpha = _transparency != null && _transparency.Length >= 6
                                && r == ((_transparency[0] << 8) | _transparency[1])
                                && g == ((_transparency[2] << 8) | _transparency[3])
                                && b == ((_transparency[4] << 8) | _transparency[5]) ? 0u : 255u;
                            return Argb(alpha, Scale(r), Scale(g), Scale(b));
                        }
                    case 3:
                        {
                            var index = Sample(line, x, 0, 1);
                            if (index * 3 + 2 >= _palette.Length)
                            {
                                return 0;
                            }

                            var alpha = _transparency != null && index < _transparency.Length ? _transparency[index] : 255u;
                            return Argb(alpha, _palette[index * 3], _palette[index * 3 + 1], _palette[index * 3 + 2]);
                        }
                    case 4:
                        {
                            var gray = Scale(Sample(line, x, 0, 2));
                            return Argb(Scale(Sample(line, x, 1, 2)), gray, gray, gray);
                        }
                    default:
                        return Argb(Scale(Sample(line, x, 3, 4)), Scale(Sample(line, x, 0, 4)), Scale(Sample(line, x, 1, 4)), Scale(Sample(line, x, 2, 4)));
                }
            }

            private int Sample(byte[] line, int x, int channel, int channels)
            {
                var sampleIndex = x * channels + channel;
                switch (_bitDepth)
                {
                    case 8:
                        return line[sampleIndex];
                    case 16:
                        return (line[sampleIndex * 2] << 8) | line[sampleIndex * 2 + 1];
                    default:
                        var bit = sampleIndex * _bitDepth;
                        var shift = 8 - _bitDepth - (bit & 7);
                        return (line[bit >> 3] >> shift) & ((1 << _bitDepth) - 1);
                }
            }

            private uint Scale(int sample)
            {
                switch (_bitDepth)
                {
                    case 16: return (uint)(sample >> 8);
                    case 8: return (uint)sample;
                    default:
                        // Palette indices are not scaled; grey samples are spread over 0..255.
                        return _colorType == 3 ? (uint)sample : (uint)(sample * 255 / ((1 << _bitDepth) - 1));
                }
            }

            private static uint Argb(uint a, uint r, uint g, uint b)
            {
                return a == 0 ? 0u : (a << 24) | (r << 16) | (g << 8) | b;
            }
        }

        private static void Unfilter(
            byte[] raw,
            ref int position,
            int width,
            int height,
            int bitsPerPixel,
            Action<int, byte[]> row)
        {
            var stride = (width * bitsPerPixel + 7) / 8;
            var bpp = Math.Max(1, bitsPerPixel / 8);
            var previous = new byte[stride];
            var current = new byte[stride];
            for (var y = 0; y < height; y++)
            {
                if (position + 1 + stride > raw.Length)
                {
                    throw new InvalidDataException("The PNG image data is truncated.");
                }

                var filter = raw[position++];
                for (var i = 0; i < stride; i++)
                {
                    var value = raw[position + i];
                    var left = i >= bpp ? current[i - bpp] : 0;
                    var up = previous[i];
                    var upLeft = i >= bpp ? previous[i - bpp] : 0;
                    switch (filter)
                    {
                        case 0: break;
                        case 1: value += (byte)left; break;
                        case 2: value += up; break;
                        case 3: value += (byte)((left + up) >> 1); break;
                        case 4: value += (byte)Paeth(left, up, upLeft); break;
                        default: throw new InvalidDataException("The PNG image uses an unknown filter.");
                    }

                    current[i] = value;
                }

                position += stride;
                row(y, current);
                var swap = previous;
                previous = current;
                current = swap;
            }
        }

        private static int Paeth(int a, int b, int c)
        {
            var p = a + b - c;
            var pa = Math.Abs(p - a);
            var pb = Math.Abs(p - b);
            var pc = Math.Abs(p - c);
            if (pa <= pb && pa <= pc)
            {
                return a;
            }

            return pb <= pc ? b : c;
        }

        private static int Channels(int colorType)
        {
            switch (colorType)
            {
                case 0: return 1;
                case 2: return 3;
                case 3: return 1;
                case 4: return 2;
                case 6: return 4;
                default: return 0;
            }
        }

        private static bool ValidDepth(int colorType, int bitDepth)
        {
            switch (colorType)
            {
                case 0: return bitDepth == 1 || bitDepth == 2 || bitDepth == 4 || bitDepth == 8 || bitDepth == 16;
                case 3: return bitDepth == 1 || bitDepth == 2 || bitDepth == 4 || bitDepth == 8;
                default: return bitDepth == 8 || bitDepth == 16;
            }
        }

        private static bool HasSignature(byte[] data)
        {
            for (var i = 0; i < Signature.Length; i++)
            {
                if (data[i] != Signature[i])
                {
                    return false;
                }
            }

            return true;
        }

        private static void WriteChunk(Stream stream, string type, byte[] data)
        {
            var header = new byte[8];
            WriteInt32(header, 0, data.Length);
            Encoding.ASCII.GetBytes(type, 0, 4, header, 4);
            stream.Write(header, 0, 8);
            stream.Write(data, 0, data.Length);
            var crc = UpdateCrc(0xFFFFFFFFu, header, 4, 4);
            crc = UpdateCrc(crc, data, 0, data.Length) ^ 0xFFFFFFFFu;
            var trailer = new byte[4];
            WriteInt32(trailer, 0, (int)crc);
            stream.Write(trailer, 0, 4);
        }

        private static uint UpdateCrc(uint crc, byte[] data, int offset, int count)
        {
            for (var i = 0; i < count; i++)
            {
                crc = CrcTable[(crc ^ data[offset + i]) & 0xFF] ^ (crc >> 8);
            }

            return crc;
        }

        private static uint[] BuildCrcTable()
        {
            var table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                var c = n;
                for (var k = 0; k < 8; k++)
                {
                    c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                }

                table[n] = c;
            }

            return table;
        }

        private static byte[] Slice(byte[] data, int offset, int length)
        {
            var copy = new byte[length];
            Buffer.BlockCopy(data, offset, copy, 0, length);
            return copy;
        }

        private static int ReadInt32(byte[] data, int offset)
        {
            return (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];
        }

        private static void WriteInt32(byte[] data, int offset, int value)
        {
            data[offset] = (byte)(value >> 24);
            data[offset + 1] = (byte)(value >> 16);
            data[offset + 2] = (byte)(value >> 8);
            data[offset + 3] = (byte)value;
        }
    }
}
