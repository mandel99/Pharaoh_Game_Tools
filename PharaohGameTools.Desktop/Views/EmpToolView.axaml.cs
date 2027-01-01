using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using PharaohGameTools.Core;
using PharaohGameTools.Desktop.Infrastructure;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text;

namespace PharaohGameTools.Desktop.Views;

/// <summary>One line of the record list. Its cells follow the record while it is edited.</summary>
internal sealed class EmpRow : INotifyPropertyChanged
{
    private static readonly string[] CellNames = { nameof(Cell0), nameof(Cell1), nameof(Cell2), nameof(Cell3), nameof(Cell4), nameof(Cell5), nameof(Cell6) };
    private string[] _cells = new string[CellNames.Length];

    public EmpRow(int index)
    {
        Index = index;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public int Index { get; }
    public object[] SortKeys { get; private set; } = Array.Empty<object>();
    public string Cell0 => _cells[0];
    public string Cell1 => _cells[1];
    public string Cell2 => _cells[2];
    public string Cell3 => _cells[3];
    public string Cell4 => _cells[4];
    public string Cell5 => _cells[5];
    public string Cell6 => _cells[6];

    public void Set(string[] cells, object[] sortKeys)
    {
        _cells = cells;
        SortKeys = sortKeys;
        foreach (string name in CellNames)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}

public partial class EmpToolView : UserControl
{
    private enum RecordView
    {
        Objects,
        Routes,
        Slots
    }

    private sealed record ChoiceItem(int Value, string Text)
    {
        public override string ToString() => Text;
    }

    private sealed class TradeRow
    {
        public required int Resource { get; init; }
        public required CheckBox Sells { get; init; }
        public required CheckBox Buys { get; init; }
        public ComboBox? Demand { get; init; }
    }

    private const double DefaultListPaneRatio = 1.6;
    private const double DefaultMapPaneRatio = 1.25;
    private const double DefaultEditorPaneRatio = 1.25;
    private const double WheelStep = 48;
    // What the objects of the game's own file hold in their in-use byte.
    private const int InUseMarker = 2;

    private static readonly FileFilter EmpFilter = new("Pharaoh empire files", ".emp");

    private static readonly string[][] HeaderTexts =
    {
        new[] { "#", "Kind", "Name", "Type", "X", "Y", "State" },
        new[] { "#", "Kind", "Status", "Length", "Pts", "Step", "State" },
        new[] { "#", "View X", "View Y", "Flag", string.Empty, string.Empty, "State" }
    };

    private static readonly IReadOnlyList<ChoiceItem> KindChoices = Choices(EmpireNames.Kinds);
    private static readonly IReadOnlyList<ChoiceItem> CityChoices = Choices(EmpireNames.Cities);
    private static readonly IReadOnlyList<ChoiceItem> RegionChoices = Choices(EmpireNames.Regions);
    private static readonly IReadOnlyList<ChoiceItem> CityTypeChoices = Choices(EmpireNames.CityTypes);
    private static readonly IReadOnlyList<ChoiceItem> LabelSideChoices = Choices(EmpireNames.LabelSides);
    private static readonly IReadOnlyList<ChoiceItem> DemandChoices = Choices(EmpireNames.DemandLevels);
    private static readonly IReadOnlyList<ChoiceItem> RouteKindChoices = new[]
    {
        new ChoiceItem(EmpireRoute.KindLand, "Land"),
        new ChoiceItem(EmpireRoute.KindSea, "Sea")
    };

    private readonly ObservableCollection<EmpRow> _rows = new();
    private readonly List<Action> _objectLoaders = new();
    private readonly List<Action> _routeLoaders = new();
    private readonly List<Action> _slotLoaders = new();
    private readonly List<Control> _cityEditors = new();
    private readonly List<Control> _routeEditors = new();
    private readonly List<TradeRow> _tradeRows = new();
    private readonly bool _ready;

    private EmpireFile? _file;
    private RecordView _view = RecordView.Objects;
    private int _routeSlot;
    private int _sortColumn;
    private bool _sortDescending;
    private bool _loading;
    private bool _refreshing;
    private bool _reloadAfterEdit;
    private bool _relistAfterEdit;
    private bool _layoutTouched;
    private int _pictureRequest;
    private WriteableBitmap? _picture;
    private string? _pictureSource;
    private string? _pictureProblem;

    private StackPanel _objectPanel = null!;
    private StackPanel _routePanel = null!;
    private StackPanel _slotPanel = null!;
    private ComboBox _nameComboBox = null!;
    private TextBlock _tradeSummaryTextBlock = null!;
    private TextBlock _routeStatusTextBlock = null!;
    private TextBlock _routeInfoTextBlock = null!;
    private TextBox _routePointsTextBox = null!;
    private NumericUpDown _routeStepBox = null!;

    public EmpToolView()
    {
        InitializeComponent();
        RecordsListBox.ItemsSource = _rows;
        RouteSlotComboBox.ItemsSource = Enumerable.Range(0, EmpireFile.SlotCount).Select(static x => x.ToString(CultureInfo.InvariantCulture)).ToArray();
        RouteSlotComboBox.SelectedIndex = 0;
        BuildObjectEditor();
        BuildRouteEditor();
        BuildSlotEditor();
        EditorScrollViewer.AddHandler(PointerWheelChangedEvent, EditorScrollViewer_PointerWheelChanged, RoutingStrategies.Tunnel);
        MapControl.ObjectPicked += MapControl_ObjectPicked;
        StatusBanner.Set(StatusSeverity.Informational, "Ready", "Open an EMP file to inspect and edit the Kingdom Map.");
        _ready = true;
        UpdateHeaders();
        LoadEditor();
        UpdateCommandState();
    }

    // Named columns are not generated as fields, so they are looked up by position.
    private ColumnDefinition ListPaneColumn => PanelsGrid.ColumnDefinitions[0];
    private ColumnDefinition MapPaneColumn => PanelsGrid.ColumnDefinitions[2];
    private ColumnDefinition EditorPaneColumn => PanelsGrid.ColumnDefinitions[4];

    private int SelectedIndex => (RecordsListBox.SelectedItem as EmpRow)?.Index ?? -1;

    private bool ShowAll => ShowAllCheckBox.IsChecked == true;

    private EmpireObject? CurrentObject
    {
        get
        {
            int index = SelectedIndex;
            return _file != null && _view == RecordView.Objects && index >= 0 && index < _file.Objects.Count ? _file.Objects[index] : null;
        }
    }

    private EmpireRoute? CurrentRoute
    {
        get
        {
            if (_file == null || _view != RecordView.Routes)
            {
                return null;
            }

            IReadOnlyList<EmpireRoute> routes = _file.GetRoutes(_routeSlot);
            int index = SelectedIndex;
            return index >= 0 && index < routes.Count ? routes[index] : null;
        }
    }

    private EmpireSlot? CurrentSlot
    {
        get
        {
            int index = SelectedIndex;
            return _file != null && _view == RecordView.Slots && index >= 0 && index < _file.Slots.Count ? _file.Slots[index] : null;
        }
    }

    internal EmpToolLayoutSettings CaptureLayout()
    {
        return new EmpToolLayoutSettings
        {
            HasSavedLayout = _layoutTouched && ListPaneColumn.ActualWidth > 0,
            ListPaneRatio = ListPaneColumn.ActualWidth,
            MapPaneRatio = MapPaneColumn.ActualWidth,
            EditorPaneRatio = EditorPaneColumn.ActualWidth
        };
    }

    internal void ApplyLayout(EmpToolLayoutSettings? settings)
    {
        if (settings == null || !settings.HasSavedLayout)
        {
            return;
        }

        _layoutTouched = true;
        ListPaneColumn.Width = Star(settings.ListPaneRatio, DefaultListPaneRatio);
        MapPaneColumn.Width = Star(settings.MapPaneRatio, DefaultMapPaneRatio);
        EditorPaneColumn.Width = Star(settings.EditorPaneRatio, DefaultEditorPaneRatio);
    }

    private static GridLength Star(double value, double fallback)
    {
        return new GridLength(value > 0 && double.IsFinite(value) ? value : fallback, GridUnitType.Star);
    }

    public async Task PromptOpenAsync()
    {
        if (HasUnsavedChanges())
        {
            DialogResult answer = await Dialogs.AskAsync(
                this,
                "Open EMP",
                "The open empire file has changes that are not saved. Open another file and discard them?",
                "Discard Changes");
            if (answer != DialogResult.Primary)
            {
                return;
            }
        }

        string? path = await FilePickers.OpenFileAsync(this, "Open EMP", EmpFilter);
        if (path != null)
        {
            await OpenEmpFileAsync(path);
        }
    }

    public async Task PromptSaveAsync()
    {
        if (_file == null)
        {
            await Dialogs.ShowMessageAsync(this, "Save EMP", "Open an EMP file first.");
            return;
        }

        string suggestedName = string.IsNullOrEmpty(_file.SourcePath) ? "Pharaoh2.emp" : Path.GetFileName(_file.SourcePath);
        string? path = await FilePickers.SaveFileAsync(this, "Save EMP", suggestedName, EmpFilter);
        if (path != null)
        {
            await SaveEmpFileAsync(path);
        }
    }

    private async Task SaveEmpFileAsync(string path)
    {
        if (_file == null)
        {
            return;
        }

        bool replaceReadOnly = false;
        if (EmpireFile.IsReadOnly(path))
        {
            DialogResult answer = await Dialogs.AskAsync(
                this,
                "Read-only File",
                Path.GetFileName(path) + " is read-only, which is how the game installs its empire file."
                    + Environment.NewLine + Environment.NewLine
                    + "Replace it with the edited file? The file stays read-only. This cannot be undone, so keep a copy of the original.",
                "Replace");
            if (answer != DialogResult.Primary)
            {
                return;
            }

            replaceReadOnly = true;
        }

        EmpireFile file = _file;
        string? folderBefore = Path.GetDirectoryName(file.SourcePath);
        try
        {
            SetBusy("Saving EMP...", "Writing the empire file...");
            // Nothing is edited while the bytes are written.
            IsEnabled = false;
            try
            {
                await Task.Run(() => file.Save(path, replaceReadOnly));
            }
            finally
            {
                IsEnabled = true;
            }

            RefreshList();
            UpdateFileInfo();
            SetReady("Saved: " + path);
            if (!string.Equals(folderBefore, Path.GetDirectoryName(path), StringComparison.OrdinalIgnoreCase))
            {
                await LoadPictureAsync(path);
            }
        }
        catch (Exception ex)
        {
            SetError("Save failed.");
            await Dialogs.ShowMessageAsync(this, "Save EMP Failed", ex.Message);
        }
    }

    public bool HasUnsavedChanges()
    {
        return _file != null && _file.IsModified;
    }

    private async void OpenButton_Click(object? sender, RoutedEventArgs e) => await PromptOpenAsync();

    private async void SaveButton_Click(object? sender, RoutedEventArgs e) => await PromptSaveAsync();

    private void RevertButton_Click(object? sender, RoutedEventArgs e)
    {
        CurrentObject?.Revert();
        CurrentRoute?.Revert();
        CurrentSlot?.Revert();
        LoadEditor();
        AfterRecordChanged();
    }

    private async void RevertAllButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_file == null || !_file.IsModified)
        {
            return;
        }

        DialogResult answer = await Dialogs.AskAsync(
            this,
            "Revert All",
            "Discard every change made since the file was opened or last saved?",
            "Revert All");
        if (answer != DialogResult.Primary)
        {
            return;
        }

        _file.RevertAll();
        RefreshList();
        UpdateFileInfo();
        UpdateStatus();
    }

