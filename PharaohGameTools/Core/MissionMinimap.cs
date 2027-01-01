using System;
using System.IO;

namespace PharaohGameTools.Core
{
    /// <summary>What the PAK tool shows of a mission: its scenario data and the picture of its map.</summary>
    internal sealed class MissionPreview
    {
        /// <summary>The scenario data, or null when the entry is not a saved game with a scenario.</summary>
        public MissionInfo Info { get; private set; }
        /// <summary>The minimap, or null when it cannot be drawn.</summary>
        public SgPixels Minimap { get; private set; }
        /// <summary>Why the scenario data or the minimap is missing.</summary>
        public string Problem { get; private set; }

        public static MissionPreview Load(byte[] data)
        {
            var preview = new MissionPreview();
            try
            {
                var file = SavedGameFile.TryParse(data);
                preview.Info = MissionInfo.Read(file);
                if (preview.Info == null)
                {
                    preview.Problem = "This entry is not a saved game with scenario data.";
                    return preview;
                }

                preview.Minimap = MissionMinimap.Render(file, preview.Info);
                if (preview.Minimap == null)
                {
                    preview.Problem = "This entry has no map that can be drawn.";
                }
            }
            catch (InvalidDataException ex)
            {
                preview.Problem = ex.Message;
            }

            return preview;
        }
    }

    /// <summary>
    /// Draws the map of a saved game the way the game's minimap does (MinimapDraw, 0x0043E810): every tile is two
    /// pixels wide and one high, a row of the view below the previous one and shifted by one pixel. A map is a
    /// diamond in its grid, so this picture of it is a rectangle, two pixels wider and one higher than the map
    /// has tiles. The colours are the game's minimap tiles
    /// (Pharaoh_General.sg3, image tags 410-421, 480 and 492) as their 15-bit values.
    /// </summary>
    internal static class MissionMinimap
    {
        private const int GridSize = 228;
        private const int TileCount = GridSize * GridSize;
        private const int BuildingTypeOffset = 0x10;

        // Bits of a terrain grid word.
        private const uint Tree = 0x1;
        private const uint Rock = 0x2;
        private const uint Water = 0x4;
        private const uint Building = 0x8;
        private const uint Shrub = 0x10;
        private const uint Garden = 0x20;
        private const uint Road = 0x40;
        private const uint Canal = 0x100;
        private const uint Elevation = 0x200;
        private const uint Meadow = 0x800;
        private const uint Wall = 0x4000;
        private const uint Floodplain = 0x10000;
        private const uint Marshland = 0x40000;
        private const uint Dune = 0x2000000;
        private const uint MonumentSite = 0x10000000;
        private const uint MonumentFloor = 0x40000000;

        // Building types the minimap treats apart.
        private const int FirstHouse = 10;
        private const int LastHouse = 29;
        private const int Bandstand = 30;
        private const int Booth = 31;
        private const int Pavilion = 33;
        private const int WaterLift = 90;
        private const int FestivalSquare = 209;

        // The left and right pixel of every tile variant.
        private static readonly ushort[] LandTiles = { 0xEECF, 0xE68C, 0xE6CE, 0xEAF0, 0xF711, 0xE6AF, 0xE6AE, 0xF711, 0xEAAC, 0xEAAE, 0xF6CE, 0xF6F1, 0xE2AE, 0xEEF0, 0xF6EF, 0xF2D1 };
        private static readonly ushort[] WaterTiles = { 0x9D8C, 0x996B, 0x996B, 0x9D8C, 0x996B, 0x9D8C, 0x996C, 0x996B };
        private static readonly ushort[] TreeTiles = { 0xAE45, 0xA585, 0x90E1, 0xC606, 0x8165, 0x9923, 0x8500, 0xA1C3 };
        private static readonly ushort[] MarshTiles = { 0xA1CD, 0xAE2E };
        private static readonly ushort[] RockTiles = { 0xE693, 0xC18C, 0xD20F, 0xDE4F, 0xE6B3, 0xD20F, 0xC9EE, 0xE270 };
        private static readonly ushort[] MeadowTiles = { 0xCA49, 0xB1E6, 0xBA26, 0xD644, 0xD646, 0xB5C6, 0xC203, 0xD228 };
        private static readonly ushort[] RoadTiles = { 0xEF37, 0xE716 };
        private static readonly ushort[] HouseTiles = { 0xFFFA, 0xFB51 };
        private static readonly ushort[] WaterLiftTiles = { 0xEB58, 0xFBDB };
        private static readonly ushort[] CanalTiles = { 0xC2FF, 0xAA17 };
        private static readonly ushort[] DuneTiles = { 0xFB55, 0xEEF2, 0xFB75, 0xFB54, 0xF313, 0xF734, 0xF734, 0xFB54 };

