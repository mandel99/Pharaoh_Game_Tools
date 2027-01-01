using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using PharaohGameTools.Core;
using PharaohGameTools.Desktop.Infrastructure;
using System.Collections.ObjectModel;
using System.Text;

namespace PharaohGameTools.Desktop.Views;

internal sealed class PakEntryRow
{
    public required PakEntry Entry { get; init; }
    public required string IdText { get; init; }
    public required string DisplayName { get; init; }
    public required string MissionDisplayName { get; init; }
    public required string FileDisplayName { get; init; }
    public required string FileVersionText { get; init; }
    public required string OffsetText { get; init; }
    public required string SizeText { get; init; }
    public required string StateText { get; init; }
}

public partial class PakToolView : UserControl
{
    private static readonly FileFilter PakFilter = new("PAK archives", ".pak");
    private static readonly FileFilter SavFilter = new("Save files", ".sav");
    private readonly ObservableCollection<PakEntryRow> _rows = new();
    private const double DefaultListPaneRatio = 2.2;
    private const double DefaultMissionPaneRatio = 1;
    private const int MaxMinimapScale = 6;
    private PakContainer? _pakContainer;
    private string _sortKey = "Id";
    private bool _sortDescending;
    private bool _layoutTouched;

    // The mission shown in the side panel: the data it was read from, what was read, and the request that asked for it.
    private byte[]? _missionData;
    private MissionPreview? _mission;
    private int _missionRequest;
    private WriteableBitmap? _minimapBitmap;

    private sealed class PakBatchImportResult
    {
        public PakContainer? WorkingContainer { get; set; }
        public List<string> ReplacedEntries { get; } = new();
        public List<string> MissingEntries { get; } = new();
        public List<string> ExtraEntries { get; } = new();
        public List<string> ErrorEntries { get; } = new();
        public int ExpectedEntryCount { get; set; }
        public int ImportedFileCount { get; set; }
        public bool CountMismatch { get; set; }
    }

    public PakToolView()
    {
        InitializeComponent();
        EntriesListBox.ItemsSource = _rows;
        StatusBanner.Set(StatusSeverity.Informational, "Ready", "Open a PAK file to inspect its entries.");
        UpdateSortHeaders();
        UpdateSelectionState();
    }

    // Named columns are not generated as fields, so they are looked up by position.
    private ColumnDefinition ListPaneColumn => PanelsGrid.ColumnDefinitions[0];
    private ColumnDefinition MissionPaneColumn => PanelsGrid.ColumnDefinitions[2];

    internal PakToolLayoutSettings CaptureLayout()
    {
        return new PakToolLayoutSettings
        {
            HasSavedLayout = _layoutTouched && ListPaneColumn.ActualWidth > 0,
            ListPaneRatio = ListPaneColumn.ActualWidth,
            MissionPaneRatio = MissionPaneColumn.ActualWidth
        };
    }

    internal void ApplyLayout(PakToolLayoutSettings? settings)
    {
        if (settings == null || !settings.HasSavedLayout)
        {
            return;
        }

        _layoutTouched = true;
        ListPaneColumn.Width = Star(settings.ListPaneRatio, DefaultListPaneRatio);
        MissionPaneColumn.Width = Star(settings.MissionPaneRatio, DefaultMissionPaneRatio);
    }

    private static GridLength Star(double value, double fallback)
    {
        return new GridLength(value > 0 && double.IsFinite(value) ? value : fallback, GridUnitType.Star);
    }

    private void Splitter_DragCompleted(object? sender, VectorEventArgs e)
    {
        _layoutTouched = true;
    }

    public async Task PromptOpenAsync()
    {
        string? path = await FilePickers.OpenFileAsync(this, "Open PAK", PakFilter);
        if (path != null)
        {
            await OpenPakFileAsync(path);
        }
    }

    public async Task PromptSaveAsync()
    {
        if (_pakContainer == null)
        {
            await Dialogs.ShowMessageAsync(this, "Save PAK", "Open a PAK file first.");
            return;
        }

        string? path = await FilePickers.SaveFileAsync(this, "Save PAK", Path.GetFileName(_pakContainer.SourcePath), PakFilter);
        if (path == null)
        {
            return;
        }

        try
        {
            PakContainer container = _pakContainer;
            SetBusy("Saving PAK...", "Writing rebuilt archive...");
            await Task.Run(() => PakArchive.Save(container, path));
            RefreshEntryList();
            SetReady("Saved: " + path);
        }
        catch (Exception ex)
        {
            SetError("Save failed.");
            await Dialogs.ShowMessageAsync(this, "Save PAK Failed", ex.Message);
        }
    }

