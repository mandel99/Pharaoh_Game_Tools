using System;
using System.Collections.Generic;
using System.Linq;

namespace PharaohGameTools.Core
{
    internal enum SgAnimationKind
    {
        /// <summary>A single image.</summary>
        Static,
        /// <summary>
        /// A base image whose record counts the frames after it (+0x1E): the game draws the base and then frame k
        /// (image base + k) at the base's top-left corner plus the base's sprite offset (DetailAnimation, generic branch).
        /// </summary>
        Building,
        /// <summary>A walker-style group: image = first + frame * facings + facing; each frame is drawn at minus its own sprite offset.</summary>
        Facing,
        /// <summary>Every image of a group in turn, each drawn at minus its own sprite offset.</summary>
        Sequence,
        /// <summary>A water tile: the ground pass steps it through 6 images of its group (CityGround.c DrawNormalTile).</summary>
        Water
    }

    /// <summary>Integer rectangle (left, top, width, height).</summary>
    internal struct SgRect
    {
        public SgRect(int x, int y, int width, int height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        public static readonly SgRect Empty = new SgRect(0, 0, 0, 0);

        public int X { get; }
        public int Y { get; }
        public int Width { get; }
        public int Height { get; }
        public int Right => X + Width;
        public int Bottom => Y + Height;
        public bool IsEmpty => Width <= 0 || Height <= 0;

        public static SgRect Union(SgRect a, SgRect b)
        {
            if (a.IsEmpty)
            {
                return b;
            }

            if (b.IsEmpty)
            {
                return a;
            }

            var x = Math.Min(a.X, b.X);
            var y = Math.Min(a.Y, b.Y);
            return new SgRect(x, y, Math.Max(a.Right, b.Right) - x, Math.Max(a.Bottom, b.Bottom) - y);
        }

        public override string ToString()
        {
            return string.Format("{0},{1} {2}x{3}", X, Y, Width, Height);
        }
    }

    internal sealed class SgAnimationFrame
    {
        /// <summary>Image (record index) of the frame.</summary>
        public int Image { get; set; }
        /// <summary>Top-left corner of the frame in animation coordinates.</summary>
        public int X { get; set; }
        public int Y { get; set; }
    }

    internal sealed class SgAnimationPlan
    {
        public SgAnimationKind Kind { get; set; }
        public string Description { get; set; }
        /// <summary>Image drawn under every frame at (0, 0), for building animations.</summary>
        public int? BaseImage { get; set; }
        public List<SgAnimationFrame> Frames { get; } = new List<SgAnimationFrame>();
        /// <summary>The animation runs forward and then backward (record +0x30 of the base).</summary>
        public bool PingPong { get; set; }
        /// <summary>Milliseconds per frame.</summary>
        public int IntervalMs { get; set; }
        public int FacingCount { get; set; }
        public int Facing { get; set; } = -1;
        /// <summary>Area covered by the base and every frame, in animation coordinates.</summary>
        public SgRect Bounds { get; set; }

        public bool IsAnimated => Frames.Count > 1;

        public int IndexOfImage(int image)
        {
            return Frames.FindIndex(x => x.Image == image);
        }
    }

    /// <summary>
    /// Finds the animation an image belongs to, the way the game plays it (LostTomb web/js/render/cityRenderer.js
    /// advanceSpriteFrame and #drawGenericAnimation, web/js/sim/walkerImages.js).
    /// </summary>
    internal static class SgAnimation
    {
        /// <summary>Animation slot n of the game is due every n * 20 ms (AnimationFrameStateUpdate).</summary>
        public const int SlotStaggerMs = 20;
        public const int WalkerFacings = 8;
        /// <summary>Frame time of walker and other group animations, which step with the game ticks.</summary>
        public const int GroupIntervalMs = 80;
        private const int MinimumIntervalMs = 40;
        /// <summary>The water steps when more than 60 ms have passed since its last step, i.e. every ~4 frames at 60 Hz.</summary>
        public const int WaterIntervalMs = 67;
        public const int WaterFrames = 6;
        /// <summary>Image groups of ImageGroups.h whose tiles the ground pass animates, with their step.</summary>
        public const int ShallowWaterTag = 516;
        public const int DeepWaterTag = 558;
        public const int DeepWaterBloodTag = 718;
        private const int MaximumSequenceLength = 128;

        public static SgAnimationPlan Find(SgContainer container, ImageEntry selected)
        {
            if (container == null || selected == null || selected.Record == null)
            {
                return null;
            }

            var plan = TryBuilding(container, selected)
                ?? TryWater(container, selected)
                ?? TryProfile(container, selected)
                ?? TryGroup(container, selected)
                ?? Static(selected);
            plan.Bounds = ComputeBounds(container, plan);
            return plan;
        }

