using System;
using System.Collections.Generic;
using System.IO;

namespace PharaohGameTools.Core
{
    /// <summary>
    /// What an object of the Kingdom Map is (the first byte of its record). The game's map skips every object
    /// of another kind.
    /// </summary>
    internal enum EmpireObjectKind
    {
        Graphic = 0,
        City = 1,
        Region = 2,
        InvasionPoint = 3
    }

    /// <summary>
    /// The empire file of Pharaoh (Pharaoh2.emp): the Kingdom Map that "Reset map" of the mission editor loads.
    /// The file is read the way the game reads it (EmpireFileOpen and EmpireFileLoadSlot of the LostTomb
    /// reconstruction): 40 slot headers of 32 bytes, then 200 objects of 76 bytes, and for each slot 50 routes of
    /// 324 bytes from a fixed place further on. The bytes between and behind these tables are kept as they are.
    /// Every change is written into a copy of the file's bytes, so a file that was not edited is saved byte for byte.
    /// </summary>
    internal sealed class EmpireFile
    {
        public const int SlotCount = 40;
        public const int SlotSize = 32;
        public const int ObjectsOffset = SlotCount * SlotSize;
        public const int ObjectCount = 200;
        public const int ObjectSize = 76;
        public const int RouteCount = 50;
        public const int RouteSize = 324;
        public const int RouteBlockSize = RouteCount * RouteSize;
        /// <summary>Where the game reads the routes of slot 0; the routes of slot N follow N blocks later.</summary>
        public const int RoutesOffset = 0xBFB80;
        public const int MinimumLength = ObjectsOffset + (ObjectCount * ObjectSize);

        private const string TemporarySuffix = ".saving";

        private readonly byte[] _data;
        private readonly byte[] _original;
        private readonly EmpireSlot[] _slots;
        private readonly EmpireObject[] _objects;
        private readonly EmpireRoute[][] _routes = new EmpireRoute[SlotCount][];

        private EmpireFile(byte[] data)
        {
            _data = (byte[])data.Clone();
            _original = (byte[])data.Clone();
            _slots = new EmpireSlot[SlotCount];
            for (var i = 0; i < SlotCount; i++)
            {
                _slots[i] = new EmpireSlot(this, i);
            }

            _objects = new EmpireObject[ObjectCount];
            for (var i = 0; i < ObjectCount; i++)
            {
                _objects[i] = new EmpireObject(this, i);
            }
        }

        /// <summary>The file the data was read from or last saved to; null for data that came from memory.</summary>
        public string SourcePath { get; private set; }

        public int Length
        {
            get { return _data.Length; }
        }

        public IReadOnlyList<EmpireSlot> Slots
        {
            get { return _slots; }
        }

        public IReadOnlyList<EmpireObject> Objects
        {
            get { return _objects; }
        }

        /// <summary>
        /// The index of the first object record that is not in use, or 200 when all are. The game's map draws the
        /// objects in the order of the table and stops at this record, so it never shows one that lies behind it.
        /// </summary>
        public int FirstUnusedObject
        {
            get
            {
                for (var i = 0; i < ObjectCount; i++)
                {
                    if (_objects[i].InUse == 0)
                    {
                        return i;
                    }
                }

                return ObjectCount;
            }
        }

        /// <summary>True when the data differs from what was read or last saved.</summary>
        public bool IsModified
        {
            get { return !_data.AsSpan().SequenceEqual(_original); }
        }

        public static EmpireFile Load(string path)
        {
            var file = Parse(File.ReadAllBytes(path));
            file.SourcePath = path;
            return file;
        }

        /// <summary>Reads an empire file from memory. A file too short for the tables the game reads is refused.</summary>
        public static EmpireFile Parse(byte[] data)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            if (data.Length < MinimumLength)
            {
                throw new InvalidDataException(string.Format(
                    "This is not a Pharaoh empire file: it has {0} bytes, and the slot headers with the object table take {1}.",
                    data.Length,
                    MinimumLength));
            }

            return new EmpireFile(data);
        }