    public async Task PromptBatchExportAsync()
    {
        if (_pakContainer == null)
        {
            await PromptOpenAsync();
            if (_pakContainer == null)
            {
                return;
            }
        }

        string? folder = await FilePickers.PickFolderAsync(this, "Batch export: output folder");
        if (folder == null || _pakContainer == null)
        {
            return;
        }

        PakContainer container = _pakContainer;
        string root = Path.Combine(folder, Path.GetFileNameWithoutExtension(container.SourcePath));
        try
        {
            SetBusy("Exporting PAK entries...", "Writing SAV files...");
            await Task.Run(() =>
            {
                Directory.CreateDirectory(root);
                foreach (PakEntry entry in container.Entries.OrderBy(x => x.Index))
                {
                    File.WriteAllBytes(Path.Combine(root, BuildPakExportFileName(entry)), entry.Data ?? Array.Empty<byte>());
                }
            });

            SetReady($"Exported {container.Entries.Count} entries to {root}");
            UpdateSelectionInfo(GetSelectedEntry());
        }
        catch (Exception ex)
        {
            SetError("Batch export failed.");
            await Dialogs.ShowMessageAsync(this, "Batch Export Failed", ex.Message);
        }
    }

    public bool HasUnsavedPakChanges()
    {
        return _pakContainer?.HasPendingChanges == true;
    }

    public async Task PromptBatchImportAsync()
    {
        if (_pakContainer == null)
        {
            await Dialogs.ShowMessageAsync(this, "Batch Import", "Open a PAK file first.");
            return;
        }

        string? importFolder = await FilePickers.PickFolderAsync(this, "Batch import: folder with SAV files");
        if (importFolder == null)
        {
            return;
        }

        try
        {
            PakContainer container = _pakContainer;
            SetBusy("Importing PAK entries...", "Matching SAV files and rebuilding archive...");
            PakBatchImportResult importResult = await Task.Run(() => BuildBatchImportResult(container, importFolder));
            if (importResult.ReplacedEntries.Count > 0 && importResult.WorkingContainer != null)
            {
                _pakContainer = importResult.WorkingContainer;
            }

            RefreshEntryList();
            SetSelectionInfoAfterImport(importResult);
            SetBatchImportStatus(importResult);
            await Dialogs.ShowReportAsync(this, "Batch Import Report", "PAK batch import finished.", BuildReport(importResult), null, "Close");
        }
        catch (Exception ex)
        {
            SetError("Batch import failed.");
            await Dialogs.ShowMessageAsync(this, "Batch Import Failed", ex.Message);
        }
    }

    private async void OpenButton_Click(object? sender, RoutedEventArgs e) => await PromptOpenAsync();

    private async void SaveButton_Click(object? sender, RoutedEventArgs e) => await PromptSaveAsync();

    private async void BatchExportButton_Click(object? sender, RoutedEventArgs e) => await PromptBatchExportAsync();

    private async void BatchImportButton_Click(object? sender, RoutedEventArgs e) => await PromptBatchImportAsync();

    private async void ExtractButton_Click(object? sender, RoutedEventArgs e)
    {
        PakEntry? entry = GetSelectedEntry();
        if (entry == null)
        {
            return;
        }

        string? path = await FilePickers.SaveFileAsync(this, "Extract entry", BuildPakExportFileName(entry), SavFilter);
        if (path == null)
        {
            return;
        }

        try
        {
            await File.WriteAllBytesAsync(path, entry.Data ?? Array.Empty<byte>());
            SetReady("Extracted: " + path);
            UpdateSelectionInfo(entry);
        }
        catch (Exception ex)
        {
            SetError("Extract failed.");
            await Dialogs.ShowMessageAsync(this, "Extract Entry Failed", ex.Message);
        }
    }

    private async void ReplaceButton_Click(object? sender, RoutedEventArgs e)
    {
        PakEntry? entry = GetSelectedEntry();
        if (entry == null || _pakContainer == null)
        {
            return;
        }

        string? path = await FilePickers.OpenFileAsync(this, "Replace entry", new FileFilter("Save or map files", ".sav", ".map"));
        if (path == null)
        {
            return;
        }

        try
        {
            byte[] bytes = await File.ReadAllBytesAsync(path);
            PakArchive.ReplaceEntry(_pakContainer, entry, bytes);
            RefreshEntryList();
            SelectEntry(entry.Index);
            SetReady($"Replaced {entry.FileName} with {Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            SetError("Replace failed.");
            await Dialogs.ShowMessageAsync(this, "Replace Entry Failed", ex.Message);
        }
    }

    private void EntriesListBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        UpdateSelectionState();
    }

