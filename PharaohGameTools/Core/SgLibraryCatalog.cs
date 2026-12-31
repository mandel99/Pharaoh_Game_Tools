using System;
using System.Collections.Generic;

namespace PharaohGameTools.Core
{
    /// <summary>
    /// The sprite library slots of the game and the image tags they own, after LostTomb
    /// (web/js/core/startup.js SPRITE_LIBRARIES, game/assets/SpriteLibraries.c tag limits,
    /// game/assets/ImageGroups.h names, and the libraries the game swaps into a slot at run time).
    /// </summary>
    internal static class SgLibraryCatalog
    {
        /// <summary>Libraries loaded at boot, in slot order; each library's image ids follow the previous one's.</summary>
        public static readonly string[] BootLibraries =
        {
            "Pharaoh_Unloaded", "SprMain", "Hyksos", "Pharaoh_General",
            "Pharaoh_Terrain", "SPHINX1A", "SPHINX1B", "SPHINX1C", "SPHINX1D",
            "SPHINX_EXTRA", "TEMPLE_NILE", "empire", "SprAmbient", "Pharaoh_Fonts",
            "Egyptian", "SprMain2", "expansion", "PyramidDummy", "CaesareumDummy",
            "LtHouseDummy", "LibMainDummy", "LibMainDummy", "LibMainDummy",
            "LibExtra", "MausCarryoverDummy", "TombThutDummy", "AbuSimbelDummy",
            "TombTutDummy", "TombSetiDummy", "TombRamDummy"
        };

        /// <summary>End (exclusive) of the image tags of each slot; slot s owns tags FirstTag(s) .. TagLimits[s] - 1.</summary>
        private static readonly int[] TagLimits =
        {
            0x27, 0xfd, 0x10e, 0x1f2, 0x234, 0x235, 0x236, 0x237, 0x238, 0x239,
            0x240, 0x241, 0x27a, 0x282, 0x293, 0x2c7, 0x2f0, 0x2fc, 0x2fd, 0x2fe,
            0x2ff, 0x300, 0x301, 0x312, 0x317, 0x32c, 0x33c, 0x353, 0x370, 0x393
        };

        private static readonly string[] EnemyLibraries =
        {
            "HYKSOS", "SEAPEOPLE", "HITTITE", "MITANI", "KUSHITE", "LIBIAN", "NUBIAN",
            "CANAANITE", "ASSYRIAN", "ROMAN", "PHOENICIAN", "PERSIAN"
        };

        private static readonly string[] ExtraLibraries =
        {
            "SPHINX_EXTRA", "OBELISK_EXTRA", "SUN_TEMPLE_EXTRA", "MAUSOLEUM0_EXTRA", "MAUSOLEUM1_EXTRA", "MAUSOLEUM2_EXTRA"
        };

        private static readonly string[] TempleLibraries = { "TEMPLE_NILE", "TEMPLE_RA", "TEMPLE_PTAH", "TEMPLE_SETH", "TEMPLE_BAST" };

        private static readonly string[] PyramidLibraries = { "PYRAMID", "BENT_PYRAMID", "MUDBRICK_PYRAMID", "STEPPED_PYRAMID", "MASTABA", "PyramidDummy" };

        /// <summary>Name prefixes of the monument libraries of the slots 18 to 29 (the dummies and the real ones).</summary>
        private static readonly KeyValuePair<string, int[]>[] MonumentPrefixes =
        {
            new KeyValuePair<string, int[]>("Caesareum", new[] { 18 }),
            new KeyValuePair<string, int[]>("LtHouse", new[] { 19 }),
            new KeyValuePair<string, int[]>("LibMaina", new[] { 20 }),
            new KeyValuePair<string, int[]>("LibMainb", new[] { 21 }),
            new KeyValuePair<string, int[]>("LibMainc", new[] { 22 }),
            new KeyValuePair<string, int[]>("LibMainDummy", new[] { 20, 21, 22 }),
            new KeyValuePair<string, int[]>("LibExtra", new[] { 23 }),
            new KeyValuePair<string, int[]>("MausCarryover", new[] { 24 }),
            new KeyValuePair<string, int[]>("TombThut", new[] { 25 }),
            new KeyValuePair<string, int[]>("AbuSimbel", new[] { 26 }),
            new KeyValuePair<string, int[]>("TombTut", new[] { 27 }),
            new KeyValuePair<string, int[]>("TombSeti", new[] { 28 }),
            new KeyValuePair<string, int[]>("TombRam", new[] { 29 })
        };