        /// <summary>True when the file reaches as far as the routes of this slot.</summary>
        public bool HasRoutes(int slot)
        {
            return slot >= 0
                && slot < SlotCount
                && (long)RoutesOffset + ((long)(slot + 1) * RouteBlockSize) <= _data.Length;
        }

        /// <summary>The 50 routes the game reads for a slot; empty when the file ends before them.</summary>
        public IReadOnlyList<EmpireRoute> GetRoutes(int slot)
        {
            if (!HasRoutes(slot))
            {
                return Array.Empty<EmpireRoute>();
            }

            if (_routes[slot] == null)
            {
                var routes = new EmpireRoute[RouteCount];
                for (var i = 0; i < RouteCount; i++)
                {
                    routes[i] = new EmpireRoute(this, slot, i);
                }

                _routes[slot] = routes;
            }

            return _routes[slot];
        }

        /// <summary>The bytes of the file with all changes.</summary>
        public byte[] ToArray()
        {
            return (byte[])_data.Clone();
        }

        /// <summary>Takes back every change since the file was read or last saved.</summary>
        public void RevertAll()
        {
            Buffer.BlockCopy(_original, 0, _data, 0, _data.Length);
        }

        public static bool IsReadOnly(string path)
        {
            return File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0;
        }

        /// <summary>
        /// Writes the file under a temporary name first and gives it its name only when it is complete. A read-only
        /// file is replaced only when <paramref name="replaceReadOnly"/> is set, and it stays read-only: the game
        /// installs its empire file that way.
        /// </summary>
        public void Save(string path, bool replaceReadOnly)
        {
            var readOnly = IsReadOnly(path);
            if (readOnly && !replaceReadOnly)
            {
                throw new IOException(string.Format(
                    "{0} is read-only, so nothing was saved.",
                    Path.GetFileName(path)));
            }

            var directory = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var temporary = path + TemporarySuffix;
            DeleteWritable(temporary);
            try
            {
                File.WriteAllBytes(temporary, _data);
                if (readOnly)
                {
                    File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
                }

                try
                {
                    File.Move(temporary, path, true);
                }
                finally
                {
                    if (readOnly && File.Exists(path))
                    {
                        File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
                    }
                }
            }
            finally
            {
                try
                {
                    DeleteWritable(temporary);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    // The save already failed or already finished; a leftover temporary file is not the empire file.
                }
            }

            Buffer.BlockCopy(_data, 0, _original, 0, _data.Length);
            SourcePath = path;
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

        internal int ReadByte(int offset)
        {
            return _data[offset];
        }

        internal void WriteByte(int offset, int value, string field)
        {
            if (value < 0 || value > byte.MaxValue)
            {
                throw new ArgumentOutOfRangeException(field, value, "The value does not fit into one byte (0 to 255).");
            }

            _data[offset] = (byte)value;
        }

        internal int ReadInt16(int offset)
        {
            return (short)(_data[offset] | (_data[offset + 1] << 8));
        }

        internal void WriteInt16(int offset, int value, string field)
        {
            if (value < short.MinValue || value > short.MaxValue)
            {
                throw new ArgumentOutOfRangeException(field, value, "The value does not fit into two bytes (-32768 to 32767).");
            }

            _data[offset] = (byte)value;
            _data[offset + 1] = (byte)(value >> 8);
        }

        internal int ReadUInt16(int offset)
        {
            return _data[offset] | (_data[offset + 1] << 8);
        }

        internal void WriteUInt16(int offset, int value, string field)
        {
            if (value < 0 || value > ushort.MaxValue)
            {
                throw new ArgumentOutOfRangeException(field, value, "The value does not fit into two bytes (0 to 65535).");
            }

            _data[offset] = (byte)value;
            _data[offset + 1] = (byte)(value >> 8);
        }

        internal uint ReadUInt32(int offset)
        {
            return (uint)(_data[offset] | (_data[offset + 1] << 8) | (_data[offset + 2] << 16) | (_data[offset + 3] << 24));
        }

        internal void WriteUInt32(int offset, uint value)
        {
            _data[offset] = (byte)value;
            _data[offset + 1] = (byte)(value >> 8);
            _data[offset + 2] = (byte)(value >> 16);
            _data[offset + 3] = (byte)(value >> 24);
        }

        internal byte[] ReadBytes(int offset, int count)
        {
            var bytes = new byte[count];
            Buffer.BlockCopy(_data, offset, bytes, 0, count);
            return bytes;
        }

        internal void Fill(int offset, int count, byte value)
        {
            for (var i = 0; i < count; i++)
            {
                _data[offset + i] = value;
            }
        }

        internal bool IsZero(int offset, int count)
        {
            for (var i = 0; i < count; i++)
            {
                if (_data[offset + i] != 0)
                {
                    return false;
                }
            }

            return true;
        }

        internal bool IsChanged(int offset, int count)
        {
            return !_data.AsSpan(offset, count).SequenceEqual(_original.AsSpan(offset, count));
        }

        internal void Revert(int offset, int count)
        {
            Buffer.BlockCopy(_original, offset, _data, offset, count);
        }
    }

