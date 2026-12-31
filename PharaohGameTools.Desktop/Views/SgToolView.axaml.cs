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

namespace PharaohGameTools.Desktop.Views;

internal sealed class SgArchiveRow
{
    public required ArchiveItem ArchiveItem { get; init; }
    public required string DisplayName { get; init; }
    public required string Path { get; init; }
    public required string TypeText { get; init; }
    public required string StateText { get; init; }
}

internal sealed class SgImageRow
{
    public required ImageEntry Image { get; init; }
    public required string DisplayIdText { get; init; }
    public required string Name { get; init; }
    public required string GroupName { get; init; }
    public required string SubgroupName { get; init; }
    public required string TypeText { get; init; }
    public required string SizeText { get; init; }
    public required string Source555Name { get; init; }
    public required string MirrorText { get; init; }
}

public partial class SgToolView : UserControl
{
    private const double DefaultLeftPaneRatio = 1.1;
    private const double DefaultMiddlePaneRatio = 1.9;
    private const double DefaultRightPaneRatio = 1.25;
    private const double DefaultPreviewPaneRatio = 1.6;
    private const double DefaultDetailsPaneRatio = 0.9;
    private static readonly FileFilter Sg3Filter = new("SG3 archives", ".sg3");
    private static readonly FileFilter Loose555Filter = new("555 image data", ".555");

    private readonly ObservableCollection<SgArchiveRow> _archiveRows = new();
    private readonly ObservableCollection<SgImageRow> _imageRows = new();
    private readonly List<ArchiveItem> _archiveItems = new();
    private readonly List<SortCriterion> _archiveSortCriteria = new();
    private readonly List<SortCriterion> _imageSortCriteria = new();
    private readonly DispatcherTimer _previewAnimationTimer = new();
    private bool _hideSystemItems = true;
    private bool _animatePreviewPreferred = true;
    private bool _layoutTouched;
    private bool _suppressArchiveSelectionChanged;
    private bool _suppressImageSelectionChanged;
    private bool _suppressAnimatePreviewToggle;
    private bool _suppressHideSystemToggle;
    private int _previewAnimationFrameIndex;
    private int _previewAnimationDirection = 1;
    private int _previewRequestVersion;
    private WriteableBitmap? _previewBitmap;
    private SgAnimationPlan? _previewAnimationPlan;
    private ArchiveItem? _currentArchiveItem;
    private ImageEntry? _currentImage;

    private sealed class SortCriterion
    {
        public required string Key { get; init; }
        public bool Descending { get; set; }
    }

    private sealed class PreviewFrame
    {
        public required int Width { get; init; }
        public required int Height { get; init; }
        public required uint[] Argb { get; init; }
    }

    public SgToolView()
    {
        InitializeComponent();
        _archiveSortCriteria.Add(new SortCriterion { Key = "DisplayName" });
        _imageSortCriteria.Add(new SortCriterion { Key = "Id" });
        ArchivesListBox.ItemsSource = _archiveRows;
        ImagesListBox.ItemsSource = _imageRows;
        _previewAnimationTimer.Tick += PreviewAnimationTimer_Tick;
        StatusBanner.Set(StatusSeverity.Informational, "Ready", "Open one or more SG3 files to inspect packages and images.");
        UpdateSortHeaderButtons();
        UpdateUiState();
    }

    private ColumnDefinition LeftPaneColumn => PanelsGrid.ColumnDefinitions[0];
    private ColumnDefinition MiddlePaneColumn => PanelsGrid.ColumnDefinitions[2];
    private ColumnDefinition RightPaneColumn => PanelsGrid.ColumnDefinitions[4];
    private RowDefinition PreviewPaneRow => PreviewDetailsGrid.RowDefinitions[1];
    private RowDefinition DetailsPaneRow => PreviewDetailsGrid.RowDefinitions[3];

    /// <summary>Raised when the user toggles "Hide system items" inside the tool.</summary>
    public event EventHandler<bool>? HideSystemItemsChanged;

    internal SgToolLayoutSettings CaptureLayout()
    {
        return new SgToolLayoutSettings
        {
            HasSavedLayout = _layoutTouched && LeftPaneColumn.ActualWidth > 0,
            LeftPaneRatio = LeftPaneColumn.ActualWidth,
            MiddlePaneRatio = MiddlePaneColumn.ActualWidth,
            RightPaneRatio = RightPaneColumn.ActualWidth,
            PreviewPaneRatio = PreviewPaneRow.ActualHeight,
            DetailsPaneRatio = DetailsPaneRow.ActualHeight
        };
    }

    internal void ApplyLayout(SgToolLayoutSettings? settings)
    {
        if (settings == null || !settings.HasSavedLayout)
        {
            return;
        }

        _layoutTouched = true;
        LeftPaneColumn.Width = Star(settings.LeftPaneRatio, DefaultLeftPaneRatio);
        MiddlePaneColumn.Width = Star(settings.MiddlePaneRatio, DefaultMiddlePaneRatio);
        RightPaneColumn.Width = Star(settings.RightPaneRatio, DefaultRightPaneRatio);
        PreviewPaneRow.Height = Star(settings.PreviewPaneRatio, DefaultPreviewPaneRatio);
        DetailsPaneRow.Height = Star(settings.DetailsPaneRatio, DefaultDetailsPaneRatio);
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
        IReadOnlyList<string> paths = await FilePickers.OpenFilesAsync(this, "Open SG3 files", Sg3Filter, Loose555Filter);
        if (paths.Count > 0)
        {
            await OpenFilesAsync(paths);
        }
    }

    public async Task PromptSaveAsync()
    {
        ArchiveItem? archiveItem = GetSelectedArchiveItem();
        if (archiveItem?.Container == null)
        {
            await Dialogs.ShowMessageAsync(this, "Save File", "Select a loaded SG3 or 555 package first.");
            return;
        }

        string? folder = await FilePickers.PickFolderAsync(this, "Choose the output folder");
        if (folder == null)
        {
            return;
        }

        try
        {
            SetBusy("Saving package...", "Writing SG3 / 555 output files...");
            SaveResult result = await Task.Run(() => SgArchive.SaveContainer(archiveItem.Container, folder));
            archiveItem.WasSaved = result.WrittenFiles.Count > 0;
            RefreshArchiveRows(preserveSelection: archiveItem.Path);
            RefreshImageRowsKeepingSelection();
            SetReady(result.WrittenFiles.Count > 0 ? "Package saved." : "There were no changes to save.");
        }
        catch (Exception ex)
        {
            SetError("Save failed.");
            await Dialogs.ShowMessageAsync(this, "Save File Failed", ex.Message);
        }
    }

