using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PharaohGameTools.Core
{
    internal sealed class Rec
    {
        public uint Offset, Length, TopBytes;
        public int Linked;
        public short Width, Height, Frames, OffsetX, OffsetY;
        public byte DrawType, BitmapId, Speed;
        public bool Compressed, External, Top, Mirror, Reverse;
    }

    internal sealed class Sg3Builder
    {
        public uint Version = 0xD3;
        public List<string> Bitmaps = new List<string>();
        public short[] Groups = new short[300];
        public List<Rec> Records = new List<Rec>();
        public Dictionary<int, string> TailNames = new Dictionary<int, string>();

        public byte[] Build()
        {
            var n = Records.Count;
            var maxRecords = n + 1;
            var size = 40680 + (maxRecords * 64) + (TailNames.Count > 0 ? 300 * 48 : 0);
            var b = new byte[size];
            W32(b, 4, Version);
            W32(b, 12, (uint)maxRecords);
            W32(b, 16, (uint)n);
            W32(b, 20, (uint)Bitmaps.Count);
            for (var g = 0; g < 300; g++) W16(b, 0x50 + g * 2, (ushort)Groups[g]);
            for (var i = 0; i < Bitmaps.Count; i++)
            {
                var name = System.Text.Encoding.ASCII.GetBytes(Bitmaps[i]);
                Buffer.BlockCopy(name, 0, b, 680 + i * 200, name.Length);
            }

            for (var i = 0; i < n; i++)
            {
                var r = Records[i];
                var o = 40680 + (i + 1) * 64;
                W32(b, o + 0, r.Offset); W32(b, o + 4, r.Length); W32(b, o + 8, r.TopBytes);
                W32(b, o + 0x10, (uint)r.Linked);
                W16(b, o + 0x14, (ushort)r.Width); W16(b, o + 0x16, (ushort)r.Height);
                W16(b, o + 0x1E, (ushort)r.Frames); W16(b, o + 0x22, (ushort)r.OffsetX); W16(b, o + 0x24, (ushort)r.OffsetY);
                b[o + 0x30] = (byte)(r.Reverse ? 1 : 0);
                b[o + 0x32] = r.DrawType; b[o + 0x33] = (byte)(r.Compressed ? 1 : 0); b[o + 0x34] = (byte)(r.External ? 1 : 0);
                b[o + 0x35] = (byte)(r.Top ? 1 : 0); b[o + 0x38] = r.BitmapId; b[o + 0x3A] = r.Speed; b[o + 0x3E] = (byte)(r.Mirror ? 1 : 0);
            }

            foreach (var pair in TailNames)
            {
                var name = System.Text.Encoding.ASCII.GetBytes(pair.Value);
                Buffer.BlockCopy(name, 0, b, 40680 + maxRecords * 64 + pair.Key * 48, name.Length);
            }

            return b;
        }

        public static void W32(byte[] b, int o, uint v) { b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); b[o + 2] = (byte)(v >> 16); b[o + 3] = (byte)(v >> 24); }
        public static void W16(byte[] b, int o, ushort v) { b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); }
    }

    internal static class Tests
    {
        private static int _failures;
        private static int _checks;
        private static readonly Random Rng = new Random(1234);

        public static int Run()
        {
            var tests = new List<KeyValuePair<string, Action>>
            {
                T("group table and tail names", GroupTable),
                T("raw round trip keeps bits", RawRoundTrip),
                T("rle encoder rules", RleRules),
                T("diamond round trip", DiamondRoundTrip),
                T("footprint round trip", FootprintRoundTrip),
                T("isometric top round trip", IsometricRoundTrip),
                T("isometric edit", IsometricEdit),
                T("mirror", MirrorTest),
                T("save sequential internal", SaveSequential),
                T("save external", SaveExternal),
                T("tags and slots", TagsAndSlots),
                T("system skip and runtime ids", SystemSkip),
                T("classify", ClassifyTest),
                T("animation", AnimationTest),
                T("png round trip", PngRoundTrip),
                T("batch export and import", BatchRoundTrip),
                T("save follows the game's reading order", SaveGameReadOrder),
                T("save and read-only files", SaveOverReadOnly),
                T("batch import of image ids from 10000", BatchLargeIds),
                T("pk explode", PkExplodeTest),
                T("mission objectives and minimap", MissionPreviewTest),
                T("mission preview of damaged data and maps", MissionPreviewEdges),
            };

            foreach (var test in tests)
            {
                var before = _failures;
                try
                {
                    test.Value();
                }
                catch (Exception ex)
                {
                    _failures++;
                    Console.WriteLine("  EXCEPTION " + ex);
                }

                Console.WriteLine((before == _failures ? "PASS " : "FAIL ") + test.Key);
            }

            Console.WriteLine(string.Format("{0} checks, {1} failures", _checks, _failures));
            return _failures == 0 ? 0 : 1;
        }

        private static KeyValuePair<string, Action> T(string name, Action action) => new KeyValuePair<string, Action>(name, action);

        private static void Check(bool condition, string message)
        {
            _checks++;
            if (!condition)
            {
                _failures++;
                Console.WriteLine("  failed: " + message);
            }
        }

        private static void Eq<TValue>(TValue expected, TValue actual, string message)
        {
            Check(EqualityComparer<TValue>.Default.Equals(expected, actual), message + " expected " + expected + " got " + actual);
        }

        private static string TempDir()
        {
            var dir = Path.Combine(Path.GetTempPath(), "PharaohGameToolsTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static ushort RandomColor() => (ushort)Rng.Next(0, 0x7FFF);

        private static SgPixels RandomPixels(int w, int h, double transparent)
        {
            var p = new SgPixels(w, h);
            for (var i = 0; i < p.Argb.Length; i++)
            {
                if (Rng.NextDouble() < transparent) continue;
                p.Argb[i] = SgImageCodec.Rgb555ToArgb(RandomColor());
            }

            return p;
        }

        private static ImageRecord Record(SgImageKind kind, int w, int h)
        {
            var r = new ImageRecord { Index = 1, Width = (short)w, Height = (short)h };
            switch (kind)
            {
                case SgImageKind.Raw: r.DrawType = 1; break;
                case SgImageKind.Compressed: r.DrawType = 0; r.IsFullyCompressed = true; break;
                case SgImageKind.Diamond: r.DrawType = 30; break;
                case SgImageKind.Footprint: r.DrawType = 30; break;
                case SgImageKind.Isometric: r.DrawType = 30; r.HasIsometricTop = true; break;
            }

            return r;
        }

        private static SgDecodedImage RoundTrip(ImageRecord record, SgPixels pixels, out byte[] bytes)
        {
            var encoded = SgImageCodec.Encode(record, pixels, null);
            bytes = encoded.Pixels;
            record.Length = (uint)bytes.Length;
            if (encoded.IsometricTopBytes.HasValue) record.UncompressedLength = encoded.IsometricTopBytes.Value;
            return SgImageCodec.Decode(record, bytes, 0);
        }

        private static void GroupTable()
        {
            var b = new Sg3Builder();
            b.Bitmaps.Add("a.bmp");
            for (var i = 0; i < 9; i++) b.Records.Add(new Rec { Width = 1, Height = 1, DrawType = 1, Length = 2, Offset = (uint)(4 + i * 2) });
            b.Groups[0] = 1; b.Groups[1] = 4; b.Groups[5] = 7; b.Groups[7] = 4;
            b.TailNames[5] = "SPR_TEST";
            var dir = TempDir();
            var path = Path.Combine(dir, "Unknown.sg3");
            File.WriteAllBytes(path, b.Build());
            var c = SgArchive.LoadFromSg3(path, dir);
            Eq(10, c.Records.Count, "records incl. unused");
            Eq(9, c.Images.Count, "images");
            Eq(4, c.StructuralSubgroups.Count, "groups");
            var groups = c.StructuralSubgroups;
            Eq(0, groups[0].GroupNumber, "g0"); Eq(1, groups[0].StartImage, "g0 start"); Eq(3, groups[0].EndImage, "g0 end");
            Eq(1, groups[1].GroupNumber, "g1"); Eq(0, groups[1].Count, "duplicate start is empty");
            Eq(7, groups[2].GroupNumber, "g7"); Eq(4, groups[2].StartImage, "g7 start"); Eq(6, groups[2].EndImage, "g7 end");
            Eq(5, groups[3].GroupNumber, "g5"); Eq(9, groups[3].EndImage, "last end");
            Eq("SPR_TEST", groups[3].ExplicitTailName, "tail name by group number");
            Eq("SPR_TEST", c.Images[8].GroupName, "tail name used");
            Eq(4, c.TagCount, "tag count");
            Eq(3, groups[2].TagOrdinal, "tag ordinal goes by group number (group 7 after group 5)");
            Eq(2, groups[3].TagOrdinal, "tag ordinal of group 5");
            Check(c.Images[4].Group == groups[2], "image 5 in group 7");
            Check(c.LibrarySlot == null, "unknown library has no slot");
        }

        private static void RawRoundTrip()
        {
            var record = Record(SgImageKind.Raw, 5, 4);
            var data = new byte[5 * 4 * 2];
            for (var i = 0; i < 20; i++)
            {
                var v = i % 7 == 0 ? SgConstants.TransparentColor : (ushort)(RandomColor() | 0x8000);
                data[i * 2] = (byte)v; data[i * 2 + 1] = (byte)(v >> 8);
            }

            record.Length = (uint)data.Length;
            var decoded = SgImageCodec.Decode(record, data, 0);
            Check(!decoded.Composite.IsOpaque(0), "key is transparent");
            var same = SgImageCodec.Encode(record, decoded.Composite.Clone(), decoded);
            Check(same.Pixels.SequenceEqual(data), "unchanged raw keeps every bit");
            var changed = decoded.Composite.Clone();
            changed.Argb[3] = SgImageCodec.Rgb555ToArgb(0x1234);
            var enc = SgImageCodec.Encode(record, changed, decoded);
            var v3 = (ushort)(enc.Pixels[6] | (enc.Pixels[7] << 8));
            Eq((ushort)(0x1234 | 0x8000), v3, "changed pixel takes the shared high bit");
            for (var i = 0; i < 20; i++) if (i != 3) Check(enc.Pixels[i * 2] == data[i * 2] && enc.Pixels[i * 2 + 1] == data[i * 2 + 1], "other pixels unchanged " + i);
        }

        private static void RleRules()
        {
            foreach (var size in new[] { Tuple.Create(40, 3), Tuple.Create(300, 2), Tuple.Create(1, 1), Tuple.Create(17, 5) })
            {
                var record = Record(SgImageKind.Compressed, size.Item1, size.Item2);
                var pixels = RandomPixels(size.Item1, size.Item2, 0.3);
                if (size.Item1 == 300)
                {
                    for (var x = 0; x < 300; x++) pixels.Argb[x] = 0;
                    for (var x = 0; x < 300; x++) pixels.Argb[300 + x] = SgImageCodec.Rgb555ToArgb(0x0421);
                }

                byte[] bytes;
                var decoded = RoundTrip(record, pixels, out bytes);
                Check(SgImageCodec.LookTheSame(pixels, decoded.Composite), "rle round trip " + size);
                var pos = 0;
                for (var row = 0; row < size.Item2; row++)
                {
                    var x = 0;
                    while (x < size.Item1)
                    {
                        var token = bytes[pos++];
                        if (token == 255) { x += bytes[pos++]; continue; }
                        Check(token >= 1 && token <= 16, "run within 1..16");
                        x += token; pos += token * 2;
                    }

                    Eq(size.Item1, x, "row ends at the width");
                }

                Eq(bytes.Length, pos, "no extra bytes");
                var again = SgImageCodec.Encode(record, decoded.Composite.Clone(), decoded);
                Check(again.Pixels.SequenceEqual(bytes), "re-encode identical");
            }
        }

        private static void DiamondRoundTrip()
        {
            var record = Record(SgImageKind.Diamond, 58, 40);
            Eq(SgImageKind.Diamond, record.Kind, "kind");
            Eq(30, SgImageLayout.DecodedHeight(record), "diamond height forced to 30");
            var data = new byte[1800];
            for (var i = 0; i < 900; i++) { var v = i % 50 == 0 ? SgConstants.TransparentColor : RandomColor(); data[i * 2] = (byte)v; data[i * 2 + 1] = (byte)(v >> 8); }
            record.Length = 1800;
            var decoded = SgImageCodec.Decode(record, data, 0);
            Eq(58, decoded.Composite.Width, "w"); Eq(30, decoded.Composite.Height, "h");
            Eq(900, decoded.Composite.Source.Count(x => x >= 0), "900 stored pixels");
            Check(!decoded.Composite.IsOpaque(0), "corner transparent");
            Check(decoded.Composite.Source[28] >= 0 && decoded.Composite.Source[29] >= 0 && decoded.Composite.Source[27] < 0 && decoded.Composite.Source[30] < 0, "top row is 2 wide at 28..29");
            Check(decoded.Composite.IsOpaque(14 * 58 + 0) && decoded.Composite.IsOpaque(14 * 58 + 57), "middle row full width");
            var enc = SgImageCodec.Encode(record, decoded.Composite.Clone(), decoded);
            Check(enc.Pixels.SequenceEqual(data), "diamond identical");
            var fresh = SgImageCodec.Encode(record, decoded.Composite.Clone(), null);
            Check(fresh.Pixels.SequenceEqual(data), "diamond identical without original");
        }

        private static void FootprintRoundTrip()
        {
            foreach (var n in new[] { 2, 3, 6 })
            {
                var w = 60 * n - 2;
                var record = Record(SgImageKind.Footprint, w, 30 * n);
                Eq(SgImageKind.Footprint, record.Kind, "kind");
                var data = new byte[n * n * 1800];
                for (var i = 0; i < data.Length / 2; i++) { var v = RandomColor(); data[i * 2] = (byte)v; data[i * 2 + 1] = (byte)(v >> 8); }
                record.Length = (uint)data.Length;
                var decoded = SgImageCodec.Decode(record, data, 0);
                Eq(n * n * 900, decoded.Composite.Source.Count(x => x >= 0), "every tile pixel lands on its own spot n=" + n);
                var enc = SgImageCodec.Encode(record, decoded.Composite.Clone(), null);
                Check(enc.Pixels.SequenceEqual(data), "footprint identical n=" + n);
                var mask = SgImageLayout.FootprintMask(w, 30 * n, n);
                Eq(n * n * 900, mask.Count(x => x), "mask size");
            }
        }

        private static SgDecodedImage BuildIsometric(int n, int h, out ImageRecord record, out byte[] data)
        {
            var w = 60 * n - 2;
            record = Record(SgImageKind.Isometric, w, h);
            var tiles = new byte[n * n * 1800];
            for (var i = 0; i < tiles.Length / 2; i++) { var v = RandomColor(); tiles[i * 2] = (byte)v; tiles[i * 2 + 1] = (byte)(v >> 8); }
            var topRows = SgImageLayout.TopRows(h, n);
            var top = RandomPixels(w, topRows, 0.5);
            var plan = new SgPixels(w, h);
            Array.Copy(top.Argb, plan.Argb, top.Argb.Length);
            var topRecord = Record(SgImageKind.Compressed, w, topRows);
            var topBytes = SgImageCodec.Encode(topRecord, top, null).Pixels;
            data = tiles.Concat(topBytes).ToArray();
            record.Length = (uint)data.Length;
            record.UncompressedLength = (uint)tiles.Length;
            return SgImageCodec.Decode(record, data, 0);
        }

        private static void IsometricRoundTrip()
        {
            foreach (var n in new[] { 1, 2, 3 })
            {
                ImageRecord record;
                byte[] data;
                var decoded = BuildIsometric(n, 30 * n + 40, out record, out data);
                Eq(SgImageKind.Isometric, decoded.Kind, "kind");
                Check(decoded.Top != null && decoded.Footprint != null, "layers");
                var enc = SgImageCodec.Encode(record, decoded.Composite.Clone(), decoded);
                Eq(record.UncompressedLength, enc.IsometricTopBytes ?? 0, "top bytes");
                Check(enc.Pixels.SequenceEqual(data), "isometric identical n=" + n);
            }
        }

        private static void IsometricEdit()
        {
            ImageRecord record;
            byte[] data;
            var decoded = BuildIsometric(2, 100, out record, out data);
            var w = record.Width;
            var mask = SgImageLayout.FootprintMask(w, 100, 2);
            var changed = decoded.Composite.Clone();
            // a pixel outside the diamonds in the top rows, one inside the diamonds below the top, and one over the diamonds where the top covers
            var outside = 0;
            var below = 99 * w + 58;
            Check(mask[below], "below pixel in mask");
            var covered = -1;
            for (var p = 0; p < SgImageLayout.TopRows(100, 2) * w; p++) if (mask[p] && decoded.Top.IsOpaque(p)) { covered = p; break; }
            Check(covered >= 0, "found a covered pixel");
            changed.Argb[outside] = SgImageCodec.Rgb555ToArgb(0x1111);
            changed.Argb[below] = SgImageCodec.Rgb555ToArgb(0x2222);
            changed.Argb[covered] = SgImageCodec.Rgb555ToArgb(0x3333);
            var enc = SgImageCodec.Encode(record, changed, decoded);
            record.Length = (uint)enc.Pixels.Length;
            record.UncompressedLength = enc.IsometricTopBytes.Value;
            var again = SgImageCodec.Decode(record, enc.Pixels, 0);
            Check(SgImageCodec.LookTheSame(changed, again.Composite), "edit shows after re-decode");
            Check(again.Top.IsOpaque(covered), "covered pixel stays in the top");
            Eq(0x3333, again.Footprint.Source[covered], "covered pixel also in the footprint");
            Check(!again.Top.IsOpaque(below), "below pixel not in the top");
        }

        private static void MirrorTest()
        {
            var p = new SgPixels(3, 2);
            p.Argb[0] = 0xFF000001; p.Argb[2] = 0xFF000003; p.Argb[3] = 0xFF000004;
            var m = SgImageCodec.Mirror(p);
            Eq(4, m.Width, "one column wider");
            Check(!m.IsOpaque(0) && !m.IsOpaque(4), "first column empty");
            Eq(0xFF000003u, m.Argb[1], "row 0 x1"); Eq(0xFF000001u, m.Argb[3], "row 0 x3"); Eq(0xFF000004u, m.Argb[7], "row 1 x3");
        }

        private static byte[] Pix(ushort[] values)
        {
            var b = new byte[values.Length * 2];
            for (var i = 0; i < values.Length; i++) { b[i * 2] = (byte)values[i]; b[i * 2 + 1] = (byte)(values[i] >> 8); }
            return b;
        }

        private static void SaveSequential()
        {
            var dir = TempDir();
            var raw1 = Pix(new ushort[] { 1, 2, 3, 4 });
            var rleRecord = Record(SgImageKind.Compressed, 3, 2);
            var rlePixels = RandomPixels(3, 2, 0.3);
            var rle = SgImageCodec.Encode(rleRecord, rlePixels, null).Pixels;
            var raw2 = Pix(new ushort[] { 9 });
            var b = new Sg3Builder();
            b.Bitmaps.Add("x.bmp");
            b.Records.Add(new Rec { Width = 2, Height = 2, DrawType = 1, Offset = 4, Length = (uint)raw1.Length });
            b.Records.Add(new Rec { Width = 3, Height = 2, DrawType = 0, Compressed = true, Offset = (uint)(4 + raw1.Length), Length = (uint)rle.Length });
            b.Records.Add(new Rec { Width = 1, Height = 1, DrawType = 1, Offset = (uint)(4 + raw1.Length + rle.Length), Length = 2 });
            b.Records.Add(new Rec { Width = 3, Height = 2, DrawType = 0, Compressed = true, Mirror = true, Linked = -2 });
            b.Groups[0] = 1;
            var tail = new byte[] { 0xAA, 0xBB };
            var file555 = new byte[] { 0, 0, 0, 0 }.Concat(raw1).Concat(rle).Concat(raw2).Concat(tail).ToArray();
            var sg3 = b.Build();
            Sg3Builder.W32(sg3, 32, (uint)file555.Length);
            File.WriteAllBytes(Path.Combine(dir, "Lib.sg3"), sg3);
            File.WriteAllBytes(Path.Combine(dir, "Lib.555"), file555);
            var c = SgArchive.LoadFromSg3(Path.Combine(dir, "Lib.sg3"), dir);
            Eq(4, c.Images.Count, "images");
            var decodedMirror = SgArchive.DecodeOriginal(c, 4);
            Eq(4, decodedMirror.Composite.Width, "mirror is one wider");
            Check(SgArchive.GetReplaceBlocker(c, c.Images[3]) != null, "mirror cannot be replaced");

            var bigger = RandomPixels(3, 2, 0);
            var output = Path.Combine(dir, "out");
            SgArchive.SaveContainer(c, output, e => e.Record.Index == 2 ? bigger : null);
            var reloaded = SgArchive.LoadFromSg3(Path.Combine(output, "Lib.sg3"), output);
            var bytes = File.ReadAllBytes(Path.Combine(output, "Lib.555"));
            Check(SgArchive.IsSequentialLayout(reloaded.Records.Skip(1).ToList(), bytes.Length), "saved 555 is sequential");
            Check(SgImageCodec.LookTheSame(bigger, SgArchive.DecodeOriginal(reloaded, 2).Composite), "replaced image decodes");
            Eq(9, SgArchive.DecodeOriginal(reloaded, 3).Composite.Source[0], "next image moved with the cursor");
            Eq((byte)0xBB, bytes[bytes.Length - 1], "tail kept");
            Eq((uint)bytes.Length, BitConverter.ToUInt32(File.ReadAllBytes(Path.Combine(output, "Lib.sg3")), 32), "header 555 size");
            Check(SgImageCodec.LookTheSame(SgImageCodec.Mirror(bigger), SgArchive.DecodeOriginal(reloaded, 4).Composite), "mirror follows");

            var noChange = Path.Combine(dir, "same");
            SgArchive.SaveContainer(c, noChange, e => e.Record.Index == 2 ? SgArchive.DecodeOriginal(c, 2).Composite : null);
            Check(File.ReadAllBytes(Path.Combine(noChange, "Lib.555")).SequenceEqual(file555), "unchanged replacement keeps the file");
            Check(File.ReadAllBytes(Path.Combine(noChange, "Lib.sg3")).SequenceEqual(sg3), "unchanged replacement keeps the sg3");
        }

        private static void SaveExternal()
        {
            var dir = TempDir();
            var b = new Sg3Builder();
            b.Bitmaps.Add("Lib.bmp");
            b.Bitmaps.Add("Big.bmp");
            var ext = new byte[] { 7, 7 }.Concat(Pix(new ushort[] { 1, 2, 3, 4 })).Concat(Pix(new ushort[] { 5, 6 })).ToArray();
            b.Records.Add(new Rec { Width = 2, Height = 2, DrawType = 0, External = true, BitmapId = 1, Offset = 3, Length = 8 });
            b.Records.Add(new Rec { Width = 2, Height = 1, DrawType = 0, External = true, BitmapId = 1, Offset = 11, Length = 4 });
            b.Groups[0] = 1;
            File.WriteAllBytes(Path.Combine(dir, "Lib.sg3"), b.Build());
            File.WriteAllBytes(Path.Combine(dir, "Big.555"), ext);
            var c = SgArchive.LoadFromSg3(Path.Combine(dir, "Lib.sg3"), dir);
            Eq("Big.555", c.Images[0].Source555Name, "external source by bitmap id");
            Eq(1, SgArchive.DecodeOriginal(c, 1).Composite.Source[0], "offset minus one");
            var replacement = RandomPixels(2, 2, 0);
            var output = Path.Combine(dir, "out");
            SgArchive.SaveContainer(c, output, e => e.Record.Index == 1 ? replacement : null);
            var saved = File.ReadAllBytes(Path.Combine(output, "Big.555"));
            Eq(ext.Length, saved.Length, "same size replacement written in place");
            var reloaded = SgArchive.LoadFromSg3(Path.Combine(output, "Lib.sg3"), output);
            Check(SgImageCodec.LookTheSame(replacement, SgArchive.DecodeOriginal(reloaded, 1).Composite), "in place decodes");
            Eq(5, SgArchive.DecodeOriginal(reloaded, 2).Composite.Source[0], "other external image untouched");

            var compressed = new Sg3Builder();
            compressed.Bitmaps.Add("Big.bmp");
            compressed.Records.Add(new Rec { Width = 2, Height = 2, DrawType = 0, Compressed = true, External = true, BitmapId = 0, Offset = 1, Length = 4 });
            compressed.Records.Add(new Rec { Width = 2, Height = 2, DrawType = 0, Compressed = true, External = true, BitmapId = 0, Offset = 1, Length = 4 });
            var dir2 = TempDir();
            File.WriteAllBytes(Path.Combine(dir2, "C.sg3"), compressed.Build());
            File.WriteAllBytes(Path.Combine(dir2, "Big.555"), new byte[] { 255, 2, 255, 2 });
            var c2 = SgArchive.LoadFromSg3(Path.Combine(dir2, "C.sg3"), dir2);
            var full = RandomPixels(2, 2, 0);
            SgArchive.SaveContainer(c2, Path.Combine(dir2, "out"), e => e.Record.Index == 1 ? full : null);
            var r2 = SgArchive.LoadFromSg3(Path.Combine(dir2, "out", "C.sg3"), Path.Combine(dir2, "out"));
            Check(SgImageCodec.LookTheSame(full, SgArchive.DecodeOriginal(r2, 1).Composite), "shared span appended");
            Check(!SgArchive.DecodeOriginal(r2, 2).Composite.IsOpaque(0), "shared span still serves the other image");
            Eq(5u, r2.Records[1].Offset, "appended offset plus one");
        }

        private static void TagsAndSlots()
        {
            var dir = TempDir();
            var b = new Sg3Builder();
            b.Bitmaps.Add("ambient.bmp");
            for (var i = 0; i < 60; i++) b.Records.Add(new Rec { Width = 1, Height = 1, DrawType = 1 });
            for (var g = 0; g < 57; g++) b.Groups[g] = (short)(g + 1);
            File.WriteAllBytes(Path.Combine(dir, "SprAmbient.sg3"), b.Build());
            var c = SgArchive.LoadFromSg3(Path.Combine(dir, "SprAmbient.sg3"), dir);
            Eq(12, c.LibrarySlot ?? -1, "slot");
            Eq(0x241, c.FirstTag ?? -1, "first tag");
            Eq(57, c.ExpectedTagCount ?? -1, "expected tags");
            Check(c.TagsMatchSlot, "tags match");
            Eq(577, c.StructuralSubgroups[0].TagId ?? -1, "first group tag");
            Eq("WaterDrift", c.StructuralSubgroups[0].TagName, "tag name");
            Check(c.FirstRuntimeImage == null, "runtime ids unknown without boot libraries");

            Check(SgLibraryCatalog.GetCandidateSlots("SEAPEOPLE").SequenceEqual(new[] { 2 }), "enemy slot");
            Check(SgLibraryCatalog.GetCandidateSlots("SPHINX3C").SequenceEqual(new[] { 7 }), "sphinx slot");
            Check(SgLibraryCatalog.GetCandidateSlots("TombThutFin").SequenceEqual(new[] { 25 }), "tomb slot");
            Check(SgLibraryCatalog.GetCandidateSlots("LibMainDummy").SequenceEqual(new[] { 20, 21, 22 }), "lib main dummy");
            Check(SgLibraryCatalog.GetCandidateSlots("TombTut").SequenceEqual(new[] { 27 }), "tut");
            Eq(39, SgLibraryCatalog.FirstTag(1), "SprMain first tag");
            Eq(214, SgLibraryCatalog.ExpectedTagCount(1), "SprMain tags");
            Eq(17, SgLibraryCatalog.ExpectedTagCount(2), "enemy tags");
            Eq("HunterSpear", SgLibraryCatalog.GetTagName(39), "tag 39");
        }

        private static void SystemSkip()
        {
            var dir = TempDir();
            var unloaded = new Sg3Builder();
            unloaded.Bitmaps.Add("system.bmp");
            for (var i = 0; i < 250; i++) unloaded.Records.Add(new Rec { Width = 1, Height = 1, DrawType = 1 });
            unloaded.Groups[0] = 1;
            File.WriteAllBytes(Path.Combine(dir, "Pharaoh_Unloaded.sg3"), unloaded.Build());

            var main = new Sg3Builder();
            main.Bitmaps.Add("system.bmp");
            main.Bitmaps.Add("hunter.bmp");
            for (var i = 0; i < 230; i++) main.Records.Add(new Rec { Width = 1, Height = 1, DrawType = 1, BitmapId = (byte)(i < 200 ? 0 : 1) });
            main.Groups[0] = 150;
            main.Groups[1] = 201;
            main.Groups[2] = 211;
            File.WriteAllBytes(Path.Combine(dir, "SprMain.sg3"), main.Build());

            var u = SgArchive.LoadFromSg3(Path.Combine(dir, "Pharaoh_Unloaded.sg3"), dir);
            Check(!u.GameSkipsSystemImages && !u.HasSystemBlock, "slot 0 keeps its system images");
            Eq(1, u.FirstRuntimeImage ?? -1, "slot 0 starts at 1");

            var c = SgArchive.LoadFromSg3(Path.Combine(dir, "SprMain.sg3"), dir);
            Check(c.GameSkipsSystemImages, "skips system images");
            Check(c.HasSystemBlock, "system block");
            Eq(4, c.StructuralSubgroups.Count, "system block + 3 groups");
            Eq(2, c.TagCount, "group starting at 150 takes no tag");
            Eq(-1, c.StructuralSubgroups[1].TagOrdinal, "no tag for 150");
            Eq(39, c.StructuralSubgroups[2].TagId ?? -1, "201 takes the first tag");
            Eq(251, c.FirstRuntimeImage ?? -1, "after the 250 images of slot 0");
            Eq(251, c.Images[200].Resolution.RuntimeImageId ?? -1, "image 201 is runtime 251");
            Check(c.Images[100].Resolution.RuntimeImageId == null, "system images have no runtime id");
            Check(SgArchive.GetReplaceBlocker(c, c.Images[0]) != null, "system image blocked");
            Check(c.Images[0].IsSystemImage, "system image flagged");
        }

        private static void ClassifyTest()
        {
            Eq(SgImageKind.Empty, new ImageRecord { DrawType = 30, Width = 26, Height = 14 }.Kind, "26 not drawn");
            Eq(SgImageKind.Raw, new ImageRecord { DrawType = 30, Width = 60, Height = 30 }.Kind, "odd iso width raw");
            Eq(SgImageKind.Compressed, new ImageRecord { DrawType = 20, Width = 5, Height = 5 }.Kind, "compressed colour");
            Eq(SgImageKind.Raw, new ImageRecord { DrawType = 30, Width = 58, Height = 30, IsExternal = true }.Kind, "external raw");
            Eq(SgImageKind.Isometric, new ImageRecord { DrawType = 30, Width = 118, Height = 90, HasIsometricTop = true }.Kind, "iso");
        }

        private static void PngRoundTrip()
        {
            foreach (var size in new[] { Tuple.Create(1, 1), Tuple.Create(7, 3), Tuple.Create(64, 33) })
            {
                var pixels = new SgPixels(size.Item1, size.Item2);
                for (var i = 0; i < pixels.Argb.Length; i++)
                {
                    var alpha = Rng.Next(4) == 0 ? 0u : (uint)Rng.Next(1, 256);
                    pixels.Argb[i] = alpha == 0 ? 0 : (alpha << 24) | (uint)Rng.Next(0, 1 << 24);
                }

                var back = SgPng.Decode(SgPng.Encode(pixels));
                Eq(pixels.Width, back.Width, "width");
                Eq(pixels.Height, back.Height, "height");
                Check(pixels.Argb.SequenceEqual(back.Argb), "pixels " + size);
            }
        }

        private static void BatchRoundTrip()
        {
            var dir = TempDir();
            var b = new Sg3Builder();
            b.Bitmaps.Add("pics.bmp");
            var colors = new ushort[4 * 3];
            for (var i = 0; i < colors.Length; i++) colors[i] = (ushort)(RandomColor() | 1);
            var raw = Pix(colors);
            b.Records.Add(new Rec { Width = 4, Height = 3, DrawType = 1, Offset = 4, Length = (uint)raw.Length });
            b.Groups[0] = 1;
            var sg3 = b.Build();
            var file555 = new byte[4].Concat(raw).ToArray();
            Sg3Builder.W32(sg3, 32, (uint)file555.Length);
            File.WriteAllBytes(Path.Combine(dir, "Pics.sg3"), sg3);
            File.WriteAllBytes(Path.Combine(dir, "Pics.555"), file555);
            var c = SgArchive.LoadFromSg3(Path.Combine(dir, "Pics.sg3"), dir);
            var workspace = Path.Combine(dir, "workspace");
            BatchWorkspace.ExportContainer(c, workspace);
            var exported = Directory.GetFiles(workspace, "*.png", SearchOption.AllDirectories);
            Eq(1, exported.Length, "one png");
            Eq(0, BatchWorkspace.ApplyImport(c, workspace).ChangedCount, "unchanged png imports nothing");

            var edited = SgPng.Load(exported[0]);
            edited.Argb[5] = 0xFF00FF00;
            SgPng.Save(edited, exported[0]);
            var result = BatchWorkspace.ApplyImport(c, workspace);
            Eq(1, result.ChangedCount, "edited png imported");
            Check(c.HasPendingChanges, "pending changes");
            var outDir = Path.Combine(dir, "out");
            SgArchive.SaveContainer(c, outDir);
            var saved = SgArchive.LoadFromSg3(Path.Combine(outDir, "Pics.sg3"), outDir);
            var pixels = ImagingCodec.DecodeImage(saved, saved.Images[0]);
            Eq(0xFF00F800u, pixels.Argb[5] & 0xFFF8F8F8u, "edited pixel saved");
            Eq(ImagingCodec.DecodeImage(c, c.Images[0]).Argb[0], pixels.Argb[0], "other pixels kept");
        }

        private static void SaveGameReadOrder()
        {
            // The game reads the images of the library's own .555 file one after another from byte 4 and ignores
            // their stored offsets. Some records of the "Dummy" libraries store offset 0, and a record without
            // pixels can store anything.
            var dir = TempDir();
            var raw1 = Pix(new ushort[] { 1, 2, 3, 4 });
            var sparse = new SgPixels(3, 2);
            sparse.Argb[0] = SgImageCodec.Rgb555ToArgb(0x1234);
            var rle = SgImageCodec.Encode(Record(SgImageKind.Compressed, 3, 2), sparse, null).Pixels;
            var raw4 = Pix(new ushort[] { 0x7FE0 });
            var b = new Sg3Builder();
            b.Bitmaps.Add("x.bmp");
            b.Records.Add(new Rec { Width = 2, Height = 2, DrawType = 1, Offset = 4, Length = (uint)raw1.Length });
            b.Records.Add(new Rec { Width = 3, Height = 2, DrawType = 0, Compressed = true, Offset = (uint)(4 + raw1.Length), Length = (uint)rle.Length });
            b.Records.Add(new Rec { Width = 1, Height = 1, DrawType = 1, Offset = 9999, Length = 0 });
            b.Records.Add(new Rec { Width = 1, Height = 1, DrawType = 1, Offset = 0, Length = 2 });
            b.Groups[0] = 1;
            var file555 = new byte[4].Concat(raw1).Concat(rle).Concat(raw4).ToArray();
            var sg3 = b.Build();
            Sg3Builder.W32(sg3, 28, (uint)(file555.Length - 4 + 100));
            Sg3Builder.W32(sg3, 32, (uint)(file555.Length - 4));
            Sg3Builder.W32(sg3, 36, 100);
            File.WriteAllBytes(Path.Combine(dir, "Lib.sg3"), sg3);
            File.WriteAllBytes(Path.Combine(dir, "Lib.555"), file555);
            var c = SgArchive.LoadFromSg3(Path.Combine(dir, "Lib.sg3"), dir);
            Eq(0x7FE0, SgArchive.DecodeOriginal(c, 4).Composite.Source[0], "an image with stored offset 0 is read where the game reads it");

            // Its replacement is written to that place, and the .sg3 file then stores the offset.
            var one = new SgPixels(1, 1);
            one.Argb[0] = SgImageCodec.Rgb555ToArgb(0x001F);
            var out1 = Path.Combine(dir, "out1");
            SgArchive.SaveContainer(c, out1, e => e.Record.Index == 4 ? one : null);
            var saved555 = File.ReadAllBytes(Path.Combine(out1, "Lib.555"));
            Eq(file555.Length, saved555.Length, "file size kept");
            Eq(0x001F, saved555[saved555.Length - 2] | (saved555[saved555.Length - 1] << 8), "replacement is where the game reads the image");
            var savedSg3 = File.ReadAllBytes(Path.Combine(out1, "Lib.sg3"));
            Eq((uint)(file555.Length - 2), BitConverter.ToUInt32(savedSg3, 40680 + (4 * 64)), "stored offset corrected");
            Eq(9999u, BitConverter.ToUInt32(savedSg3, 40680 + (3 * 64)), "record without pixels keeps its stored offset");

            // A bigger image before it moves it, and a record without pixels gets some.
            var full = RandomPixels(3, 2, 0);
            var out2 = Path.Combine(dir, "out2");
            SgArchive.SaveContainer(c, out2, e => e.Record.Index == 2 ? full : e.Record.Index == 3 ? one : null);
            var r = SgArchive.LoadFromSg3(Path.Combine(out2, "Lib.sg3"), out2);
            var bytes2 = File.ReadAllBytes(Path.Combine(out2, "Lib.555"));
            Eq(4L + r.Records.Skip(1).Sum(x => (long)x.Length), (long)bytes2.Length, "the file is its header and its images");
            Check(SgImageCodec.LookTheSame(full, SgArchive.DecodeOriginal(r, 2).Composite), "bigger image decodes");
            Eq(0x001F, SgArchive.DecodeOriginal(r, 3).Composite.Source[0], "record without pixels got its pixel");
            Eq(0x7FE0, SgArchive.DecodeOriginal(r, 4).Composite.Source[0], "the image behind them moved");
            var sg3b = File.ReadAllBytes(Path.Combine(out2, "Lib.sg3"));
            long cursor = 4;
            for (var i = 1; i <= 4; i++)
            {
                var length = BitConverter.ToUInt32(sg3b, 40680 + (i * 64) + 4);
                if (i >= 3)
                {
                    Eq(i == 3 ? 0x001F : 0x7FE0, bytes2[cursor] | (bytes2[cursor + 1] << 8), "image " + i + " read like the game reads it");
                    Eq((uint)cursor, BitConverter.ToUInt32(sg3b, 40680 + (i * 64)), "image " + i + " stored offset");
                }

                cursor += length;
            }

            Eq((uint)(bytes2.Length - 4), BitConverter.ToUInt32(sg3b, 32), "header counts the bytes of the own .555 file");
            Eq((uint)(bytes2.Length - 4 + 100), BitConverter.ToUInt32(sg3b, 28), "header total follows");
        }

        private static void SaveOverReadOnly()
        {
            // Game files copied from the CD are read-only. A save must not pass that on to its output, and a
            // file it cannot replace must stop it before anything is written.
            var dir = TempDir();
            var b = new Sg3Builder();
            b.Bitmaps.Add("Lib.bmp");
            b.Bitmaps.Add("Big.bmp");
            b.Records.Add(new Rec { Width = 2, Height = 1, DrawType = 1, Offset = 4, Length = 4 });
            b.Records.Add(new Rec { Width = 2, Height = 1, DrawType = 0, Compressed = true, Offset = 8, Length = 2 });
            b.Records.Add(new Rec { Width = 2, Height = 1, DrawType = 0, External = true, BitmapId = 1, Offset = 1, Length = 4 });
            b.Groups[0] = 1;
            var sg3 = b.Build();
            var names = new[] { "Lib.sg3", "Lib.555", "Big.555" };
            File.WriteAllBytes(Path.Combine(dir, names[0]), sg3);
            File.WriteAllBytes(Path.Combine(dir, names[1]), new byte[4].Concat(Pix(new ushort[] { 1, 2 })).Concat(new byte[] { 255, 2 }).ToArray());
            File.WriteAllBytes(Path.Combine(dir, names[2]), Pix(new ushort[] { 5, 6 }));
            foreach (var name in names)
            {
                File.SetAttributes(Path.Combine(dir, name), FileAttributes.ReadOnly);
            }

            try
            {
                var c = SgArchive.LoadFromSg3(Path.Combine(dir, "Lib.sg3"), dir);
                var output = Path.Combine(dir, "out");
                var first = RandomPixels(2, 1, 0);
                SgArchive.SaveContainer(c, output, e => e.Record.Index == 1 ? first : null);
                Check((File.GetAttributes(Path.Combine(output, "Big.555")) & FileAttributes.ReadOnly) == 0, "a copied pixel file is writable");

                // Saving into the same folder again works, also when the copied file changes this time.
                var second = RandomPixels(2, 1, 0);
                SgArchive.SaveContainer(c, output, e => e.Record.Index == 1 ? first : e.Record.Index == 3 ? second : null);
                var reloaded = SgArchive.LoadFromSg3(Path.Combine(output, "Lib.sg3"), output);
                Check(SgImageCodec.LookTheSame(first, SgArchive.DecodeOriginal(reloaded, 1).Composite), "first replacement kept by the second save");
                Check(SgImageCodec.LookTheSame(second, SgArchive.DecodeOriginal(reloaded, 3).Composite), "second save replaced the copied file");

                // A read-only file in the output folder refuses the whole save.
                var sg3Before = File.ReadAllBytes(Path.Combine(output, "Lib.sg3"));
                File.SetAttributes(Path.Combine(output, "Lib.555"), FileAttributes.ReadOnly);
                var third = RandomPixels(2, 1, 0);
                var refused = false;
                try
                {
                    SgArchive.SaveContainer(c, output, e => e.Record.Index == 2 ? third : null);
                }
                catch (IOException)
                {
                    refused = true;
                }

                Check(refused, "a read-only file in the output folder refuses the save");
                Check(File.ReadAllBytes(Path.Combine(output, "Lib.sg3")).SequenceEqual(sg3Before), "a refused save leaves the sg3 as it was");
                Eq(0, Directory.GetFiles(output, "*.saving").Length, "no temporary file left");

                // The same holds for the folder the library was opened from.
                refused = false;
                try
                {
                    SgArchive.SaveContainer(c, dir, e => e.Record.Index == 2 ? third : null);
                }
                catch (IOException)
                {
                    refused = true;
                }

                Check(refused, "read-only originals are not overwritten");
                Check(File.ReadAllBytes(Path.Combine(dir, "Lib.sg3")).SequenceEqual(sg3), "the original sg3 is untouched");
            }
            finally
            {
                foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }
            }
        }

        private static void BatchLargeIds()
        {
            // SprMain.sg3 has more than 9999 images; the PNG files of the last ones have five digits in their names.
            var dir = TempDir();
            const int count = 10001;
            var b = new Sg3Builder();
            b.Bitmaps.Add("many.bmp");
            var data = new byte[4 + (count * 2)];
            for (var i = 0; i < count; i++)
            {
                b.Records.Add(new Rec { Width = 1, Height = 1, DrawType = 1, Offset = (uint)(4 + (i * 2)), Length = 2 });
                data[4 + (i * 2)] = 1;
            }

            b.Groups[0] = 1;
            File.WriteAllBytes(Path.Combine(dir, "Many.sg3"), b.Build());
            File.WriteAllBytes(Path.Combine(dir, "Many.555"), data);
            var c = SgArchive.LoadFromSg3(Path.Combine(dir, "Many.sg3"), dir);
            Eq(count, c.Images.Count, "images");

            var workspace = Path.Combine(dir, "workspace");
            Directory.CreateDirectory(Path.Combine(workspace, "many"));
            var pixel = new SgPixels(1, 1);
            pixel.Argb[0] = 0xFF00FF00;
            foreach (var id in new[] { 9999, 10000, 10002 })
            {
                SgPng.Save(pixel, Path.Combine(workspace, "many", id.ToString("D4") + ".png"));
            }

            var result = BatchWorkspace.ApplyImport(c, workspace);
            Eq(3, result.ChangedCount, "png files with five digits are imported");
            Check(c.Images[9997].ReplacementPixels != null, "image 9998 from 9999.png");
            Check(c.Images[9998].ReplacementPixels != null, "image 9999 from 10000.png");
            Check(c.Images[10000].ReplacementPixels != null, "image 10001 from 10002.png");
        }

        private static void AnimationTest()
        {
            var dir = TempDir();
            var b = new Sg3Builder();
            b.Bitmaps.Add("anim.bmp");
            // group 0: building base (58-wide diamond) with 3 frames at offset (10, 5), then a still image
            b.Records.Add(new Rec { Width = 58, Height = 30, DrawType = 30, Length = 1800, Frames = 3, OffsetX = 10, OffsetY = 5, Speed = 4, Reverse = true });
            for (var i = 0; i < 3; i++) b.Records.Add(new Rec { Width = 8, Height = 6, DrawType = 0, Compressed = true, Length = 0 });
            b.Records.Add(new Rec { Width = 4, Height = 4, DrawType = 1, Length = 32 });
            // group 1: walker group of 2 frames x 8 facings with offsets
            for (var i = 0; i < 16; i++) b.Records.Add(new Rec { Width = 20, Height = 30, DrawType = 0, Compressed = true, OffsetX = (short)(10 + i), OffsetY = 25 });
            // group 2: 8 corpse frames
            for (var i = 0; i < 8; i++) b.Records.Add(new Rec { Width = 20, Height = 10, DrawType = 0, Compressed = true, OffsetX = 10, OffsetY = 5 });
            b.Groups[0] = 1; b.Groups[1] = 6; b.Groups[2] = 22;
            File.WriteAllBytes(Path.Combine(dir, "Anim.sg3"), b.Build());
            var c = SgArchive.LoadFromSg3(Path.Combine(dir, "Anim.sg3"), dir);

            var plan = SgAnimation.Find(c, c.Images[2]);
            Eq(SgAnimationKind.Building, plan.Kind, "building from a frame");
            Eq(1, plan.BaseImage ?? -1, "base");
            Eq(3, plan.Frames.Count, "frames");
            Eq(10, plan.Frames[0].X, "frame x at base offset");
            Eq(5, plan.Frames[2].Y, "frame y at base offset");
            Check(plan.PingPong, "reverse");
            Eq(80, plan.IntervalMs, "speed 4 = 80 ms");
            Eq("0,0 58x30", plan.Bounds.ToString(), "bounds");
            Eq(SgAnimationKind.Building, SgAnimation.Find(c, c.Images[0]).Kind, "building from the base");
            Eq(SgAnimationKind.Static, SgAnimation.Find(c, c.Images[4]).Kind, "image after the frames is still");

            var walk = SgAnimation.Find(c, c.Images[5 + 3]);
            Eq(SgAnimationKind.Facing, walk.Kind, "walker facing");
            Eq(3, walk.Facing, "facing of image 9");
            Eq(2, walk.Frames.Count, "two frames");
            Eq(9, walk.Frames[0].Image, "first frame");
            Eq(17, walk.Frames[1].Image, "second frame");
            Eq(-13, walk.Frames[0].X, "own offset");

            var corpse = SgAnimation.Find(c, c.Images[23]);
            Eq(SgAnimationKind.Sequence, corpse.Kind, "8 frames play as one sequence");
            Eq(8, corpse.Frames.Count, "corpse frames");

            // water tiles of the terrain library
            var slot = SgLibraryCatalog.GetCandidateSlots("Pharaoh_Terrain")[0];
            var first = SgLibraryCatalog.FirstTag(slot);
            var tags = SgLibraryCatalog.ExpectedTagCount(slot);
            Check(first <= 516 && 558 < first + tags, "water tags in the terrain slot");
            var t = new Sg3Builder();
            t.Bitmaps.Add("land.bmp");
            var next = 1;
            for (var g = 0; g < tags; g++)
            {
                var size = first + g == 516 ? 12 : first + g == 558 ? 90 : 1;
                t.Groups[g] = (short)next;
                for (var i = 0; i < size; i++) t.Records.Add(new Rec { Width = 58, Height = 30, DrawType = 30, Length = 1800 });
                next += size;
            }
            File.WriteAllBytes(Path.Combine(dir, "Pharaoh_Terrain.sg3"), t.Build());
            var terrain = SgArchive.LoadFromSg3(Path.Combine(dir, "Pharaoh_Terrain.sg3"), dir);
            Check(terrain.TagsMatchSlot, "terrain tags match");
            var shallowGroup = terrain.StructuralSubgroups.First(x => x.TagId == 516);
            var shallow = SgAnimation.Find(terrain, terrain.Images[shallowGroup.StartImage + 2 - 1]);
            Eq(SgAnimationKind.Water, shallow.Kind, "shallow water");
            Eq(shallowGroup.StartImage, shallow.Frames[0].Image, "shallow first");
            Eq(shallowGroup.StartImage + 5, shallow.Frames[5].Image, "shallow last");
            Eq(2, shallow.IndexOfImage(shallowGroup.StartImage + 2), "selected frame");
            Eq(SgAnimationKind.Static, SgAnimation.Find(terrain, terrain.Images[shallowGroup.StartImage + 7 - 1]).Kind, "shore image is still");
            var deepGroup = terrain.StructuralSubgroups.First(x => x.TagId == 558);
            var deep = SgAnimation.Find(terrain, terrain.Images[deepGroup.StartImage + 33 - 1]);
            Eq(SgAnimationKind.Water, deep.Kind, "deep water");
            Eq(deepGroup.StartImage + 3, deep.Frames[0].Image, "deep first");
            Eq(deepGroup.StartImage + 78, deep.Frames[5].Image, "deep last");
        }

        /// <summary>Writes the bits of a PKWARE stream, the low bit of every byte first.</summary>
        private sealed class PkWriter
        {
            private readonly List<byte> _bytes = new List<byte>();
            private int _used = 8;

            public PkWriter(int dictionaryBits)
            {
                _bytes.Add(0);
                _bytes.Add((byte)dictionaryBits);
            }

            public PkWriter Bits(int value, int count)
            {
                for (var i = 0; i < count; i++)
                {
                    if (_used == 8)
                    {
                        _bytes.Add(0);
                        _used = 0;
                    }

                    _bytes[_bytes.Count - 1] |= (byte)(((value >> i) & 1) << _used++);
                }

                return this;
            }

            /// <summary>The bits of a code as the stream holds them, in the order given.</summary>
            public PkWriter Code(string bits)
            {
                foreach (var bit in bits) Bits(bit - '0', 1);
                return this;
            }

            public PkWriter Literals(byte[] data)
            {
                foreach (var value in data) Bits(0, 1).Bits(value, 8);
                return this;
            }

            /// <summary>The length code 519 that ends a stream.</summary>
            public byte[] End()
            {
                Code("10000000").Bits(255, 8);
                return _bytes.ToArray();
            }
        }

        private static string FailureOf(Action action)
        {
            try
            {
                action();
                return null;
            }
            catch (InvalidDataException ex)
            {
                return ex.Message;
            }
        }

        private static void PkExplodeTest()
        {
            // the example stream of zlib's blast: two literals and a copy that overlaps itself
            var sample = new byte[] { 0x00, 0x04, 0x82, 0x24, 0x25, 0x8f, 0x80, 0x7f };
            Eq("AIAIAIAIAIAIA", System.Text.Encoding.ASCII.GetString(PkExplode.Decompress(sample, 0, sample.Length, 13)), "blast sample");

            // the stream may sit inside a larger buffer
            var padded = new byte[sample.Length + 7];
            Array.Copy(sample, 0, padded, 3, sample.Length);
            Eq("AIAIAIAIAIAIA", System.Text.Encoding.ASCII.GetString(PkExplode.Decompress(padded, 3, sample.Length, 13)), "sample at an offset");

            // a copy of two bytes has two low distance bits whatever the dictionary size
            var pair = new PkWriter(6).Literals(new byte[] { (byte)'a', (byte)'b' }).Code("1101").Code("11").Bits(1, 2).End();
            Eq("abab", System.Text.Encoding.ASCII.GetString(PkExplode.Decompress(pair, 0, pair.Length, 4)), "copy of two bytes");

            var data = new byte[3000];
            Rng.NextBytes(data);
            var packed = new PkWriter(6).Literals(data).End();
            Check(PkExplode.Decompress(packed, 0, packed.Length, data.Length).SequenceEqual(data), "literals round trip");
            Eq(0, PkExplode.Decompress(new PkWriter(4).End(), 0, 4, 0).Length, "empty stream");

            Check(FailureOf(() => PkExplode.Decompress(packed, 0, packed.Length - 2, data.Length)) != null, "cut stream is refused");
            Check(FailureOf(() => PkExplode.Decompress(packed, 0, packed.Length, data.Length - 1)) != null, "longer than expected is refused");
            Check(FailureOf(() => PkExplode.Decompress(packed, 0, packed.Length, data.Length + 1)) != null, "shorter than expected is refused");
            Check(FailureOf(() => PkExplode.Decompress(sample, 0, sample.Length, 5)) != null, "copy past the expected size is refused");
            Check(FailureOf(() => PkExplode.Decompress(new byte[] { 1, 6, 0, 0 }, 0, 4, 1)) != null, "coded literals are refused");
            Check(FailureOf(() => PkExplode.Decompress(new byte[] { 0, 7, 0, 0 }, 0, 4, 1)) != null, "unknown dictionary size is refused");
            Check(FailureOf(() => PkExplode.Decompress(sample, 4, 8, 13)) != null, "range outside the buffer is refused");
            var early = new PkWriter(6).Code("111").Code("11").Bits(0, 6).End();
            Check(FailureOf(() => PkExplode.Decompress(early, 0, early.Length, 3)) != null, "copy from before the start is refused");
        }

        private enum Stored
        {
            Plain,
            Raw,
            Zeros,
            Packed
        }

        /// <summary>Builds a saved game or a .map file out of a few chunks; the chunks not given are empty.</summary>
        private sealed class ChunkFileBuilder
        {
            private sealed class Chunk
            {
                public int Size, Count;
                public Stored Stored;
                public byte[] Data;
            }

            private readonly Dictionary<int, Chunk> _chunks = new Dictionary<int, Chunk>();
            public bool Map;
            public int ChunkCount;
            public int DictionaryBits = 6;

            public void Add(int index, int size, int count, Stored stored, byte[] data)
            {
                _chunks[index] = new Chunk { Size = size, Count = count, Stored = stored, Data = data };
            }

            public byte[] Build()
            {
                var bytes = new List<byte>();
                bytes.AddRange(Map ? BitConverter.GetBytes(0x5350414Du) : new byte[] { 3, 1, 0, 0 });
                bytes.AddRange(BitConverter.GetBytes(147));
                bytes.AddRange(BitConverter.GetBytes(ChunkCount));
                var body = new List<byte>();
                for (var index = 0; index < 300; index++)
                {
                    Chunk chunk;
                    _chunks.TryGetValue(index, out chunk);
                    bytes.AddRange(BitConverter.GetBytes(chunk != null && chunk.Stored != Stored.Plain ? 1u : 0u));
                    bytes.AddRange(BitConverter.GetBytes(0x00600000u + (uint)index));
                    bytes.AddRange(BitConverter.GetBytes(chunk != null ? chunk.Size : 0));
                    bytes.AddRange(BitConverter.GetBytes(chunk != null ? chunk.Count : 0));
                    bytes.AddRange(BitConverter.GetBytes(0u));
                    if (chunk == null)
                    {
                        continue;
                    }

                    switch (chunk.Stored)
                    {
                        case Stored.Raw:
                            body.AddRange(BitConverter.GetBytes(int.MinValue));
                            body.AddRange(chunk.Data);
                            break;
                        case Stored.Zeros:
                            body.AddRange(BitConverter.GetBytes(0));
                            break;
                        case Stored.Packed:
                            var packed = new PkWriter(DictionaryBits).Literals(chunk.Data).End();
                            body.AddRange(BitConverter.GetBytes(packed.Length));
                            body.AddRange(packed);
                            break;
                        default:
                            body.AddRange(chunk.Data);
                            break;
                    }
                }

                bytes.AddRange(body);
                return bytes.ToArray();
            }
        }

        private const int MapGrid = 228;
        private const int MapTiles = MapGrid * MapGrid;
        private const int TestMapSize = 4;
        private const int TestMapStart = (((MapGrid - TestMapSize) / 2) * MapGrid) + ((MapGrid - TestMapSize) / 2);

        private static byte[] TestScenario()
        {
            var scenario = new byte[1592];
            Action<int, int> put = (offset, value) => BitConverter.GetBytes(value).CopyTo(scenario, offset);
            BitConverter.GetBytes((short)-2500).CopyTo(scenario, 0x00);
            put(0x20, 5000);
            put(0x2C, TestMapSize);
            put(0x30, TestMapSize);
            put(0x34, TestMapStart);
            System.Text.Encoding.ASCII.GetBytes("Test Mission").CopyTo(scenario, 0x3C);
            System.Text.Encoding.ASCII.GetBytes("Hold the border.").CopyTo(scenario, 0x7C);
            put(0x34C, 15);
            put(0x350, 33);
            put(0x358, 40);
            put(0x35C, 6);
            put(0x360, 2);
            scenario[0x364] = 1;
            scenario[0x367] = 1;
            put(0x370, 1);
            put(0x374, 8);
            put(0x380, 1);
            put(0x384, 1500);
            BitConverter.GetBytes((short)18).CopyTo(scenario, 0x508);
            BitConverter.GetBytes((short)21).CopyTo(scenario, 0x50C);
            put(0x510 + (13 * 4), 10);
            put(0x510 + (26 * 4), 15);
            return scenario;
        }

        /// <summary>
        /// The grids of a map of 4 x 4 tiles in the middle of the grid. Its four corner tiles lie outside the
        /// diamond of the map; the corner (0, 0) is water without the outside-map flag, like the stray land of
        /// maps made in the editor.
        /// </summary>
        private static ChunkFileBuilder TestMission(bool map)
        {
            var terrain = new uint[MapTiles];
            var random = new byte[MapTiles];
            var sprites = new byte[MapTiles];
            var buildingIds = new ushort[MapTiles];
            for (var i = 0; i < MapTiles; i++) terrain[i] = 0x80000;
            Action<int, int, uint, byte> tile = (x, y, flags, rnd) =>
            {
                terrain[TestMapStart + x + (y * MapGrid)] = flags;
                random[TestMapStart + x + (y * MapGrid)] = rnd;
            };
            for (var y = 0; y < TestMapSize; y++)
            {
                for (var x = 0; x < TestMapSize; x++) tile(x, y, 0, 0);
            }

            tile(0, 0, 0x4, 0);
            tile(3, 0, 0x80000, 0);
            tile(0, 3, 0x80000, 0);
            tile(3, 3, 0x80000, 0);
            tile(1, 0, 0x4, 0);
            sprites[TestMapStart + 1] = 9;
            tile(2, 0, 0, 7);
            tile(0, 1, 0x8, 0);
            buildingIds[TestMapStart + MapGrid] = 3;
            tile(1, 1, 0x8, 0);
            buildingIds[TestMapStart + MapGrid + 1] = 1;
            tile(2, 1, 0x1, 2);
            tile(3, 1, 0x8, 0);
            buildingIds[TestMapStart + MapGrid + 3] = 2;
            tile(0, 2, 0x40000, 4);
            tile(1, 2, 0x40000, 3);
            tile(2, 2, 0x40, 0);
            tile(1, 3, 0x4, 1);
            tile(2, 3, 0x2, 0);

            var buildings = new byte[264 * 4];
            BitConverter.GetBytes((short)72).CopyTo(buildings, 264 + 0x10);
            BitConverter.GetBytes((short)15).CopyTo(buildings, (264 * 2) + 0x10);
            BitConverter.GetBytes((short)90).CopyTo(buildings, (264 * 3) + 0x10);

            var terrainBytes = new byte[MapTiles * 4];
            Buffer.BlockCopy(terrain, 0, terrainBytes, 0, terrainBytes.Length);
            var idBytes = new byte[MapTiles * 2];
            Buffer.BlockCopy(buildingIds, 0, idBytes, 0, idBytes.Length);

            var file = new ChunkFileBuilder { Map = map, ChunkCount = map ? 24 : 76 };
            if (map)
            {
                file.Add(4, 4, MapTiles, Stored.Zeros, null);
                file.Add(6, 4, MapTiles, Stored.Packed, terrainBytes);
                file.Add(8, 1, MapTiles, Stored.Raw, random);
                file.Add(14, 1592, 1, Stored.Plain, TestScenario());
            }
            else
            {
                file.Add(7, 4, MapTiles, Stored.Zeros, null);
                file.Add(9, 2, MapTiles, Stored.Raw, idBytes);
                file.Add(10, 4, MapTiles, Stored.Packed, terrainBytes);
                file.Add(14, 1, MapTiles, Stored.Plain, sprites);
                file.Add(15, 1, MapTiles, Stored.Plain, random);
                file.Add(32, 264, 4, Stored.Packed, buildings);
                file.Add(75, 1592, 1, Stored.Plain, TestScenario());
            }

            return file;
        }

        /// <summary>Checks the two pixels the minimap draws for a tile of the test map.</summary>
        private static void TileIs(SgPixels image, int x, int y, ushort left, ushort right, string what)
        {
            var pixel = ((x + y - 1) * image.Width) + (x - y + 2);
            Eq(SgImageCodec.Rgb555ToArgb(left), image.Argb[pixel], what + " left");
            Eq(SgImageCodec.Rgb555ToArgb(right), image.Argb[pixel + 1], what + " right");
        }

        private static void MissionPreviewTest()
        {
            var data = TestMission(false).Build();
            var file = SavedGameFile.TryParse(data);
            Check(file != null && !file.IsMap, "saved game is read");
            Eq(147, file.Version, "version");
            Eq(76, file.ChunkCount, "chunk count");
            Check(file.HasChunk(10, 4, MapTiles) && !file.HasChunk(10, 2, MapTiles) && !file.HasChunk(76), "chunk shapes");
            Eq(0, file.ReadChunk(7).Count(x => x != 0), "chunk of zeros");
            Eq(data.Length - 1592, file.GetStoredOffset(file.ScenarioChunk), "scenario is the last chunk");

            var preview = MissionPreview.Load(data);
            Check(preview.Problem == null, "no problem: " + preview.Problem);
            var info = preview.Info;
            Eq("Test Mission", info.Title, "title");
            Eq("Hold the border.", info.Description, "description");
            Check(info.HasOwnDescription, "own description");
            Eq(-2500, info.StartYear, "start year");
            Eq(5000, info.InitialFunds, "funds");
            Eq(TestMapSize, info.MapWidth, "map width");
            Eq(TestMapStart, info.MapGridStart, "map start");
            Eq("Population of 1500|6 Meager Shanties|Culture rating of 15|Kingdom rating of 40|Time limit of 8 years (until 2492 BC)",
                string.Join("|", info.GetObjectives()), "objectives");
            Eq("Small Mastaba|Sphinx", string.Join("|", info.GetMonuments()), "monuments");
            Eq("Pottery: 1000|Granite: 15", string.Join("|", info.GetBurialProvisions()), "burial provisions");
            Eq("2500 BC", MissionInfo.FormatYear(-2500), "year BC");

            // tile (x, y) is drawn at (x - y, x + y); the picture is two pixels wider and one higher than the map
            var image = preview.Minimap;
            Eq(TestMapSize + 2, image.Width, "minimap width");
            Eq(TestMapSize + 1, image.Height, "minimap height");
            TileIs(image, 1, 0, 0xEF37, 0xE716, "bridge");
            TileIs(image, 2, 0, 0xF6EF, 0xF2D1, "land");
            TileIs(image, 0, 1, 0xEB58, 0xFBDB, "water lift");
            TileIs(image, 1, 1, 0xE000, 0xD400, "building of kind 2");
            TileIs(image, 2, 1, 0x8165, 0x9923, "trees");
            TileIs(image, 3, 1, 0xFFFA, 0xFB51, "house");
            TileIs(image, 0, 2, 0xA1CD, 0xAE2E, "marsh");
            TileIs(image, 1, 2, 0xAE45, 0xA585, "marsh drawn as trees");
            TileIs(image, 2, 2, 0xEF37, 0xE716, "road");
            TileIs(image, 3, 2, 0xEECF, 0xE68C, "plain land");
            TileIs(image, 1, 3, 0x996B, 0x9D8C, "water");
            TileIs(image, 2, 3, 0xE693, 0xC18C, "rock");
            Eq(0u, image.Argb[0], "corner of the picture is transparent");
            Eq(24, image.Argb.Count(x => x != 0), "two pixels for each of the 12 tiles of the diamond");
        }

        private static void MissionPreviewEdges()
        {
            // a survival mission and open play
            var builder = TestMission(false);
            var scenario = TestScenario();
            Array.Clear(scenario, 0x370, 4);
            BitConverter.GetBytes(1).CopyTo(scenario, 0x378);
            BitConverter.GetBytes(1).CopyTo(scenario, 0x37C);
            System.Text.Encoding.ASCII.GetBytes("Brief description of this map, for players.").CopyTo(scenario, 0x7C);
            builder.Add(75, 1592, 1, Stored.Plain, scenario);
            var survival = MissionPreview.Load(builder.Build()).Info;
            Check(survival.GetObjectives().Contains("Survive for 1 year (until 2499 BC)"), "survival: " + string.Join("|", survival.GetObjectives()));
            Check(!survival.GetObjectives().Any(x => x.StartsWith("Time limit")), "no time limit");
            Check(!survival.HasOwnDescription, "editor placeholder is not a description");
            scenario[0x288] = 1;
            builder.Add(75, 1592, 1, Stored.Plain, scenario);
            Eq(1, MissionPreview.Load(builder.Build()).Info.GetObjectives().Count, "open play has one line");

            // a map file has only land
            var mapData = TestMission(true).Build();
            Check(SavedGameFile.TryParse(mapData).IsMap, "map file is recognised");
            var map = MissionPreview.Load(mapData);
            Eq("Test Mission", map.Info.Title, "map title");
            Eq(TestMapSize + 2, map.Minimap.Width, "map minimap width");
            TileIs(map.Minimap, 1, 3, 0x996B, 0x9D8C, "map water");
            TileIs(map.Minimap, 1, 0, 0x9D8C, 0x996B, "map water without a bridge");
            TileIs(map.Minimap, 3, 1, 0xEECF, 0xE68C, "building flag without a building is land");

            // damaged data gives a problem, not an exception
            var good = TestMission(false).Build();
            var noise = new byte[7000];
            Rng.NextBytes(noise);
            foreach (var bad in new[] { new byte[0], new byte[100], noise, good.Take(6012 + 5000).ToArray(), good.Take(good.Length - 1).ToArray() })
            {
                var preview = MissionPreview.Load(bad);
                Check(preview.Info == null && preview.Minimap == null && !string.IsNullOrEmpty(preview.Problem), "no preview of " + bad.Length + " bytes");
            }

            Check(MissionPreview.Load(null).Problem != null, "no preview of nothing");

            // a terrain chunk that cannot be expanded leaves the objectives readable
            var broken = TestMission(false);
            broken.DictionaryBits = 9;
            var half = MissionPreview.Load(broken.Build());
            Check(half.Info != null && half.Minimap == null && !string.IsNullOrEmpty(half.Problem), "objectives without a map: " + half.Problem);
            Eq("Test Mission", half.Info.Title, "title without a map");

            // a map size that does not fit the grid
            var wide = TestMission(false);
            var wideScenario = TestScenario();
            BitConverter.GetBytes(500).CopyTo(wideScenario, 0x2C);
            wide.Add(75, 1592, 1, Stored.Plain, wideScenario);
            var noMap = MissionPreview.Load(wide.Build());
            Check(noMap.Info != null && noMap.Minimap == null && noMap.Problem != null, "no map for a size outside the grid");
        }
    }
}