    /// <summary>
    /// One of the 40 slot headers at the start of the file. The game copies the header of the slot it loads over
    /// the header of the current one; in Caesar 3, where the file format comes from, the first two numbers are
    /// the place the map view starts at.
    /// </summary>
    internal sealed class EmpireSlot
    {
        private readonly EmpireFile _file;

        internal EmpireSlot(EmpireFile file, int index)
        {
            _file = file;
            Index = index;
            Offset = index * EmpireFile.SlotSize;
        }

        public int Index { get; }
        public int Offset { get; }

        public int X
        {
            get { return _file.ReadInt16(Offset); }
            set { _file.WriteInt16(Offset, value, nameof(X)); }
        }

        public int Y
        {
            get { return _file.ReadInt16(Offset + 2); }
            set { _file.WriteInt16(Offset + 2, value, nameof(Y)); }
        }

        /// <summary>The number behind the two positions; 1 in every header of the game's file.</summary>
        public int Flag
        {
            get { return _file.ReadUInt16(Offset + 4); }
            set { _file.WriteUInt16(Offset + 4, value, nameof(Flag)); }
        }

        public bool IsModified
        {
            get { return _file.IsChanged(Offset, EmpireFile.SlotSize); }
        }

        public void Revert()
        {
            _file.Revert(Offset, EmpireFile.SlotSize);
        }
    }

    /// <summary>
    /// One object of the Kingdom Map: a city, a region name, a simple graphic or an invasion point. The record has
    /// 76 bytes in the file; the fields follow EmpireObjectRecord of the LostTomb reconstruction up to the invasion
    /// years, and the trade demand is stored as three sets of resources (high, medium, low).
    /// </summary>
    internal sealed class EmpireObject
    {
        public const int SellSlots = 14;
        public const int BuySlots = 8;
        /// <summary>Resources from this id up have no place in the demand sets; the game gives them medium demand.</summary>
        public const int DemandResourceCount = 32;
        public const int DemandNone = 0;
        public const int DemandLow = 1;
        public const int DemandMedium = 2;
        public const int DemandHigh = 3;

        private const int KindOffset = 0;
        private const int InUseOffset = 1;
        private const int AnimationFrameOffset = 2;
        private const int XOffset = 4;
        private const int YOffset = 6;
        private const int ImageWidthOffset = 8;
        private const int ImageHeightOffset = 10;
        private const int ImageIdOffset = 12;
        private const int ImageOffsetOffset = 14;
        private const int LabelSideOffset = 19;
        private const int SecondXOffset = 20;
        private const int SecondYOffset = 22;
        private const int CityTypeOffset = 24;
        private const int NameIdOffset = 25;
        private const int RouteIdOffset = 26;
        private const int IsOpenOffset = 27;
        private const int CostOffset = 28;
        private const int SellsOffset = 30;
        private const int BuysOffset = 52;
        private const int InvasionPathOffset = 60;
        private const int InvasionYearsOffset = 61;
        private const int DemandHighOffset = 64;
        private const int DemandMediumOffset = 68;
        private const int DemandLowOffset = 72;

        private readonly EmpireFile _file;

        internal EmpireObject(EmpireFile file, int index)
        {
            _file = file;
            Index = index;
            Offset = EmpireFile.ObjectsOffset + (index * EmpireFile.ObjectSize);
        }

