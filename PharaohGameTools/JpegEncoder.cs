using System;
using System.IO;

namespace PharaohGameTools
{
    /// <summary>
    /// Baseline JPEG (JFIF, 4:2:0) encoder for the planar YUV frames of the Bink decoder, so video export needs no
    /// graphics library. The Bink planes use video levels (Y 16..235, chroma 16..240) and are expanded to the
    /// full-range YCbCr of JFIF.
    /// </summary>
    internal static class JpegEncoder
    {
        private static readonly byte[] ZigZag =
        {
            0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5,
            12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28,
            35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51,
            58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63
        };

        private static readonly byte[] LuminanceQuant =
        {
            16, 11, 10, 16, 24, 40, 51, 61, 12, 12, 14, 19, 26, 58, 60, 55,
            14, 13, 16, 24, 40, 57, 69, 56, 14, 17, 22, 29, 51, 87, 80, 62,
            18, 22, 37, 56, 68, 109, 103, 77, 24, 35, 55, 64, 81, 104, 113, 92,
            49, 64, 78, 87, 103, 121, 120, 101, 72, 92, 95, 98, 112, 100, 103, 99
        };

        private static readonly byte[] ChrominanceQuant =
        {
            17, 18, 24, 47, 99, 99, 99, 99, 18, 21, 26, 66, 99, 99, 99, 99,
            24, 26, 56, 99, 99, 99, 99, 99, 47, 66, 99, 99, 99, 99, 99, 99,
            99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99,
            99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99
        };