        // The thirteen tiles of image tag 492: the kinds of buildings, then garden, monument site and wall.
        private static readonly ushort[] KindTiles =
        {
            0xB9CE, 0xB9CE, 0xBF00, 0xB6C0, 0xE000, 0xD400, 0x97FC, 0x8736, 0xB018, 0xB018, 0xFFD2, 0xFF60, 0xFFFF, 0xFFFF,
            0x81BC, 0x8177, 0xD1B9, 0xD1B9, 0xFE88, 0xFE23, 0xBAF6, 0x8212, 0xB18C, 0xA94A, 0x8000, 0x8000
        };

        private const int GardenKind = 10;
        private const int MonumentSiteKind = 11;
        private const int WallKind = 12;

        // The kind of every building type plus one, 0 for a type without one (the game's table 0x005CE008).
        private static readonly byte[] BuildingKinds =
        {
            0, 0, 0, 0, 0, 1, 13, 2, 2, 0, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14,
            4, 4, 4, 4, 4, 4, 4, 0, 11, 11, 10, 11, 11, 11, 10, 10, 7, 7, 0, 7, 0, 6, 0, 6, 10, 8, 0, 10, 10, 10,
            5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 2, 2, 3, 3, 3, 3, 2, 9, 9, 9, 0, 8, 1, 1, 9, 9, 9, 9, 0, 0,
            2, 0, 11, 0, 10, 10, 0, 0, 0, 0, 3, 3, 2, 2, 2, 2, 3, 3, 3, 3, 3, 3, 10, 3, 3, 2, 0, 0, 0, 0,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 8, 1, 0, 0, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5,
            5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 3, 3, 0, 0, 0, 0, 8, 13, 13, 13, 13, 10, 10, 0, 0, 0, 3, 3, 3,
            7, 10, 10, 12, 9, 10, 10, 9, 9, 9, 2, 2, 2, 2, 2, 3, 2, 0, 0, 2, 10, 10, 10, 3, 3, 10, 7, 12, 12, 5,
            9, 5, 5, 12, 0, 12, 3, 3, 12, 12, 12, 3, 12, 0, 3, 12, 4, 12, 12, 12, 12, 3, 3, 3, 12, 12, 12
        };

        /// <summary>
        /// The part of the grid a map of a given size uses (the game's MapGridInitialize, 0x0046F7B0, and
        /// MapGridIsInside): a diamond in the middle of the grid. Maps made in the editor can leave land
        /// outside of it without the outside-map flag, so the flag alone does not bound the map.
        /// </summary>
        private sealed class MapBounds
        {
            public int MinX, MinY, MaxX, MaxY, CenterX, CenterY;

            public static MapBounds Create(int width, int height)
            {
                if (width <= 0 || height <= 0 || width > GridSize || height > GridSize)
                {
                    return null;
                }

                var bounds = new MapBounds { MinX = (GridSize - width) / 2, MinY = (GridSize - height) / 2 };
                bounds.MaxX = bounds.MinX + width - 1;
                bounds.MaxY = bounds.MinY + height - 1;
                bounds.CenterX = (bounds.MaxX + bounds.MinX) / 2;
                bounds.CenterY = (bounds.MaxY + bounds.MinY) / 2;
                return bounds;
            }

            public bool IsInside(int x, int y)
            {
                if (x > CenterX)
                {
                    return y <= CenterY ? x - y <= MaxX - CenterY : x + y <= MaxX + 1 + CenterY;
                }

                return y <= CenterY ? x + y >= MinX + CenterY : x - y >= CenterX - MaxY;
            }
        }