        public int Index { get; }
        /// <summary>Where the record starts in the file.</summary>
        public int Offset { get; }

        /// <summary>The kind byte; see <see cref="EmpireObjectKind"/> for the values the game knows.</summary>
        public int Kind
        {
            get { return _file.ReadByte(Offset + KindOffset); }
            set { _file.WriteByte(Offset + KindOffset, value, nameof(Kind)); }
        }

        /// <summary>0 for an unused record. The objects of the game's file hold 2 here.</summary>
        public int InUse
        {
            get { return _file.ReadByte(Offset + InUseOffset); }
            set { _file.WriteByte(Offset + InUseOffset, value, nameof(InUse)); }
        }

        public int AnimationFrame
        {
            get { return _file.ReadByte(Offset + AnimationFrameOffset); }
            set { _file.WriteByte(Offset + AnimationFrameOffset, value, nameof(AnimationFrame)); }
        }

        public int X
        {
            get { return _file.ReadInt16(Offset + XOffset); }
            set { _file.WriteInt16(Offset + XOffset, value, nameof(X)); }
        }

        public int Y
        {
            get { return _file.ReadInt16(Offset + YOffset); }
            set { _file.WriteInt16(Offset + YOffset, value, nameof(Y)); }
        }

        /// <summary>The size of the object's picture. The game sets both again when it loads the map.</summary>
        public int ImageWidth
        {
            get { return _file.ReadInt16(Offset + ImageWidthOffset); }
            set { _file.WriteInt16(Offset + ImageWidthOffset, value, nameof(ImageWidth)); }
        }

        public int ImageHeight
        {
            get { return _file.ReadInt16(Offset + ImageHeightOffset); }
            set { _file.WriteInt16(Offset + ImageHeightOffset, value, nameof(ImageHeight)); }
        }

        /// <summary>The picture of the object in the game's image table. The game sets it again for cities.</summary>
        public int ImageId
        {
            get { return _file.ReadUInt16(Offset + ImageIdOffset); }
            set { _file.WriteUInt16(Offset + ImageIdOffset, value, nameof(ImageId)); }
        }

        /// <summary>Which of the simple graphics a graphic object shows.</summary>
        public int ImageOffset
        {
            get { return _file.ReadUInt16(Offset + ImageOffsetOffset); }
            set { _file.WriteUInt16(Offset + ImageOffsetOffset, value, nameof(ImageOffset)); }
        }

        /// <summary>The side of a city its name is written on: 0 left, 1 top, 2 right, 3 bottom.</summary>
        public int LabelSide
        {
            get { return _file.ReadByte(Offset + LabelSideOffset); }
            set { _file.WriteByte(Offset + LabelSideOffset, value, nameof(LabelSide)); }
        }

        /// <summary>The second position of the record; the editor moves it in place of X and Y in one of its modes.</summary>
        public int SecondX
        {
            get { return _file.ReadInt16(Offset + SecondXOffset); }
            set { _file.WriteInt16(Offset + SecondXOffset, value, nameof(SecondX)); }
        }

        public int SecondY
        {
            get { return _file.ReadInt16(Offset + SecondYOffset); }
            set { _file.WriteInt16(Offset + SecondYOffset, value, nameof(SecondY)); }
        }

        /// <summary>0 our city, 1 Pharaoh trade city, 2 Pharaoh city, 3 Egyptian trade city, 4 Egyptian city, 5 foreign trade city, 6 foreign city.</summary>
        public int CityType
        {
            get { return _file.ReadByte(Offset + CityTypeOffset); }
            set { _file.WriteByte(Offset + CityTypeOffset, value, nameof(CityType)); }
        }

        /// <summary>The name of a city or of a region in the game's list of names.</summary>
        public int NameId
        {
            get { return _file.ReadByte(Offset + NameIdOffset); }
            set { _file.WriteByte(Offset + NameIdOffset, value, nameof(NameId)); }
        }

        /// <summary>The route number of a city. The game uses the numbers 1 to 19.</summary>
        public int RouteId
        {
            get { return _file.ReadByte(Offset + RouteIdOffset); }
            set { _file.WriteByte(Offset + RouteIdOffset, value, nameof(RouteId)); }
        }

