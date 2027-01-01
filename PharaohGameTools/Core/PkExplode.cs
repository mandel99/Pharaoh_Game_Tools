using System;
using System.IO;

namespace PharaohGameTools.Core
{
    /// <summary>
    /// Expands the PKWARE "implode" streams that hold the compressed chunks of a saved game (the game's
    /// PkExplode, 0x0055CBD0). A stream starts with two bytes, the literal mode and the number of low distance
    /// bits, and ends with the length code 519. Its bits are read from the low bit of every byte on.
    /// </summary>
    internal static class PkExplode
    {
        private const int MaxCodeBits = 13;
        private const int EndOfStream = 519;

        // The bit length of every code, packed as (repeat - 1) << 4 | length.
        private static readonly Code LengthCode = BuildCode(new byte[] { 2, 35, 36, 53, 38, 23 });
        private static readonly Code DistanceCode = BuildCode(new byte[] { 2, 20, 53, 230, 247, 151, 248 });
        private static readonly short[] LengthBase = { 3, 2, 4, 5, 6, 7, 8, 9, 10, 12, 16, 24, 40, 72, 136, 264 };
        private static readonly byte[] LengthExtraBits = { 0, 0, 0, 0, 0, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 };

        /// <summary>
        /// Expands <paramref name="length"/> bytes at <paramref name="offset"/> into exactly
        /// <paramref name="expectedSize"/> bytes. Data that is damaged, or that expands to another size, throws
        /// an <see cref="InvalidDataException"/>.
        /// </summary>
        public static byte[] Decompress(byte[] data, int offset, int length, int expectedSize)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            if (offset < 0 || length < 2 || offset > data.Length - length || expectedSize < 0)
            {
                throw new InvalidDataException("The compressed data is incomplete.");
            }

            // The game writes its chunks with plain literals only (mode 0).
            if (data[offset] != 0)
            {
                throw new InvalidDataException("Compressed data with coded literals is not supported.");
            }

            int distanceBits = data[offset + 1];
            if (distanceBits < 4 || distanceBits > 6)
            {
                throw new InvalidDataException("The compressed data has an unknown dictionary size.");
            }

            var reader = new BitReader(data, offset + 2, offset + length);
            var output = new byte[expectedSize];
            var written = 0;
            for (; ; )
            {
                if (reader.Bits(1) == 0)
                {
                    if (written >= expectedSize)
                    {
                        throw TooLong(expectedSize);
                    }

                    output[written++] = (byte)reader.Bits(8);
                    continue;
                }

                var symbol = reader.Decode(LengthCode);
                var count = LengthBase[symbol] + reader.Bits(LengthExtraBits[symbol]);
                if (count == EndOfStream)
                {
                    break;
                }

                // A copy of two bytes always has two low distance bits.
                var lowBits = count == 2 ? 2 : distanceBits;
                var distance = (reader.Decode(DistanceCode) << lowBits) + reader.Bits(lowBits) + 1;
                if (distance > written)
                {
                    throw new InvalidDataException("The compressed data copies from before its start.");
                }

                if (count > expectedSize - written)
                {
                    throw TooLong(expectedSize);
                }

                // The copy may overlap what it writes, so it goes byte by byte.
                for (var i = 0; i < count; i++)
                {
                    output[written] = output[written - distance];
                    written++;
                }
            }

            if (written != expectedSize)
            {
                throw new InvalidDataException(string.Format(
                    "The compressed data expands to {0} bytes instead of {1}.", written, expectedSize));
            }

            return output;
        }

        private static InvalidDataException TooLong(int expectedSize)
        {
            return new InvalidDataException(string.Format("The compressed data expands to more than {0} bytes.", expectedSize));
        }

        /// <summary>A canonical Huffman code: how many codes each length has, and their symbols in code order.</summary>
        private sealed class Code
        {
            public readonly short[] Count = new short[MaxCodeBits + 1];
            public short[] Symbol;
        }

        private static Code BuildCode(byte[] packedLengths)
        {
            var lengths = new System.Collections.Generic.List<int>();
            foreach (var packed in packedLengths)
            {
                for (var repeat = (packed >> 4) + 1; repeat > 0; repeat--)
                {
                    lengths.Add(packed & 15);
                }
            }

            var code = new Code { Symbol = new short[lengths.Count] };
            foreach (var length in lengths)
            {
                code.Count[length]++;
            }

            var next = new int[MaxCodeBits + 2];
            for (var length = 1; length <= MaxCodeBits; length++)
            {
                next[length + 1] = next[length] + code.Count[length];
            }

            for (var symbol = 0; symbol < lengths.Count; symbol++)
            {
                if (lengths[symbol] != 0)
                {
                    code.Symbol[next[lengths[symbol]]++] = (short)symbol;
                }
            }

            return code;
        }

        private sealed class BitReader
        {
            private readonly byte[] _data;
            private readonly int _end;
            private int _position;
            private int _buffer;
            private int _available;

            public BitReader(byte[] data, int start, int end)
            {
                _data = data;
                _position = start;
                _end = end;
            }

            public int Bits(int count)
            {
                var value = _buffer;
                while (_available < count)
                {
                    if (_position >= _end)
                    {
                        throw new InvalidDataException("The compressed data ends too early.");
                    }

                    value |= _data[_position++] << _available;
                    _available += 8;
                }

                _buffer = value >> count;
                _available -= count;
                return value & ((1 << count) - 1);
            }

            /// <summary>Reads one code. The stream stores the bits of a code inverted, the first bit first.</summary>
            public int Decode(Code code)
            {
                var value = 0;
                var first = 0;
                var index = 0;
                for (var length = 1; length <= MaxCodeBits; length++)
                {
                    value |= Bits(1) ^ 1;
                    int count = code.Count[length];
                    if (value < first + count)
                    {
                        return code.Symbol[index + (value - first)];
                    }

                    index += count;
                    first = (first + count) << 1;
                    value <<= 1;
                }

                throw new InvalidDataException("The compressed data holds an unknown code.");
            }
        }
    }
}