        /// <summary>Frame time of an animation speed slot.</summary>
        public static int IntervalForSpeed(int speedId)
        {
            return speedId <= 0 ? MinimumIntervalMs : Math.Max(MinimumIntervalMs, Math.Min(2000, speedId * SlotStaggerMs));
        }

        /// <summary>
        /// The base of the building animation that holds an image: the nearest image at or before it, in the same
        /// group, whose record counts frames reaching the image.
        /// </summary>
        public static int? FindBuildingBase(SgContainer container, int image)
        {
            if (image <= 0 || image >= container.Records.Count)
            {
                return null;
            }

            var lowest = 1;
            var entry = FindEntry(container, image);
            if (entry?.Group != null)
            {
                lowest = entry.Group.StartImage;
            }

            for (var index = image; index >= lowest && image - index <= short.MaxValue; index--)
            {
                var frames = container.Records[index].AnimationFrames;
                if (frames <= 0)
                {
                    continue;
                }

                return index + frames >= image ? (int?)index : null;
            }

            return null;
        }

        private static SgAnimationPlan TryBuilding(SgContainer container, ImageEntry selected)
        {
            var baseIndex = FindBuildingBase(container, selected.Record.Index);
            if (!baseIndex.HasValue)
            {
                return null;
            }

            var baseRecord = container.Records[baseIndex.Value];
            var plan = new SgAnimationPlan
            {
                Kind = SgAnimationKind.Building,
                BaseImage = baseIndex.Value,
                PingPong = baseRecord.CanReverse,
                IntervalMs = IntervalForSpeed(baseRecord.SpeedId)
            };

            var last = Math.Min(container.Records.Count - 1, baseIndex.Value + baseRecord.AnimationFrames);
            for (var image = baseIndex.Value + 1; image <= last; image++)
            {
                plan.Frames.Add(new SgAnimationFrame { Image = image, X = baseRecord.SpriteOffsetX, Y = baseRecord.SpriteOffsetY });
            }

            if (plan.Frames.Count == 0)
            {
                return null;
            }

            plan.Description = string.Format(
                "building: base {0:D4}, {1} frame(s) at {2},{3}, speed {4}{5}",
                baseIndex.Value,
                plan.Frames.Count,
                baseRecord.SpriteOffsetX,
                baseRecord.SpriteOffsetY,
                baseRecord.SpeedId,
                baseRecord.CanReverse ? ", forward and back" : string.Empty);
            return plan;
        }

        /// <summary>
        /// Water tiles (cityRenderer.js nextWaterImage): shallow water cycles the first 6 images of its group one by
        /// one; deep water cycles the first 90 images in steps of 15, so image i shows i, i + 15, ... i + 75.
        /// </summary>
        private static SgAnimationPlan TryWater(SgContainer container, ImageEntry selected)
        {
            var group = selected.Group;
            if (group == null || !group.TagId.HasValue || !container.TagsMatchSlot)
            {
                return null;
            }

            int step;
            switch (group.TagId.Value)
            {
                case ShallowWaterTag:
                    step = 1;
                    break;
                case DeepWaterTag:
                case DeepWaterBloodTag:
                    step = 15;
                    break;
                default:
                    return null;
            }

            var position = selected.Record.Index - group.StartImage;
            if (position < 0 || position >= step * WaterFrames || group.StartImage + step * WaterFrames - 1 > group.EndImage)
            {
                return null;
            }

            var plan = new SgAnimationPlan { Kind = SgAnimationKind.Water, IntervalMs = WaterIntervalMs };
            for (var frame = 0; frame < WaterFrames; frame++)
            {
                plan.Frames.Add(new SgAnimationFrame { Image = group.StartImage + position % step + frame * step });
            }

            plan.Description = string.Format("water: {0} cycle, {1} frames", step == 1 ? "shallow" : "deep", WaterFrames);
            return plan;
        }

        private static SgAnimationPlan TryProfile(SgContainer container, ImageEntry selected)
        {
            var group = selected.Group;
            if (group == null || group.IsSystemBlock)
            {
                return null;
            }

            StringGroupProfileEntry stringEntry;
            if (StringGroupProfile.TryResolve(container, selected.Record, group, out stringEntry))
            {
                if (!StringGroupProfile.ShouldAnimate(stringEntry, group))
                {
                    return Static(selected, "profile: still image");
                }

                var directions = StringGroupProfile.GetDirectionCount(stringEntry, group);
                return SpriteSequence(container, selected, group, directions, "profile " + stringEntry.GroupName);
            }

            var ambientEntry = SprAmbientProfile.FindEntry(container, selected.Record, group);
            if (ambientEntry != null)
            {
                var directions = SprAmbientProfile.GetDirectionCount(ambientEntry);
                if (directions > 0 && SprAmbientProfile.GetFramesPerDirection(ambientEntry) <= 1)
                {
                    return Static(selected, "profile: still image");
                }

                return SpriteSequence(container, selected, group, directions, "profile " + ambientEntry.GroupName);
            }

            return null;
        }