        /// <summary>
        /// Draws the tiles inside the map; the rest of the picture stays transparent. Returns null when the file
        /// lacks the terrain of a map of the size the scenario gives. Walkers are not drawn, and a building is
        /// filled tile by tile with the colour of its kind instead of with the game's shaded picture. A .map
        /// file holds no buildings, so only its land is drawn.
        /// </summary>
        public static SgPixels Render(SavedGameFile file, MissionInfo info)
        {
            if (file == null || info == null
                || !file.HasChunk(file.TerrainChunk, 4, TileCount)
                || !file.HasChunk(file.RandomChunk, 1, TileCount))
            {
                return null;
            }

            var bounds = MapBounds.Create(info.MapWidth, info.MapHeight);
            if (bounds == null)
            {
                return null;
            }

            var terrain = file.ReadChunk(file.TerrainChunk);
            var random = file.ReadChunk(file.RandomChunk);
            var sprites = file.HasChunk(file.SpritesChunk, 1, TileCount) ? file.ReadChunk(file.SpritesChunk) : null;
            var buildingIds = file.HasChunk(file.BuildingIdsChunk, 2, TileCount) ? file.ReadChunk(file.BuildingIdsChunk) : null;

            // Tile (x, y) is drawn at pixel (x - y, x + y): east goes right and down, south left and down.
            int left = int.MaxValue, right = int.MinValue, top = int.MaxValue, bottom = int.MinValue;
            for (var y = bounds.MinY; y <= bounds.MaxY; y++)
            {
                for (var x = bounds.MinX; x <= bounds.MaxX; x++)
                {
                    if (bounds.IsInside(x, y))
                    {
                        left = Math.Min(left, x - y);
                        right = Math.Max(right, x - y);
                        top = Math.Min(top, x + y);
                        bottom = Math.Max(bottom, x + y);
                    }
                }
            }

            if (right < left)
            {
                return null;
            }

            var image = new SgPixels(right - left + 2, bottom - top + 1);
            byte[] buildings = null;
            var buildingSize = 0;
            for (var y = bounds.MinY; y <= bounds.MaxY; y++)
            {
                for (var x = bounds.MinX; x <= bounds.MaxX; x++)
                {
                    if (!bounds.IsInside(x, y))
                    {
                        continue;
                    }

                    var tile = x + (y * GridSize);
                    var flags = BitConverter.ToUInt32(terrain, tile * 4);

                    ushort[] tiles;
                    int variant;
                    var building = (flags & Building) != 0 && buildingIds != null ? BitConverter.ToUInt16(buildingIds, tile * 2) : 0;
                    if (building != 0)
                    {
                        if (buildings == null)
                        {
                            buildingSize = file.GetElementSize(file.BuildingsChunk);
                            buildings = buildingSize >= BuildingTypeOffset + 2 ? file.ReadChunk(file.BuildingsChunk) : new byte[0];
                        }

                        var record = (long)building * buildingSize;
                        var type = record + BuildingTypeOffset + 2 <= buildings.Length ? BitConverter.ToInt16(buildings, (int)record + BuildingTypeOffset) : -1;
                        BuildingTile(flags, type, out tiles, out variant);
                    }
                    else
                    {
                        TerrainTile(flags, random[tile], sprites != null && sprites[tile] != 0, out tiles, out variant);
                    }

                    var pixel = ((x + y - top) * image.Width) + (x - y - left);
                    image.Argb[pixel] = SgImageCodec.Rgb555ToArgb(tiles[variant * 2]);
                    image.Argb[pixel + 1] = SgImageCodec.Rgb555ToArgb(tiles[(variant * 2) + 1]);
                }
            }

            return image;
        }

        /// <summary>The tile of a place without a building, in the order the game tests the terrain (TerrainImage).</summary>
        private static void TerrainTile(uint flags, byte random, bool sprite, out ushort[] tiles, out int variant)
        {
            variant = 0;
            if ((flags & (MonumentFloor | Road | Water)) != 0 && sprite)
            {
                tiles = RoadTiles;
            }
            else if ((flags & MonumentSite) != 0)
            {
                tiles = KindTiles;
                variant = MonumentSiteKind;
            }
            else if ((flags & Garden) != 0)
            {
                tiles = KindTiles;
                variant = GardenKind;
            }
            else if ((flags & Water) != 0)
            {
                tiles = WaterTiles;
                variant = random & 3;
            }
            else if ((flags & (Tree | Shrub)) != 0)
            {
                tiles = TreeTiles;
                variant = random & 3;
            }
            else if ((flags & Rock) != 0)
            {
                tiles = RockTiles;
                variant = random & 3;
            }
            else if ((flags & Dune) != 0)
            {
                tiles = DuneTiles;
                variant = random & 3;
            }
            else if ((flags & Elevation) != 0)
            {
                tiles = RockTiles;
                variant = random & 3;
            }
            else if ((flags & (MonumentFloor | Road)) != 0)
            {
                tiles = RoadTiles;
            }
            else if ((flags & Canal) != 0)
            {
                tiles = CanalTiles;
            }
            else if ((flags & Wall) != 0)
            {
                tiles = KindTiles;
                variant = WallKind;
            }
            else if ((flags & (Floodplain | Meadow)) != 0)
            {
                tiles = MeadowTiles;
                variant = random & 3;
            }
            else if ((flags & Marshland) != 0)
            {
                // The game adds random & 4 to the first tree tile: that is the tree tile or the first marsh tile.
                tiles = (random & 4) != 0 ? MarshTiles : TreeTiles;
            }
            else
            {
                tiles = LandTiles;
                variant = random & 7;
            }
        }

        /// <summary>The tile of a building by its type (MinimapDrawBuilding without an overlay).</summary>
        private static void BuildingTile(uint flags, int type, out ushort[] tiles, out int variant)
        {
            variant = 0;
            if ((type == Bandstand || type == Booth || type == Pavilion || type == FestivalSquare) && (flags & Road) != 0)
            {
                tiles = RoadTiles;
            }
            else if (type >= FirstHouse && type <= LastHouse)
            {
                tiles = HouseTiles;
            }
            else if (type == WaterLift)
            {
                tiles = WaterLiftTiles;
            }
            else
            {
                tiles = KindTiles;
                variant = type >= 0 && type < BuildingKinds.Length ? BuildingKinds[type] - 1 : -1;
                if (variant < 0 || variant >= KindTiles.Length / 2)
                {
                    // A type without a kind shows what it stands on.
                    variant = (flags & MonumentSite) != 0 ? MonumentSiteKind : WallKind;
                }
            }
        }
    }
}
