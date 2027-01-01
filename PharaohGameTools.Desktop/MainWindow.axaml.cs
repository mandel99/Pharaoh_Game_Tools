using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform;
using PharaohGameTools.Desktop.Infrastructure;
using System.Text;

namespace PharaohGameTools.Desktop;

public partial class MainWindow : Window
{
    private const double MinimumWidth = 900;
    private const double MinimumHeight = 600;
    private readonly LayoutSettings _layoutSettings;
    private bool _closeConfirmed;
    private bool _closePromptInProgress;
    private PixelPoint _lastNormalPosition;
    private Size _lastNormalSize;

    public MainWindow()
    {
        InitializeComponent();
        _layoutSettings = LayoutSettingsStore.Load();
        ApplyWindowLayout();
        SgToolViewHost.ApplyLayout(_layoutSettings.SgTool);
        PakToolViewHost.ApplyLayout(_layoutSettings.PakTool);
        SgToolViewHost.HideSystemItemsChanged += (_, hide) => MenuHideSystemItemsItem.IsChecked = hide;

        PositionChanged += (_, _) => TrackNormalBounds();
        SizeChanged += (_, _) => TrackNormalBounds();
        UpdateMenuForActiveTab();
    }

    private int SelectedTab => ToolTabs.SelectedIndex;

    private void ApplyWindowLayout()
    {
        MainWindowLayoutSettings settings = _layoutSettings.MainWindow;
        _lastNormalSize = new Size(Width, Height);
        if (!settings.HasSavedBounds)
        {
            return;
        }

        Width = Math.Max(MinimumWidth, settings.Width);
        Height = Math.Max(MinimumHeight, settings.Height);
        _lastNormalSize = new Size(Width, Height);
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = new PixelPoint(settings.X, settings.Y);
        _lastNormalPosition = Position;
        if (settings.IsMaximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        EnsureOnScreen();
        TrackNormalBounds();
    }

    private void EnsureOnScreen()
    {
        Screen? screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen == null)
        {
            return;
        }

        PixelRect workArea = screen.WorkingArea;
        double scale = screen.Scaling;
        var size = new PixelSize((int)(Bounds.Width * scale), (int)(Bounds.Height * scale));
        var bounds = new PixelRect(Position, size);
        if (workArea.Contains(bounds.TopLeft) && workArea.Contains(new PixelPoint(bounds.X + 40, bounds.Y + 40)))
        {
            return;
        }

        int x = workArea.X + Math.Max(0, (workArea.Width - size.Width) / 2);
        int y = workArea.Y + Math.Max(0, (workArea.Height - size.Height) / 2);
        Position = new PixelPoint(x, y);
    }

    private void TrackNormalBounds()
    {
        if (WindowState == WindowState.Normal && IsVisible)
        {
            _lastNormalPosition = Position;
            _lastNormalSize = new Size(Width, Height);
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_closeConfirmed || _closePromptInProgress)
        {
            return;
        }

        string unsavedSummary = BuildUnsavedChangesSummary();
        if (string.IsNullOrWhiteSpace(unsavedSummary))
        {
            return;
        }

        e.Cancel = true;
        _closePromptInProgress = true;
        _ = ConfirmCloseWithUnsavedChangesAsync(unsavedSummary);
    }

    protected override void OnClosed(EventArgs e)
    {
        BikPlayerViewHost.Shutdown();
        MainWindowLayoutSettings settings = _layoutSettings.MainWindow;
        settings.HasSavedBounds = true;
        settings.X = _lastNormalPosition.X;
        settings.Y = _lastNormalPosition.Y;
        settings.Width = _lastNormalSize.Width;
        settings.Height = _lastNormalSize.Height;
        settings.IsMaximized = WindowState == WindowState.Maximized;
        _layoutSettings.SgTool = SgToolViewHost.CaptureLayout();
        _layoutSettings.PakTool = PakToolViewHost.CaptureLayout();
        LayoutSettingsStore.Save(_layoutSettings);
        base.OnClosed(e);
    }

    private async Task ConfirmCloseWithUnsavedChangesAsync(string unsavedSummary)
    {
        try
        {
            DialogResult result = await Dialogs.AskAsync(
                this,
                "Unsaved Changes",
                "The following tools contain unsaved changes:"
                    + Environment.NewLine + Environment.NewLine
                    + unsavedSummary
                    + Environment.NewLine + Environment.NewLine
                    + "Do you want to close the application without saving?",
                "Close Without Saving");
            if (result == DialogResult.Primary)
            {
                _closeConfirmed = true;
                Close();
            }
        }
        finally
        {
            _closePromptInProgress = false;
        }
    }

