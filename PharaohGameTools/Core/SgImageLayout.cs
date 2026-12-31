using System;

namespace PharaohGameTools.Core
{
    /// <summary>
    /// How the game lays out the pixels of an image record (LostTomb game/rendering/ImageDraw.c,
    /// TerrainDiamond.c and UpperSpriteDraw.c, and web/js/assets/sg3.js).
    /// </summary>
    internal static class SgImageLayout
    {
        public const int DiamondWidth = 58;
        public const int DiamondHeight = 30;
        /// <summary>Bytes of one packed terrain diamond (900 pixels).</summary>
        public const int DiamondBytes = 1800;
        /// <summary>A footprint of n tiles is 60 * n - 2 pixels wide.</summary>
        public const int FootprintTileStep = 60;
        /// <summary>Longest run of pixels an unclipped native run-length draw copies (longer runs break the row).</summary>
        public const int MaxRleRun = 16;
        /// <summary>Longest transparent skip one run-length token can hold.</summary>
        public const int MaxRleSkip = 255;
        public const byte RleSkipToken = 255;

        public static SgImageKind Classify(ImageRecord record)
        {
            if (record == null || record.Width <= 0 || record.Height <= 0)
            {
                return SgImageKind.Empty;
            }

            if (record.IsExternal)
            {
                return record.IsFullyCompressed ? SgImageKind.Compressed : SgImageKind.Raw;
            }

            if (record.DrawType == SgConstants.DrawTypeIsometric)
            {
                var tiles = FootprintTiles(record.Width);
                if (tiles == 1)
                {
                    return record.HasIsometricTop ? SgImageKind.Isometric : SgImageKind.Diamond;
                }

                if (tiles > 1)
                {
                    return record.HasIsometricTop ? SgImageKind.Isometric : SgImageKind.Footprint;
                }

                if (record.Width == 26 || record.Width == 10)
                {
                    return SgImageKind.Empty;
                }

                return SgImageKind.Raw;
            }

            if (record.IsFullyCompressed || record.DrawType == SgConstants.DrawTypeCompressedColor)
            {
                return SgImageKind.Compressed;
            }

            return SgImageKind.Raw;
        }

        /// <summary>
        /// Terrain tiles along one side of an isometric image: 1 for the 58-pixel diamond, 2..6 for the footprint
        /// widths the game draws (118, 178, 238, 298, 358); 0 for any other width.
        /// </summary>
        public static int FootprintTiles(int width)
        {
            switch (width)
            {
                case 58: return 1;
                case 118: return 2;
                case 178: return 3;
                case 238: return 4;
                case 298: return 5;
                case 358: return 6;
                default: return 0;
            }
        }

        /// <summary>Width of the decoded image of a record that holds its own pixels (not a mirrored link).</summary>
        public static int DecodedWidth(ImageRecord record)
        {
            return Math.Max(1, (int)record.Width);
        }

        /// <summary>
        /// Height of the decoded image of a record that holds its own pixels: the game draws a 58-pixel diamond
        /// 30 rows high and a footprint without a top 30 rows per tile, whatever the record says.
        /// </summary>
        public static int DecodedHeight(ImageRecord record)
        {
            switch (Classify(record))
            {
                case SgImageKind.Diamond:
                    return DiamondHeight;
                case SgImageKind.Footprint:
                    return FootprintTiles(record.Width) * DiamondHeight;
                default:
                    return Math.Max(1, (int)record.Height);
            }
        }

        /// <summary>First image row of the footprint diamonds (they fill the bottom 30 * n rows).</summary>
        public static int FootprintFirstRow(int height, int tiles)
        {
            return height - (tiles * DiamondHeight);
        }

        /// <summary>Rows of the run-length top of an isometric image, drawn from the first image row.</summary>
        public static int TopRows(int height, int tiles)
        {
            return Math.Max(0, Math.Min(height, height - ((tiles * DiamondHeight) / 2) - 1));
        }

        /// <summary>Pixels of one row of a packed diamond and the column it starts at.</summary>
        public static void DiamondRow(int row, out int left, out int rowWidth)
        {
            var half = row < DiamondHeight / 2 ? row : DiamondHeight - 1 - row;
            rowWidth = (half * 4) + 2;
            left = (DiamondWidth - rowWidth) / 2;
        }

        /// <summary>Top-left corner of footprint tile <paramref name="tile"/> (in storage order) of an n x n footprint.</summary>
        public static void FootprintTileOrigin(int tiles, int tile, int firstRow, out int x, out int y)
        {
            var index = 0;
            for (var diagonal = 0; diagonal < (2 * tiles) - 1; diagonal++)
            {
                var count = diagonal < tiles ? diagonal + 1 : (2 * tiles) - 1 - diagonal;
                if (tile < index + count)
                {
                    var column = tile - index;
                    var left = ((tiles - 1) * (FootprintTileStep / 2)) - ((count - 1) * (FootprintTileStep / 2));
                    x = left + (column * FootprintTileStep);
                    y = firstRow + (diagonal * (DiamondHeight / 2));
                    return;
                }

                index += count;
            }

            throw new ArgumentOutOfRangeException(nameof(tile));
        }

        /// <summary>Marks the pixels of an image that the footprint diamonds cover.</summary>
        public static bool[] FootprintMask(int width, int height, int tiles)
        {
            var mask = new bool[width * height];
            var firstRow = FootprintFirstRow(height, tiles);
            for (var tile = 0; tile < tiles * tiles; tile++)
            {
                int originX;
                int originY;
                FootprintTileOrigin(tiles, tile, firstRow, out originX, out originY);
                for (var row = 0; row < DiamondHeight; row++)
                {
                    int left;
                    int rowWidth;
                    DiamondRow(row, out left, out rowWidth);
                    var y = originY + row;
                    if (y < 0 || y >= height)
                    {
                        continue;
                    }

                    for (var column = 0; column < rowWidth; column++)
                    {
                        var x = originX + left + column;
                        if (x >= 0 && x < width)
                        {
                            mask[(y * width) + x] = true;
                        }
                    }
                }
            }

            return mask;
        }

        public static string DescribeKind(SgImageKind kind)
        {
            switch (kind)
            {
                case SgImageKind.Raw: return "raw";
                case SgImageKind.Compressed: return "compressed";
                case SgImageKind.Diamond: return "diamond";
                case SgImageKind.Footprint: return "footprint";
                case SgImageKind.Isometric: return "isometric";
                default: return "empty";
            }
        }
    }
}