    private void ViewComboBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_ready)
        {
            return;
        }

        _view = ViewComboBox.SelectedIndex switch
        {
            1 => RecordView.Routes,
            2 => RecordView.Slots,
            _ => RecordView.Objects
        };
        _sortColumn = 0;
        _sortDescending = false;
        UpdateHeaders();
        RefreshList(-1);
    }

    private void RouteSlotComboBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_ready)
        {
            return;
        }

        _routeSlot = Math.Clamp(RouteSlotComboBox.SelectedIndex, 0, EmpireFile.SlotCount - 1);
        if (_view == RecordView.Routes)
        {
            RefreshList(-1);
        }
        else
        {
            PushSelectionToMap();
        }

        UpdateFileInfo();
    }

    private void ShowAllCheckBox_IsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (!_ready)
        {
            return;
        }

        if (_view == RecordView.Objects)
        {
            RefreshList();
        }
        else
        {
            PushSelectionToMap();
        }
    }

    private void RecordsListBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_refreshing)
        {
            return;
        }

        LoadEditor();
        PushSelectionToMap();
        UpdateCommandState();
    }

    private void SortHeader_Tapped(object? sender, TappedEventArgs e)
    {
        if (sender is not TextBlock { Tag: string tag } || !int.TryParse(tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out int column))
        {
            return;
        }

        _sortDescending = column == _sortColumn && !_sortDescending;
        _sortColumn = column;
        UpdateHeaders();
        RefreshList();
    }

    private void Splitter_DragCompleted(object? sender, VectorEventArgs e)
    {
        _layoutTouched = true;
    }

    private void MapControl_ObjectPicked(object? sender, int index)
    {
        if (_file == null)
        {
            return;
        }

        if (_view != RecordView.Objects)
        {
            ViewComboBox.SelectedIndex = 0;
        }

        SelectRow(index);
    }

    /// <summary>The wheel scrolls the panel; it never changes the field that happens to be under the pointer.</summary>
    private void EditorScrollViewer_PointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        double limit = Math.Max(0, EditorScrollViewer.Extent.Height - EditorScrollViewer.Viewport.Height);
        double y = Math.Clamp(EditorScrollViewer.Offset.Y - (e.Delta.Y * WheelStep), 0, limit);
        EditorScrollViewer.Offset = new Vector(EditorScrollViewer.Offset.X, y);
        e.Handled = true;
    }

    private async Task OpenEmpFileAsync(string fileName)
    {
        try
        {
            SetBusy("Loading EMP...", "Reading the empire file...");
            EmpireFile file = await Task.Run(() => EmpireFile.Load(fileName));
            _file = file;
            _pictureRequest++;
            WriteableBitmap? oldPicture = _picture;
            _picture = null;
            _pictureSource = null;
            _pictureProblem = null;
            MapControl.Show(_file, null);
            oldPicture?.Dispose();
            RefreshList(-1);
            UpdateFileInfo();
            SetReady("Loaded: " + Path.GetFileName(fileName));
            await LoadPictureAsync(fileName);
        }
        catch (Exception ex)
        {
            _file = null;
            MapControl.Show(null, null);
            RefreshList(-1);
            UpdateFileInfo();
            SetError("EMP load failed.");
            await Dialogs.ShowMessageAsync(this, "EMP Tool", ex.Message);
        }
    }

    /// <summary>Looks for the game's picture of the Kingdom Map near the file. The map is drawn without it when there is none.</summary>
    private async Task LoadPictureAsync(string empirePath)
    {
        int request = ++_pictureRequest;
        WriteableBitmap? bitmap = null;
        string? source = null;
        string? problem = null;
        try
        {
            (SgPixels? pixels, string? library) = await Task.Run(() =>
            {
                string? found = EmpireMapPicture.FindLibrary(empirePath);
                return (found == null ? null : EmpireMapPicture.Load(found), found);
            });
            if (request != _pictureRequest)
            {
                return;
            }

            if (pixels != null)
            {
                bitmap = BitmapInterop.ToBitmap(pixels.Argb, pixels.Width, pixels.Height);
                source = library;
            }
        }
        catch (Exception ex)
        {
            if (request != _pictureRequest)
            {
                return;
            }

            // The picture only helps to find the cities; the file is shown without it.
            problem = ex.Message;
        }

        WriteableBitmap? old = _picture;
        _picture = bitmap;
        _pictureSource = source;
        _pictureProblem = problem;
        MapControl.Show(_file, _picture);
        old?.Dispose();
        PushSelectionToMap();
    }

    /// <summary>
    /// The records the list shows. Of the objects these are the ones in front of the first unused record, which are
    /// the ones the game's map goes through, unless all 200 are asked for. The selected record always stays listed.
    /// </summary>
    private IEnumerable<int> ListedIndexes(int keep)
    {
        if (_file == null)
        {
            return Array.Empty<int>();
        }

        switch (_view)
        {
            case RecordView.Routes:
                return Enumerable.Range(0, _file.GetRoutes(_routeSlot).Count);
            case RecordView.Slots:
                return Enumerable.Range(0, _file.Slots.Count);
            default:
                int listed = ShowAll ? _file.Objects.Count : _file.FirstUnusedObject;
                IEnumerable<int> indexes = Enumerable.Range(0, listed);
                return keep >= listed && keep < _file.Objects.Count ? indexes.Append(keep) : indexes;
        }
    }

    private void RefreshList(int? select = null)
    {
        int keep = select ?? SelectedIndex;
        _refreshing = true;
        try
        {
            _rows.Clear();
            var rows = new List<EmpRow>();
            foreach (int index in ListedIndexes(keep))
            {
                var row = new EmpRow(index);
                FillRow(row);
                rows.Add(row);
            }

            IOrderedEnumerable<EmpRow> ordered = _sortDescending
                ? rows.OrderByDescending(x => x.SortKeys[_sortColumn], KeyComparer.Instance)
                : rows.OrderBy(x => x.SortKeys[_sortColumn], KeyComparer.Instance);
            foreach (EmpRow row in ordered.ThenBy(static x => x.Index))
            {
                _rows.Add(row);
            }

            EmpRow? selected = keep >= 0 ? _rows.FirstOrDefault(x => x.Index == keep) : null;
            RecordsListBox.SelectedItem = selected;
            if (selected != null)
            {
                RecordsListBox.ScrollIntoView(selected);
            }
        }
        finally
        {
            _refreshing = false;
        }

        LoadEditor();
        PushSelectionToMap();
        UpdateCommandState();
    }

    private void SelectRow(int index)
    {
        EmpRow? row = _rows.FirstOrDefault(x => x.Index == index);
        if (row != null)
        {
            RecordsListBox.SelectedItem = row;
            RecordsListBox.ScrollIntoView(row);
        }
    }

    private void FillRow(EmpRow row)
    {
        if (_file == null)
        {
            return;
        }

        switch (_view)
        {
            case RecordView.Routes:
                FillRouteRow(row, _file.GetRoutes(_routeSlot)[row.Index]);
                break;
            case RecordView.Slots:
                EmpireSlot slot = _file.Slots[row.Index];
                row.Set(
                    new[] { Number(slot.Index), Number(slot.X), Number(slot.Y), Number(slot.Flag), string.Empty, string.Empty, State(slot.IsModified, true) },
                    new object[] { slot.Index, slot.X, slot.Y, slot.Flag, 0, 0, State(slot.IsModified, true) });
                break;
            default:
                FillObjectRow(row, _file.Objects[row.Index], _file.FirstUnusedObject);
                break;
        }
    }

    private static void FillObjectRow(EmpRow row, EmpireObject item, int firstUnused)
    {
        bool isCity = item.Kind == (int)EmpireObjectKind.City;
        bool isNamed = isCity || item.Kind == (int)EmpireObjectKind.Region;
        string kind = EmpireNames.Kind(item.Kind);
        string name = isNamed ? item.DisplayName : "-";
        string type = isCity ? EmpireNames.CityType(item.CityType) : "-";
        // A record in use behind the first unused one is never reached by the game's map.
        string state = item.InUse != 0 && item.Index > firstUnused && !item.IsModified ? "Unreached" : State(item.IsModified, item.InUse != 0);
        row.Set(
            new[] { Number(item.Index), kind, name, type, Number(item.X), Number(item.Y), state },
            new object[] { item.Index, kind, name, type, item.X, item.Y, state });
    }

    private static void FillRouteRow(EmpRow row, EmpireRoute route)
    {
        bool kept = route.IsKeptByGame;
        int points = route.GetPoints().Length;
        int length = route.GetLength();
        string kind = kept ? EmpireNames.RouteKind(route.Kind) : "-";
        string status = RouteStatus(route);
        string state = State(route.IsModified, true);
        row.Set(
            new[] { Number(route.Index), kind, status, kept ? Number(length) : "-", kept ? Number(points) : "-", kept ? Number(route.Step) : "-", state },
            new object[] { route.Index, kind, status, kept ? length : -1, kept ? points : -1, kept ? route.Step : -1, state });
    }

    private static string RouteStatus(EmpireRoute route)
    {
        if (!route.IsKeptByGame)
        {
            return route.IsBlank ? "Blank" : "Not a route";
        }

        if (route.Index == 0)
        {
            return "Emptied by the game";
        }

        return route.PointCount == 0 ? "Empty route" : "Route";
    }

    private static string State(bool modified, bool inUse)
    {
        return modified ? "Unsaved" : inUse ? "Original" : "Unused";
    }

    private static string Number(int value)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }

    private void UpdateHeaders()
    {
        TextBlock[] headers = { Header0, Header1, Header2, Header3, Header4, Header5, Header6 };
        string[] texts = HeaderTexts[(int)_view];
        for (int i = 0; i < headers.Length; i++)
        {
            bool active = i == _sortColumn && texts[i].Length > 0;
            headers[i].Text = active ? $"{texts[i]} {(_sortDescending ? "\u25BC" : "\u25B2")}" : texts[i];
            headers[i].IsHitTestVisible = texts[i].Length > 0;
        }
    }

    private void PushSelectionToMap()
    {
        int index = SelectedIndex;
        MapControl.SetSelection(
            _view == RecordView.Objects ? index : -1,
            _routeSlot,
            _view == RecordView.Routes ? index : -1,
            _view == RecordView.Slots ? index : -1,
            ShowAll);
        UpdateMapCaption();
    }

    private void UpdateMapCaption()
    {
        if (_file == null)
        {
            MapCaptionTextBlock.Text = "Kingdom Map";
            return;
        }

        string picture = _pictureSource != null
            ? "Picture from " + Path.GetFileName(_pictureSource) + "."
            : _pictureProblem != null
                ? "The Kingdom Map picture could not be read: " + _pictureProblem
                : "No Empire.sg3 near this file, so the map is drawn without the game's picture.";
        MapCaptionTextBlock.Text = $"Routes of slot {_routeSlot}. {picture}";
    }

    private void UpdateFileInfo()
    {
        if (_file == null)
        {
            FileInfoTextBlock.Text = "Open an empire file.";
            return;
        }

        int cities = 0;
        int regions = 0;
        int others = 0;
        int unreached = 0;
        int firstUnused = _file.FirstUnusedObject;
        foreach (EmpireObject item in _file.Objects)
        {
            if (item.Index >= firstUnused)
            {
                unreached += item.InUse != 0 ? 1 : 0;
                continue;
            }

            if (item.Kind == (int)EmpireObjectKind.City)
            {
                cities++;
            }
            else if (item.Kind == (int)EmpireObjectKind.Region)
            {
                regions++;
            }
            else
            {
                others++;
            }
        }

        var text = new StringBuilder();
        text.Append(string.IsNullOrEmpty(_file.SourcePath) ? "Empire file" : Path.GetFileName(_file.SourcePath));
        text.Append(" \u00B7 ").Append(_file.Length.ToString("N0", CultureInfo.InvariantCulture)).Append(" bytes");
        if (!string.IsNullOrEmpty(_file.SourcePath) && EmpireFile.IsReadOnly(_file.SourcePath))
        {
            text.Append(" \u00B7 read-only");
        }

        text.Append(" \u00B7 ").Append(Count(cities, "city", "cities")).Append(", ").Append(Count(regions, "region", "regions"));
        if (others > 0)
        {
            text.Append(" and ").Append(Count(others, "other object", "other objects"));
        }

        if (unreached > 0)
        {
            text.Append(" (").Append(Count(unreached, "more record", "more records")).Append(" in use behind the first unused one)");
        }
        IReadOnlyList<EmpireRoute> routes = _file.GetRoutes(_routeSlot);
        text.Append(" \u00B7 ");
        if (routes.Count == 0)
        {
            text.Append($"the file ends before the routes of slot {_routeSlot}");
        }
        else
        {
            // The game never uses route 0.
            int kept = routes.Count(static x => x.Index > 0 && x.IsKeptByGame);
            text.Append($"slot {_routeSlot}: the game keeps {kept} of {routes.Count - 1} route records");
        }

        FileInfoTextBlock.Text = text.ToString();
    }

    private static string Count(int count, string one, string many)
    {
        return count.ToString(CultureInfo.InvariantCulture) + " " + (count == 1 ? one : many);
    }

    private void UpdateCommandState()
    {
        bool hasFile = _file != null;
        SaveButton.IsEnabled = hasFile;
        RevertAllButton.IsEnabled = hasFile && _file!.IsModified;
        RevertButton.IsEnabled = (CurrentObject?.IsModified ?? false) || (CurrentRoute?.IsModified ?? false) || (CurrentSlot?.IsModified ?? false);
    }

    private void UpdateStatus()
    {
        if (_file == null)
        {
            return;
        }

        if (_file.IsModified)
        {
            StatusBanner.Set(StatusSeverity.Warning, "Unsaved changes", "The empire file has changes that are not saved.");
        }
        else
        {
            SetReady("Loaded: " + (string.IsNullOrEmpty(_file.SourcePath) ? "empire file" : Path.GetFileName(_file.SourcePath)));
        }
    }

    /// <summary>Follows an edit of the selected record: its line in the list, the texts of the editor, the map and the state.</summary>
    private void AfterRecordChanged()
    {
        if (RecordsListBox.SelectedItem is EmpRow row)
        {
            FillRow(row);
        }

        UpdateEditorTexts();
        MapControl.Refresh();
        UpdateFileInfo();
        UpdateStatus();
        UpdateCommandState();
        if (_relistAfterEdit)
        {
            // Which records the game's map reaches follows the first unused one, so the list is made again.
            _relistAfterEdit = false;
            _reloadAfterEdit = false;
            Dispatcher.UIThread.Post(() => RefreshList());
        }
        else if (_reloadAfterEdit)
        {
            // The kind decides which names and fields an object has; they are set up again once this edit is done.
            _reloadAfterEdit = false;
            Dispatcher.UIThread.Post(LoadEditor);
        }
    }

    private void LoadEditor()
    {
        EmpireObject? item = CurrentObject;
        EmpireRoute? route = CurrentRoute;
        EmpireSlot? slot = CurrentSlot;
        _objectPanel.IsVisible = item != null;
        _routePanel.IsVisible = route != null;
        _slotPanel.IsVisible = slot != null;

        _loading = true;
        try
        {
            if (item != null)
            {
                bool isCity = item.Kind == (int)EmpireObjectKind.City;
                foreach (Action load in _objectLoaders)
                {
                    load();
                }

                _nameComboBox.IsEnabled = isCity || item.Kind == (int)EmpireObjectKind.Region;
                foreach (Control editor in _cityEditors)
                {
                    editor.IsEnabled = isCity;
                }
            }

            if (route != null)
            {
                foreach (Action load in _routeLoaders)
                {
                    load();
                }

                bool kept = route.IsKeptByGame;
                foreach (Control editor in _routeEditors)
                {
                    editor.IsEnabled = kept;
                }
            }

            if (slot != null)
            {
                foreach (Action load in _slotLoaders)
                {
                    load();
                }
            }
        }
        finally
        {
            _loading = false;
        }

        UpdateEditorTexts();
    }

    private void UpdateEditorTexts()
    {
        EmpireObject? item = CurrentObject;
        EmpireRoute? route = CurrentRoute;
        EmpireSlot? slot = CurrentSlot;
        if (item != null)
        {
            EditorTitleTextBlock.Text = $"Object {item.Index} \u00B7 {item.DisplayName}";
            int firstUnused = _file!.FirstUnusedObject;
            string reach = item.InUse == 0
                ? string.Empty
                : item.Index > firstUnused
                    ? $" The game's map stops at the first unused record ({firstUnused}), so it does not reach this one."
                    : item.Kind > (int)EmpireObjectKind.InvasionPoint
                        ? " The game's map skips objects of this kind."
                        : string.Empty;
            EditorNoteTextBlock.Text = $"Record of {EmpireFile.ObjectSize} bytes at offset {item.Offset} (0x{item.Offset:X}).{reach}";
            _tradeSummaryTextBlock.Text =
                $"Sells {item.GetSells().Length} of {EmpireObject.SellSlots}, buys {item.GetBuys().Length} of {EmpireObject.BuySlots}. "
                + "Demand per year: low 15, medium 25, high 40 (1500, 2500 and 4000 for goods counted in units).";
        }
        else if (route != null)
        {
            EditorTitleTextBlock.Text = $"Route {route.Index} of slot {route.Slot}";
            EditorNoteTextBlock.Text = $"Record of {EmpireFile.RouteSize} bytes at offset {route.Offset} (0x{route.Offset:X}).";
            bool kept = route.IsKeptByGame;
            _routeStatusTextBlock.Text = !kept
                ? "These bytes are not a stored route: when the game loads the routes of this slot, it empties this record. Make Empty Route writes the same empty route, which can then be edited."
                : route.Index == 0
                    ? "The game keeps route 0 empty: its points are thrown away when the routes are loaded."
                    : "The game keeps this record as a route.";
            _routeInfoTextBlock.Text = kept
                ? $"{Count(route.PointCount, "point", "points")}, length {route.GetLength()}. Ends at objects {route.FirstObject} and {route.LastObject}; the game finds them again when it loads the routes."
                : string.Empty;
        }
        else if (slot != null)
        {
            EditorTitleTextBlock.Text = $"Map slot {slot.Index}";
            EditorNoteTextBlock.Text =
                $"Header of {EmpireFile.SlotSize} bytes at offset {slot.Offset} (0x{slot.Offset:X}). In Caesar 3, where this file format comes from, X and Y are where the view of the map starts.";
        }
        else
        {
            EditorTitleTextBlock.Text = _view switch
            {
                RecordView.Routes => "Route",
                RecordView.Slots => "Map slot",
                _ => "Object"
            };
            EditorNoteTextBlock.Text = _file == null
                ? "Open an empire file."
                : _view == RecordView.Routes && _file.GetRoutes(_routeSlot).Count == 0
                    ? $"The file ends before the routes of slot {_routeSlot}."
                    : "Select a record in the list, or click a city on the map, to edit it.";
        }
    }

    private void BuildObjectEditor()
    {
        _objectPanel = new StackPanel { Spacing = 8 };
        EmpireObject? Current() => CurrentObject;

        Grid form = NewForm();
        AddChoice(form, _objectLoaders, "Kind", Current, static _ => KindChoices, static x => x.Kind, (x, value) =>
        {
            x.Kind = value;
            _reloadAfterEdit = true;
        });
        AddCheck(form, _objectLoaders, "Record", "In use", Current, static x => x.InUse != 0, (x, value) =>
        {
            x.InUse = value ? InUseMarker : 0;
            _relistAfterEdit = true;
        });
        _nameComboBox = AddChoice(form, _objectLoaders, "Name", Current, NameChoices, static x => x.NameId, static (x, value) => x.NameId = value);
        AddNumber(form, _objectLoaders, "X", short.MinValue, short.MaxValue, Current, static x => x.X, static (x, value) => x.X = value);
        AddNumber(form, _objectLoaders, "Y", short.MinValue, short.MaxValue, Current, static x => x.Y, static (x, value) => x.Y = value);
        _cityEditors.Add(AddChoice(form, _objectLoaders, "City type", Current, static _ => CityTypeChoices, static x => x.CityType, static (x, value) => x.CityType = value));
        _cityEditors.Add(AddChoice(form, _objectLoaders, "Name side", Current, static _ => LabelSideChoices, static x => x.LabelSide, static (x, value) => x.LabelSide = value));
        _cityEditors.Add(AddNumber(form, _objectLoaders, "Route number", 0, byte.MaxValue, Current, static x => x.RouteId, static (x, value) => x.RouteId = value, "The game uses the route numbers 1 to 19."));
        _cityEditors.Add(AddNumber(form, _objectLoaders, "Route cost", short.MinValue, short.MaxValue, Current, static x => x.Cost, static (x, value) => x.Cost = value, "What it costs to open the trade route."));
        _cityEditors.Add(AddCheck(form, _objectLoaders, "Trade route", "Open", Current, static x => x.IsOpen != 0, static (x, value) => x.IsOpen = value ? 1 : 0));
        _objectPanel.Children.Add(form);

        var tradePanel = new StackPanel { Spacing = 4 };
        tradePanel.Children.Add(new TextBlock { Text = "Trade", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 4, 0, 0) });
        _tradeSummaryTextBlock = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.75 };
        tradePanel.Children.Add(_tradeSummaryTextBlock);
        tradePanel.Children.Add(BuildTradeGrid());
        _cityEditors.Add(tradePanel);
        _objectPanel.Children.Add(tradePanel);

        Grid more = NewForm();
        AddNumber(more, _objectLoaders, "Picture id", 0, ushort.MaxValue, Current, static x => x.ImageId, static (x, value) => x.ImageId = value, "The game sets the picture of a city again when it loads the map.");
        AddNumber(more, _objectLoaders, "Picture width", short.MinValue, short.MaxValue, Current, static x => x.ImageWidth, static (x, value) => x.ImageWidth = value);
        AddNumber(more, _objectLoaders, "Picture height", short.MinValue, short.MaxValue, Current, static x => x.ImageHeight, static (x, value) => x.ImageHeight = value);
        AddNumber(more, _objectLoaders, "Graphic number", 0, ushort.MaxValue, Current, static x => x.ImageOffset, static (x, value) => x.ImageOffset = value, "Which of the simple graphics a graphic object shows.");
        AddNumber(more, _objectLoaders, "Second X", short.MinValue, short.MaxValue, Current, static x => x.SecondX, static (x, value) => x.SecondX = value);
        AddNumber(more, _objectLoaders, "Second Y", short.MinValue, short.MaxValue, Current, static x => x.SecondY, static (x, value) => x.SecondY = value);
        AddNumber(more, _objectLoaders, "Animation frame", 0, byte.MaxValue, Current, static x => x.AnimationFrame, static (x, value) => x.AnimationFrame = value);
        AddNumber(more, _objectLoaders, "Invasion path", 0, byte.MaxValue, Current, static x => x.InvasionPathId, static (x, value) => x.InvasionPathId = value);
        AddNumber(more, _objectLoaders, "Invasion years", 0, byte.MaxValue, Current, static x => x.InvasionYears, static (x, value) => x.InvasionYears = value);
        _objectPanel.Children.Add(new Expander { Header = "More fields", HorizontalAlignment = HorizontalAlignment.Stretch, Content = more });

        EditorHost.Children.Add(_objectPanel);
    }

    private static IReadOnlyList<ChoiceItem> NameChoices(EmpireObject item)
    {
        return item.Kind switch
        {
            (int)EmpireObjectKind.City => CityChoices,
            (int)EmpireObjectKind.Region => RegionChoices,
            _ => Array.Empty<ChoiceItem>()
        };
    }

    private Grid BuildTradeGrid()
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto") };
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        string[] titles = { "Resource", "Sells", "Buys", "Demand" };
        for (int column = 0; column < titles.Length; column++)
        {
            var title = new TextBlock { Text = titles[column], Opacity = 0.75, Margin = new Thickness(column == 0 ? 0 : 6, 2, 6, 2) };
            Grid.SetColumn(title, column);
            grid.Children.Add(title);
        }

        for (int resource = 1; resource < MissionInfo.ResourceCount; resource++)
        {
            int row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var name = new TextBlock { Text = MissionInfo.GetResourceName(resource), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var sells = new CheckBox { Margin = new Thickness(6, 0), HorizontalAlignment = HorizontalAlignment.Center, MinWidth = 0 };
            var buys = new CheckBox { Margin = new Thickness(6, 0), HorizontalAlignment = HorizontalAlignment.Center, MinWidth = 0 };
            Control demand;
            ComboBox? demandBox = null;
            if (EmpireObject.HasDemandLevel(resource))
            {
                demandBox = new ComboBox { ItemsSource = DemandChoices, MinWidth = 96, Margin = new Thickness(0, 1) };
                demand = demandBox;
            }
            else
            {
                demand = new TextBlock { Text = "Medium", Opacity = 0.75, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
                ToolTip.SetTip(demand, "The record has no place for the demand of this resource; the game gives it medium demand.");
            }

            Control[] cells = { name, sells, buys, demand };
            for (int column = 0; column < cells.Length; column++)
            {
                Grid.SetRow(cells[column], row);
                Grid.SetColumn(cells[column], column);
                grid.Children.Add(cells[column]);
            }

            var tradeRow = new TradeRow { Resource = resource, Sells = sells, Buys = buys, Demand = demandBox };
            _tradeRows.Add(tradeRow);
            sells.IsCheckedChanged += (_, _) => OnTradeListChanged(tradeRow, true);
            buys.IsCheckedChanged += (_, _) => OnTradeListChanged(tradeRow, false);
            if (demandBox != null)
            {
                demandBox.SelectionChanged += (_, _) => OnDemandChanged(tradeRow);
            }
        }

        _objectLoaders.Add(() =>
        {
            EmpireObject? item = CurrentObject;
            if (item == null)
            {
                return;
            }

            int[] sold = item.GetSells();
            int[] bought = item.GetBuys();
            foreach (TradeRow tradeRow in _tradeRows)
            {
                tradeRow.Sells.IsChecked = Array.IndexOf(sold, tradeRow.Resource) >= 0;
                tradeRow.Buys.IsChecked = Array.IndexOf(bought, tradeRow.Resource) >= 0;
                if (tradeRow.Demand != null)
                {
                    tradeRow.Demand.SelectedItem = DemandChoices[item.GetDemand(tradeRow.Resource)];
                }
            }
        });
        return grid;
    }

    private void OnTradeListChanged(TradeRow row, bool sellList)
    {
        EmpireObject? item = CurrentObject;
        if (_loading || item == null)
        {
            return;
        }

        CheckBox box = sellList ? row.Sells : row.Buys;
        bool wanted = box.IsChecked == true;
        bool listed = sellList ? item.Sells(row.Resource) : item.Buys(row.Resource);
        if (listed == wanted)
        {
            return;
        }

        bool done = sellList ? item.SetSells(row.Resource, wanted) : item.SetBuys(row.Resource, wanted);
        if (!done)
        {
            _loading = true;
            box.IsChecked = false;
            _loading = false;
            StatusBanner.Set(
                StatusSeverity.Warning,
                "List full",
                sellList
                    ? $"A city sells at most {EmpireObject.SellSlots} resources. Take one out first."
                    : $"A city buys at most {EmpireObject.BuySlots} resources. Take one out first.");
            return;
        }

        AfterRecordChanged();
    }

    private void OnDemandChanged(TradeRow row)
    {
        EmpireObject? item = CurrentObject;
        if (_loading || item == null || row.Demand?.SelectedItem is not ChoiceItem level || item.GetDemand(row.Resource) == level.Value)
        {
            return;
        }

        item.SetDemand(row.Resource, level.Value);
        AfterRecordChanged();
    }

    private void BuildRouteEditor()
    {
        _routePanel = new StackPanel { Spacing = 8 };
        EmpireRoute? Current() => CurrentRoute;

        _routeStatusTextBlock = new TextBlock { TextWrapping = TextWrapping.Wrap };
        _routePanel.Children.Add(_routeStatusTextBlock);
        var resetButton = new Button { Content = "Make Empty Route" };
        ToolTip.SetTip(resetButton, "Writes the empty route the game itself puts in place of a record it does not keep: step 5, land, no points.");
        resetButton.Click += (_, _) =>
        {
            EmpireRoute? route = CurrentRoute;
            if (route != null)
            {
                route.Reset();
                LoadEditor();
                AfterRecordChanged();
            }
        };
        _routePanel.Children.Add(resetButton);

        Grid form = NewForm();
        _routeEditors.Add(AddChoice(form, _routeLoaders, "Kind", Current, static _ => RouteKindChoices, static x => x.Kind, static (x, value) => x.Kind = value));

        // A step outside 1 to 50 makes the game empty the record, so the field offers no other.
        _routeStepBox = NewNumberBox(1, EmpireRoute.LongestStep);
        _routeStepBox.ValueChanged += (_, e) =>
        {
            EmpireRoute? route = CurrentRoute;
            if (_loading || route == null || !route.IsKeptByGame || e.NewValue is not decimal value)
            {
                return;
            }

            int step = (int)Math.Round(value);
            if (step >= 1 && step <= EmpireRoute.LongestStep && step != route.Step)
            {
                route.Step = step;
                AfterRecordChanged();
            }
        };
        AddRow(form, "Step", _routeStepBox, "The distance between two samples along the route, 1 to 50. The game starts new routes with 5.");
        _routeLoaders.Add(() =>
        {
            EmpireRoute? route = CurrentRoute;
            _routeStepBox.Value = route != null && route.IsKeptByGame ? route.Step : null;
        });
        _routeEditors.Add(_routeStepBox);
        _routeEditors.Add(AddCheck(form, _routeLoaders, "Record", "In use", Current, static x => x.InUse != 0, static (x, value) => x.InUse = value ? 1 : 0));
        _routePanel.Children.Add(form);

        var pointsPanel = new StackPanel { Spacing = 4 };
        pointsPanel.Children.Add(new TextBlock { Text = "Points", FontWeight = FontWeight.SemiBold });
        pointsPanel.Children.Add(new TextBlock { Text = $"One point on each line as x, y. A route has at most {EmpireRoute.PointCapacity} points.", TextWrapping = TextWrapping.Wrap, Opacity = 0.75 });
        _routePointsTextBox = new TextBox { AcceptsReturn = true, Height = 170, TextWrapping = TextWrapping.NoWrap };
        if (Application.Current != null && Application.Current.TryFindResource("MonospaceFont", out object? font) && font is FontFamily family)
        {
            _routePointsTextBox.FontFamily = family;
        }

        pointsPanel.Children.Add(_routePointsTextBox);
        var applyButton = new Button { Content = "Apply Points" };
        applyButton.Click += (_, _) => ApplyRoutePoints();
        pointsPanel.Children.Add(applyButton);
        _routeInfoTextBlock = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.75 };
        pointsPanel.Children.Add(_routeInfoTextBlock);
        _routeEditors.Add(pointsPanel);
        _routePanel.Children.Add(pointsPanel);
        _routeLoaders.Add(() =>
        {
            EmpireRoute? route = CurrentRoute;
            _routePointsTextBox.Text = route == null
                ? string.Empty
                : string.Join(Environment.NewLine, route.GetPoints().Select(static x => $"{Number(x.X)}, {Number(x.Y)}"));
        });

        EditorHost.Children.Add(_routePanel);
    }

    private void ApplyRoutePoints()
    {
        EmpireRoute? route = CurrentRoute;
        if (route == null || !route.IsKeptByGame)
        {
            return;
        }

        if (!TryParsePoints(_routePointsTextBox.Text ?? string.Empty, out List<EmpireRoutePoint> points, out string problem))
        {
            StatusBanner.Set(StatusSeverity.Error, "Points not applied", problem);
            return;
        }

        route.SetPoints(points);
        AfterRecordChanged();
    }

    private static bool TryParsePoints(string text, out List<EmpireRoutePoint> points, out string problem)
    {
        points = new List<EmpireRoutePoint>();
        problem = string.Empty;
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.Length == 0)
            {
                continue;
            }

            string[] parts = line.Split(new[] { ',', ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2
                || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int x)
                || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int y)
                || x < short.MinValue || x > short.MaxValue || y < short.MinValue || y > short.MaxValue)
            {
                problem = $"Line {i + 1}: write x and y as two whole numbers from -32768 to 32767.";
                return false;
            }

            points.Add(new EmpireRoutePoint(x, y));
        }

        if (points.Count > EmpireRoute.PointCapacity)
        {
            problem = $"A route has at most {EmpireRoute.PointCapacity} points; these are {points.Count}.";
            return false;
        }

        return true;
    }

    private void BuildSlotEditor()
    {
        _slotPanel = new StackPanel { Spacing = 8 };
        EmpireSlot? Current() => CurrentSlot;

        Grid form = NewForm();
        AddNumber(form, _slotLoaders, "View X", short.MinValue, short.MaxValue, Current, static x => x.X, static (x, value) => x.X = value);
        AddNumber(form, _slotLoaders, "View Y", short.MinValue, short.MaxValue, Current, static x => x.Y, static (x, value) => x.Y = value);
        AddNumber(form, _slotLoaders, "Flag", 0, ushort.MaxValue, Current, static x => x.Flag, static (x, value) => x.Flag = value, "The number behind the two positions; 1 in every header of the game's file.");
        _slotPanel.Children.Add(form);
        _slotPanel.Children.Add(new TextBlock
        {
            Text = "When the mission editor resets the Kingdom Map, it copies the header of the slot it loads over the header of the current slot.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75
        });
        EditorHost.Children.Add(_slotPanel);
    }

    private static Grid NewForm()
    {
        return new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
    }

    private static void AddRow(Grid form, string label, Control editor, string? hint = null)
    {
        int row = form.RowDefinitions.Count;
        form.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 12, 3) };
        Grid.SetRow(text, row);
        editor.Margin = new Thickness(0, 3);
        editor.HorizontalAlignment = HorizontalAlignment.Stretch;
        Grid.SetRow(editor, row);
        Grid.SetColumn(editor, 1);
        form.Children.Add(text);
        form.Children.Add(editor);
        if (hint != null)
        {
            ToolTip.SetTip(editor, hint);
        }
    }

    private static NumericUpDown NewNumberBox(int minimum, int maximum)
    {
        return new NumericUpDown
        {
            Minimum = minimum,
            Maximum = maximum,
            Increment = 1,
            FormatString = "0",
            ClipValueToMinMax = true
        };
    }

    private NumericUpDown AddNumber<TRecord>(
        Grid form,
        List<Action> loaders,
        string label,
        int minimum,
        int maximum,
        Func<TRecord?> current,
        Func<TRecord, int> get,
        Action<TRecord, int> set,
        string? hint = null)
        where TRecord : class
    {
        NumericUpDown box = NewNumberBox(minimum, maximum);
        box.ValueChanged += (_, e) =>
        {
            TRecord? record = current();
            if (_loading || record == null || e.NewValue is not decimal value)
            {
                return;
            }

            int number = (int)Math.Round(value);
            if (number < minimum || number > maximum || get(record) == number)
            {
                return;
            }

            set(record, number);
            AfterRecordChanged();
        };
        AddRow(form, label, box, hint);
        loaders.Add(() =>
        {
            TRecord? record = current();
            box.Value = record == null ? null : get(record);
        });
        return box;
    }

    private ComboBox AddChoice<TRecord>(
        Grid form,
        List<Action> loaders,
        string label,
        Func<TRecord?> current,
        Func<TRecord, IReadOnlyList<ChoiceItem>> options,
        Func<TRecord, int> get,
        Action<TRecord, int> set)
        where TRecord : class
    {
        var box = new ComboBox();
        box.SelectionChanged += (_, _) =>
        {
            TRecord? record = current();
            if (_loading || record == null || box.SelectedItem is not ChoiceItem item || get(record) == item.Value)
            {
                return;
            }

            set(record, item.Value);
            AfterRecordChanged();
        };
        AddRow(form, label, box);
        loaders.Add(() =>
        {
            TRecord? record = current();
            if (record == null)
            {
                box.ItemsSource = null;
                return;
            }

            // A value the game has no name for stays in the list as it is, so showing a record never changes it.
            int value = get(record);
            List<ChoiceItem> items = options(record).ToList();
            ChoiceItem? selected = items.FirstOrDefault(x => x.Value == value);
            if (selected == null)
            {
                selected = new ChoiceItem(value, $"Value {value}");
                items.Add(selected);
            }

            box.ItemsSource = items;
            box.SelectedItem = selected;
        });
        return box;
    }

    private CheckBox AddCheck<TRecord>(
        Grid form,
        List<Action> loaders,
        string label,
        string text,
        Func<TRecord?> current,
        Func<TRecord, bool> get,
        Action<TRecord, bool> set)
        where TRecord : class
    {
        var box = new CheckBox { Content = text };
        box.IsCheckedChanged += (_, _) =>
        {
            TRecord? record = current();
            bool value = box.IsChecked == true;
            if (_loading || record == null || get(record) == value)
            {
                return;
            }

            set(record, value);
            AfterRecordChanged();
        };
        AddRow(form, label, box);
        loaders.Add(() =>
        {
            TRecord? record = current();
            box.IsChecked = record != null && get(record);
        });
        return box;
    }

    private static IReadOnlyList<ChoiceItem> Choices(string[] names)
    {
        return names.Select(static (name, index) => new ChoiceItem(index, name)).ToArray();
    }

    private void SetBusy(string title, string message) => StatusBanner.Set(StatusSeverity.Informational, title, message);

    private void SetReady(string message) => StatusBanner.Set(StatusSeverity.Success, "Ready", message);

    private void SetError(string message) => StatusBanner.Set(StatusSeverity.Error, "Error", message);

    /// <summary>Orders the cells of a column: numbers by value, texts by their letters.</summary>
    private sealed class KeyComparer : IComparer<object>
    {
        public static readonly KeyComparer Instance = new();

        public int Compare(object? x, object? y)
        {
            if (x is int a && y is int b)
            {
                return a.CompareTo(b);
            }

            return string.Compare(Convert.ToString(x, CultureInfo.InvariantCulture), Convert.ToString(y, CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);
        }
    }
}
