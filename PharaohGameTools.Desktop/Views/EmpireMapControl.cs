using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using PharaohGameTools.Core;
using System.Globalization;

namespace PharaohGameTools.Desktop.Views;

/// <summary>
/// Draws the Kingdom Map of an empire file: the game's map picture when there is one, the cities, the region names
/// and the routes of one slot. A click picks the object under the pointer.
/// </summary>
internal sealed class EmpireMapControl : Control
{
    private const double MapMargin = 6;
    private const double PickDistance = 9;
    private const double CityRadius = 3.5;
    // City names are drawn once the map is large enough for them not to cover each other.
    private const double NamesFromScale = 0.5;
    private const int LargestPictureSide = 400;
    // The game writes a region name centred in a box of this size and frames a selected object four pixels around it.
    private const int RegionBoxWidth = 90;
    private const int RegionBoxHeight = 20;
    private const int SelectionFrame = 4;
    private const int FirstSkippedKind = 4;

    private static readonly IBrush SurfaceBrush = Brush("#FF14181E");
    private static readonly IBrush PlainMapBrush = Brush("#FF233040");
    private static readonly IBrush HintBrush = Brush("#C0FFFFFF");
    private static readonly IBrush ChipBrush = Brush("#D010141A");
    private static readonly IBrush ChipTextBrush = Brush("#FFFFFFFF");
    private static readonly IBrush RegionBrush = Brush("#FF3B2A18");
    private static readonly IBrush RegionPlainBrush = Brush("#B0FFFFFF");
    private static readonly IBrush OurCityBrush = Brush("#FFFFD54F");
    private static readonly IBrush PharaohCityBrush = Brush("#FFEF6C6C");
    private static readonly IBrush EgyptianCityBrush = Brush("#FF7CCB7F");
    private static readonly IBrush ForeignCityBrush = Brush("#FF64B5F6");
    private static readonly IBrush OtherObjectBrush = Brush("#FFB0B7C3");
    private static readonly IPen FramePen = new Pen(Brush("#667C8EA3"), 1);
    private static readonly IPen CityPen = new Pen(Brush("#FF10141A"), 1);
    private static readonly IPen TradeCityPen = new Pen(Brush("#FFFFFFFF"), 1.5);
    private static readonly IPen SelectionPen = new Pen(Brush("#FFFFFFFF"), 2);
    private static readonly IPen SelectionBoxPen = new Pen(Brush("#FFFFFFFF"), 1, new DashStyle(new double[] { 3, 3 }, 0));
    private static readonly IPen LandRoutePen = new Pen(Brush("#FF8A4B14"), 1.5);
    private static readonly IPen SeaRoutePen = new Pen(Brush("#FF1F5FA8"), 1.5);
    private static readonly IPen SelectedRoutePen = new Pen(Brush("#FFFFFFFF"), 2.5);
    private static readonly IPen SlotPen = new Pen(Brush("#FFFFD54F"), 1.5);
    private static readonly Typeface LabelTypeface = new(FontFamily.Default);
    private static readonly Cursor HandCursor = new(StandardCursorType.Hand);
    private static readonly Typeface RegionTypeface = new(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);

    private EmpireFile? _file;
    private IImage? _picture;
    private int _selectedObject = -1;
    private int _hoverObject = -1;
    private int _routeSlot;
    private int _selectedRoute = -1;
    private int _selectedSlot = -1;
    private bool _showAll;

    public EmpireMapControl()
    {
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
    }

    /// <summary>Raised with the index of the object that was clicked.</summary>
    public event EventHandler<int>? ObjectPicked;

    public void Show(EmpireFile? file, IImage? picture)
    {
        _file = file;
        _picture = picture;
        _hoverObject = -1;
        InvalidateVisual();
    }