    public async Task PromptSaveAllAsync()
    {
        List<SgContainer> containers = _archiveItems
            .Where(static x => x.Container != null && (x.Container.HasPendingChanges || x.Container.IsLoose555))
            .Select(static x => x.Container)
            .ToList();

        if (containers.Count == 0)
        {
            await Dialogs.ShowMessageAsync(this, "Save All", "There are no changed SG3 / 555 packages to save.");
            return;
        }

        string? folder = await FilePickers.PickFolderAsync(this, "Choose the output folder");
        if (folder == null)
        {
            return;
        }

        try
        {
            SetBusy("Saving packages...", "Writing all changed SG3 / 555 files...");
            await Task.Run(() =>
            {
                foreach (SgContainer container in containers)
                {
                    SgArchive.SaveContainer(container, folder);
                }
            });

            foreach (ArchiveItem item in _archiveItems.Where(x => x.Container != null && containers.Contains(x.Container)))
            {
                item.WasSaved = true;
            }

            RefreshArchiveRows(preserveSelection: _currentArchiveItem?.Path);
            RefreshImageRowsKeepingSelection();
            SetReady("All changed packages were saved.");
        }
        catch (Exception ex)
        {
            SetError("Save all failed.");
            await Dialogs.ShowMessageAsync(this, "Save All Failed", ex.Message);
        }
    }

    public async Task PromptBatchExportAsync()
    {
        string? sourceFolder = await FilePickers.PickFolderAsync(this, "Batch export: folder with SG3 files");
        if (sourceFolder == null)
        {
            return;
        }

        string? outputFolder = await FilePickers.PickFolderAsync(this, "Batch export: output folder for PNG workspaces");
        if (outputFolder == null)
        {
            return;
        }

        bool? includeSystemImages = await Dialogs.AskWithCheckBoxAsync(
            this,
            "Batch Export",
            $"Export every SG3 package from{Environment.NewLine}{sourceFolder}{Environment.NewLine}to PNG workspaces in{Environment.NewLine}{outputFolder}",
            "Include system.bmp images in exported workspaces",
            !_hideSystemItems,
            "Continue");
        if (!includeSystemImages.HasValue)
        {
            return;
        }

        try
        {
            SetBusy("Batch export...", "Scanning SG3 files and exporting PNG workspaces...");
            int exportedCount = await Task.Run(() =>
            {
                List<ArchiveItem> exportItems = ArchiveRepository.ScanFolder(sourceFolder);
                if (exportItems.Count == 0)
                {
                    throw new InvalidOperationException("The selected folder does not contain any SG3 files.");
                }

                int count = 0;
                foreach (ArchiveItem archiveItem in exportItems)
                {
                    SgContainer container = ArchiveRepository.LoadArchive(archiveItem);
                    string targetFolder = System.IO.Path.Combine(outputFolder, System.IO.Path.GetFileNameWithoutExtension(archiveItem.Path));
                    BatchWorkspace.ExportContainer(container, targetFolder, !includeSystemImages.Value);
                    count++;
                }

                return count;
            });

            SetReady($"Exported {exportedCount} SG3 package(s).");
        }
        catch (Exception ex)
        {
            SetError("Batch export failed.");
            await Dialogs.ShowMessageAsync(this, "Batch Export Failed", ex.Message);
        }
    }

    public async Task PromptBatchImportAsync()
    {
        string? sourceFolder = await FilePickers.PickFolderAsync(this, "Batch import: folder with the original SG3 files");
        if (sourceFolder == null)
        {
            return;
        }

        string? importFolder = await FilePickers.PickFolderAsync(this, "Batch import: folder with the edited PNG workspaces");
        if (importFolder == null)
        {
            return;
        }

        string? outputFolder = await FilePickers.PickFolderAsync(this, "Batch import: output folder for rebuilt SG3/555 files");
        if (outputFolder == null)
        {
            return;
        }

        try
        {
            SetBusy("Batch import...", "Applying imported PNG workspaces back to SG3 packages...");
            string summary = await Task.Run(() => RunBatchImport(sourceFolder, importFolder, outputFolder));
            SetReady("Batch import completed.");
            await Dialogs.ShowMessageAsync(this, "Batch Import", summary);
        }
        catch (Exception ex)
        {
            SetError("Batch import failed.");
            await Dialogs.ShowMessageAsync(this, "Batch Import Failed", ex.Message);
        }
    }

    private static string RunBatchImport(string sourceFolder, string importFolder, string outputFolder)
    {
        List<ArchiveItem> importItems = ArchiveRepository.ScanFolder(sourceFolder);
        if (importItems.Count == 0)
        {
            throw new InvalidOperationException("The selected SG3 source folder does not contain any SG3 files.");
        }

        int importedCount = 0;
        int changedImages = 0;
        int sizeMismatchCount = 0;
        List<string> messages = new();
        foreach (ArchiveItem archiveItem in importItems)
        {
            string workspaceFolder = System.IO.Path.Combine(importFolder, System.IO.Path.GetFileNameWithoutExtension(archiveItem.Path));
            if (!Directory.Exists(workspaceFolder))
            {
                continue;
            }

            SgContainer container = ArchiveRepository.LoadArchive(archiveItem);
            BatchWorkspace.ImportResult result = BatchWorkspace.ApplyImport(container, workspaceFolder);
            sizeMismatchCount += result.SizeMismatchCount;
            messages.AddRange(result.Messages);
            if (result.ChangedCount > 0)
            {
                SgArchive.SaveContainer(container, outputFolder);
                changedImages += result.ChangedCount;
                importedCount++;
            }
        }

        string summary = $"Imported {importedCount} SG3 package(s) with {changedImages} changed image(s).";
        if (messages.Count > 0)
        {
            string details = string.Join(Environment.NewLine, messages.Take(12));
            if (messages.Count > 12)
            {
                details += Environment.NewLine + $"... and {messages.Count - 12} more message(s).";
            }

            if (sizeMismatchCount > 0)
            {
                summary += Environment.NewLine + Environment.NewLine
                    + $"Skipped {sizeMismatchCount} image(s) because their resolution does not match SG3.";
            }

            summary += Environment.NewLine + Environment.NewLine + details;
        }

        return summary;
    }