        public int IsOpen
        {
            get { return _file.ReadByte(Offset + IsOpenOffset); }
            set { _file.WriteByte(Offset + IsOpenOffset, value, nameof(IsOpen)); }
        }

        /// <summary>What it costs to open the trade route to the city.</summary>
        public int Cost
        {
            get { return _file.ReadInt16(Offset + CostOffset); }
            set { _file.WriteInt16(Offset + CostOffset, value, nameof(Cost)); }
        }

        public int InvasionPathId
        {
            get { return _file.ReadByte(Offset + InvasionPathOffset); }
            set { _file.WriteByte(Offset + InvasionPathOffset, value, nameof(InvasionPathId)); }
        }

        public int InvasionYears
        {
            get { return _file.ReadByte(Offset + InvasionYearsOffset); }
            set { _file.WriteByte(Offset + InvasionYearsOffset, value, nameof(InvasionYears)); }
        }

        /// <summary>True when every byte of the record is zero.</summary>
        public bool IsEmpty
        {
            get { return _file.IsZero(Offset, EmpireFile.ObjectSize); }
        }

        public bool IsModified
        {
            get { return _file.IsChanged(Offset, EmpireFile.ObjectSize); }
        }

        /// <summary>The name the record stands for: a city name, a region name, or what kind of object it is.</summary>
        public string DisplayName
        {
            get
            {
                switch (Kind)
                {
                    case (int)EmpireObjectKind.City:
                        return EmpireNames.City(NameId);
                    case (int)EmpireObjectKind.Region:
                        return EmpireNames.Region(NameId);
                    default:
                        return EmpireNames.Kind(Kind);
                }
            }
        }

        public void Revert()
        {
            _file.Revert(Offset, EmpireFile.ObjectSize);
        }

        /// <summary>Empties the record: every byte becomes zero.</summary>
        public void Clear()
        {
            _file.Fill(Offset, EmpireFile.ObjectSize, 0);
        }

        public byte[] GetBytes()
        {
            return _file.ReadBytes(Offset, EmpireFile.ObjectSize);
        }

        /// <summary>The resources the city sells, in the order of the record.</summary>
        public int[] GetSells()
        {
            return ReadList(SellsOffset, SellSlots);
        }

        /// <summary>The resources the city buys, in the order of the record.</summary>
        public int[] GetBuys()
        {
            return ReadList(BuysOffset, BuySlots);
        }

        public bool Sells(int resource)
        {
            return Array.IndexOf(GetSells(), resource) >= 0;
        }

        public bool Buys(int resource)
        {
            return Array.IndexOf(GetBuys(), resource) >= 0;
        }

        /// <summary>Adds a resource to what the city sells or takes it out. False when all 14 places are taken.</summary>
        public bool SetSells(int resource, bool sells)
        {
            return WriteList(SellsOffset, SellSlots, resource, sells);
        }

        /// <summary>Adds a resource to what the city buys or takes it out. False when all 8 places are taken.</summary>
        public bool SetBuys(int resource, bool buys)
        {
            return WriteList(BuysOffset, BuySlots, resource, buys);
        }

        /// <summary>True for the resources whose demand the record can hold.</summary>
        public static bool HasDemandLevel(int resource)
        {
            return resource >= 0 && resource < DemandResourceCount;
        }

        /// <summary>
        /// The demand for a resource: 0 none, 1 low, 2 medium, 3 high. Where a resource is in more than one set
        /// the higher one counts, as in the game. A resource without a place in the sets has medium demand.
        /// </summary>
        public int GetDemand(int resource)
        {
            if (!HasDemandLevel(resource))
            {
                return DemandMedium;
            }

            var bit = 1u << resource;
            if ((_file.ReadUInt32(Offset + DemandHighOffset) & bit) != 0)
            {
                return DemandHigh;
            }

            if ((_file.ReadUInt32(Offset + DemandMediumOffset) & bit) != 0)
            {
                return DemandMedium;
            }

            return (_file.ReadUInt32(Offset + DemandLowOffset) & bit) != 0 ? DemandLow : DemandNone;
        }