    private void SortHeader_Tapped(object? sender, TappedEventArgs e)
    {
        if (sender is not TextBlock { Tag: string key })
        {
            return;
        }

        _sortDescending = key == _sortKey && !_sortDescending;
        _sortKey = key;
        UpdateSortHeaders();
        RefreshEntryList();
    }

    private void UpdateSortHeaders()
    {
        foreach ((TextBlock header, string text) in new[]
        {
            (IdHeader, "ID"), (NameHeader, "Name"), (MissionHeader, "Mission"), (FileHeader, "File"),
            (VersionHeader, "Version"), (OffsetHeader, "Offset"), (SizeHeader, "Size"), (StateHeader, "State")
        })
        {
            bool active = string.Equals(header.Tag as string, _sortKey, StringComparison.Ordinal);
            header.Text = active ? $"{text} {(_sortDescending ? "\u25BC" : "\u25B2")}" : text;
        }
    }

    private async Task OpenPakFileAsync(string fileName)
    {
        try
        {
            SetBusy("Loading PAK...", "Parsing mission entries...");
            _pakContainer = await Task.Run(() => PakArchive.Load(fileName));
            RefreshEntryList();
            SetReady($"Loaded: {Path.GetFileName(fileName)} ({_pakContainer.Entries.Count} entries)");
        }
        catch (Exception ex)
        {
            _pakContainer = null;
            _rows.Clear();
            UpdateSelectionState();
            SetError("PAK load failed.");
            await Dialogs.ShowMessageAsync(this, "PAK Tool", ex.Message);
        }
    }

    private static string GetFileDisplayName(PakEntry entry)
    {
        return string.IsNullOrWhiteSpace(entry.MapFileName) ? entry.FileName : entry.MapFileName;
    }

    private IEnumerable<PakEntry> SortEntries(IEnumerable<PakEntry> entries)
    {
        IOrderedEnumerable<PakEntry> ordered = _sortKey switch
        {
            "Name" => Order(entries, static x => x.DisplayName, StringComparer.OrdinalIgnoreCase),
            "Mission" => Order(entries, static x => x.MissionDisplayName, StringComparer.OrdinalIgnoreCase),
            "File" => Order(entries, GetFileDisplayName, StringComparer.OrdinalIgnoreCase),
            "Version" => Order(entries, static x => x.FileVersion ?? -1, Comparer<int>.Default),
            "Offset" => Order(entries, static x => x.Offset, Comparer<int>.Default),
            "Size" => Order(entries, static x => x.Size, Comparer<int>.Default),
            "State" => Order(entries, static x => x.IsModified, Comparer<bool>.Default),
            _ => Order(entries, static x => x.Index, Comparer<int>.Default)
        };

        return ordered.ThenBy(static x => x.Index);
    }

    private IOrderedEnumerable<PakEntry> Order<TKey>(IEnumerable<PakEntry> entries, Func<PakEntry, TKey> key, IComparer<TKey> comparer)
    {
        return _sortDescending ? entries.OrderByDescending(key, comparer) : entries.OrderBy(key, comparer);
    }

    private void RefreshEntryList()
    {
        int? selectedIndex = GetSelectedEntry()?.Index;
        _rows.Clear();

        if (_pakContainer != null)
        {
            foreach (PakEntry entry in SortEntries(_pakContainer.Entries))
            {
                _rows.Add(new PakEntryRow
                {
                    Entry = entry,
                    IdText = entry.Index.ToString(),
                    DisplayName = entry.DisplayName,
                    MissionDisplayName = entry.MissionDisplayName,
                    FileDisplayName = GetFileDisplayName(entry),
                    FileVersionText = entry.FileVersion?.ToString() ?? string.Empty,
                    OffsetText = $"0x{entry.Offset:X}",
                    SizeText = entry.Size.ToString(),
                    StateText = entry.IsModified ? "Unsaved" : "Original"
                });
            }
        }

        if (selectedIndex.HasValue)
        {
            SelectEntry(selectedIndex.Value);
        }

        UpdateSelectionState();
    }

    private PakEntry? GetSelectedEntry()
    {
        return (EntriesListBox.SelectedItem as PakEntryRow)?.Entry;
    }