        // Standard Huffman tables (ITU T.81 Annex K.3).
        private static readonly byte[] DcLuminanceCounts = { 0, 1, 5, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0 };
        private static readonly byte[] DcLuminanceValues = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 };
        private static readonly byte[] DcChrominanceCounts = { 0, 3, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0 };
        private static readonly byte[] DcChrominanceValues = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 };
        private static readonly byte[] AcLuminanceCounts = { 0, 2, 1, 3, 3, 2, 4, 3, 5, 5, 4, 4, 0, 0, 1, 0x7d };
        private static readonly byte[] AcLuminanceValues =
        {
            0x01, 0x02, 0x03, 0x00, 0x04, 0x11, 0x05, 0x12, 0x21, 0x31, 0x41, 0x06, 0x13, 0x51, 0x61, 0x07,
            0x22, 0x71, 0x14, 0x32, 0x81, 0x91, 0xa1, 0x08, 0x23, 0x42, 0xb1, 0xc1, 0x15, 0x52, 0xd1, 0xf0,
            0x24, 0x33, 0x62, 0x72, 0x82, 0x09, 0x0a, 0x16, 0x17, 0x18, 0x19, 0x1a, 0x25, 0x26, 0x27, 0x28,
            0x29, 0x2a, 0x34, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3a, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x49,
            0x4a, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59, 0x5a, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68, 0x69,
            0x6a, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7a, 0x83, 0x84, 0x85, 0x86, 0x87, 0x88, 0x89,
            0x8a, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9a, 0xa2, 0xa3, 0xa4, 0xa5, 0xa6, 0xa7,
            0xa8, 0xa9, 0xaa, 0xb2, 0xb3, 0xb4, 0xb5, 0xb6, 0xb7, 0xb8, 0xb9, 0xba, 0xc2, 0xc3, 0xc4, 0xc5,
            0xc6, 0xc7, 0xc8, 0xc9, 0xca, 0xd2, 0xd3, 0xd4, 0xd5, 0xd6, 0xd7, 0xd8, 0xd9, 0xda, 0xe1, 0xe2,
            0xe3, 0xe4, 0xe5, 0xe6, 0xe7, 0xe8, 0xe9, 0xea, 0xf1, 0xf2, 0xf3, 0xf4, 0xf5, 0xf6, 0xf7, 0xf8,
            0xf9, 0xfa
        };
        private static readonly byte[] AcChrominanceCounts = { 0, 2, 1, 2, 4, 4, 3, 4, 7, 5, 4, 4, 0, 1, 2, 0x77 };
        private static readonly byte[] AcChrominanceValues =
        {
            0x00, 0x01, 0x02, 0x03, 0x11, 0x04, 0x05, 0x21, 0x31, 0x06, 0x12, 0x41, 0x51, 0x07, 0x61, 0x71,
            0x13, 0x22, 0x32, 0x81, 0x08, 0x14, 0x42, 0x91, 0xa1, 0xb1, 0xc1, 0x09, 0x23, 0x33, 0x52, 0xf0,
            0x15, 0x62, 0x72, 0xd1, 0x0a, 0x16, 0x24, 0x34, 0xe1, 0x25, 0xf1, 0x17, 0x18, 0x19, 0x1a, 0x26,
            0x27, 0x28, 0x29, 0x2a, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3a, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48,
            0x49, 0x4a, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59, 0x5a, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68,
            0x69, 0x6a, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7a, 0x82, 0x83, 0x84, 0x85, 0x86, 0x87,
            0x88, 0x89, 0x8a, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9a, 0xa2, 0xa3, 0xa4, 0xa5,
            0xa6, 0xa7, 0xa8, 0xa9, 0xaa, 0xb2, 0xb3, 0xb4, 0xb5, 0xb6, 0xb7, 0xb8, 0xb9, 0xba, 0xc2, 0xc3,
            0xc4, 0xc5, 0xc6, 0xc7, 0xc8, 0xc9, 0xca, 0xd2, 0xd3, 0xd4, 0xd5, 0xd6, 0xd7, 0xd8, 0xd9, 0xda,
            0xe2, 0xe3, 0xe4, 0xe5, 0xe6, 0xe7, 0xe8, 0xe9, 0xea, 0xf2, 0xf3, 0xf4, 0xf5, 0xf6, 0xf7, 0xf8,
            0xf9, 0xfa
        };

        private static readonly HuffmanTable DcLuminance = new HuffmanTable(DcLuminanceCounts, DcLuminanceValues);
        private static readonly HuffmanTable DcChrominance = new HuffmanTable(DcChrominanceCounts, DcChrominanceValues);
        private static readonly HuffmanTable AcLuminance = new HuffmanTable(AcLuminanceCounts, AcLuminanceValues);
        private static readonly HuffmanTable AcChrominance = new HuffmanTable(AcChrominanceCounts, AcChrominanceValues);
        private static readonly double[] DctScale = BuildDctScale();

        /// <summary>
        /// Encodes one frame. <paramref name="yuv"/> holds the Y plane (width x height) followed by the U and V planes
        /// ((width + 1) / 2 x (height + 1) / 2 each), as the Bink decoder returns them.
        /// </summary>
        public static byte[] EncodeYuv420(byte[] yuv, int width, int height, int quality)
        {
            if (yuv == null)
            {
                throw new ArgumentNullException(nameof(yuv));
            }

            if (width <= 0 || height <= 0 || width > 65535 || height > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(width));
            }

            var chromaWidth = (width + 1) >> 1;
            var chromaHeight = (height + 1) >> 1;
            if (yuv.Length < width * height + 2 * chromaWidth * chromaHeight)
            {
                throw new ArgumentException("The frame is smaller than its size.", nameof(yuv));
            }

            var lumaQuant = ScaleQuant(LuminanceQuant, quality);
            var chromaQuant = ScaleQuant(ChrominanceQuant, quality);
            var lumaDivisors = Divisors(lumaQuant);
            var chromaDivisors = Divisors(chromaQuant);
            var yLevels = BuildLevels(16, 219);
            var cLevels = BuildLevels(16, 224);

            using (var stream = new MemoryStream(width * height / 4 + 1024))
            {
                WriteHeaders(stream, width, height, lumaQuant, chromaQuant);
                var writer = new BitWriter(stream);
                var block = new double[64];
                var coefficients = new int[64];
                int dcY = 0, dcCb = 0, dcCr = 0;
                var uOffset = width * height;
                var vOffset = uOffset + chromaWidth * chromaHeight;
                for (var mcuY = 0; mcuY < height; mcuY += 16)
                {
                    for (var mcuX = 0; mcuX < width; mcuX += 16)
                    {
                        for (var part = 0; part < 4; part++)
                        {
                            var bx = mcuX + (part & 1) * 8;
                            var by = mcuY + (part >> 1) * 8;
                            LoadBlock(yuv, 0, width, height, bx, by, yLevels, block);
                            dcY = EncodeBlock(writer, block, coefficients, lumaDivisors, dcY, DcLuminance, AcLuminance);
                        }

                        LoadBlock(yuv, uOffset, chromaWidth, chromaHeight, mcuX >> 1, mcuY >> 1, cLevels, block);
                        dcCb = EncodeBlock(writer, block, coefficients, chromaDivisors, dcCb, DcChrominance, AcChrominance);
                        LoadBlock(yuv, vOffset, chromaWidth, chromaHeight, mcuX >> 1, mcuY >> 1, cLevels, block);
                        dcCr = EncodeBlock(writer, block, coefficients, chromaDivisors, dcCr, DcChrominance, AcChrominance);
                    }
                }

                writer.Flush();
                stream.WriteByte(0xFF);
                stream.WriteByte(0xD9);
                return stream.ToArray();
            }
        }

        private static void LoadBlock(byte[] data, int offset, int planeWidth, int planeHeight, int x0, int y0, byte[] levels, double[] block)
        {
            for (var y = 0; y < 8; y++)
            {
                var sy = Math.Min(y0 + y, planeHeight - 1);
                var row = offset + sy * planeWidth;
                for (var x = 0; x < 8; x++)
                {
                    var sx = Math.Min(x0 + x, planeWidth - 1);
                    block[y * 8 + x] = levels[data[row + sx]] - 128.0;
                }
            }
        }

        private static int EncodeBlock(BitWriter writer, double[] block, int[] coefficients, double[] divisors, int previousDc, HuffmanTable dc, HuffmanTable ac)
        {
            ForwardDct(block);
            for (var i = 0; i < 64; i++)
            {
                var natural = ZigZag[i];
                coefficients[i] = (int)Math.Round(block[natural] * divisors[natural], MidpointRounding.AwayFromZero);
            }

            var difference = coefficients[0] - previousDc;
            WriteValue(writer, dc, 0, difference);
            var zeros = 0;
            for (var i = 1; i < 64; i++)
            {
                var value = coefficients[i];
                if (value == 0)
                {
                    zeros++;
                    continue;
                }

                while (zeros > 15)
                {
                    writer.Write(ac.Codes[0xF0], ac.Lengths[0xF0]);
                    zeros -= 16;
                }

                WriteValue(writer, ac, zeros << 4, value);
                zeros = 0;
            }

            if (zeros > 0)
            {
                writer.Write(ac.Codes[0x00], ac.Lengths[0x00]);
            }

            return coefficients[0];
        }

        private static void WriteValue(BitWriter writer, HuffmanTable table, int runBits, int value)
        {
            var magnitude = value < 0 ? -value : value;
            var size = 0;
            while (magnitude != 0)
            {
                size++;
                magnitude >>= 1;
            }

            var symbol = runBits | size;
            writer.Write(table.Codes[symbol], table.Lengths[symbol]);
            if (size > 0)
            {
                var bits = value < 0 ? value + (1 << size) - 1 : value;
                writer.Write(bits, size);
            }
        }

        /// <summary>AAN floating-point forward DCT (the IJG jfdctflt); the output still needs <see cref="DctScale"/>.</summary>
        private static void ForwardDct(double[] d)
        {
            for (var pass = 0; pass < 2; pass++)
            {
                for (var i = 0; i < 8; i++)
                {
                    var o = pass == 0 ? i * 8 : i;
                    var step = pass == 0 ? 1 : 8;
                    double d0 = d[o], d1 = d[o + step], d2 = d[o + 2 * step], d3 = d[o + 3 * step];
                    double d4 = d[o + 4 * step], d5 = d[o + 5 * step], d6 = d[o + 6 * step], d7 = d[o + 7 * step];
                    var tmp0 = d0 + d7; var tmp7 = d0 - d7;
                    var tmp1 = d1 + d6; var tmp6 = d1 - d6;
                    var tmp2 = d2 + d5; var tmp5 = d2 - d5;
                    var tmp3 = d3 + d4; var tmp4 = d3 - d4;

                    var tmp10 = tmp0 + tmp3; var tmp13 = tmp0 - tmp3;
                    var tmp11 = tmp1 + tmp2; var tmp12 = tmp1 - tmp2;
                    d[o] = tmp10 + tmp11;
                    d[o + 4 * step] = tmp10 - tmp11;
                    var z1 = (tmp12 + tmp13) * 0.707106781;
                    d[o + 2 * step] = tmp13 + z1;
                    d[o + 6 * step] = tmp13 - z1;

                    tmp10 = tmp4 + tmp5;
                    tmp11 = tmp5 + tmp6;
                    tmp12 = tmp6 + tmp7;
                    var z5 = (tmp10 - tmp12) * 0.382683433;
                    var z2 = 0.541196100 * tmp10 + z5;
                    var z4 = 1.306562965 * tmp12 + z5;
                    var z3 = tmp11 * 0.707106781;
                    var z11 = tmp7 + z3;
                    var z13 = tmp7 - z3;
                    d[o + 5 * step] = z13 + z2;
                    d[o + 3 * step] = z13 - z2;
                    d[o + step] = z11 + z4;
                    d[o + 7 * step] = z11 - z4;
                }
            }
        }

        private static double[] BuildDctScale()
        {
            double[] factors = { 1.0, 1.387039845, 1.306562965, 1.175875602, 1.0, 0.785694958, 0.541196100, 0.275899379 };
            var scale = new double[64];
            for (var row = 0; row < 8; row++)
            {
                for (var col = 0; col < 8; col++)
                {
                    scale[row * 8 + col] = factors[row] * factors[col] * 8.0;
                }
            }

            return scale;
        }

        private static double[] Divisors(byte[] quant)
        {
            var divisors = new double[64];
            for (var i = 0; i < 64; i++)
            {
                divisors[i] = 1.0 / (quant[i] * DctScale[i]);
            }

            return divisors;
        }

        /// <summary>Quantisation table scaled by the IJG quality rule, in natural order.</summary>
        private static byte[] ScaleQuant(byte[] table, int quality)
        {
            quality = Math.Max(1, Math.Min(100, quality));
            var scale = quality < 50 ? 5000 / quality : 200 - quality * 2;
            var result = new byte[64];
            for (var i = 0; i < 64; i++)
            {
                result[i] = (byte)Math.Max(1, Math.Min(255, (table[i] * scale + 50) / 100));
            }

            return result;
        }

        /// <summary>Maps video-level samples to full range: luma 16..235 to 0..255, chroma 16..240 around 128.</summary>
        private static byte[] BuildLevels(int black, int range)
        {
            var levels = new byte[256];
            var centre = range == 219 ? 0 : 128;
            var origin = range == 219 ? black : 128;
            for (var i = 0; i < 256; i++)
            {
                levels[i] = (byte)Math.Max(0, Math.Min(255, (int)Math.Round((i - origin) * 255.0 / range + centre)));
            }

            return levels;
        }

        private static void WriteHeaders(Stream stream, int width, int height, byte[] lumaQuant, byte[] chromaQuant)
        {
            stream.Write(new byte[] { 0xFF, 0xD8 }, 0, 2);
            // JFIF APP0
            stream.Write(new byte[] { 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00 }, 0, 18);

            var dqt = new byte[2 + 2 * 65];
            dqt[0] = 0x00;
            dqt[1] = 0x84;
            dqt[2] = 0x00;
            for (var i = 0; i < 64; i++)
            {
                dqt[3 + i] = lumaQuant[ZigZag[i]];
            }

            dqt[67] = 0x01;
            for (var i = 0; i < 64; i++)
            {
                dqt[68 + i] = chromaQuant[ZigZag[i]];
            }

            stream.WriteByte(0xFF);
            stream.WriteByte(0xDB);
            stream.Write(dqt, 0, dqt.Length);

            stream.Write(new byte[]
            {
                0xFF, 0xC0, 0x00, 0x11, 0x08,
                (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width,
                0x03, 0x01, 0x22, 0x00, 0x02, 0x11, 0x01, 0x03, 0x11, 0x01
            }, 0, 19);

            WriteHuffman(stream, 0x00, DcLuminanceCounts, DcLuminanceValues);
            WriteHuffman(stream, 0x10, AcLuminanceCounts, AcLuminanceValues);
            WriteHuffman(stream, 0x01, DcChrominanceCounts, DcChrominanceValues);
            WriteHuffman(stream, 0x11, AcChrominanceCounts, AcChrominanceValues);

            stream.Write(new byte[] { 0xFF, 0xDA, 0x00, 0x0C, 0x03, 0x01, 0x00, 0x02, 0x11, 0x03, 0x11, 0x00, 0x3F, 0x00 }, 0, 14);
        }

        private static void WriteHuffman(Stream stream, byte classAndId, byte[] counts, byte[] values)
        {
            var length = 2 + 1 + 16 + values.Length;
            stream.WriteByte(0xFF);
            stream.WriteByte(0xC4);
            stream.WriteByte((byte)(length >> 8));
            stream.WriteByte((byte)length);
            stream.WriteByte(classAndId);
            stream.Write(counts, 0, 16);
            stream.Write(values, 0, values.Length);
        }

        private sealed class HuffmanTable
        {
            public HuffmanTable(byte[] counts, byte[] values)
            {
                Codes = new int[256];
                Lengths = new int[256];
                var code = 0;
                var k = 0;
                for (var length = 1; length <= 16; length++)
                {
                    for (var i = 0; i < counts[length - 1]; i++)
                    {
                        Codes[values[k]] = code;
                        Lengths[values[k]] = length;
                        k++;
                        code++;
                    }

                    code <<= 1;
                }
            }

            public int[] Codes { get; }
            public int[] Lengths { get; }
        }

        private sealed class BitWriter
        {
            private readonly Stream _stream;
            private int _buffer;
            private int _count;

            public BitWriter(Stream stream)
            {
                _stream = stream;
            }

            public void Write(int bits, int length)
            {
                for (var i = length - 1; i >= 0; i--)
                {
                    _buffer = (_buffer << 1) | ((bits >> i) & 1);
                    _count++;
                    if (_count == 8)
                    {
                        Emit();
                    }
                }
            }

            public void Flush()
            {
                while (_count != 0)
                {
                    // Pad with one bits.
                    Write(1, 1);
                }
            }

            private void Emit()
            {
                var value = (byte)_buffer;
                _stream.WriteByte(value);
                if (value == 0xFF)
                {
                    _stream.WriteByte(0x00);
                }

                _buffer = 0;
                _count = 0;
            }
        }
    }
}