        public void SetDemand(int resource, int level)
        {
            if (!HasDemandLevel(resource))
            {
                throw new ArgumentOutOfRangeException(nameof(resource), resource, "The record has no place for the demand of this resource.");
            }

            if (level < DemandNone || level > DemandHigh)
            {
                throw new ArgumentOutOfRangeException(nameof(level), level, "The demand is 0 (none), 1 (low), 2 (medium) or 3 (high).");
            }

            var bit = 1u << resource;
            WriteDemandSet(DemandHighOffset, bit, level == DemandHigh);
            WriteDemandSet(DemandMediumOffset, bit, level == DemandMedium);
            WriteDemandSet(DemandLowOffset, bit, level == DemandLow);
        }

        private void WriteDemandSet(int offset, uint bit, bool set)
        {
            var value = _file.ReadUInt32(Offset + offset);
            _file.WriteUInt32(Offset + offset, set ? value | bit : value & ~bit);
        }

        private int[] ReadList(int offset, int slots)
        {
            var list = new List<int>();
            for (var i = 0; i < slots; i++)
            {
                var resource = _file.ReadByte(Offset + offset + i);
                if (resource != 0)
                {
                    list.Add(resource);
                }
            }

            return list.ToArray();
        }

        private bool WriteList(int offset, int slots, int resource, bool present)
        {
            if (resource < 1 || resource > byte.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(resource), resource, "A resource is a number from 1 to 255.");
            }

            var list = new List<int>(ReadList(offset, slots));
            if (list.Contains(resource) == present)
            {
                return true;
            }

            if (present)
            {
                if (list.Count >= slots)
                {
                    return false;
                }

                // The game's file lists the resources in rising order.
                list.Add(resource);
                list.Sort();
            }
            else
            {
                list.RemoveAll(x => x == resource);
            }

            for (var i = 0; i < slots; i++)
            {
                _file.WriteByte(Offset + offset + i, i < list.Count ? list[i] : 0, nameof(resource));
            }