        /// <summary>Names of the image tags the game code uses (ImageGroups.h without the ImageGroup prefix).</summary>
        private static readonly Dictionary<int, string> TagNames = new Dictionary<int, string>
        {
            { 2, "AdvisorBackground" },
            { 10, "TradePanel" },
            { 11, "SettingsBackground" },
            { 16, "MessagePictures" },
            { 21, "FestivalGraph" },
            { 22, "EditorSidebar" },
            { 25, "WalkerPortraits" },
            { 26, "WalkerPortraitsSecond" },
            { 27, "WalkerPortraitsThird" },
            { 29, "PlayerBackground" },
            { 39, "HunterSpear" },
            { 40, "HunterSpearShadow" },
            { 48, "CarrierSprite" },
            { 50, "SpearSprite" },
            { 57, "MarketTraderWalk" },
            { 58, "MarketTraderCorpse" },
            { 59, "ConstableWalk" },
            { 60, "ConstableCorpse" },
            { 61, "ConstableAttack" },
            { 62, "StaticWalker" },
            { 71, "ThiefWalk" },
            { 72, "ThiefCorpse" },
            { 73, "TransportShipSail" },
            { 74, "TransportShipSink" },
            { 75, "TransportShipIdle" },
            { 76, "ReedGathererWalk" },
            { 77, "ReedGathererCorpse" },
            { 78, "ReedGathererWork" },
            { 79, "ReedGathererCarry" },
            { 91, "CaravanDonkeyWalk" },
            { 92, "CaravanDonkeyCorpse" },
            { 98, "WaterCarrierWalk" },
            { 99, "WaterCarrierCorpse" },
            { 100, "ArcherWalk" },
            { 101, "ArcherCorpse" },
            { 102, "ArcherAttack" },
            { 103, "InfantryWalk" },
            { 104, "InfantryCorpse" },
            { 105, "InfantryAttack" },
            { 106, "ChariotWalk" },
            { 107, "ChariotCorpse" },
            { 108, "ChariotAttack" },
            { 112, "LumberjackWalk" },
            { 113, "LumberjackCorpse" },
            { 114, "LumberjackWork" },
            { 115, "LumberjackCarry" },
            { 116, "ResourceCart" },
            { 145, "SpecialResourceCart" },
            { 148, "BricklayerWalk" },
            { 149, "BricklayerCorpse" },
            { 150, "BricklayerWork" },
            { 151, "BricklayerCarry" },
            { 152, "InfantryFormation" },
            { 155, "LaborerWalk" },
            { 156, "LaborerCorpse" },
            { 157, "LaborerSow" },
            { 158, "LaborerTend" },
            { 159, "LaborerHarvest" },
            { 160, "LaborerHaul" },
            { 161, "SledPullerWalk" },
            { 162, "TradeShipSail" },
            { 163, "TradeShipSink" },
            { 164, "TradeShipIdle" },
            { 165, "DockerWalk" },
            { 166, "DockerCorpse" },
            { 177, "FerrySail" },
            { 178, "FerrySink" },
            { 179, "FerryIdle" },
            { 180, "WarshipWalkerSail" },
            { 181, "WarshipWalkerSink" },
            { 182, "WarshipWalkerIdle" },
            { 184, "CarpenterWalk" },
            { 185, "CarpenterCorpse" },
            { 186, "CarpenterWork" },
            { 189, "StonemasonWalk" },
            { 190, "StonemasonCorpse" },
            { 191, "StonemasonWork" },
            { 194, "StonemasonCarry" },
            { 238, "NobleWalk" },
            { 239, "NobleCorpse" },
            { 242, "PlagueCitizenWalk" },
            { 244, "PlagueCitizenCorpse" },
            { 251, "MagistrateWalk" },
            { 252, "MagistrateCorpse" },
            { 253, "ArcherWalkAlternate" },
            { 254, "ArcherCorpseAlternate" },
            { 255, "ArcherAttackAlternate" },
            { 257, "InfantryWalkAlternate" },
            { 258, "InfantryCorpseAlternate" },
            { 259, "InfantryAttackAlternate" },
            { 260, "EnemyTransportSail" },
            { 261, "EnemyTransportSink" },
            { 262, "EnemyTransportIdle" },
            { 263, "EnemyWarshipSail" },
            { 264, "EnemyWarshipSink" },
            { 265, "EnemyWarshipIdle" },
            { 266, "ChariotWalkAlternate" },
            { 267, "ChariotCorpseAlternate" },
            { 268, "ChariotAttackAlternate" },
            { 271, "LegionMorale" },
            { 272, "ShipStandard" },
            { 273, "MilitaryFooter" },
            { 274, "EmpireCityDefault" },
            { 275, "OverlayStatusIcons" },
            { 278, "HappyAnkh" },
            { 282, "LettuceCrops" },
            { 283, "GranaryFood" },
            { 284, "PanelButton" },
            { 286, "SenetHouse" },
            { 287, "CityPalace" },
            { 288, "TempleRa" },
            { 289, "TemplePtah" },
            { 290, "TempleSeth" },
            { 291, "Bazaar" },
            { 292, "Well" },
            { 293, "ReedGatherer" },
            { 294, "TempleOsiris" },
            { 305, "VacantLot" },
            { 306, "FloodplainFarm" },
            { 307, "GraniteQuarry" },
            { 308, "TownPalace" },
            { 309, "ClayPit" },
            { 311, "ScribalSchool" },
            { 312, "Library" },
            { 313, "PapyrusMaker" },
            { 314, "BazaarFancy" },
            { 315, "JugglerSchool" },
            { 316, "VillagePalace" },
            { 317, "Pavilion" },
            { 318, "FestivalSquare" },
            { 319, "PavilionStages" },
            { 320, "Conservatory" },
            { 321, "DanceSchool" },
            { 322, "PomegranateCrops" },
            { 323, "StandardFlag" },
            { 324, "ChickpeaCrops" },
            { 325, "GrainCrops" },
            { 326, "BricklayersGuild" },
            { 327, "Bandstand" },
            { 328, "Garden" },
            { 331, "Courthouse" },
            { 332, "TaxCollector" },
            { 333, "PoliceStation" },
            { 334, "WoodCutter" },
            { 335, "Fort" },
            { 336, "Dentist" },
            { 337, "Apothecary" },
            { 338, "WaterSupply" },
            { 339, "Physician" },
            { 345, "TempleBast" },
            { 346, "WorkCamp" },
            { 347, "Firehouse" },
            { 348, "MilitaryShips" },
            { 350, "ArchitectPost" },
            { 351, "StorageYard" },
            { 352, "StorageYardSpace" },
            { 353, "StorageYardGoods" },
            { 354, "PersonalMansion" },
            { 355, "FamilyMansion" },
            { 356, "DynastyMansion" },
            { 357, "StonemasonsGuild" },
            { 359, "MessageIcons" },
            { 360, "CarpentersGuild" },
            { 361, "VenueRoad" },
            { 363, "LaborPriority" },
            { 367, "Roadblock" },
            { 368, "Granary" },
            { 369, "BarleyCrops" },
            { 374, "CattleRanch" },
            { 376, "Plaza" },
            { 380, "WrathBolt" },
            { 381, "BoothStages" },
            { 383, "Booth" },
            { 384, "FigCrops" },
            { 385, "Brewery" },
            { 386, "BuildMenuCategories" },
            { 388, "Jeweler" },
            { 389, "ChariotMaker" },
            { 390, "Sidebar" },
            { 391, "Weaver" },
            { 392, "Weaponsmith" },
            { 393, "Brickworks" },
            { 394, "Potter" },
            { 395, "StandardPole" },
            { 396, "LegionStandard" },
            { 397, "AdvisorPortraits" },
            { 400, "LegionButtons" },
            { 401, "OuterPanel" },
            { 402, "InnerPanel" },
            { 403, "ContextIcons" },
            { 404, "Tower" },
            { 407, "IrrigationDitch" },
            { 410, "MinimapLand" },
            { 411, "MinimapRock" },
            { 412, "MinimapTrees" },
            { 414, "MinimapWater" },
            { 415, "MinimapRoad" },
            { 416, "MinimapBuilding" },
            { 417, "MinimapHouse" },
            { 418, "MinimapOverlay" },
            { 420, "MinimapGarden" },
            { 421, "MinimapBlack" },
            { 426, "ProblemIcons" },
            { 427, "AdvisorBullet" },
            { 428, "AdvisorTabHighlight" },
            { 429, "AdvisorTabs" },
            { 433, "EmpireCityEgyptian" },
            { 435, "Recruiter" },
            { 436, "EmpireCityPharaoh" },
            { 437, "PlazaTiles" },
            { 438, "EmpireCityForeign" },
            { 439, "LimestoneQuarry" },
            { 440, "EmpireArrows" },
            { 441, "EmpireBorder" },
            { 442, "MilitaryAcademy" },
            { 443, "ButtonBorder" },
            { 444, "Mortuary" },
            { 445, "HuntingLodge" },
            { 447, "EmpireLandTrade" },
            { 448, "EmpireSeaTrade" },
            { 452, "NativeHut" },
            { 453, "MissionPost" },
            { 454, "GoldMine" },
            { 456, "StoneQuarry" },
            { 457, "GemstoneMine" },
            { 459, "EmpireOrnamentFirst" },
            { 460, "EmpireOrnamentLast" },
            { 463, "FlaxCrops" },
            { 465, "CopperMine" },
            { 466, "SandstoneQuarry" },
            { 480, "MinimapDune" },
            { 489, "StatueAnimation" },
            { 490, "TradeRouteIcons" },
            { 491, "EmpireBanner" },
            { 492, "MinimapSpecial" },
            { 493, "LegionHealth" },
            { 494, "MeadowFarm" },
            { 495, "ShipMarker" },
            { 497, "PyramidEntryTile" },
            { 498, "MapEdge" },
            { 500, "MonumentGround" },
            { 501, "Trees" },
            { 502, "Water" },
            { 503, "EarthquakeFault" },
            { 504, "EmptyGroundFlagged" },
            { 505, "Rock" },
            { 506, "Canal" },
            { 507, "EmptyGround" },
            { 508, "Floodplain" },
            { 509, "TreeVariation" },
            { 510, "Dune" },
            { 514, "TransportWharf" },
            { 515, "FishingWharf" },
            { 516, "Riverbank" },
            { 517, "ClearedLand/OverlayFootprints" },
            { 518, "PlacementMask" },
            { 520, "FerryLanding" },
            { 521, "EntryExitFlags" },
            { 523, "Shipwright" },
            { 525, "WarshipWharf" },
            { 528, "FloodplainEdge" },
            { 529, "MarshVegetation" },
            { 530, "PavedRoad" },
            { 531, "Rubble" },
            { 532, "RuinSmallHouse" },
            { 533, "Ruins" },
            { 534, "Meadow" },
            { 539, "OreRock" },
            { 540, "DirtRoad" },
            { 541, "RiverbankCanal" },
            { 542, "OverlayLevelShades" },
            { 543, "FloodplainLow" },
            { 546, "Dock" },
            { 547, "WaterLift" },
            { 548, "FloodplainRoad" },
            { 549, "FloodplainBlocked" },
            { 550, "FloodplainPlain" },
            { 551, "MeadowCorner" },
            { 552, "MeadowEdge" },
            { 553, "FloodplainShore" },
            { 554, "DesirabilityTiles" },
            { 555, "DesirabilityHouse" },
            { 556, "WaterServiceTiles" },
            { 557, "WaterServiceHouse" },
            { 558, "DeepWater" },
            { 560, "Bridge" },
            { 561, "FloodplainFull" },
            { 563, "MeadowBare" },
            { 564, "MonumentPartFirst" },
            { 565, "MonumentPartSecond" },
            { 566, "MonumentPartThird" },
            { 568, "MonumentFoundation" },
            { 569, "TempleComplexFirst" },
            { 570, "TempleComplexMiddle" },
            { 571, "TempleComplexLast" },
            { 575, "TempleComplexUpgrade" },
            { 576, "EmpireMap" },
            { 577, "WaterDrift" },
            { 585, "FishingSpot" },
            { 588, "SinkingShip" },
            { 590, "BedouinWalk" },
            { 591, "BedouinCorpse" },
            { 592, "BedouinAttack" },
            { 620, "EnemySpearShadow" },
            { 621, "EnemySpear" },
            { 634, "FontSmall" },
            { 635, "FontBlack" },
            { 636, "FontGreen" },
            { 637, "FontWhite" },
            { 638, "FontRed" },
            { 640, "FontTitle" },
            { 641, "FontHeading" },
            { 642, "WarshipSail" },
            { 643, "WarshipSink" },
            { 644, "WarshipIdle" },
            { 646, "EgyptianTransportSail" },
            { 647, "EgyptianTransportSink" },
            { 648, "EgyptianTransportIdle" },
            { 649, "KingdomArcher" },
            { 651, "KingdomArcherAttack" },
            { 653, "KingdomInfantry" },
            { 656, "KingdomChariot" },
            { 658, "KingdomChariotAttack" },
            { 681, "FrogWalk" },
            { 684, "FrogCorpse" },
            { 687, "TombRobberWalk" },
            { 688, "TombRobberCorpse" },
            { 694, "TombArtisanWalk" },
            { 695, "TombArtisanCorpse" },
            { 697, "TombArtisanWork" },
            { 699, "MummyWalk" },
            { 700, "MummyCorpse" },
            { 701, "MummyAttack" },
            { 702, "TransportShipSailSwept" },
            { 703, "TransportShipSinkSwept" },
            { 704, "TransportShipIdleSwept" },
            { 705, "FerrySailSwept" },
            { 706, "FerrySinkSwept" },
            { 707, "FerryIdleSwept" },
            { 708, "TradeShipSailSwept" },
            { 709, "TradeShipSinkSwept" },
            { 710, "TradeShipIdleSwept" },
            { 711, "WalkerPortraitsFourth" },
            { 713, "Resources" },
            { 714, "StorageYardGoodsLate" },
            { 715, "HennaCrops" },
            { 716, "Zoo" },
            { 717, "WaterBlood" },
            { 718, "DeepWaterBlood" },
            { 719, "RiverbankBlood" },
            { 720, "FloodplainEdgeBlood" },
            { 721, "FloodplainBlood" },
            { 722, "MarshVegetationBlood" },
            { 723, "ShipwrightBlood" },
            { 724, "WarshipWharfBlood" },
            { 725, "TransportWharfBlood" },
            { 726, "RiverbankCanalBlood" },
            { 727, "FishingWharfBlood" },
            { 728, "FerryLandingBlood" },
            { 729, "DockBlood" },
            { 736, "LampMaker" },
            { 737, "PaintMaker" },
            { 741, "ArtisansGuild" },
            { 743, "MonumentRock" },
            { 745, "LargeStatueVariants" },
            { 746, "MediumStatueVariants" },
            { 747, "SmallStatueVariants" },
            { 749, "TradePanelSecond" },
            { 750, "DeepWaterSweep" },
            { 752, "PyramidBricks" },
            { 753, "PyramidLayer" },
            { 754, "PyramidCasing" },
            { 755, "PyramidCasingSecond" },
            { 756, "PyramidCasingThird" },
            { 757, "PyramidCasingFourth" },
            { 758, "PyramidCorner" },
            { 759, "MonumentFloor" },
            { 760, "MortuaryTemple" },
            { 761, "Causeway" },
            { 762, "ValleyTemple" },
            { 763, "PyramidRoof" },
            { 764, "Caesareum" },
            { 765, "Lighthouse" },
            { 766, "LibraryFront" },
            { 767, "LibraryHall" },
            { 768, "LibraryFrontPlain" },
            { 769, "LibraryGroundDug" },
            { 770, "LibraryGroundLarge" },
            { 771, "LibraryGroundMedium" },
            { 773, "LibraryGroundSmall" },
            { 774, "LibraryGroundTiny" },
            { 775, "LibraryGroundPaved" },
            { 776, "LibrarySideFirst" },
            { 777, "LibrarySideSecond" },
            { 778, "LibrarySideThird" },
            { 779, "LibrarySideFourth" },
            { 780, "LibrarySideFifth" },
            { 781, "LibrarySideFifthLate" },
            { 782, "LibraryCornerFirst" },
            { 783, "LibraryCornerSecond" },
            { 784, "LibraryGateFirst" },
            { 785, "LibraryGateSecond" },
            { 790, "MausoleumFloor" },
            { 812, "AbuSimbelStatuesRear" },
            { 813, "AbuSimbelStatues" },
            { 814, "AbuSimbelMidcutBackRear" },
            { 815, "AbuSimbelMidcutBack" },
            { 816, "AbuSimbelMidcutFront" },
            { 817, "AbuSimbelStairs" },
            { 818, "AbuSimbelCliffEdgeFirst" },
            { 819, "AbuSimbelCliffEdgeSecond" },
            { 820, "AbuSimbelCliffEdgeThird" },
            { 821, "AbuSimbelCliffEdgeFourth" },
            { 822, "AbuSimbelCliffCornerFirst" },
            { 823, "AbuSimbelCliffCornerSecond" },
            { 824, "AbuSimbelCliffCornerThird" },
            { 825, "AbuSimbelCliffCornerFourth" },
            { 826, "AbuSimbelStatueTopFirst" },
            { 827, "AbuSimbelStatueTopSecond" },
        };