    private string BuildUnsavedChangesSummary()
    {
        var lines = new StringBuilder();
        if (SgToolViewHost.HasUnsavedArchiveChanges())
        {
            lines.AppendLine("- SG3 Tool");
        }

        if (TextToolViewHost.HasUnsavedDocumentChanges())
        {
            lines.AppendLine("- Text Tool");
        }

        if (PakToolViewHost.HasUnsavedPakChanges())
        {
            lines.AppendLine("- PAK Tool");
        }

        return lines.ToString().TrimEnd();
    }

    private async void OpenFileMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        switch (SelectedTab)
        {
            case 0:
                await SgToolViewHost.PromptOpenAsync();
                break;
            case 1:
                await TextToolViewHost.PromptOpenAsync();
                break;
            case 2:
                await PakToolViewHost.PromptOpenAsync();
                break;
            case 3:
                await BikPlayerViewHost.PromptOpenAsync();
                break;
        }
    }

    private async void SaveFileMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        switch (SelectedTab)
        {
            case 0:
                await SgToolViewHost.PromptSaveAsync();
                break;
            case 1:
                await TextToolViewHost.PromptSaveUsingSourceFormatAsync();
                break;
            case 2:
                await PakToolViewHost.PromptSaveAsync();
                break;
            case 3:
                await Dialogs.ShowMessageAsync(this, "Save File", "Bik Player does not save source BIK files. Use Export AVI or Export MP4 inside the tab.");
                break;
        }
    }

    private async void SaveAllMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        if (SelectedTab == 0)
        {
            await SgToolViewHost.PromptSaveAllAsync();
            return;
        }

        await Dialogs.ShowMessageAsync(this, "Save All", "Save All is only available for the sg3/555 tab.");
    }

    private async void BatchExportMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        switch (SelectedTab)
        {
            case 0:
                await SgToolViewHost.PromptBatchExportAsync();
                break;
            case 2:
                await PakToolViewHost.PromptBatchExportAsync();
                break;
            default:
                await Dialogs.ShowMessageAsync(this, "Batch Export", "Batch export is not available for the current tab.");
                break;
        }
    }

    private async void BatchImportMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        switch (SelectedTab)
        {
            case 0:
                await SgToolViewHost.PromptBatchImportAsync();
                break;
            case 2:
                await PakToolViewHost.PromptBatchImportAsync();
                break;
            default:
                await Dialogs.ShowMessageAsync(this, "Batch Import", "Batch import is not available for the current tab.");
                break;
        }
    }

    private void HideSystemItemsMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        if (SelectedTab == 0)
        {
            SgToolViewHost.SetHideSystemItems(MenuHideSystemItemsItem.IsChecked);
        }
    }

    private async void SgToolHelpMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        await Dialogs.ShowMessageAsync(this, "sg3/555 Tool Help", HelpTexts.SgTool);
    }

    private async void TextToolHelpMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        await Dialogs.ShowMessageAsync(this, "Text Tool Help", HelpTexts.TextTool);
    }

    private async void PakToolHelpMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        await Dialogs.ShowMessageAsync(this, "PAK Tool Help", HelpTexts.PakTool);
    }

    private async void BikToolHelpMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        await Dialogs.ShowMessageAsync(this, "Bik Player Help", HelpTexts.BikPlayer);
    }

    private void ExitMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    private void ToolTabs_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ReferenceEquals(e.Source, ToolTabs))
        {
            UpdateMenuForActiveTab();
        }
    }

    private void UpdateMenuForActiveTab()
    {
        if (MenuSaveAllItem == null)
        {
            return;
        }

        bool isSgTool = SelectedTab == 0;
        bool isPakTool = SelectedTab == 2;
        MenuSaveAllItem.IsEnabled = isSgTool;
        MenuBatchExportItem.IsEnabled = isSgTool || isPakTool;
        MenuBatchImportItem.IsEnabled = isSgTool || isPakTool;
        MenuHideSystemItemsItem.IsEnabled = isSgTool;
        if (isSgTool)
        {
            MenuHideSystemItemsItem.IsChecked = SgToolViewHost.GetHideSystemItems();
        }
    }
}