    /// <summary>What is marked on the map; -1 for an object, a route or a map slot that is not selected.</summary>
    public void SetSelection(int selectedObject, int routeSlot, int selectedRoute, int selectedSlot, bool showAll)
    {
        _selectedObject = selectedObject;
        _routeSlot = routeSlot;
        _selectedRoute = selectedRoute;
        _selectedSlot = selectedSlot;
        _showAll = showAll;
        InvalidateVisual();
    }

    public void Refresh()
    {
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var area = new Rect(Bounds.Size);
        context.FillRectangle(SurfaceBrush, area);
        if (_file == null)
        {
            FormattedText hint = Text("Open an empire file to see its map", 12, HintBrush, LabelTypeface);
            hint.MaxTextWidth = Math.Max(40, area.Width - 24);
            hint.TextAlignment = TextAlignment.Center;
            context.DrawText(hint, new Point(12, Math.Max(0, (area.Height - hint.Height) / 2)));
            return;
        }

        Rect map = GetMapRect();
        if (map.Width <= 0)
        {
            return;
        }

        if (_picture != null)
        {
            context.DrawImage(_picture, new Rect(_picture.Size), map);
        }
        else
        {
            context.FillRectangle(PlainMapBrush, map);
        }

        using (context.PushClip(map))
        {
            DrawRoutes(context, map);
            DrawObjects(context, map);
            DrawSlot(context, map);
        }

        context.DrawRectangle(FramePen, map);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        int index = FindObject(e.GetPosition(this));
        if (index >= 0)
        {
            ObjectPicked?.Invoke(this, index);
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        SetHover(FindObject(e.GetPosition(this)));
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        SetHover(-1);
    }

    private void SetHover(int index)
    {
        if (index == _hoverObject)
        {
            return;
        }

        _hoverObject = index;
        Cursor = index >= 0 ? HandCursor : Cursor.Default;
        InvalidateVisual();
    }

    private Rect GetMapRect()
    {
        double width = Bounds.Width - (2 * MapMargin);
        double height = Bounds.Height - (2 * MapMargin);
        if (width <= 0 || height <= 0)
        {
            return default;
        }

        double scale = Math.Min(width / EmpireMapPicture.Width, height / EmpireMapPicture.Height);
        double mapWidth = EmpireMapPicture.Width * scale;
        double mapHeight = EmpireMapPicture.Height * scale;
        return new Rect(MapMargin + ((width - mapWidth) / 2), MapMargin + ((height - mapHeight) / 2), mapWidth, mapHeight);
    }

    private static Point ToScreen(Rect map, double x, double y)
    {
        double scale = map.Width / EmpireMapPicture.Width;
        return new Point(map.X + (x * scale), map.Y + (y * scale));
    }

    /// <summary>
    /// The objects the game's map draws are shown: the ones in front of the first unused record, of a kind the
    /// game knows. The selected record is shown whatever it is, and every record that holds something on request.
    /// </summary>
    private bool IsShown(EmpireObject item, int firstUnused)
    {
        return item.Index == _selectedObject
            || (item.Index < firstUnused && item.Kind < FirstSkippedKind)
            || (_showAll && !item.IsEmpty);
    }

    /// <summary>The size of the object on the map, or nothing for a size that is no picture.</summary>
    private static Size PictureSize(EmpireObject item)
    {
        if (item.Kind == (int)EmpireObjectKind.Region)
        {
            return new Size(RegionBoxWidth, RegionBoxHeight);
        }

        int width = item.ImageWidth;
        int height = item.ImageHeight;
        return width > 0 && height > 0 && width <= LargestPictureSide && height <= LargestPictureSide ? new Size(width, height) : default;
    }

    private static Point Centre(Rect map, EmpireObject item)
    {
        Size size = PictureSize(item);
        return ToScreen(map, item.X + (size.Width / 2), item.Y + (size.Height / 2));
    }

    private int FindObject(Point position)
    {
        if (_file == null)
        {
            return -1;
        }

        Rect map = GetMapRect();
        if (map.Width <= 0)
        {
            return -1;
        }

        int firstUnused = _file.FirstUnusedObject;
        int best = -1;
        double bestDistance = PickDistance * PickDistance;
        foreach (EmpireObject item in _file.Objects)
        {
            if (!IsShown(item, firstUnused))
            {
                continue;
            }

            Point centre = Centre(map, item);
            double dx = centre.X - position.X;
            double dy = centre.Y - position.Y;
            double distance = (dx * dx) + (dy * dy);
            // Of two objects at the same distance the city wins: its point is the one that is drawn.
            bool closer = distance < bestDistance;
            bool cityAtSameDistance = distance == bestDistance && best >= 0
                && item.Kind == (int)EmpireObjectKind.City && _file.Objects[best].Kind != (int)EmpireObjectKind.City;
            if (closer || cityAtSameDistance)
            {
                best = item.Index;
                bestDistance = distance;
            }
        }

        return best;
    }

    private void DrawRoutes(DrawingContext context, Rect map)
    {
        IReadOnlyList<EmpireRoute> routes = _file!.GetRoutes(_routeSlot);
        for (int i = 1; i < routes.Count; i++)
        {
            if (i != _selectedRoute)
            {
                DrawRoute(context, map, routes[i], routes[i].Kind == EmpireRoute.KindSea ? SeaRoutePen : LandRoutePen, false);
            }
        }

        if (_selectedRoute > 0 && _selectedRoute < routes.Count)
        {
            DrawRoute(context, map, routes[_selectedRoute], SelectedRoutePen, true);
        }
    }

    private static void DrawRoute(DrawingContext context, Rect map, EmpireRoute route, IPen pen, bool withPoints)
    {
        EmpireRoutePoint[] points = route.GetPoints();
        for (int i = 1; i < points.Length; i++)
        {
            context.DrawLine(pen, ToScreen(map, points[i - 1].X, points[i - 1].Y), ToScreen(map, points[i].X, points[i].Y));
        }

        if (!withPoints)
        {
            return;
        }

        foreach (EmpireRoutePoint point in points)
        {
            context.DrawEllipse(ChipTextBrush, CityPen, ToScreen(map, point.X, point.Y), 2.5, 2.5);
        }
    }

    private void DrawObjects(DrawingContext context, Rect map)
    {
        double scale = map.Width / EmpireMapPicture.Width;
        int firstUnused = _file!.FirstUnusedObject;
        IBrush regionBrush = _picture != null ? RegionBrush : RegionPlainBrush;
        double regionSize = Math.Clamp(20 * scale, 9, 15);

        foreach (EmpireObject item in _file.Objects)
        {
            if (IsShown(item, firstUnused) && item.Kind == (int)EmpireObjectKind.Region)
            {
                // The name is larger here than in the game for its place, so it is kept inside the map.
                FormattedText name = Text(item.DisplayName.ToUpperInvariant(), regionSize, regionBrush, RegionTypeface);
                Point centre = Centre(map, item);
                double left = Math.Clamp(centre.X - (name.Width / 2), map.X + 2, Math.Max(map.X + 2, map.Right - name.Width - 2));
                context.DrawText(name, new Point(left, centre.Y - (name.Height / 2)));
            }
        }

        foreach (EmpireObject item in _file.Objects)
        {
            if (!IsShown(item, firstUnused) || item.Kind == (int)EmpireObjectKind.Region)
            {
                continue;
            }

            Point centre = Centre(map, item);
            if (item.Kind == (int)EmpireObjectKind.City)
            {
                IPen pen = EmpireNames.IsTradeCity(item.CityType) ? TradeCityPen : CityPen;
                context.DrawEllipse(CityBrush(item.CityType), pen, centre, CityRadius, CityRadius);
            }
            else
            {
                context.DrawRectangle(OtherObjectBrush, CityPen, new Rect(centre.X - 2.5, centre.Y - 2.5, 5, 5));
            }
        }

        if (scale >= NamesFromScale)
        {
            foreach (EmpireObject item in _file.Objects)
            {
                if (IsShown(item, firstUnused) && item.Kind == (int)EmpireObjectKind.City && item.Index != _selectedObject && item.Index != _hoverObject)
                {
                    DrawName(context, map, item);
                }
            }
        }

        if (_hoverObject >= 0 && _hoverObject != _selectedObject)
        {
            DrawName(context, map, _file.Objects[_hoverObject]);
        }

        if (_selectedObject >= 0)
        {
            EmpireObject selected = _file.Objects[_selectedObject];
            Size size = PictureSize(selected);
            if (size.Width > 0)
            {
                // The frame the game's own editor draws around the selected object.
                bool isRegion = selected.Kind == (int)EmpireObjectKind.Region;
                double width = isRegion ? size.Width : size.Width + (2 * SelectionFrame);
                double height = isRegion ? size.Height : size.Height + (2 * SelectionFrame);
                Point topLeft = ToScreen(map, selected.X - SelectionFrame, selected.Y - SelectionFrame);
                context.DrawRectangle(SelectionBoxPen, new Rect(topLeft, new Size(width * scale, height * scale)));
            }

            if (selected.Kind != (int)EmpireObjectKind.Region)
            {
                context.DrawEllipse(null, SelectionPen, Centre(map, selected), CityRadius + 3, CityRadius + 3);
                DrawName(context, map, selected);
            }
        }
    }

    /// <summary>Writes the name of an object next to it, for a city on the side its name has in the game.</summary>
    private static void DrawName(DrawingContext context, Rect map, EmpireObject item)
    {
        FormattedText name = Text(item.DisplayName, 11, ChipTextBrush, LabelTypeface);
        Point centre = Centre(map, item);
        double gap = CityRadius + 6;
        int side = item.Kind == (int)EmpireObjectKind.City ? item.LabelSide : 2;
        Point origin = side switch
        {
            0 => new Point(centre.X - gap - name.Width, centre.Y - (name.Height / 2)),
            1 => new Point(centre.X - (name.Width / 2), centre.Y - gap - name.Height),
            3 => new Point(centre.X - (name.Width / 2), centre.Y + gap),
            _ => new Point(centre.X + gap, centre.Y - (name.Height / 2))
        };

        // A name that would leave the map is moved back into it.
        double x = Math.Clamp(origin.X, map.X + 3, Math.Max(map.X + 3, map.Right - name.Width - 3));
        double y = Math.Clamp(origin.Y, map.Y + 2, Math.Max(map.Y + 2, map.Bottom - name.Height - 2));
        context.DrawRectangle(ChipBrush, null, new Rect(x - 3, y - 1, name.Width + 6, name.Height + 2), 3, 3);
        context.DrawText(name, new Point(x, y));
    }

    private void DrawSlot(DrawingContext context, Rect map)
    {
        if (_selectedSlot < 0 || _selectedSlot >= _file!.Slots.Count)
        {
            return;
        }

        EmpireSlot slot = _file.Slots[_selectedSlot];
        Point point = ToScreen(map, slot.X, slot.Y);
        context.DrawLine(SlotPen, new Point(point.X - 8, point.Y), new Point(point.X + 8, point.Y));
        context.DrawLine(SlotPen, new Point(point.X, point.Y - 8), new Point(point.X, point.Y + 8));
        context.DrawEllipse(null, SlotPen, point, 4, 4);
    }

    private static IBrush CityBrush(int cityType)
    {
        return cityType switch
        {
            0 => OurCityBrush,
            1 or 2 => PharaohCityBrush,
            3 or 4 => EgyptianCityBrush,
            _ => ForeignCityBrush
        };
    }

    private static FormattedText Text(string text, double size, IBrush brush, Typeface typeface)
    {
        return new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, size, brush);
    }

    private static IBrush Brush(string color)
    {
        return new SolidColorBrush(Color.Parse(color)).ToImmutable();
    }
}