    public void SetHideSystemItems(bool hideSystemItems)
    {
        if (_hideSystemItems == hideSystemItems)
        {
            return;
        }

        _hideSystemItems = hideSystemItems;
        _suppressHideSystemToggle = true;
        try
        {
            HideSystemItemsCheckBox.IsChecked = hideSystemItems;
        }
        finally
        {
            _suppressHideSystemToggle = false;
        }

        ApplyHideSystemItems();
    }

    public bool GetHideSystemItems()
    {
        return _hideSystemItems;
    }

    public bool HasUnsavedArchiveChanges()
    {
        return _archiveItems.Any(static x => x.Container != null && x.Container.HasPendingChanges);
    }

    private async Task OpenFilesAsync(IEnumerable<string> paths)
    {
        List<ArchiveItem> newItems = CreateArchiveItems(paths);
        if (newItems.Count == 0)
        {
            await Dialogs.ShowMessageAsync(this, "Open File", "No SG3 or 555 files were selected.");
            return;
        }

        List<ArchiveItem> addedItems = new();
        foreach (ArchiveItem item in newItems)
        {
            if (_archiveItems.Any(existing => string.Equals(existing.Path, item.Path, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            _archiveItems.Add(item);
            addedItems.Add(item);
        }

        if (addedItems.Count == 0)
        {
            ArchiveItem? existingMatch = _archiveItems.FirstOrDefault(existing =>
                newItems.Any(candidate => string.Equals(candidate.Path, existing.Path, StringComparison.OrdinalIgnoreCase)));
            if (existingMatch != null)
            {
                SelectArchiveByPath(existingMatch.Path);
                await LoadArchiveSelectionAsync(existingMatch);
                SetReady("Selected the already loaded package.");
            }

            return;
        }

        RefreshArchiveRows(preserveSelection: addedItems[0].Path);
        await LoadArchiveSelectionAsync(addedItems[0]);
        SetReady($"Added {addedItems.Count} file(s).");
    }

    private static List<ArchiveItem> CreateArchiveItems(IEnumerable<string> paths)
    {
        List<ArchiveItem> items = new();
        foreach (string path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            bool isSg3 = path.EndsWith(".sg3", StringComparison.OrdinalIgnoreCase);
            bool is555 = path.EndsWith(".555", StringComparison.OrdinalIgnoreCase);
            if (isSg3 || is555)
            {
                items.Add(new ArchiveItem
                {
                    Path = path,
                    SourceDirectory = System.IO.Path.GetDirectoryName(path),
                    IsLoose555 = is555
                });
            }
        }

        return items;
    }

    private void RefreshArchiveRows(string? preserveSelection = null)
    {
        _suppressArchiveSelectionChanged = true;
        try
        {
            _archiveRows.Clear();
            foreach (ArchiveItem archiveItem in SortArchiveItems(_archiveItems))
            {
                _archiveRows.Add(new SgArchiveRow
                {
                    ArchiveItem = archiveItem,
                    DisplayName = archiveItem.DisplayName,
                    Path = archiveItem.Path,
                    TypeText = archiveItem.IsLoose555 ? "555" : "SG3",
                    StateText = GetArchiveStateText(archiveItem)
                });
            }

            if (!string.IsNullOrWhiteSpace(preserveSelection))
            {
                ArchivesListBox.SelectedItem = _archiveRows.FirstOrDefault(x =>
                    string.Equals(x.ArchiveItem.Path, preserveSelection, StringComparison.OrdinalIgnoreCase));
            }
        }
        finally
        {
            _suppressArchiveSelectionChanged = false;
        }

        UpdateUiState();
    }

    private void RefreshImageRows()
    {
        int? preferredDisplayId = _currentImage?.DisplayId;
        _suppressImageSelectionChanged = true;
        try
        {
            _imageRows.Clear();
            _currentImage = null;
            ClearPreview();

            if (_currentArchiveItem?.Container == null)
            {
                PackageInfoTextBlock.Text = "Package:";
                InfoTextBlock.Text = "Select a package and an image.";
                UpdateUiState();
                return;
            }

            IEnumerable<ImageEntry> images = _currentArchiveItem.Container.Images.Where(IsDisplayableImage);
            if (_hideSystemItems)
            {
                images = images.Where(static image => !BatchWorkspace.IsSystemImage(image));
            }

            foreach (ImageEntry image in SortImages(images))
            {
                _imageRows.Add(new SgImageRow
                {
                    Image = image,
                    DisplayIdText = image.DisplayId.ToString("D4"),
                    Name = image.Name,
                    GroupName = image.GroupName,
                    SubgroupName = image.SubgroupName,
                    TypeText = $"{image.Record.DrawType} {SgImageLayout.DescribeKind(image.Record.Kind)}",
                    SizeText = $"{image.Record.Width}x{image.Record.Height}",
                    Source555Name = string.IsNullOrWhiteSpace(image.Source555Name) ? "-" : image.Source555Name,
                    MirrorText = GetMirrorDisplayText(image)
                });
            }

            PackageInfoTextBlock.Text = BuildPackageInfoText(_currentArchiveItem.Container);
            InfoTextBlock.Text = _imageRows.Count > 0
                ? $"Loaded {_imageRows.Count} record(s). Select an item to load its preview."
                : "This package does not contain any displayable image records.";

            if (preferredDisplayId.HasValue)
            {
                ImagesListBox.SelectedItem = _imageRows.FirstOrDefault(x => x.Image.DisplayId == preferredDisplayId.Value);
            }
        }
        finally
        {
            _suppressImageSelectionChanged = false;
        }

        UpdateUiState();
    }

    private void RefreshImageRowsKeepingSelection()
    {
        int? preferredDisplayId = _currentImage?.DisplayId;
        RefreshImageRows();
        _ = SelectImageAndUpdatePreviewAsync(preferredDisplayId);
    }

    private void ApplyHideSystemItems()
    {
        int? preferredDisplayId = _currentImage?.DisplayId;
        RefreshImageRows();
        _ = SelectImageAndUpdatePreviewAsync(preferredDisplayId);
    }

    private static async Task EnsureArchiveLoadedAsync(ArchiveItem archiveItem)
    {
        if (archiveItem.IsLoaded || !string.IsNullOrWhiteSpace(archiveItem.LoadError))
        {
            return;
        }

        archiveItem.LoadingTask ??= Task.Run(() => ArchiveRepository.LoadArchive(archiveItem));
        try
        {
            archiveItem.Container = await archiveItem.LoadingTask;
            archiveItem.IsLoaded = true;
        }
        catch (Exception ex)
        {
            archiveItem.LoadError = ex.Message;
            throw;
        }
        finally
        {
            archiveItem.LoadingTask = null;
        }
    }

    private async Task LoadArchiveSelectionAsync(ArchiveItem? archiveItem)
    {
        _currentArchiveItem = archiveItem;
        if (archiveItem == null)
        {
            RefreshImageRows();
            return;
        }

        if (!string.IsNullOrWhiteSpace(archiveItem.LoadError))
        {
            RefreshImageRows();
            SetError($"{archiveItem.DisplayName} could not be loaded: {archiveItem.LoadError}");
            return;
        }

        if (!archiveItem.IsLoaded)
        {
            try
            {
                SetBusy($"Loading {archiveItem.DisplayName}...", "Reading SG3 records and source data...");
                await EnsureArchiveLoadedAsync(archiveItem);
            }
            catch (Exception ex)
            {
                RefreshArchiveRows(preserveSelection: archiveItem.Path);
                RefreshImageRows();
                SetError("Load failed.");
                await Dialogs.ShowMessageAsync(this, "Load Error", $"{archiveItem.DisplayName}:{Environment.NewLine}{ex.Message}");
                return;
            }

            if (!ReferenceEquals(_currentArchiveItem, archiveItem))
            {
                return;
            }
        }

        RefreshImageRows();
        await SelectImageAndUpdatePreviewAsync();
        SetReady(_imageRows.Count > 0
            ? $"Selected {archiveItem.DisplayName}. Loaded {_imageRows.Count} record(s)."
            : $"Selected {archiveItem.DisplayName}. This package does not contain any displayable image records.");
    }

    private void SelectArchiveByPath(string path)
    {
        SgArchiveRow? row = _archiveRows.FirstOrDefault(x => string.Equals(x.ArchiveItem.Path, path, StringComparison.OrdinalIgnoreCase));
        if (row != null)
        {
            _suppressArchiveSelectionChanged = true;
            try
            {
                ArchivesListBox.SelectedItem = row;
            }
            finally
            {
                _suppressArchiveSelectionChanged = false;
            }
        }
    }

    private ArchiveItem? GetSelectedArchiveItem()
    {
        return (ArchivesListBox.SelectedItem as SgArchiveRow)?.ArchiveItem;
    }

    private ImageEntry? GetSelectedImage()
    {
        return (ImagesListBox.SelectedItem as SgImageRow)?.Image;
    }

    private void ClearPreview()
    {
        _previewAnimationTimer.Stop();
        _previewAnimationPlan = null;
        _previewAnimationFrameIndex = 0;
        _previewAnimationDirection = 1;
        _previewRequestVersion++;
        PreviewImage.Source = null;
        OverlayTextBlock.IsVisible = true;
        ReplaceImageButton.IsEnabled = false;
        SaveImageButton.IsEnabled = false;
        AnimatePreviewCheckBox.IsEnabled = false;
    }

    private async Task UpdatePreviewAsync()
    {
        ImageEntry? image = GetSelectedImage();
        _currentImage = image;
        if (image == null)
        {
            ClearPreview();
            InfoTextBlock.Text = "Select a package and an image.";
            UpdateUiState();
            return;
        }

        try
        {
            SgAnimationPlan plan = BuildPreviewAnimation(image);
            int selectedFrameIndex = plan.IndexOfImage(image.Record.Index);
            _previewAnimationDirection = 1;
            _previewAnimationFrameIndex = Math.Max(0, selectedFrameIndex);
            if (AnimatePreviewCheckBox.IsChecked == true && plan.IsAnimated)
            {
                _previewAnimationTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(16, plan.IntervalMs));
                await ShowPreviewFrameAsync(image, plan.Frames[_previewAnimationFrameIndex], _previewAnimationFrameIndex + 1, plan.Frames.Count);
                if (ReferenceEquals(image, GetSelectedImage()))
                {
                    _previewAnimationTimer.Start();
                }
            }
            else
            {
                _previewAnimationTimer.Stop();
                SgAnimationFrame frame = selectedFrameIndex >= 0
                    ? plan.Frames[selectedFrameIndex]
                    : new SgAnimationFrame { Image = image.Record.Index };
                await ShowPreviewFrameAsync(image, frame, _previewAnimationFrameIndex + 1, plan.Frames.Count);
            }
        }
        catch (Exception ex)
        {
            _previewAnimationTimer.Stop();
            PreviewImage.Source = null;
            OverlayTextBlock.IsVisible = true;
            InfoTextBlock.Text = "Preview could not be created: " + ex.Message;
            SaveImageButton.IsEnabled = false;
            ReplaceImageButton.IsEnabled = false;
        }

        UpdateUiState();
    }

    private async Task SaveSelectedImageAsync()
    {
        ImageEntry? image = GetSelectedImage();
        if (image == null)
        {
            return;
        }

        string? path = await FilePickers.SaveFileAsync(this, "Save image", $"{image.DisplayId:D4}.png", new FileFilter("PNG image", ".png"));
        if (path == null)
        {
            return;
        }

        try
        {
            await Task.Run(() => SgPng.Save(ImagingCodec.DecodeImage(image.Container, image), path));
            SetReady("Image exported.");
        }
        catch (Exception ex)
        {
            SetError("Image export failed.");
            await Dialogs.ShowMessageAsync(this, "Save Image Failed", ex.Message);
        }
    }

    private async Task ReplaceSelectedImageAsync()
    {
        ImageEntry? image = GetSelectedImage();
        if (image == null)
        {
            return;
        }

        string? blocker = SgArchive.GetReplaceBlocker(image.Container, image);
        if (blocker != null)
        {
            await Dialogs.ShowMessageAsync(this, "Replace Image", blocker);
            return;
        }

        string? path = await FilePickers.OpenFileAsync(this, "Replace image", new FileFilter("Images", BitmapInterop.ImportExtensions));
        if (path == null)
        {
            return;
        }

        try
        {
            Tuple<int, int> expectedSize = SgArchive.GetImageSize(image.Container, image.Record);
            SgPixels source = await Task.Run(() => BitmapInterop.LoadImageFile(path));
            if (source.Width != expectedSize.Item1 || source.Height != expectedSize.Item2)
            {
                throw new InvalidOperationException(
                    $"Image size must be {expectedSize.Item1}x{expectedSize.Item2}, but the file is {source.Width}x{source.Height}.");
            }

            ImagingCodec.SetReplacement(image, source);
            RefreshArchiveRows(preserveSelection: _currentArchiveItem?.Path);
            RefreshImageRows();
            await SelectImageAndUpdatePreviewAsync(image.DisplayId);
            SetReady("Replacement image loaded.");
        }
        catch (Exception ex)
        {
            SetError("Image replace failed.");
            await Dialogs.ShowMessageAsync(this, "Replace Image Failed", ex.Message);
        }
    }

    private async Task SelectImageAndUpdatePreviewAsync(int? preferredDisplayId = null)
    {
        if (_imageRows.Count == 0)
        {
            _currentImage = null;
            ClearPreview();
            UpdateUiState();
            return;
        }

        int selectedIndex = 0;
        if (preferredDisplayId.HasValue)
        {
            for (int i = 0; i < _imageRows.Count; i++)
            {
                if (_imageRows[i].Image.DisplayId == preferredDisplayId.Value)
                {
                    selectedIndex = i;
                    break;
                }
            }
        }

        _suppressImageSelectionChanged = true;
        try
        {
            ImagesListBox.SelectedIndex = selectedIndex;
        }
        finally
        {
            _suppressImageSelectionChanged = false;
        }

        ImagesListBox.ScrollIntoView(selectedIndex);
        await UpdatePreviewAsync();
    }

    private static string BuildImageInfoText(ImageEntry frameImage, int frameNumber, int totalFrames, SgAnimationPlan? plan)
    {
        ImageRecord record = frameImage.Record;
        StructuralSubgroup? group = frameImage.Group;
        ImageNameResolution? resolution = frameImage.Resolution;
        Tuple<int, int> decodedSize = SgArchive.GetImageSize(frameImage.Container, record);
        string sizeText = decodedSize.Item1 == record.Width && decodedSize.Item2 == record.Height
            ? $"{record.Width}x{record.Height}"
            : $"{record.Width}x{record.Height} (drawn {decodedSize.Item1}x{decodedSize.Item2})";
        string groupText = group == null
            ? "-"
            : group.IsSystemBlock
                ? $"system images {group.StartImage:D4}-{group.EndImage:D4}"
                : $"{group.GroupNumber} (images {group.StartImage:D4}-{group.EndImage:D4})";
        string tagText = resolution?.TagId == null
            ? "-"
            : $"{resolution.TagId} {resolution.TagName ?? string.Empty}".TrimEnd();
        string kindText = $"{SgImageLayout.DescribeKind(record.Kind)} (draw type {record.DrawType}"
            + (record.IsFullyCompressed ? ", compressed" : string.Empty)
            + (record.IsExternal ? ", external" : string.Empty)
            + (record.HasIsometricTop ? ", top" : string.Empty)
            + ")";
        string bitmapText = frameImage.Bitmap == null ? "-" : $"{record.BitmapId} {frameImage.Bitmap.FileName}";
        string sourceText = !string.IsNullOrWhiteSpace(frameImage.Source555Name)
            ? frameImage.Source555Name
            : string.IsNullOrWhiteSpace(frameImage.Expected555Name) ? "-" : frameImage.Expected555Name + " (missing)";
        return string.Join(Environment.NewLine, new[]
        {
            $"ID: {frameImage.DisplayId:D4}",
            $"Name: {frameImage.Name}",
            $"Group: {frameImage.GroupName}",
            $"Subgroup: {frameImage.SubgroupName}",
            $"Name source: {frameImage.NameSource}",
            $"Image group: {groupText}",
            $"Image tag: {tagText}",
            $"Runtime ID: {resolution?.RuntimeImageId?.ToString() ?? "-"}",
            $"Kind: {kindText}",
            $"Size: {sizeText}",
            $"Sprite offset: {record.SpriteOffsetX}, {record.SpriteOffsetY}",
            $"Animation frames: {record.NumSprites}, speed {record.SpeedId}{(record.CanReverse ? ", forward and back" : string.Empty)}",
            $"Bitmap: {bitmapText}",
            $"Source: {sourceText}",
            $"Mirror of: {GetMirrorDisplayText(frameImage)}",
            $"State: {(frameImage.IsModified ? "Modified" : "Original")}",
            $"Frame: {frameNumber}/{Math.Max(1, totalFrames)}",
            $"Animation: {plan?.Description ?? "-"}"
        });
    }

    private static string BuildPackageInfoText(SgContainer container)
    {
        string text = $"Package: {container.DisplayName}";
        if (container.LibrarySlot is int slot)
        {
            text += $" | slot {slot}";
            if (container.FirstTag is int firstTag)
            {
                text += container.TagCount > 0
                    ? $", tags {firstTag}-{firstTag + container.TagCount - 1}"
                    : ", no tags";
                if (!container.TagsMatchSlot)
                {
                    text += $" (slot expects {container.ExpectedTagCount})";
                }
            }

            if (container.LibrarySlotCandidates.Length > 1)
            {
                text += " (slot " + string.Join("/", container.LibrarySlotCandidates) + ")";
            }
        }

        if (container.GameSkipsSystemImages)
        {
            text += " | system images skipped by the game";
        }

        return text;
    }

    private static string GetArchiveStateText(ArchiveItem archiveItem)
    {
        if (!string.IsNullOrEmpty(archiveItem.LoadError))
        {
            return "Error";
        }

        if (archiveItem.Container != null && archiveItem.Container.HasPendingChanges)
        {
            return "Unsaved";
        }

        return archiveItem.WasSaved ? "Saved" : "Unchanged";
    }

    private static string GetMirrorDisplayText(ImageEntry image)
    {
        if (image.Record.MirrorOfIndex.HasValue)
        {
            return image.Record.MirrorOfIndex.Value.ToString("D4");
        }

        return image.Record.IsMirror ? "?" : "-";
    }

    private static ImageEntry? FindImage(SgContainer container, int recordIndex)
    {
        int position = recordIndex - 1;
        if (position >= 0 && position < container.Images.Count && container.Images[position].Record.Index == recordIndex)
        {
            return container.Images[position];
        }

        return container.Images.FirstOrDefault(x => x.Record.Index == recordIndex);
    }

    /// <summary>Draws one animation frame: the building base (if any) at (0, 0) and the frame at its place.</summary>
    private static PreviewFrame ComposePreviewFrame(SgContainer container, SgAnimationPlan? plan, SgAnimationFrame frame)
    {
        Tuple<int, int> frameSize = SgArchive.GetImageSize(container, container.Records[frame.Image]);
        var frameBounds = new SgRect(frame.X, frame.Y, frameSize.Item1, frameSize.Item2);
        SgRect bounds = plan == null || plan.Bounds.IsEmpty ? frameBounds : SgRect.Union(plan.Bounds, frameBounds);
        int width = Math.Max(1, bounds.Width);
        int height = Math.Max(1, bounds.Height);
        var canvas = new uint[width * height];

        if (plan?.BaseImage is int baseIndex)
        {
            ImageEntry? baseImage = FindImage(container, baseIndex);
            if (baseImage != null)
            {
                DrawOver(canvas, width, height, ImagingCodec.DecodeImage(container, baseImage), -bounds.X, -bounds.Y);
            }
        }

        if (plan?.BaseImage != frame.Image)
        {
            ImageEntry? frameImage = FindImage(container, frame.Image);
            if (frameImage != null)
            {
                DrawOver(canvas, width, height, ImagingCodec.DecodeImage(container, frameImage), frame.X - bounds.X, frame.Y - bounds.Y);
            }
        }

        return new PreviewFrame { Width = width, Height = height, Argb = canvas };
    }

    /// <summary>Source-over blend of straight-alpha pixels onto a straight-alpha canvas.</summary>
    private static void DrawOver(uint[] canvas, int canvasWidth, int canvasHeight, SgPixels source, int left, int top)
    {
        for (int y = 0; y < source.Height; y++)
        {
            int targetY = top + y;
            if (targetY < 0 || targetY >= canvasHeight)
            {
                continue;
            }

            for (int x = 0; x < source.Width; x++)
            {
                int targetX = left + x;
                if (targetX < 0 || targetX >= canvasWidth)
                {
                    continue;
                }

                uint src = source.Argb[y * source.Width + x];
                uint srcAlpha = src >> 24;
                if (srcAlpha == 0)
                {
                    continue;
                }

                int index = targetY * canvasWidth + targetX;
                if (srcAlpha == 255)
                {
                    canvas[index] = src;
                    continue;
                }

                canvas[index] = Blend(canvas[index], src, srcAlpha);
            }
        }
    }

    private static uint Blend(uint dst, uint src, uint srcAlpha)
    {
        uint dstAlpha = dst >> 24;
        uint outAlpha = srcAlpha + dstAlpha * (255 - srcAlpha) / 255;
        if (outAlpha == 0)
        {
            return 0;
        }

        uint Channel(int shift)
        {
            uint s = (src >> shift) & 0xFF;
            uint d = (dst >> shift) & 0xFF;
            return (s * srcAlpha + d * dstAlpha * (255 - srcAlpha) / 255) / outAlpha;
        }

        return (outAlpha << 24) | (Channel(16) << 16) | (Channel(8) << 8) | Channel(0);
    }

    private async Task ShowPreviewFrameAsync(ImageEntry selectedImage, SgAnimationFrame frame, int frameNumber, int totalFrames)
    {
        SgAnimationPlan? plan = _previewAnimationPlan;
        SgContainer container = selectedImage.Container;
        int requestVersion = ++_previewRequestVersion;
        PreviewFrame preview = await Task.Run(() => ComposePreviewFrame(container, plan, frame));
        if (requestVersion != _previewRequestVersion || !ReferenceEquals(selectedImage, GetSelectedImage()))
        {
            return;
        }

        ImageEntry frameImage = FindImage(container, frame.Image) ?? selectedImage;
        _previewBitmap = BitmapInterop.ToBitmap(preview.Argb, preview.Width, preview.Height, _previewBitmap);
        PreviewImage.Source = null;
        PreviewImage.Source = _previewBitmap;
        ApplyZoom();
        PreviewImage.InvalidateVisual();
        OverlayTextBlock.IsVisible = false;
        PackageInfoTextBlock.Text = BuildPackageInfoText(container);
        InfoTextBlock.Text = BuildImageInfoText(frameImage, frameNumber, totalFrames, plan);
        SaveImageButton.IsEnabled = true;
        ReplaceImageButton.IsEnabled = AnimatePreviewCheckBox.IsChecked != true
            && SgArchive.GetReplaceBlocker(container, selectedImage) == null;
    }

    private SgAnimationPlan BuildPreviewAnimation(ImageEntry selectedImage)
    {
        SgAnimationPlan plan = SgAnimation.Find(selectedImage.Container, selectedImage);
        _previewAnimationPlan = plan;
        AnimatePreviewCheckBox.IsEnabled = plan.IsAnimated;
        _suppressAnimatePreviewToggle = true;
        try
        {
            AnimatePreviewCheckBox.IsChecked = plan.IsAnimated && _animatePreviewPreferred;
        }
        finally
        {
            _suppressAnimatePreviewToggle = false;
        }

        return plan;
    }

    private static bool IsDisplayableImage(ImageEntry image)
    {
        return image?.Record != null
            && image.Record.Width > 0
            && image.Record.Height > 0
            && (image.Record.HasData || image.Record.IsMirror || image.Record.MirrorOfIndex.HasValue);
    }

    private void ApplyZoom()
    {
        int zoom = ZoomComboBox.SelectedIndex switch
        {
            1 => 1,
            2 => 2,
            3 => 4,
            _ => 0
        };

        if (zoom == 0 || _previewBitmap == null)
        {
            PreviewScrollViewer.HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
            PreviewScrollViewer.VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
            int fitScale = GetIntegerFitScale();
            if (fitScale > 1 && _previewBitmap != null)
            {
                // Small sprites are enlarged by whole pixels so they stay sharp.
                PreviewImage.Stretch = Stretch.Fill;
                PreviewImage.StretchDirection = StretchDirection.Both;
                PreviewImage.Width = _previewBitmap.PixelSize.Width * fitScale;
                PreviewImage.Height = _previewBitmap.PixelSize.Height * fitScale;
                return;
            }

            PreviewImage.Stretch = Stretch.Uniform;
            PreviewImage.StretchDirection = StretchDirection.DownOnly;
            PreviewImage.Width = double.NaN;
            PreviewImage.Height = double.NaN;
            return;
        }

        PreviewScrollViewer.HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
        PreviewScrollViewer.VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
        PreviewImage.Stretch = Stretch.Fill;
        PreviewImage.StretchDirection = StretchDirection.Both;
        PreviewImage.Width = _previewBitmap.PixelSize.Width * zoom;
        PreviewImage.Height = _previewBitmap.PixelSize.Height * zoom;
    }

    private int GetIntegerFitScale()
    {
        if (_previewBitmap == null)
        {
            return 1;
        }

        Thickness margin = PreviewImage.Margin;
        double availableWidth = PreviewScrollViewer.Bounds.Width - margin.Left - margin.Right;
        double availableHeight = PreviewScrollViewer.Bounds.Height - margin.Top - margin.Bottom;
        double fit = Math.Min(availableWidth / _previewBitmap.PixelSize.Width, availableHeight / _previewBitmap.PixelSize.Height);
        return double.IsFinite(fit) ? Math.Clamp((int)Math.Floor(fit), 1, 6) : 1;
    }

    private void PreviewScrollViewer_SizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (ZoomComboBox.SelectedIndex <= 0)
        {
            ApplyZoom();
        }
    }

    private void SetBusy(string title, string message)
    {
        StatusBanner.Set(StatusSeverity.Informational, title, message);
    }

    private void SetReady(string message)
    {
        StatusBanner.Set(StatusSeverity.Success, "Ready", message);
        UpdateUiState();
    }

    private void SetError(string message)
    {
        StatusBanner.Set(StatusSeverity.Error, "Error", message);
        UpdateUiState();
    }

    private void UpdateUiState()
    {
        bool hasLoadedArchive = _currentArchiveItem?.Container != null;
        bool hasImage = _currentImage != null;
        SaveButton.IsEnabled = hasLoadedArchive;
        SaveAllButton.IsEnabled = _archiveItems.Any(static x => x.Container != null && (x.Container.HasPendingChanges || x.Container.IsLoose555));
        SaveImageButton.IsEnabled = hasImage && PreviewImage.Source != null;
        if (!hasImage || AnimatePreviewCheckBox.IsChecked == true || _currentImage?.Record.IsMirror == true)
        {
            ReplaceImageButton.IsEnabled = false;
        }
    }

    private async void OpenButton_Click(object? sender, RoutedEventArgs e) => await PromptOpenAsync();

    private async void SaveButton_Click(object? sender, RoutedEventArgs e) => await PromptSaveAsync();

    private async void SaveAllButton_Click(object? sender, RoutedEventArgs e) => await PromptSaveAllAsync();

    private async void BatchExportButton_Click(object? sender, RoutedEventArgs e) => await PromptBatchExportAsync();

    private async void BatchImportButton_Click(object? sender, RoutedEventArgs e) => await PromptBatchImportAsync();

    private async void SaveImageButton_Click(object? sender, RoutedEventArgs e) => await SaveSelectedImageAsync();

    private async void ReplaceImageButton_Click(object? sender, RoutedEventArgs e) => await ReplaceSelectedImageAsync();

    private async void ArchivesListBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressArchiveSelectionChanged)
        {
            return;
        }