    private void SelectEntry(int index)
    {
        PakEntryRow? row = _rows.FirstOrDefault(x => x.Entry.Index == index);
        if (row != null)
        {
            EntriesListBox.SelectedItem = row;
            EntriesListBox.ScrollIntoView(row);
        }
    }

    private void UpdateSelectionState()
    {
        bool hasContainer = _pakContainer != null;
        bool hasSelection = GetSelectedEntry() != null;
        SaveButton.IsEnabled = hasContainer;
        ExtractButton.IsEnabled = hasSelection;
        ReplaceButton.IsEnabled = hasSelection;
        BatchExportButton.IsEnabled = hasContainer;
        BatchImportButton.IsEnabled = hasContainer;
        UpdateSelectionInfo(GetSelectedEntry());
        UpdateMissionPreview(GetSelectedEntry());
    }

    /// <summary>
    /// Shows the map and the objectives of the selected entry in the side panel. The entry is read on a
    /// background thread; an answer that arrives after the selection has moved on is dropped.
    /// </summary>
    private async void UpdateMissionPreview(PakEntry? entry)
    {
        int request = ++_missionRequest;
        if (entry == null)
        {
            ShowMission(null, null);
            return;
        }

        byte[] data = entry.Data;
        if (_mission == null || !ReferenceEquals(data, _missionData))
        {
            MissionPreview? mission = null;
            string? failure = null;
            try
            {
                mission = await Task.Run(() => MissionPreview.Load(data));
            }
            catch (Exception ex)
            {
                failure = ex.Message;
            }

            if (request != _missionRequest)
            {
                return;
            }

            if (mission == null)
            {
                _missionData = null;
                _mission = null;
                ShowMissionProblem(entry, failure ?? "This entry could not be read.");
                return;
            }

            _missionData = data;
            _mission = mission;
        }

        ShowMission(entry, _mission);
    }

    private void ShowMission(PakEntry? entry, MissionPreview? mission)
    {
        if (entry == null || mission == null)
        {
            MissionTitleTextBlock.Text = "Mission";
            MissionInfoTextBlock.Text = _pakContainer == null
                ? "Open a PAK file and select a mission to see its map and objectives."
                : "Select a mission to see its map and objectives.";
            ShowMinimap(null, "No mission selected");
            return;
        }

        MissionInfo? info = mission.Info;
        if (info == null)
        {
            ShowMissionProblem(entry, mission.Problem ?? "This entry could not be read.");
            return;
        }

        MissionTitleTextBlock.Text = string.IsNullOrWhiteSpace(info.Title) ? entry.DisplayName : info.Title;
        MissionInfoTextBlock.Text = BuildMissionText(entry, info);
        ShowMinimap(mission.Minimap, mission.Problem ?? "No map");
    }

    private void ShowMissionProblem(PakEntry entry, string problem)
    {
        MissionTitleTextBlock.Text = entry.DisplayName;
        MissionInfoTextBlock.Text = problem;
        ShowMinimap(null, "No map");
    }

    private static string BuildMissionText(PakEntry entry, MissionInfo info)
    {
        var text = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(entry.CityName))
        {
            text.AppendLine($"City: {entry.CityName}");
        }

        text.AppendLine($"Start: {MissionInfo.FormatYear(info.StartYear)}");
        text.AppendLine($"Funds: {info.InitialFunds} Db");
        text.AppendLine($"Map: {info.MapWidth} x {info.MapHeight} tiles");

        List<string> objectives = info.GetObjectives();
        if (objectives.Count == 0)
        {
            objectives.Add("None set");
        }

        AppendMissionSection(text, "Objectives", objectives);
        AppendMissionSection(text, "Monuments", info.GetMonuments());
        AppendMissionSection(text, "Burial provisions", info.GetBurialProvisions());
        if (info.HasOwnDescription)
        {
            text.AppendLine();
            text.AppendLine("Description");
            text.AppendLine(info.Description);
        }

