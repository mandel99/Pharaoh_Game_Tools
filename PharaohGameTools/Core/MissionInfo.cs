using System;
using System.Collections.Generic;
using System.Text;

namespace PharaohGameTools.Core
{
    /// <summary>
    /// What the scenario chunk of a saved game says about a mission: its title, start, map and win criteria
    /// (the game's ScenarioMetadata; the briefing and the editor's "Win criteria" window show these fields).
    /// </summary>
    internal sealed class MissionInfo
    {
        public const int RatingCount = 4;
        public const int MonumentGoalCount = 3;

        // Offsets in the scenario chunk.
        private const int StartYearOffset = 0x00;
        private const int InitialFundsOffset = 0x20;
        private const int MapWidthOffset = 0x2C;
        private const int MapHeightOffset = 0x30;
        private const int MapGridStartOffset = 0x34;
        private const int TitleOffset = 0x3C;
        private const int TitleLength = 0x40;
        private const int DescriptionOffset = 0x7C;
        private const int DescriptionLength = 0x200;
        private const int OpenPlayOffset = 0x288;
        private const int RatingGoalsOffset = 0x34C;
        private const int HousesGoalOffset = 0x35C;
        private const int HousesLevelOffset = 0x360;
        private const int RatingEnabledOffset = 0x364;
        private const int TimeLimitOffset = 0x370;
        private const int SurvivalOffset = 0x378;
        private const int PopulationGoalOffset = 0x380;
        private const int MonumentIdsOffset = 0x508;
        private const int ProvisionsOffset = 0x510;
        private const int ProvisionCount = 36;
        private const int RequiredLength = ProvisionsOffset + (ProvisionCount * 4);

        // How the editor's placeholder description starts ("... of this map" or "... of this mission").
        private const string EditorDescriptionStart = "Brief description of this m";

        // Pharaoh_Text.eng 62:12-15, the rating goals in the order of the file.
        private static readonly string[] RatingNames = { "Culture", "Prosperity", "Monument", "Kingdom" };

        // Pharaoh_Text.eng 29:20-39, the housing levels as the briefing names a housing goal.
        private static readonly string[] HousingLevelNames =
        {
            "Crude Huts", "Sturdy Huts", "Meager Shanties", "Common Shanties", "Rough Cottages",
            "Ordinary Cottages", "Modest Homesteads", "Spacious Homesteads", "Modest Apartments",
            "Spacious Apartments", "Common Residences", "Spacious Residences", "Elegant Residences",
            "Fancy Residences", "Common Manors", "Spacious Manors", "Elegant Manors", "Stately Manors",
            "Modest Estates", "Palatial Estates"
        };

        // Pharaoh_Text.eng 198:1-37, the monument a goal id stands for.
        private static readonly string[] MonumentNames =
        {
            null, "Small Bent Pyramid", "Medium Bent Pyramid", "Small Mudbrick Pyramid", "Medium Mudbrick Pyramid",
            "Large Mudbrick Pyramid", "Mudbrick Pyramid Complex", "Grand Mudbrick Pyramid Complex",
            "Small Stepped Pyramid", "Medium Stepped Pyramid", "Large Stepped Pyramid", "Stepped Pyramid Complex",
            "Grand Stepped Pyramid Complex", "Small Pyramid", "Medium Pyramid", "Large Pyramid", "Pyramid Complex",
            "Grand Pyramid Complex", "Small Mastaba", "Medium Mastaba", "Large Mastaba", "Sphinx", "Small Obelisk",
            "Large Obelisk", "Sun Temple", "Mausoleum", "Mausoleum", "Mausoleum", "Pharos Lighthouse",
            "Alexandria's Library", "Caesareum", "Colossi", "Temple of Luxor", "Small Royal Burial Tomb",
            "Medium Royal Burial Tomb", "Large Royal Burial Tomb", "Grand Royal Burial Tomb", "Abu Simbel"
        };

        // Pharaoh_Text.eng 23:1-35, the goods by resource id.
        private static readonly string[] ResourceNames =
        {
            null, "Grain", "Meat", "Lettuce", "Chickpeas", "Pomegranates", "Figs", "Fish", "Game meat", "Straw",
            "Weapons", "Clay", "Bricks", "Pottery", "Barley", "Beer", "Flax", "Linen", "Gems", "Luxury goods",
            "Wood", "Gold", "Reeds", "Papyrus", "Plain stone", "Limestone", "Granite", null, "Chariots", "Copper",
            "Sandstone", "Oil", "Henna", "Paint", "Lamps", "Marble"
        };