            return true;
        }
    }

    /// <summary>A point of a route on the Kingdom Map.</summary>
    internal struct EmpireRoutePoint
    {
        public EmpireRoutePoint(int x, int y)
        {
            X = x;
            Y = y;
        }

        public int X { get; }
        public int Y { get; }
    }

    /// <summary>
    /// One of the 50 routes of a slot (EmpireRoute of the LostTomb reconstruction, 324 bytes): the step between two
    /// samples, up to 50 points, and the kind. When the game loads the routes it empties every record that does not
    /// look like a stored route, and it always takes the points from route 0.
    /// </summary>
    internal sealed class EmpireRoute
    {
        public const int PointCapacity = 50;
        public const int KindLand = 1;
        public const int KindSea = 2;
        public const int DefaultStep = 5;
        public const int LongestStep = 50;

        private const int StepOffset = 0;
        private const int PathPointerOffset = 4;
        private const int PointsOffset = 8;
        private const int PointSize = 6;
        private const int PathLengthOffset = 308;
        private const int PathCapacityOffset = 312;
        private const int FirstObjectOffset = 316;
        private const int LastObjectOffset = 318;
        private const int KindOffset = 320;
        private const int PointCountOffset = 321;
        private const int InUseOffset = 322;

        private readonly EmpireFile _file;

        internal EmpireRoute(EmpireFile file, int slot, int index)
        {
            _file = file;
            Slot = slot;
            Index = index;
            Offset = EmpireFile.RoutesOffset + (slot * EmpireFile.RouteBlockSize) + (index * EmpireFile.RouteSize);
        }

        public int Slot { get; }
        public int Index { get; }
        public int Offset { get; }

        /// <summary>The distance between two samples along the route, 1 to 50.</summary>
        public int Step
        {
            get { return _file.ReadByte(Offset + StepOffset); }
            set { _file.WriteByte(Offset + StepOffset, value, nameof(Step)); }
        }

        /// <summary>1 for a land route, 2 for a sea route.</summary>
        public int Kind
        {
            get { return _file.ReadByte(Offset + KindOffset); }
            set { _file.WriteByte(Offset + KindOffset, value, nameof(Kind)); }
        }

        public int InUse
        {
            get { return _file.ReadByte(Offset + InUseOffset); }
            set { _file.WriteByte(Offset + InUseOffset, value, nameof(InUse)); }
        }

        /// <summary>The number of points the record says it has; more than 50 in a record that is no route.</summary>
        public int PointCount
        {
            get { return _file.ReadByte(Offset + PointCountOffset); }
        }

        /// <summary>The objects at the two ends of the route, -1 for none. The game finds them again when it loads the routes.</summary>
        public int FirstObject
        {
            get { return _file.ReadInt16(Offset + FirstObjectOffset); }
        }

        public int LastObject
        {
            get { return _file.ReadInt16(Offset + LastObjectOffset); }
        }

        /// <summary>True when every byte of the record is zero.</summary>
        public bool IsBlank
        {
            get { return _file.IsZero(Offset, EmpireFile.RouteSize); }
        }

        /// <summary>
        /// True when the game keeps the record as a route: no sample buffer in it, at most 50 points, a kind up to 2
        /// and a step from 1 to 50. The game empties every other record when it loads the routes.
        /// </summary>
        public bool IsKeptByGame
        {
            get
            {
                return _file.ReadUInt32(Offset + PathPointerOffset) == 0
                    && _file.ReadUInt32(Offset + PathCapacityOffset) == 0
                    && PointCount <= PointCapacity
                    && Kind <= KindSea
                    && Step >= 1
                    && Step <= LongestStep;
            }
        }

        public bool IsModified
        {
            get { return _file.IsChanged(Offset, EmpireFile.RouteSize); }
        }

        /// <summary>The points of the route; none for a record the game would empty.</summary>
        public EmpireRoutePoint[] GetPoints()
        {
            if (!IsKeptByGame)
            {
                return Array.Empty<EmpireRoutePoint>();
            }

            var points = new EmpireRoutePoint[PointCount];
            for (var i = 0; i < points.Length; i++)
            {
                var at = Offset + PointsOffset + (i * PointSize);
                points[i] = new EmpireRoutePoint(_file.ReadInt16(at), _file.ReadInt16(at + 2));
            }

            return points;
        }

        /// <summary>
        /// The length the game first reckons for the route: for every part one more than the longer of its two sides.
        /// </summary>
        public int GetLength()
        {
            var points = GetPoints();
            var length = 0;
            for (var i = 1; i < points.Length; i++)
            {
                length += Math.Max(Math.Abs(points[i].X - points[i - 1].X), Math.Abs(points[i].Y - points[i - 1].Y)) + 1;
            }

            return length;
        }

        /// <summary>Writes the points of the route. The record must be one the game keeps; see <see cref="Reset"/>.</summary>
        public void SetPoints(IReadOnlyList<EmpireRoutePoint> points)
        {
            if (points == null)
            {
                throw new ArgumentNullException(nameof(points));
            }

            if (points.Count > PointCapacity)
            {
                throw new ArgumentOutOfRangeException(nameof(points), points.Count, "A route has at most 50 points.");
            }

            if (!IsKeptByGame)
            {
                throw new InvalidOperationException("The record is not a route the game keeps. Reset it first.");
            }

            foreach (var point in points)
            {
                if (point.X < short.MinValue || point.X > short.MaxValue || point.Y < short.MinValue || point.Y > short.MaxValue)
                {
                    throw new ArgumentOutOfRangeException(nameof(points), "A point of a route lies between -32768 and 32767.");
                }
            }

            _file.Fill(Offset + PointsOffset, PointCapacity * PointSize, 0);
            for (var i = 0; i < points.Count; i++)
            {
                var at = Offset + PointsOffset + (i * PointSize);
                _file.WriteInt16(at, points[i].X, nameof(points));
                _file.WriteInt16(at + 2, points[i].Y, nameof(points));
            }

            _file.WriteByte(Offset + PointCountOffset, points.Count, nameof(points));
        }

        /// <summary>
        /// Makes the record the empty route the game itself writes over a record it does not keep: step 5, a land
        /// route, no points and no object at either end.
        /// </summary>
        public void Reset()
        {
            _file.Fill(Offset, EmpireFile.RouteSize, 0);
            _file.WriteByte(Offset + StepOffset, DefaultStep, nameof(Step));
            _file.WriteInt16(Offset + FirstObjectOffset, -1, nameof(FirstObject));
            _file.WriteInt16(Offset + LastObjectOffset, -1, nameof(LastObject));
            _file.WriteByte(Offset + KindOffset, KindLand, nameof(Kind));
        }

        public void Revert()
        {
            _file.Revert(Offset, EmpireFile.RouteSize);
        }
    }

    /// <summary>
    /// The names the game shows for the numbers of an empire object. They are the English names of the game
    /// (Pharaoh_Text.eng: cities 195, regions 196, city types 39, label sides 86), so the tool needs no game folder.
    /// </summary>
    internal static class EmpireNames
    {
        public static readonly string[] Cities =
        {
            "Abu", "Abedju", "Bahariya Oasis", "Baki", "Behdet", "Bubastis", "Buhen", "Byblos", "Dahshur",
            "Dakhla Oasis", "Djedu", "Dunqul Oasis", "Enkomi", "Farafra Oasis", "Gaza", "Heh", "Henen-nesw",
            "Hetepsenusret", "Iken", "Itjtawy", "Iunet", "Jericho", "Kebet", "Kerma", "Kharga Oasis", "Khmun",
            "Knossos", "Kyrene", "Meidum", "Men-nefer", "Menat Khufu", "Mycenae", "Nekhen", "Nubt", "On",
            "Perwadjyt", "Pwenet", "Qadesh", "Rostja", "Rowarty", "Saqqara", "Sauty", "Sawu", "Selima Oasis",
            "Serabit Khadim", "Shaat", "Sharuhen", "Thinis", "Timna", "Toshka", "Tyre", "Waset", "Migdol",
            "Alexandria", "Sumur", "Deir el-Medina", "Abu Simbel", "Actium", "Rome", "Tanis", "Pi-Yer",
            "Siwi Oasis", "Maritis", "Piramesse", "Athens", "Cleoantonopolis"
        };

        public static readonly string[] Regions =
        {
            "Crete", "Cyprus", "Eastern Africa", "Eastern Desert", "Greece", "Libya", "Lower Egypt", "Delta",
            "Fayuum", "Nubia", "Palestine", "Sinai", "Syria", "Upper Egypt", "Western Desert", "Lebanon", "Canaan"
        };

        public static readonly string[] CityTypes =
        {
            "Our city", "Pharaoh trade city", "Pharaoh city", "Egyptian trade city", "Egyptian city",
            "Foreign trade city", "Foreign city"
        };

        public static readonly string[] LabelSides = { "Left", "Top", "Right", "Bottom" };

        public static readonly string[] Kinds = { "Graphic", "City", "Region", "Invasion point" };

        public static readonly string[] DemandLevels = { "None", "Low", "Medium", "High" };

        public static string City(int nameId)
        {
            return NameOf(Cities, nameId) ?? string.Format("City {0}", nameId);
        }

        public static string Region(int nameId)
        {
            return NameOf(Regions, nameId) ?? string.Format("Region {0}", nameId);
        }

        public static string CityType(int cityType)
        {
            return NameOf(CityTypes, cityType) ?? string.Format("Type {0}", cityType);
        }

        public static string LabelSide(int side)
        {
            return NameOf(LabelSides, side) ?? string.Format("Side {0}", side);
        }

        public static string Kind(int kind)
        {
            return NameOf(Kinds, kind) ?? string.Format("Kind {0}", kind);
        }

        public static string RouteKind(int kind)
        {
            return kind == EmpireRoute.KindLand ? "Land" : kind == EmpireRoute.KindSea ? "Sea" : string.Format("Kind {0}", kind);
        }

        /// <summary>True for the city types that trade with the player.</summary>
        public static bool IsTradeCity(int cityType)
        {
            return cityType == 1 || cityType == 3 || cityType == 5;
        }

        private static string NameOf(string[] names, int index)
        {
            return index >= 0 && index < names.Length ? names[index] : null;
        }
    }
}
