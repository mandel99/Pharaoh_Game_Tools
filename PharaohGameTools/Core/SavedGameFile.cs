using System;
using System.IO;

namespace PharaohGameTools.Core
{
    /// <summary>
    /// The chunks of a saved game (a mission of a .pak file or a .sav file) or of a .map file. A saved game
    /// starts with four setting bytes and a map with "MAPS"; its version and the table of its own chunks follow
    /// (a count and 300 records of 20 bytes: codec, address, element size, element count, upgrade). The chunks
    /// come after the table in its order, from index 7 on in a saved game and from index 4 on in a map (the
    /// game's ScenarioPreview and ChunkIo). A chunk with a codec starts with its stored size: 0x80000000 when
    /// it is stored as it is, 0 when it holds only zeros, otherwise the size of its compressed data.
    /// </summary>
    internal sealed class SavedGameFile
    {
        private const uint MapMagic = 0x5350414D;
        private const int VersionOffset = 4;
        private const int TableOffset = 12;
        private const int TableCapacity = 300;
        private const int RecordSize = 20;
        private const int FirstSavedGameChunk = 7;
        private const int FirstMapChunk = 4;
        private const int StoredRaw = int.MinValue;
        private const int MaxChunkBytes = 64 * 1024 * 1024;

        private enum Storage
        {
            Missing,
            Raw,
            Zeros,
            Compressed
        }

        private readonly byte[] _data;
        private readonly Storage[] _storage = new Storage[TableCapacity];
        private readonly int[] _elementSize = new int[TableCapacity];
        private readonly int[] _elementCount = new int[TableCapacity];
        private readonly int[] _offset = new int[TableCapacity];
        private readonly int[] _storedSize = new int[TableCapacity];

        private SavedGameFile(byte[] data)
        {
            _data = data;
        }

        public int Version { get; private set; }

        /// <summary>The number of chunks in the table of the file.</summary>
        public int ChunkCount { get; private set; }

        /// <summary>True for a .map file, which holds only the land of a map and its scenario.</summary>
        public bool IsMap { get; private set; }

        // The chunks this tool reads, by their place in the table; -1 for one a map does not have.
        public int TerrainChunk { get { return IsMap ? 6 : 10; } }
        public int RandomChunk { get { return IsMap ? 8 : 15; } }
        public int ScenarioChunk { get { return IsMap ? 14 : 75; } }
        public int BuildingIdsChunk { get { return IsMap ? -1 : 9; } }
        /// <summary>The grid the minimap draws a road for on a road, water or monument floor tile (a bridge).</summary>
        public int SpritesChunk { get { return IsMap ? -1 : 14; } }
        public int BuildingsChunk { get { return IsMap ? -1 : 32; } }

        /// <summary>Reads the chunk table, or returns null when the data is not a saved game.</summary>
        public static SavedGameFile TryParse(byte[] data)
        {
            if (data == null || data.Length < TableOffset + (TableCapacity * RecordSize))
            {
                return null;
            }

            var isMap = BitConverter.ToUInt32(data, 0) == MapMagic;
            var firstChunk = isMap ? FirstMapChunk : FirstSavedGameChunk;
            var count = BitConverter.ToInt32(data, TableOffset - 4);
            if (count <= firstChunk || count > TableCapacity)
            {
                return null;
            }

            var file = new SavedGameFile(data)
            {
                Version = BitConverter.ToInt32(data, VersionOffset),
                ChunkCount = count,
                IsMap = isMap
            };

            // A chunk that does not fit ends the walk; it and the chunks after it are missing.
            long position = TableOffset + (TableCapacity * RecordSize);
            for (var index = firstChunk; index < count; index++)
            {
                var record = TableOffset + (index * RecordSize);
                var codec = BitConverter.ToUInt32(data, record);
                var elementSize = BitConverter.ToInt32(data, record + 8);
                var elementCount = BitConverter.ToInt32(data, record + 12);
                var bytes = (long)elementSize * elementCount;
                if (elementSize < 0 || elementCount < 0 || bytes > MaxChunkBytes)
                {
                    break;
                }

                var storage = Storage.Raw;
                long stored = bytes;
                if (codec != 0)
                {
                    if (position + 4 > data.Length)
                    {
                        break;
                    }

                    var header = BitConverter.ToInt32(data, (int)position);
                    position += 4;
                    if (header == 0)
                    {
                        storage = Storage.Zeros;
                        stored = 0;
                    }
                    else if (header != StoredRaw)
                    {
                        if (header < 0)
                        {
                            break;
                        }

                        storage = Storage.Compressed;
                        stored = header;
                    }
                }

                if (position + stored > data.Length)
                {
                    break;
                }

                file._storage[index] = storage;
                file._elementSize[index] = elementSize;
                file._elementCount[index] = elementCount;
                file._offset[index] = (int)position;
                file._storedSize[index] = (int)stored;
                position += stored;
            }

            return file;
        }

        /// <summary>True when the file holds the chunk with elements of this size and number.</summary>
        public bool HasChunk(int index, int elementSize, int elementCount)
        {
            return HasChunk(index) && _elementSize[index] == elementSize && _elementCount[index] == elementCount;
        }

        public bool HasChunk(int index)
        {
            return index >= 0 && index < TableCapacity && _storage[index] != Storage.Missing;
        }

        public int GetElementSize(int index)
        {
            return HasChunk(index) ? _elementSize[index] : 0;
        }

        /// <summary>Where the stored bytes of a chunk start in the file, or -1 when the file does not hold it.</summary>
        public int GetStoredOffset(int index)
        {
            return HasChunk(index) ? _offset[index] : -1;
        }

        /// <summary>The expanded bytes of a chunk.</summary>
        public byte[] ReadChunk(int index)
        {
            if (!HasChunk(index))
            {
                throw new InvalidDataException(string.Format("The saved game does not hold chunk {0}.", index));
            }

            var size = _elementSize[index] * _elementCount[index];
            switch (_storage[index])
            {
                case Storage.Zeros:
                    return new byte[size];
                case Storage.Compressed:
                    return PkExplode.Decompress(_data, _offset[index], _storedSize[index], size);
                default:
                    var bytes = new byte[size];
                    Buffer.BlockCopy(_data, _offset[index], bytes, 0, size);
                    return bytes;
            }
        }
    }
}