        // The goods a monument counts one by one; of the others it counts loads of 100 (burial provisions dialog).
        private static readonly int[] ResourcesCountedSingly = { 10, 24, 25, 26, 28, 30, 35 };

        public string Title { get; private set; }
        public string Description { get; private set; }
        /// <summary>False when the description is empty or still the text the editor starts a new map with.</summary>
        public bool HasOwnDescription
        {
            get { return Description.Length != 0 && !Description.StartsWith(EditorDescriptionStart, StringComparison.OrdinalIgnoreCase); }
        }

        public int StartYear { get; private set; }
        public int InitialFunds { get; private set; }
        public int MapWidth { get; private set; }
        public int MapHeight { get; private set; }
        /// <summary>The place of the map's first tile in the grids of 228 x 228 tiles.</summary>
        public int MapGridStart { get; private set; }
        /// <summary>A mission without win or lose conditions.</summary>
        public bool OpenPlay { get; private set; }
        public bool PopulationGoalEnabled { get; private set; }
        public int PopulationGoal { get; private set; }
        /// <summary>The number of houses of <see cref="HousesLevel"/> or better to have; 0 when there is no such goal.</summary>
        public int HousesGoal { get; private set; }
        public int HousesLevel { get; private set; }
        /// <summary>The culture, prosperity, monument and kingdom rating to reach.</summary>
        public int[] RatingGoals { get; } = new int[RatingCount];
        public bool[] RatingGoalEnabled { get; } = new bool[RatingCount];
        /// <summary>The mission is lost when it is not won after this many years.</summary>
        public bool TimeLimitEnabled { get; private set; }
        public int TimeLimitYears { get; private set; }
        /// <summary>The mission is won when the city lasts this many years.</summary>
        public bool SurvivalEnabled { get; private set; }
        public int SurvivalYears { get; private set; }
        /// <summary>The monuments of the mission, 0 for an unused place.</summary>
        public int[] MonumentIds { get; } = new int[MonumentGoalCount];
        /// <summary>The burial provisions the monuments need, by resource id.</summary>
        public int[] BurialProvisions { get; } = new int[ProvisionCount];

        /// <summary>Reads the scenario chunk of a saved game, or returns null when the file has none.</summary>
        public static MissionInfo Read(SavedGameFile file)
        {
            if (file == null || !file.HasChunk(file.ScenarioChunk))
            {
                return null;
            }

            var data = file.ReadChunk(file.ScenarioChunk);
            if (data.Length < RequiredLength)
            {
                return null;
            }

            var info = new MissionInfo
            {
                StartYear = BitConverter.ToInt16(data, StartYearOffset),
                InitialFunds = BitConverter.ToInt32(data, InitialFundsOffset),
                MapWidth = BitConverter.ToInt32(data, MapWidthOffset),
                MapHeight = BitConverter.ToInt32(data, MapHeightOffset),
                MapGridStart = BitConverter.ToInt32(data, MapGridStartOffset),
                Title = ReadText(data, TitleOffset, TitleLength),
                Description = ReadText(data, DescriptionOffset, DescriptionLength),
                OpenPlay = BitConverter.ToInt16(data, OpenPlayOffset) != 0,
                HousesGoal = BitConverter.ToInt32(data, HousesGoalOffset),
                HousesLevel = BitConverter.ToInt32(data, HousesLevelOffset),
                TimeLimitEnabled = BitConverter.ToInt32(data, TimeLimitOffset) != 0,
                TimeLimitYears = BitConverter.ToInt32(data, TimeLimitOffset + 4),
                SurvivalEnabled = BitConverter.ToInt32(data, SurvivalOffset) != 0,
                SurvivalYears = BitConverter.ToInt32(data, SurvivalOffset + 4),
                PopulationGoalEnabled = BitConverter.ToInt32(data, PopulationGoalOffset) != 0,
                PopulationGoal = BitConverter.ToInt32(data, PopulationGoalOffset + 4)
            };

            for (var i = 0; i < RatingCount; i++)
            {
                info.RatingGoals[i] = BitConverter.ToInt32(data, RatingGoalsOffset + (i * 4));
                info.RatingGoalEnabled[i] = data[RatingEnabledOffset + i] != 0;
            }

            for (var i = 0; i < MonumentGoalCount; i++)
            {
                info.MonumentIds[i] = BitConverter.ToInt16(data, MonumentIdsOffset + (i * 2));
            }

            for (var i = 0; i < ProvisionCount; i++)
            {
                info.BurialProvisions[i] = BitConverter.ToInt32(data, ProvisionsOffset + (i * 4));
            }

            return info;
        }