        public static int SlotCount => TagLimits.Length;

        /// <summary>First image tag of a slot (tags count from 1).</summary>
        public static int FirstTag(int slot)
        {
            return slot <= 0 ? 1 : TagLimits[slot - 1];
        }

        /// <summary>Number of tags the game expects a library of the slot to define.</summary>
        public static int ExpectedTagCount(int slot)
        {
            return TagLimits[slot] - FirstTag(slot);
        }

        public static string GetTagName(int tagId)
        {
            string name;
            return TagNames.TryGetValue(tagId, out name) ? name : null;
        }

        /// <summary>
        /// Slots the game loads a library of this name into: the boot slot, or the slot a scenario swaps it into.
        /// More than one slot means the name alone does not decide it (LibMainDummy, the obelisks).
        /// </summary>
        public static int[] GetCandidateSlots(string libraryName)
        {
            if (string.IsNullOrWhiteSpace(libraryName))
            {
                return new int[0];
            }

            var name = libraryName.Trim();
            var boot = new List<int>();
            for (var slot = 0; slot < BootLibraries.Length; slot++)
            {
                if (string.Equals(BootLibraries[slot], name, StringComparison.OrdinalIgnoreCase))
                {
                    boot.Add(slot);
                }
            }

            if (boot.Count > 0)
            {
                return boot.ToArray();
            }

            if (Contains(EnemyLibraries, name))
            {
                return new[] { 2 };
            }

            if (Contains(ExtraLibraries, name))
            {
                return new[] { 9 };
            }

            if (Contains(TempleLibraries, name))
            {
                return new[] { 10 };
            }

            if (Contains(PyramidLibraries, name))
            {
                return new[] { 17 };
            }

            if (name.Length == 8 && name.StartsWith("SPHINX", StringComparison.OrdinalIgnoreCase) && char.IsDigit(name[6]))
            {
                var part = char.ToUpperInvariant(name[7]);
                if (part >= 'A' && part <= 'D')
                {
                    return new[] { 5 + (part - 'A') };
                }
            }

            if (name.StartsWith("Obelisk", StringComparison.OrdinalIgnoreCase))
            {
                return new[] { 5, 6, 7 };
            }

            foreach (var pair in MonumentPrefixes)
            {
                if (name.StartsWith(pair.Key, StringComparison.OrdinalIgnoreCase))
                {
                    return pair.Value;
                }
            }

            return new int[0];
        }

        private static bool Contains(string[] names, string name)
        {
            foreach (var candidate in names)
            {
                if (string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