        return text.ToString().TrimEnd();
    }

    private static void AppendMissionSection(StringBuilder text, string title, List<string> lines)
    {
        if (lines.Count == 0)
        {
            return;
        }

        text.AppendLine();
        text.AppendLine(title);
        foreach (string line in lines)
        {
            text.AppendLine($"\u2022 {line}");
        }
    }

    private void ShowMinimap(SgPixels? minimap, string placeholder)
    {
        if (minimap == null)
        {
            MinimapImage.Source = null;
            MinimapOverlayTextBlock.Text = placeholder;
            MinimapOverlayTextBlock.IsVisible = true;
            return;
        }

        _minimapBitmap = BitmapInterop.ToBitmap(minimap.Argb, minimap.Width, minimap.Height, _minimapBitmap);
        MinimapImage.Source = _minimapBitmap;
        MinimapImage.InvalidateVisual();
        MinimapOverlayTextBlock.IsVisible = false;
        FitMinimap();
    }

    /// <summary>
    /// Enlarges the minimap as far as the panel allows in steps that keep its tiles sharp: a whole number of
    /// times, or a whole number of screen pixels for each map pixel where the display is scaled. A map larger
    /// than the panel is scaled down to fit.
    /// </summary>
    private void FitMinimap()
    {
        if (MinimapImage.Source is not WriteableBitmap bitmap)
        {
            return;
        }

        Thickness margin = MinimapImage.Margin;
        double availableWidth = MinimapHost.Bounds.Width - margin.Left - margin.Right;
        double availableHeight = MinimapHost.Bounds.Height - margin.Top - margin.Bottom;
        double fit = Math.Min(availableWidth / bitmap.PixelSize.Width, availableHeight / bitmap.PixelSize.Height);
        if (double.IsFinite(fit) && fit >= 1)
        {
            double displayScaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            double scale = Math.Max(Math.Floor(fit), Math.Floor(fit * displayScaling) / displayScaling);
            scale = Math.Min(scale, MaxMinimapScale);
            MinimapImage.Stretch = Stretch.Fill;
            MinimapImage.StretchDirection = StretchDirection.Both;
            MinimapImage.Width = bitmap.PixelSize.Width * scale;
            MinimapImage.Height = bitmap.PixelSize.Height * scale;
            return;
        }

        MinimapImage.Stretch = Stretch.Uniform;
        MinimapImage.StretchDirection = StretchDirection.DownOnly;
        MinimapImage.Width = double.NaN;
        MinimapImage.Height = double.NaN;
    }

    private void MinimapHost_SizeChanged(object? sender, SizeChangedEventArgs e)
    {
        FitMinimap();
    }

    private void UpdateSelectionInfo(PakEntry? entry)
    {
        if (entry == null)
        {
            SelectionInfoTextBlock.Text = _pakContainer == null
                ? "Open a PAK file."
                : $"{_pakContainer.Entries.Count} entries loaded.";
            return;
        }

        string missionOffset = entry.MissionTitleOffset.HasValue ? $"0x{entry.MissionTitleOffset.Value:X}" : "-";
        SelectionInfoTextBlock.Text =
            $"City: {EmptyDash(entry.CityName)} | Mission: {EmptyDash(entry.MissionDisplayName)} | Mission offset: {missionOffset} | File: {EmptyDash(GetFileDisplayName(entry))}";
    }

    private static PakBatchImportResult BuildBatchImportResult(PakContainer source, string importFolder)
    {
        var result = new PakBatchImportResult { WorkingContainer = PakArchive.Clone(source) };
        PakContainer working = result.WorkingContainer;

        Dictionary<int, string> files = Directory.GetFiles(importFolder, "*.sav", SearchOption.AllDirectories)
            .Select(path => new { Path = path, EntryNumber = TryParsePakExportEntryNumber(path) })
            .Where(x => x.EntryNumber.HasValue)
            .GroupBy(x => x.EntryNumber!.Value)
            .ToDictionary(g => g.Key, g => g.OrderBy(x => x.Path, StringComparer.OrdinalIgnoreCase).First().Path);

        result.ExpectedEntryCount = working.Entries.Count;
        result.ImportedFileCount = files.Count;
        result.CountMismatch = result.ImportedFileCount != result.ExpectedEntryCount;

        foreach (int extraKey in files.Keys.Where(key => key < 1 || key > result.ExpectedEntryCount).OrderBy(key => key))
        {
            result.ExtraEntries.Add($"{extraKey:D3}: extra source file ({files[extraKey]})");
        }

        foreach (PakEntry entry in working.Entries.OrderBy(x => x.Index))
        {
            int key = entry.Index + 1;
            if (!files.TryGetValue(key, out string? sourcePath))
            {
                result.MissingEntries.Add($"{key:D3}: missing source file");
                continue;
            }

            try
            {
                PakArchive.ReplaceEntry(working, entry, File.ReadAllBytes(sourcePath));
                result.ReplacedEntries.Add($"{key:D3}: {GetFileDisplayName(entry)} <- {sourcePath}");
            }
            catch (Exception ex)
            {
                result.ErrorEntries.Add($"{key:D3}: {ex.Message} ({sourcePath})");
            }
        }

        return result;
    }

    private void SetSelectionInfoAfterImport(PakBatchImportResult result)
    {
        SelectionInfoTextBlock.Text = result.ReplacedEntries.Count > 0
            ? $"Imported {result.ReplacedEntries.Count} entries into the open PAK. Offsets and sizes were recalculated in memory."
            : "No matching SAV files were found for import.";
    }

    private void SetBatchImportStatus(PakBatchImportResult result)
    {
        if (result.ReplacedEntries.Count == 0)
        {
            SetReady("Batch import finished. No PAK entries were changed.");
            return;
        }

        StatusBanner.Set(
            StatusSeverity.Warning,
            "Unsaved PAK",
            result.ErrorEntries.Count > 0
                ? $"Imported {result.ReplacedEntries.Count} entries into the open PAK. Some entries failed; review the report. Save the PAK to persist changes."
                : $"Imported {result.ReplacedEntries.Count} entries into the open PAK. Table data, sizes, offsets and states were updated. Save the PAK to persist changes.");
    }

    private static string BuildReport(PakBatchImportResult result)
    {
        var report = new StringBuilder();
        report.AppendLine($"Expected files: {result.ExpectedEntryCount}");
        report.AppendLine($"Found import files: {result.ImportedFileCount}");
        report.AppendLine($"Replaced: {result.ReplacedEntries.Count}");
        report.AppendLine($"Missing: {result.MissingEntries.Count}");
        report.AppendLine($"Extra: {result.ExtraEntries.Count}");
        report.AppendLine($"Errors: {result.ErrorEntries.Count}");
        report.AppendLine();

        if (result.ReplacedEntries.Count > 0)
        {
            report.AppendLine("The open PAK was updated in memory.");
            report.AppendLine("Entry sizes, offsets, and state flags in the table were recalculated.");
            report.AppendLine("Use Save PAK or File > Save File... when you want to write these changes to disk.");
            report.AppendLine();
        }
        else if (result.ErrorEntries.Count > 0)
        {
            report.AppendLine("No changes were applied to the open PAK because no entry could be imported successfully.");
            report.AppendLine();
        }
        else if (result.MissingEntries.Count > 0 || result.ExtraEntries.Count > 0 || result.CountMismatch)
        {
            report.AppendLine("Missing entries were kept from the original PAK, and extra source files were ignored.");
            report.AppendLine();
        }

        AppendReportSection(report, "Replaced entries:", result.ReplacedEntries);
        AppendReportSection(report, "Skipped because the source file was missing:", result.MissingEntries);
        AppendReportSection(report, "Skipped because the source file does not map to any PAK entry:", result.ExtraEntries);
        AppendReportSection(report, "Errors:", result.ErrorEntries);
        return report.ToString().TrimEnd();
    }

    private static void AppendReportSection(StringBuilder report, string title, List<string> lines)
    {
        if (lines.Count == 0)
        {
            return;
        }

        report.AppendLine(title);
        foreach (string line in lines)
        {
            report.AppendLine(line);
        }

        report.AppendLine();
    }

    private void SetBusy(string title, string message) => StatusBanner.Set(StatusSeverity.Informational, title, message);

    private void SetReady(string message) => StatusBanner.Set(StatusSeverity.Success, "Ready", message);

    private void SetError(string message) => StatusBanner.Set(StatusSeverity.Error, "Error", message);

    private static string EmptyDash(string? value) => string.IsNullOrWhiteSpace(value) ? "-" : value;

    private static string BuildPakExportFileName(PakEntry entry)
    {
        string stableName = $"{entry.Index + 1:D3}";
        string safeLabel = BinaryHelpers.SanitizeFolderName(entry.DisplayName);
        return string.IsNullOrWhiteSpace(safeLabel) ? stableName + ".sav" : $"{safeLabel}_{stableName}.sav";
    }

    private static int? TryParsePakExportEntryNumber(string path)
    {
        string fileName = Path.GetFileNameWithoutExtension(path);
        if (fileName.Length == 0)
        {
            return null;
        }

        string trailingDigits = new(fileName.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
        if (trailingDigits.Length > 0 && int.TryParse(trailingDigits, out int trailing))
        {
            return trailing;
        }

        string leadingDigits = new(fileName.TakeWhile(char.IsDigit).ToArray());
        return leadingDigits.Length > 0 && int.TryParse(leadingDigits, out int leading) ? leading : null;
    }
}