        /// <summary>
        /// The win criteria in the order and wording of the briefing (population, housing, the four ratings),
        /// followed by the time limit and the survival time, which only the editor shows.
        /// </summary>
        public List<string> GetObjectives()
        {
            var lines = new List<string>();
            if (OpenPlay)
            {
                lines.Add("Open play (no win or lose conditions)");
                return lines;
            }

            if (PopulationGoalEnabled)
            {
                lines.Add(string.Format("Population of {0}", PopulationGoal));
            }

            if (HousesGoal != 0)
            {
                var level = HousesLevel >= 0 && HousesLevel < HousingLevelNames.Length
                    ? HousingLevelNames[HousesLevel]
                    : string.Format("houses of level {0}", HousesLevel);
                lines.Add(string.Format("{0} {1}", HousesGoal, level));
            }

            for (var i = 0; i < RatingCount; i++)
            {
                if (RatingGoalEnabled[i])
                {
                    lines.Add(string.Format("{0} rating of {1}", RatingNames[i], RatingGoals[i]));
                }
            }

            if (TimeLimitEnabled)
            {
                lines.Add(string.Format("Time limit of {0} (until {1})", FormatYears(TimeLimitYears), FormatYear(StartYear + TimeLimitYears)));
            }

            if (SurvivalEnabled)
            {
                lines.Add(string.Format("Survive for {0} (until {1})", FormatYears(SurvivalYears), FormatYear(StartYear + SurvivalYears)));
            }

            return lines;
        }

        /// <summary>The names of the monuments of the mission.</summary>
        public List<string> GetMonuments()
        {
            var lines = new List<string>();
            foreach (var id in MonumentIds)
            {
                if (id != 0)
                {
                    lines.Add(NameOf(MonumentNames, id) ?? string.Format("Monument {0}", id));
                }
            }

            return lines;
        }

        /// <summary>The burial provisions with their amounts as the game shows them.</summary>
        public List<string> GetBurialProvisions()
        {
            var lines = new List<string>();
            for (var resource = 1; resource < ProvisionCount; resource++)
            {
                var amount = BurialProvisions[resource];
                if (amount > 0)
                {
                    var shown = Array.IndexOf(ResourcesCountedSingly, resource) >= 0 ? amount : (long)amount * 100;
                    lines.Add(string.Format("{0}: {1}", GetResourceName(resource), shown));
                }
            }

            return lines;
        }

        /// <summary>The number of resource ids of the game, the unused id 0 included.</summary>
        public const int ResourceCount = 36;

        /// <summary>The game's name of a resource, or "Resource N" for an id the game has no name for.</summary>
        public static string GetResourceName(int resource)
        {
            return NameOf(ResourceNames, resource) ?? string.Format("Resource {0}", resource);
        }

        /// <summary>A year of the game's calendar: negative years are BC.</summary>
        public static string FormatYear(int year)
        {
            return year < 0 ? string.Format("{0} BC", -(long)year) : string.Format("{0} AD", year);
        }

        private static string FormatYears(int years)
        {
            return years == 1 ? "1 year" : string.Format("{0} years", years);
        }

        private static string NameOf(string[] names, int index)
        {
            return index > 0 && index < names.Length ? names[index] : null;
        }

        private static string ReadText(byte[] data, int offset, int maxLength)
        {
            var length = 0;
            while (length < maxLength && data[offset + length] != 0)
            {
                length++;
            }

            return Encoding.GetEncoding("iso-8859-1").GetString(data, offset, length).Trim();
        }
    }
}