        await LoadArchiveSelectionAsync(GetSelectedArchiveItem());
    }

    private async void ImagesListBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressImageSelectionChanged)
        {
            return;
        }

        await UpdatePreviewAsync();
    }

    private async void PreviewAnimationTimer_Tick(object? sender, EventArgs e)
    {
        ImageEntry? selectedImage = GetSelectedImage();
        SgAnimationPlan? plan = _previewAnimationPlan;
        if (selectedImage == null || AnimatePreviewCheckBox.IsChecked != true || plan == null || !plan.IsAnimated)
        {
            _previewAnimationTimer.Stop();
            return;
        }

        int count = plan.Frames.Count;
        if (plan.PingPong)
        {
            _previewAnimationFrameIndex += _previewAnimationDirection;
            if (_previewAnimationFrameIndex >= count)
            {
                _previewAnimationFrameIndex = Math.Max(0, count - 2);
                _previewAnimationDirection = -1;
            }
            else if (_previewAnimationFrameIndex < 0)
            {
                _previewAnimationFrameIndex = count > 1 ? 1 : 0;
                _previewAnimationDirection = 1;
            }
        }
        else
        {
            _previewAnimationFrameIndex = (_previewAnimationFrameIndex + 1) % count;
        }

        try
        {
            await ShowPreviewFrameAsync(selectedImage, plan.Frames[_previewAnimationFrameIndex], _previewAnimationFrameIndex + 1, count);
        }
        catch
        {
            _previewAnimationTimer.Stop();
        }
    }

    private void HideSystemItemsCheckBox_Changed(object? sender, RoutedEventArgs e)
    {
        if (_suppressHideSystemToggle)
        {
            return;
        }

        bool hide = HideSystemItemsCheckBox.IsChecked != false;
        if (hide == _hideSystemItems)
        {
            return;
        }

        _hideSystemItems = hide;
        HideSystemItemsChanged?.Invoke(this, hide);
        ApplyHideSystemItems();
    }

    private async void AnimatePreviewCheckBox_Changed(object? sender, RoutedEventArgs e)
    {
        if (_suppressAnimatePreviewToggle)
        {
            return;
        }

        _animatePreviewPreferred = AnimatePreviewCheckBox.IsChecked == true;
        await UpdatePreviewAsync();
    }

    private void ZoomComboBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (PreviewImage != null)
        {
            ApplyZoom();
        }
    }

    private async void SortHeader_Tapped(object? sender, TappedEventArgs e)
    {
        if (sender is not TextBlock { Tag: string tag })
        {
            return;
        }

        string[] parts = tag.Split(':');
        if (parts.Length != 2)
        {
            return;
        }

        bool isArchive = string.Equals(parts[0], "Archive", StringComparison.Ordinal);
        bool additive = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        ToggleSort(isArchive ? _archiveSortCriteria : _imageSortCriteria, parts[1], additive);
        UpdateSortHeaderButtons();

        if (isArchive)
        {
            RefreshArchiveRows(_currentArchiveItem?.Path);
            return;
        }

        int? preferredDisplayId = _currentImage?.DisplayId;
        RefreshImageRows();
        await SelectImageAndUpdatePreviewAsync(preferredDisplayId);
    }

    private static void ToggleSort(List<SortCriterion> criteria, string key, bool additive)
    {
        SortCriterion? existing = criteria.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.Ordinal));
        if (!additive)
        {
            bool descending = existing != null && !existing.Descending;
            criteria.Clear();
            criteria.Add(new SortCriterion { Key = key, Descending = descending });
            return;
        }

        if (existing == null)
        {
            criteria.Add(new SortCriterion { Key = key });
        }
        else
        {
            existing.Descending = !existing.Descending;
        }
    }

    private IEnumerable<ArchiveItem> SortArchiveItems(IEnumerable<ArchiveItem> items)
    {
        List<ArchiveItem> ordered = items.ToList();
        ordered.Sort((a, b) =>
        {
            foreach (SortCriterion criterion in _archiveSortCriteria)
            {
                int result = criterion.Key switch
                {
                    "Type" => a.IsLoose555.CompareTo(b.IsLoose555),
                    "State" => string.Compare(GetArchiveStateText(a), GetArchiveStateText(b), StringComparison.OrdinalIgnoreCase),
                    _ => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase)
                };

                if (result != 0)
                {
                    return criterion.Descending ? -result : result;
                }
            }

            return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
        });

        return ordered;
    }

    private IEnumerable<ImageEntry> SortImages(IEnumerable<ImageEntry> images)
    {
        List<ImageEntry> ordered = images.ToList();
        ordered.Sort((a, b) =>
        {
            foreach (SortCriterion criterion in _imageSortCriteria)
            {
                int result = CompareImageEntriesByKey(a, b, criterion.Key);
                if (result != 0)
                {
                    return criterion.Descending ? -result : result;
                }
            }

            return a.DisplayId.CompareTo(b.DisplayId);
        });

        return ordered;
    }

    private static int CompareImageEntriesByKey(ImageEntry a, ImageEntry b, string key)
    {
        return key switch
        {
            "Name" => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase),
            "Group" => string.Compare(a.GroupName, b.GroupName, StringComparison.OrdinalIgnoreCase),
            "Subgroup" => string.Compare(a.SubgroupName, b.SubgroupName, StringComparison.OrdinalIgnoreCase),
            "Type" => a.Record.DrawType != b.Record.DrawType
                ? a.Record.DrawType.CompareTo(b.Record.DrawType)
                : a.Record.Kind.CompareTo(b.Record.Kind),
            "Size" => a.Record.Width != b.Record.Width
                ? a.Record.Width.CompareTo(b.Record.Width)
                : a.Record.Height.CompareTo(b.Record.Height),
            "Source" => string.Compare(a.Source555Name, b.Source555Name, StringComparison.OrdinalIgnoreCase),
            "Mirror" => Nullable.Compare(a.Record.MirrorOfIndex, b.Record.MirrorOfIndex),
            _ => a.DisplayId.CompareTo(b.DisplayId)
        };
    }

    private void UpdateSortHeaderButtons()
    {
        UpdateSortHeader(ArchiveDisplayNameSortButton, "Available Files", _archiveSortCriteria, "DisplayName");
        UpdateSortHeader(ArchiveTypeSortButton, "Type", _archiveSortCriteria, "Type");
        UpdateSortHeader(ArchiveStateSortButton, "State", _archiveSortCriteria, "State");
        UpdateSortHeader(ImageIdSortButton, "ID", _imageSortCriteria, "Id");
        UpdateSortHeader(ImageNameSortButton, "Name", _imageSortCriteria, "Name");
        UpdateSortHeader(ImageGroupSortButton, "Group", _imageSortCriteria, "Group");
        UpdateSortHeader(ImageSubgroupSortButton, "Subgroup", _imageSortCriteria, "Subgroup");
        UpdateSortHeader(ImageTypeSortButton, "Type", _imageSortCriteria, "Type");
        UpdateSortHeader(ImageSizeSortButton, "Size", _imageSortCriteria, "Size");
        UpdateSortHeader(ImageSourceSortButton, "Source", _imageSortCriteria, "Source");
        UpdateSortHeader(ImageMirrorSortButton, "Mirror", _imageSortCriteria, "Mirror");
    }

    private static void UpdateSortHeader(TextBlock textBlock, string baseText, List<SortCriterion> criteria, string key)
    {
        int index = criteria.FindIndex(x => string.Equals(x.Key, key, StringComparison.Ordinal));
        if (index < 0)
        {
            textBlock.Text = baseText;
            return;
        }

        string arrow = criteria[index].Descending ? "\u25BC" : "\u25B2";
        string order = criteria.Count > 1 ? (index + 1).ToString() : string.Empty;
        textBlock.Text = $"{baseText} {arrow}{order}";
    }
}