        /// <summary>
        /// Groups of sprites the game moves around (non-isometric images with a sprite offset): 8 interleaved facings
        /// when the group holds a multiple of 8 images and more than 8, otherwise the whole group.
        /// </summary>
        private static SgAnimationPlan TryGroup(SgContainer container, ImageEntry selected)
        {
            var group = selected.Group;
            if (group == null || group.IsSystemBlock || group.Count < 2 || group.Count > MaximumSequenceLength * WalkerFacings)
            {
                return null;
            }

            var records = Enumerable.Range(group.StartImage, group.Count).Select(x => container.Records[x]).ToList();
            if (records.Any(IsIsometric) || !records.Any(x => x.SpriteOffsetX != 0 || x.SpriteOffsetY != 0))
            {
                return null;
            }

            var facings = group.Count > WalkerFacings && group.Count % WalkerFacings == 0 ? WalkerFacings : 0;
            if (facings == 0 && group.Count > MaximumSequenceLength)
            {
                return null;
            }

            return SpriteSequence(container, selected, group, facings, "group");
        }

        private static SgAnimationPlan SpriteSequence(SgContainer container, ImageEntry selected, StructuralSubgroup group, int facings, string source)
        {
            var count = group.Count;
            var position = selected.Record.Index - group.StartImage;
            var plan = new SgAnimationPlan();
            if (facings > 1 && count % facings == 0 && count / facings > 1)
            {
                plan.Kind = SgAnimationKind.Facing;
                plan.FacingCount = facings;
                plan.Facing = position % facings;
                for (var image = group.StartImage + plan.Facing; image <= group.EndImage; image += facings)
                {
                    plan.Frames.Add(SpriteFrame(container, image));
                }

                plan.Description = string.Format("{0}: facing {1} of {2}, {3} frame(s)", source, plan.Facing + 1, facings, plan.Frames.Count);
            }
            else if (facings > 1 && count % facings == 0)
            {
                return Static(selected, source + ": one image per facing");
            }
            else
            {
                plan.Kind = SgAnimationKind.Sequence;
                for (var image = group.StartImage; image <= group.EndImage; image++)
                {
                    plan.Frames.Add(SpriteFrame(container, image));
                }

                plan.Description = string.Format("{0}: {1} frame(s)", source, plan.Frames.Count);
            }

            var speed = container.Records[group.StartImage].SpeedId;
            plan.IntervalMs = speed > 0 ? IntervalForSpeed(speed) : GroupIntervalMs;
            return plan.Frames.Count > 1 ? plan : Static(selected);
        }

        private static SgAnimationFrame SpriteFrame(SgContainer container, int image)
        {
            var record = container.Records[image];
            return new SgAnimationFrame { Image = image, X = -record.SpriteOffsetX, Y = -record.SpriteOffsetY };
        }

        private static SgAnimationPlan Static(ImageEntry selected, string description = "still image")
        {
            var plan = new SgAnimationPlan
            {
                Kind = SgAnimationKind.Static,
                Description = description,
                IntervalMs = GroupIntervalMs
            };
            plan.Frames.Add(new SgAnimationFrame { Image = selected.Record.Index });
            return plan;
        }

        private static bool IsIsometric(ImageRecord record)
        {
            var kind = record.Kind;
            return kind == SgImageKind.Diamond || kind == SgImageKind.Footprint || kind == SgImageKind.Isometric;
        }

        private static ImageEntry FindEntry(SgContainer container, int image)
        {
            var position = image - 1;
            if (position >= 0 && position < container.Images.Count && container.Images[position].Record.Index == image)
            {
                return container.Images[position];
            }

            return container.Images.FirstOrDefault(x => x.Record.Index == image);
        }

        private static SgRect ComputeBounds(SgContainer container, SgAnimationPlan plan)
        {
            var bounds = SgRect.Empty;
            if (plan.BaseImage.HasValue)
            {
                var size = SgArchive.GetImageSize(container, container.Records[plan.BaseImage.Value]);
                bounds = new SgRect(0, 0, size.Item1, size.Item2);
            }

            foreach (var frame in plan.Frames)
            {
                var size = SgArchive.GetImageSize(container, container.Records[frame.Image]);
                var rect = new SgRect(frame.X, frame.Y, size.Item1, size.Item2);
                bounds = bounds.IsEmpty ? rect : SgRect.Union(bounds, rect);
            }

            return bounds;
        }
    }
}
