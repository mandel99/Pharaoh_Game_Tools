using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using BinkInspector;
using PharaohGameTools.Desktop.Audio;
using PharaohGameTools.Desktop.Infrastructure;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;

namespace PharaohGameTools.Desktop.Views;

internal sealed class BikThumbnailItem : INotifyPropertyChanged
{
    private string _summaryText = string.Empty;
    private string _overlayText = string.Empty;
    private Bitmap? _previewImage;
    private bool _isLoading;

    public required string FilePath { get; init; }

    public required string DisplayName { get; init; }

    public string SummaryText
    {
        get => _summaryText;
        set => SetField(ref _summaryText, value);
    }

    public string OverlayText
    {
        get => _overlayText;
        set
        {
            if (SetField(ref _overlayText, value))
            {
                OnPropertyChanged(nameof(OverlayVisible));
            }
        }
    }

    public Bitmap? PreviewImage
    {
        get => _previewImage;
        set => SetField(ref _previewImage, value);
    }

    public bool IsLoading
    {
        get => _isLoading;
        set
        {
            if (SetField(ref _isLoading, value))
            {
                OnPropertyChanged(nameof(OverlayVisible));
            }
        }
    }

    public bool OverlayVisible => !_isLoading && !string.IsNullOrWhiteSpace(_overlayText);

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged(string? propertyName)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

public partial class BikPlayerView : UserControl
{
    private const int BikFrameQueueLimit = 12;
    private const int ThumbnailTargetFrameSamplePercent = 10;
    private const int ThumbnailMaxWidth = 152;
    private const int ThumbnailMaxHeight = 92;
    private const double SeekCheckpointIntervalSeconds = 2.0;
    private const string NoVideoText = "Open a BIK video to preview and play it here.";
    private static readonly FileFilter BikFilter = new("BIK video", ".bik");

    private static readonly object s_checkpointCacheSync = new();
    private static readonly Dictionary<string, List<BikDecoderCheckpoint>> s_fileCheckpointCache = new(StringComparer.OrdinalIgnoreCase);

    private readonly DispatcherTimer _playbackTimer;
    private readonly Stopwatch _playbackClock = new();
    private readonly ObservableCollection<BikThumbnailItem> _thumbnailItems = new();
    private readonly object _checkpointSync = new();
    private readonly Lazy<IAudioOutput?> _audioOutput = new(AudioOutputFactory.Create);

    private string? _sourcePath;
    private BinkFile? _bikFile;
    private PcmAudio? _audio;
    private WriteableBitmap? _frameBitmap;
    private ConcurrentQueue<BikQueuedFrame>? _queuedFrames;
    private CancellationTokenSource? _decodeCancellation;
    private Task? _decodeTask;
    private volatile bool _decodeCompleted;
    private volatile string? _decodeFailure;
    private int _queuedFrameCount;
    private int _displayedFrameIndex = -1;
    private bool _isPaused;
    private bool _isPlaying;
    private bool _audioActive;
    private bool _updatingTimeline;
    private bool _timelinePointerActive;
    private bool _sliderPointerDown;
    private bool _suppressThumbnailSelection;
    private string? _thumbnailFolderPath;
    private CancellationTokenSource? _thumbnailLoadCancellation;
    private int _thumbnailLoadVersion;
    private double _playbackStartSeconds;
    private CancellationTokenSource? _timelineSeekCancellation;
    private int _pendingStartFrameIndex = -1;
    private bool _resumePlaybackAfterTimelineSeek;
    private bool _isTimelineSeekInProgress;
    private int _seekRequestVersion;
    private int _requestedTimelineFrameIndex = -1;
    private PreparedPlaybackStart? _preparedPlaybackStart;
    private List<BikDecoderCheckpoint> _decoderCheckpoints = new();
    private CancellationTokenSource? _checkpointBuildCancellation;
    private int _checkpointBuildVersion;

    public BikPlayerView()
    {
        InitializeComponent();
        _playbackTimer = new DispatcherTimer(DispatcherPriority.Render);
        _playbackTimer.Tick += OnPlaybackTimerTick;
        ThumbnailListBox.ItemsSource = _thumbnailItems;
        StatusBanner.Set(StatusSeverity.Informational, "Ready", "Open a .bik file to start playback.");

        TimelineSlider.AddHandler(PointerPressedEvent, TimelineSlider_PointerPressed, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        TimelineSlider.AddHandler(PointerReleasedEvent, TimelineSlider_PointerReleased, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        TimelineSlider.AddHandler(PointerCaptureLostEvent, TimelineSlider_PointerCaptureLost, RoutingStrategies.Bubble, handledEventsToo: true);
        TimelineSlider.ValueChanged += TimelineSlider_ValueChanged;

        UpdatePlaybackUi();
    }

    public void Shutdown()
    {
        CancelScheduledTimelineSeek();
        CancelThumbnailLoading();
        CancelCheckpointBuild();
        ClearDecoderCheckpoints();
        StopPlayback(clearPreview: true);
        if (_audioOutput.IsValueCreated)
        {
            _audioOutput.Value?.Dispose();
        }
    }

    public async Task PromptOpenAsync()
    {
        string? path = await FilePickers.OpenFileAsync(this, "Open BIK video", BikFilter);
        if (path != null)
        {
            await OpenBikFileAsync(path);
        }
    }

    public async Task PromptOpenFolderAsync()
    {
        string? folder = await FilePickers.PickFolderAsync(this, "Open a folder with BIK videos");
        if (folder != null)
        {
            await LoadBikFolderAsync(folder);
        }
    }

    private bool AudioAvailable => _audio != null && _audioOutput.Value != null;

    private async void OpenButton_Click(object? sender, RoutedEventArgs e) => await PromptOpenAsync();

    private async void OpenFolderButton_Click(object? sender, RoutedEventArgs e) => await PromptOpenFolderAsync();

    private async void PlayPauseButton_Click(object? sender, RoutedEventArgs e) => await TogglePlaybackAsync();

    private void StopButton_Click(object? sender, RoutedEventArgs e)
    {
        StopPlayback(clearPreview: false);
        if (_bikFile != null && _bikFile.FrameIndex.Count > 0)
        {
            CancelScheduledTimelineSeek();
            _timelinePointerActive = false;
            _requestedTimelineFrameIndex = -1;
            _pendingStartFrameIndex = 0;
            try
            {
                ShowBikFrame(DecodeBikFrame(_bikFile, 0));
                SetReady("Playback stopped.");
            }
            catch (Exception ex)
            {
                SetError("First frame could not be decoded: " + ex.Message);
            }
        }

        UpdatePlaybackUi();
    }

    private async void ExportAviButton_Click(object? sender, RoutedEventArgs e)
    {
        await ExportAsync(
            ".avi",
            new FileFilter("AVI video", ".avi"),
            "Exporting AVI",
            "Writing MJPEG video with PCM audio to AVI.",
            (file, path, progress) => AviPcmExporter.Export(file, path, progress));
    }

    private async void ExportMp4Button_Click(object? sender, RoutedEventArgs e)
    {
        await ExportAsync(
            ".mp4",
            new FileFilter("MP4 video", ".mp4"),
            "Exporting MP4",
            "Writing experimental MJPEG + PCM MP4 file.",
            (file, path, progress) => MjpegMp4Muxer.Export(file, path, progress));
    }

    private async Task ExportAsync(
        string extension,
        FileFilter filter,
        string title,
        string message,
        Action<BinkFile, string, IProgress<ExportProgressInfo>> export)
    {
        BinkFile? file = _bikFile;
        if (file == null || string.IsNullOrWhiteSpace(_sourcePath))
        {
            return;
        }

        string? path = await FilePickers.SaveFileAsync(this, title, Path.GetFileNameWithoutExtension(_sourcePath) + extension, filter);
        if (path == null)
        {
            return;
        }

        string format = extension.TrimStart('.').ToUpperInvariant();
        try
        {
            if (_isPlaying)
            {
                PausePlayback();
            }

            SetBusy(title + "...", message);
            await Dialogs.RunWithProgressAsync(this, title, message, progress => export(file, path, progress));
            SetReady($"{format} export completed: {path}");
        }
        catch (Exception ex)
        {
            SetError($"{format} export failed.");
            await Dialogs.ShowMessageAsync(this, $"Export {format} Failed", BuildExceptionDetails(ex));
        }
    }

    private async Task LoadBikFolderAsync(string folderPath)
    {
        CancelThumbnailLoading();
        try
        {
            string[] bikFiles = Directory.GetFiles(folderPath, "*.bik", SearchOption.TopDirectoryOnly)
                .Concat(Directory.GetFiles(folderPath, "*.BIK", SearchOption.TopDirectoryOnly))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(static path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
                .ToArray();

            _thumbnailItems.Clear();
            _thumbnailFolderPath = folderPath;
            UpdateThumbnailBrowserVisibility();

            if (bikFiles.Length == 0)
            {
                SetReady("The selected folder does not contain any BIK files.");
                return;
            }

            foreach (string bikPath in bikFiles)
            {
                _thumbnailItems.Add(new BikThumbnailItem
                {
                    FilePath = bikPath,
                    DisplayName = Path.GetFileName(bikPath),
                    SummaryText = "Loading checkpoints...",
                    IsLoading = true
                });
            }

            UpdateThumbnailBrowserVisibility();
            SetReady($"Loaded {bikFiles.Length} BIK file(s). Previews are being generated in the background.");

            var cancellation = new CancellationTokenSource();
            _thumbnailLoadCancellation = cancellation;
            int loadVersion = ++_thumbnailLoadVersion;
            _ = PopulateThumbnailImagesAsync(loadVersion, cancellation.Token);
        }
        catch (Exception ex)
        {
            _thumbnailItems.Clear();
            UpdateThumbnailBrowserVisibility();
            SetError("Folder load failed.");
            await Dialogs.ShowMessageAsync(this, "Bik Player", ex.Message);
        }
    }

    private async Task PopulateThumbnailImagesAsync(int loadVersion, CancellationToken cancellationToken)
    {
        try
        {
            // Decode a few files at a time so a large folder does not starve playback.
            using var throttle = new SemaphoreSlim(Math.Max(1, Environment.ProcessorCount / 2));
            List<Task> decodeTasks = _thumbnailItems
                .ToList()
                .Select(item => PopulateThumbnailItemAsync(item, loadVersion, throttle, cancellationToken))
                .ToList();
            await Task.WhenAll(decodeTasks);

            if (loadVersion == _thumbnailLoadVersion && !string.IsNullOrWhiteSpace(_thumbnailFolderPath) && !_isPlaying)
            {
                SetReady($"Loaded {_thumbnailItems.Count} BIK preview(s) from {Path.GetFileName(_thumbnailFolderPath)}.");
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (loadVersion == _thumbnailLoadVersion)
            {
                SetError("Thumbnail generation failed.");
                await Dialogs.ShowMessageAsync(this, "Bik Player", ex.Message);
            }
        }
    }

    private async Task PopulateThumbnailItemAsync(BikThumbnailItem item, int loadVersion, SemaphoreSlim throttle, CancellationToken cancellationToken)
    {
        try
        {
            await throttle.WaitAsync(cancellationToken);
            try
            {
                var progress = new Progress<ThumbnailBuildProgress>(update =>
                {
                    if (loadVersion != _thumbnailLoadVersion)
                    {
                        return;
                    }

                    item.IsLoading = update.IsLoading;
                    if (update.PreviewPixels.Length > 0)
                    {
                        item.PreviewImage = BitmapInterop.FromBgra(update.PreviewPixels, update.Width, update.Height);
                    }
                });

                BikThumbnailData thumbnail = await Task.Run(() => BuildThumbnailData(item.FilePath, cancellationToken, progress), cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (loadVersion != _thumbnailLoadVersion)
                {
                    return;
                }

                item.SummaryText = thumbnail.SummaryText;
                item.OverlayText = thumbnail.OverlayText;
                item.IsLoading = false;
                item.PreviewImage = thumbnail.Pixels.Length > 0
                    ? BitmapInterop.FromBgra(thumbnail.Pixels, thumbnail.Width, thumbnail.Height)
                    : null;
            }
            finally
            {
                throttle.Release();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (loadVersion == _thumbnailLoadVersion)
            {
                item.IsLoading = false;
                item.SummaryText = "Unreadable";
                item.OverlayText = ex.Message;
            }
        }
    }

    private void CancelThumbnailLoading()
    {
        CancellationTokenSource? cancellation = _thumbnailLoadCancellation;
        _thumbnailLoadCancellation = null;
        _thumbnailLoadVersion++;
        CancelAndDispose(cancellation);
    }

    private async void ThumbnailListBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressThumbnailSelection || ThumbnailListBox.SelectedItem is not BikThumbnailItem item)
        {
            return;
        }

        _suppressThumbnailSelection = true;
        try
        {
            ThumbnailListBox.SelectedItem = null;
        }
        finally
        {
            _suppressThumbnailSelection = false;
        }

        await OpenBikFileAsync(item.FilePath, autoPlay: true);
    }

    private async Task OpenBikFileAsync(string path, bool autoPlay = false)
    {
        try
        {
            CancelCheckpointBuild();
            ClearDecoderCheckpoints();
            StopPlayback(clearPreview: true);
            _audio = null;
            SetBusy("Loading BIK...", "Reading video stream and preparing audio...");

            (BinkFile file, PcmAudio? audio, BikQueuedFrame firstFrame) = await Task.Run(() =>
            {
                BinkFile loaded = BinkFile.Load(path);
                PcmAudio? decodedAudio = loaded.AudioTracks.Count > 0 ? BuildBikAudio(loaded) : null;
                BikQueuedFrame frame = loaded.FrameIndex.Count > 0 ? DecodeBikFrame(loaded, 0) : new BikQueuedFrame();
                return (loaded, decodedAudio, frame);
            });

            _bikFile = file;
            _sourcePath = path;
            _audio = audio;
            _displayedFrameIndex = -1;
            _pendingStartFrameIndex = 0;
            _requestedTimelineFrameIndex = -1;
            _decodeFailure = null;
            _decodeCompleted = false;
            _isPaused = false;
            _isPlaying = false;
            StartCheckpointBuild(file);

            if (firstFrame.Yuv.Length > 0)
            {
                ShowBikFrame(firstFrame);
            }
            else
            {
                PreviewImage.Source = null;
                OverlayTextBlock.IsVisible = true;
            }

            string audioText = audio == null
                ? "no"
                : _audioOutput.Value == null ? "yes (no audio player found)" : "yes";
            InfoTextBlock.Text = string.Format(
                "{0} | {1}x{2} | {3} frames | {4:0.###} fps | audio: {5}",
                Path.GetFileName(path),
                file.Width,
                file.Height,
                file.FrameIndex.Count,
                GetFramesPerSecond(file),
                audioText);

            DurationTextBlock.Text = FormatTime(GetDurationSeconds());
            UpdateTimelineFromFrame(Math.Max(firstFrame.FrameIndex, 0));
            UpdateTimeDisplay(0);
            SetReady(AudioAvailable
                ? "Ready. Audio is prepared and playback is available."
                : audio != null
                    ? "Ready. No audio player was found on this system, so playback is silent."
                    : "Ready. This file was loaded without a playable audio track.");

            if (autoPlay)
            {
                await StartPlaybackAsync();
            }
        }
        catch (Exception ex)
        {
            _bikFile = null;
            _sourcePath = null;
            _audio = null;
            PreviewImage.Source = null;
            OverlayTextBlock.Text = NoVideoText;
            OverlayTextBlock.IsVisible = true;
            InfoTextBlock.Text = "No BIK file loaded.";
            PositionTextBlock.Text = "00:00";
            DurationTextBlock.Text = "00:00";
            UpdateTimelineFromFrame(0);
            SetError("BIK load failed.");
            await Dialogs.ShowMessageAsync(this, "Bik Player", ex.Message);
        }
        finally
        {
            UpdatePlaybackUi();
        }
    }

    private async Task TogglePlaybackAsync()
    {
        if (_bikFile == null)
        {
            await Dialogs.ShowMessageAsync(this, "Bik Player", "Open a BIK file first.");
            return;
        }

        if (_isPlaying)
        {
            PausePlayback();
            return;
        }

        await StartPlaybackAsync(GetPlaybackResumeFrameIndex());
    }

    private async Task StartPlaybackAsync(int startFrameIndex = 0)
    {
        if (_bikFile == null || _bikFile.FrameIndex.Count == 0)
        {
            return;
        }

        BinkFile file = _bikFile;
        startFrameIndex = Math.Clamp(startFrameIndex, 0, file.FrameIndex.Count - 1);
        if (startFrameIndex >= file.FrameIndex.Count - 1 && !_isPaused)
        {
            // Pressing Play at the very end starts over.
            startFrameIndex = 0;
        }

        PreparedPlaybackStart? preparedStart = TakePreparedPlaybackStart(startFrameIndex);
        StopPlayback(clearPreview: false);
        _decodeFailure = null;
        _decodeCompleted = false;
        _queuedFrameCount = 0;
        _queuedFrames = new ConcurrentQueue<BikQueuedFrame>();
        _decodeCancellation = new CancellationTokenSource();
        _isPlaying = true;
        _isPaused = false;
        _displayedFrameIndex = Math.Max(startFrameIndex - 1, -1);
        _pendingStartFrameIndex = startFrameIndex;
        _playbackStartSeconds = startFrameIndex / Math.Max(GetFramesPerSecond(file), 1.0);
        _playbackClock.Restart();

        _playbackTimer.Interval = GetPlaybackPollInterval(file);
        _playbackTimer.Start();

        CancellationToken token = _decodeCancellation.Token;
        ConcurrentQueue<BikQueuedFrame> queue = _queuedFrames;
        _decodeTask = Task.Run(() => DecodeFramesLoop(file, queue, startFrameIndex, preparedStart, token), token);

        _audioActive = false;
        if (AudioAvailable)
        {
            try
            {
                _audioOutput.Value!.Play(_audio!, _playbackStartSeconds);
                _audioActive = true;
            }
            catch (Exception ex)
            {
                SetError("Audio playback could not be started: " + ex.Message);
            }
        }

        if (!_audioActive || StatusBanner.Severity != StatusSeverity.Error)
        {
            SetBusy("Playing", "Playback started.");
        }

        UpdatePlaybackUi();
        OnPlaybackTimerTick(this, EventArgs.Empty);
        await Task.Yield();
    }

    private void PausePlayback()
    {
        if (!_isPlaying)
        {
            return;
        }

        _pendingStartFrameIndex = GetPlaybackResumeFrameIndex();
        _requestedTimelineFrameIndex = -1;
        AbortPlayback();
        _isPaused = true;
        SetBusy("Paused", GetFrameStatusText("Paused"));
        UpdatePlaybackUi();
    }

    /// <summary>Stops the timer, audio and decoder, keeping the displayed frame.</summary>
    private void AbortPlayback()
    {
        _playbackTimer.Stop();
        _isPlaying = false;
        _playbackClock.Reset();
        StopAudio();

        CancellationTokenSource? cancellation = _decodeCancellation;
        _decodeCancellation = null;
        cancellation?.Cancel();

        try
        {
            _decodeTask?.Wait(200);
        }
        catch
        {
        }

        _decodeTask = null;
        _queuedFrames = null;
        _queuedFrameCount = 0;
        _decodeCompleted = false;
        _decodeFailure = null;
        cancellation?.Dispose();
        DisposePreparedPlaybackStart();
    }

    private void StopPlayback(bool clearPreview)
    {
        AbortPlayback();
        _isPaused = false;
        _requestedTimelineFrameIndex = -1;
        _timelinePointerActive = false;
        if (clearPreview)
        {
            _displayedFrameIndex = -1;
            _frameBitmap = null;
            PreviewImage.Source = null;
        }

        if (_bikFile == null)
        {
            PositionTextBlock.Text = "00:00";
            UpdateTimelineFromFrame(0);
        }
        else
        {
            UpdateTimelineFromFrame(Math.Max(_displayedFrameIndex, 0));
        }
    }

    private void DecodeFramesLoop(
        BinkFile file,
        ConcurrentQueue<BikQueuedFrame> queue,
        int requestedStartFrameIndex,
        PreparedPlaybackStart? preparedStart,
        CancellationToken cancellationToken)
    {
        try
        {
            using BinkSequentialPacketReader reader = preparedStart?.Reader ?? new BinkSequentialPacketReader(file);
            BinkVideoDecoder decoder = preparedStart?.Decoder ?? new BinkVideoDecoder(file);
            int firstFrameIndex = 0;
            int width = (int)file.Width;
            int height = (int)file.Height;
            if (preparedStart != null)
            {
                BikQueuedFrame first = preparedStart.FirstFrame;
                first.Bgra ??= ConvertBikYuvToBgra(first.Yuv, width, height);
                queue.Enqueue(first);
                Interlocked.Increment(ref _queuedFrameCount);
                firstFrameIndex = preparedStart.NextFrameIndex;
            }

            for (int frameIndex = firstFrameIndex; frameIndex < file.FrameIndex.Count; frameIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                while (Volatile.Read(ref _queuedFrameCount) >= BikFrameQueueLimit)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Thread.Sleep(5);
                }

                FramePacket packet = reader.ReadFramePacket(frameIndex);
                BinkDecodedVideoFrame decoded = decoder.Decode(packet);
                if (frameIndex < requestedStartFrameIndex)
                {
                    continue;
                }

                queue.Enqueue(new BikQueuedFrame
                {
                    FrameIndex = frameIndex,
                    Yuv = decoded.Yuv,
                    Bgra = ConvertBikYuvToBgra(decoded.Yuv, width, height)
                });
                Interlocked.Increment(ref _queuedFrameCount);
            }

            _decodeCompleted = true;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _decodeFailure = ex.Message;
            _decodeCompleted = true;
        }
    }

    private void OnPlaybackTimerTick(object? sender, EventArgs e)
    {
        if (!_isPlaying)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(_decodeFailure))
        {
            string error = _decodeFailure!;
            StopPlayback(clearPreview: false);
            SetError("Decoding failed.");
            UpdatePlaybackUi();
            _ = Dialogs.ShowMessageAsync(this, "Bik Player Decode Failed", error);
            return;
        }

        int targetFrameIndex = GetTargetFrameIndex();
        BikQueuedFrame? frameToShow = null;
        ConcurrentQueue<BikQueuedFrame>? queue = _queuedFrames;
        while (queue != null && queue.TryPeek(out BikQueuedFrame? frame) && frame.FrameIndex <= targetFrameIndex)
        {
            queue.TryDequeue(out frameToShow);
            Interlocked.Decrement(ref _queuedFrameCount);
        }

        if (frameToShow != null)
        {
            ShowBikFrame(frameToShow);
            SetBusy("Playing", GetFrameStatusText("Playing"));
            return;
        }

        UpdateTimeDisplay(GetPlaybackSeconds());

        if (_bikFile != null
            && _decodeCompleted
            && _displayedFrameIndex >= _bikFile.FrameIndex.Count - 1
            && !IsMediaStillPlaying())
        {
            StopPlayback(clearPreview: false);
            SetReady(GetFrameStatusText("Playback finished"));
            UpdatePlaybackUi();
        }
    }

    private bool IsMediaStillPlaying()
    {
        if (_audioActive && _audioOutput.Value?.IsPlaying == true)
        {
            return true;
        }

        // Without audio the clock decides: let the last frame stay for its full duration.
        return !_audioActive && GetPlaybackSeconds() < GetDurationSeconds();
    }

    private void ShowBikFrame(BikQueuedFrame frame)
    {
        if (_bikFile == null)
        {
            return;
        }

        int width = (int)_bikFile.Width;
        int height = (int)_bikFile.Height;
        byte[] pixels = frame.Bgra ?? ConvertBikYuvToBgra(frame.Yuv, width, height);
        WriteableBitmap bitmap = BitmapInterop.FromBgra(pixels, width, height, _frameBitmap);
        if (!ReferenceEquals(bitmap, _frameBitmap) || PreviewImage.Source != bitmap)
        {
            _frameBitmap = bitmap;
            PreviewImage.Source = bitmap;
        }

        PreviewImage.InvalidateVisual();
        OverlayTextBlock.IsVisible = false;
        _displayedFrameIndex = frame.FrameIndex;
        _pendingStartFrameIndex = frame.FrameIndex;
        UpdateTimelineFromFrame(frame.FrameIndex);
        UpdateTimeDisplay(_isPlaying
            ? GetPlaybackSeconds()
            : frame.FrameIndex / Math.Max(GetFramesPerSecond(_bikFile), 1.0));
    }

    private static BikThumbnailData BuildThumbnailData(string path, CancellationToken cancellationToken, IProgress<ThumbnailBuildProgress>? progress)
    {
        BinkFile file = BinkFile.Load(path);
        if (file.FrameIndex.Count == 0)
        {
            return new BikThumbnailData
            {
                Width = 0,
                Height = 0,
                Pixels = Array.Empty<byte>(),
                OverlayText = "No frames",
                SummaryText = "Empty video stream"
            };
        }

        List<BikDecoderCheckpoint> checkpoints = BuildCheckpointList(file, cancellationToken, progress, out BikQueuedFrame thumbnailFrame);
        cancellationToken.ThrowIfCancellationRequested();
        StoreCheckpointCache(path, checkpoints);
        byte[] bgraPixels = ConvertBikYuvToBgra(thumbnailFrame.Yuv, (int)file.Width, (int)file.Height);
        ScaledBitmapData scaled = ScaleBgraForThumbnail(bgraPixels, (int)file.Width, (int)file.Height, ThumbnailMaxWidth, ThumbnailMaxHeight);

        return new BikThumbnailData
        {
            Width = scaled.Width,
            Height = scaled.Height,
            Pixels = scaled.Pixels,
            OverlayText = string.Empty,
            SummaryText = $"{file.Width}x{file.Height} | {GetFramesPerSecond(file):0.###} fps | {FormatTime(file.FrameIndex.Count / Math.Max(GetFramesPerSecond(file), 1.0))}"
        };
    }

    private static BikQueuedFrame DecodeBikFrame(BinkFile file, int frameIndex)
    {
        using var reader = new BinkSequentialPacketReader(file);
        var decoder = new BinkVideoDecoder(file);
        for (int i = 0; i <= frameIndex; i++)
        {
            BinkDecodedVideoFrame decoded = decoder.Decode(reader.ReadFramePacket(i));
            if (i == frameIndex)
            {
                return new BikQueuedFrame { FrameIndex = i, Yuv = decoded.Yuv };
            }
        }

        throw new InvalidOperationException("The requested frame could not be decoded.");
    }

    private static byte[] ConvertBikYuvToBgra(byte[] yuv, int width, int height)
    {
        int chromaWidth = (width + 1) >> 1;
        int yPlaneSize = width * height;
        int uvPlaneSize = chromaWidth * ((height + 1) >> 1);
        int uOffset = yPlaneSize;
        int vOffset = yPlaneSize + uvPlaneSize;
        byte[] pixels = new byte[width * height * 4];

        for (int y = 0; y < height; y++)
        {
            int yRow = y * width;
            int uvRow = (y >> 1) * chromaWidth;
            int pixelRow = y * width * 4;
            for (int x = 0; x < width; x++)
            {
                int c = Math.Max(0, yuv[yRow + x] - 16);
                int uvIndex = uvRow + (x >> 1);
                int d = yuv[uOffset + uvIndex] - 128;
                int e = yuv[vOffset + uvIndex] - 128;

                int pixelOffset = pixelRow + (x * 4);
                pixels[pixelOffset] = ClampToByte((298 * c + 516 * d + 128) >> 8);
                pixels[pixelOffset + 1] = ClampToByte((298 * c - 100 * d - 208 * e + 128) >> 8);
                pixels[pixelOffset + 2] = ClampToByte((298 * c + 409 * e + 128) >> 8);
                pixels[pixelOffset + 3] = 255;
            }
        }

        return pixels;
    }

    private static byte ClampToByte(int value)
    {
        return (byte)Math.Clamp(value, 0, 255);
    }

    private static ScaledBitmapData ScaleBgraForThumbnail(byte[] sourcePixels, int sourceWidth, int sourceHeight, int maxWidth, int maxHeight)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0 || sourcePixels.Length == 0)
        {
            return new ScaledBitmapData { Width = 0, Height = 0, Pixels = Array.Empty<byte>() };
        }

        double scale = Math.Min(1.0, Math.Min((double)maxWidth / sourceWidth, (double)maxHeight / sourceHeight));
        int targetWidth = Math.Max(1, (int)Math.Round(sourceWidth * scale));
        int targetHeight = Math.Max(1, (int)Math.Round(sourceHeight * scale));
        byte[] targetPixels = new byte[targetWidth * targetHeight * 4];

        for (int y = 0; y < targetHeight; y++)
        {
            int sourceY = Math.Min(sourceHeight - 1, (int)(y / scale));
            for (int x = 0; x < targetWidth; x++)
            {
                int sourceX = Math.Min(sourceWidth - 1, (int)(x / scale));
                Buffer.BlockCopy(sourcePixels, ((sourceY * sourceWidth) + sourceX) * 4, targetPixels, ((y * targetWidth) + x) * 4, 4);
            }
        }

        return new ScaledBitmapData { Width = targetWidth, Height = targetHeight, Pixels = targetPixels };
    }

    private static double GetFramesPerSecond(BinkFile file)
    {
        return file.FpsDenominator == 0 ? 0 : (double)file.FpsNumerator / file.FpsDenominator;
    }

    private static TimeSpan GetPlaybackPollInterval(BinkFile file)
    {
        double frameDurationMs = 1000.0 / Math.Max(GetFramesPerSecond(file), 1.0);

        // Poll more often than the frame duration so frames land close to their time despite timer jitter.
        return TimeSpan.FromMilliseconds(Math.Clamp(frameDurationMs / 3.0, 4.0, 8.0));
    }

    private int GetTargetFrameIndex()
    {
        if (_bikFile == null)
        {
            return 0;
        }

        int target = (int)Math.Floor(GetPlaybackSeconds() * Math.Max(GetFramesPerSecond(_bikFile), 1.0));
        return Math.Clamp(target, 0, Math.Max(0, _bikFile.FrameIndex.Count - 1));
    }

    private double GetPlaybackSeconds()
    {
        if (_audioActive && _audioOutput.Value != null && _audioOutput.Value.TryGetPositionSeconds(out double seconds))
        {
            return seconds;
        }

        return _playbackStartSeconds + _playbackClock.Elapsed.TotalSeconds;
    }

    private double GetDurationSeconds()
    {
        if (_bikFile == null || _bikFile.FrameIndex.Count == 0)
        {
            return 0;
        }

        return _bikFile.FrameIndex.Count / Math.Max(GetFramesPerSecond(_bikFile), 1.0);
    }

    private string GetFrameStatusText(string prefix)
    {
        if (_bikFile == null)
        {
            return prefix;
        }

        int displayedFrameIndex = GetUiFrameIndex();
        int displayed = displayedFrameIndex < 0 ? 0 : displayedFrameIndex + 1;
        return $"{prefix}. Frame {displayed}/{_bikFile.FrameIndex.Count}.";
    }

    private static string FormatTime(double seconds)
    {
        TimeSpan value = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return value.TotalHours >= 1 ? value.ToString(@"hh\:mm\:ss") : value.ToString(@"mm\:ss");
    }

    private int GetPlaybackResumeFrameIndex()
    {
        if (_bikFile == null || _bikFile.FrameIndex.Count == 0)
        {
            return 0;
        }

        if (_pendingStartFrameIndex >= 0)
        {
            return Math.Clamp(_pendingStartFrameIndex, 0, _bikFile.FrameIndex.Count - 1);
        }

        return _displayedFrameIndex >= 0 ? Math.Clamp(_displayedFrameIndex, 0, _bikFile.FrameIndex.Count - 1) : 0;
    }

    private int GetUiFrameIndex()
    {
        if (_bikFile == null || _bikFile.FrameIndex.Count == 0)
        {
            return -1;
        }

        if (_isPlaying && _displayedFrameIndex >= 0)
        {
            return Math.Clamp(_displayedFrameIndex, 0, _bikFile.FrameIndex.Count - 1);
        }

        return GetPlaybackResumeFrameIndex();
    }

    private void UpdateTimelineFromFrame(int frameIndex)
    {
        _updatingTimeline = true;
        try
        {
            if (_bikFile == null || _bikFile.FrameIndex.Count == 0)
            {
                TimelineSlider.IsEnabled = false;
                TimelineSlider.Maximum = 1;
                TimelineSlider.Value = 0;
                return;
            }

            TimelineSlider.IsEnabled = true;
            TimelineSlider.Maximum = Math.Max(_bikFile.FrameIndex.Count - 1, 1);
            if (!_sliderPointerDown)
            {
                TimelineSlider.Value = Math.Clamp(frameIndex, 0, _bikFile.FrameIndex.Count - 1);
            }
        }
        finally
        {
            _updatingTimeline = false;
        }
    }

    private void UpdateTimeDisplay(double playbackSeconds)
    {
        int frameIndex = GetUiFrameIndex();
        string frameText = _bikFile == null || frameIndex < 0 ? "F0" : "F" + (frameIndex + 1);
        PositionTextBlock.Text = FormatTime(playbackSeconds) + " | " + frameText;
        DurationTextBlock.Text = FormatTime(GetDurationSeconds());
    }

    private void UpdatePlaybackUi()
    {
        bool hasVideo = _bikFile != null && _bikFile.FrameIndex.Count > 0;
        PlayPauseButton.IsEnabled = hasVideo;
        StopButton.IsEnabled = hasVideo && (_isPlaying || _isPaused || _displayedFrameIndex > 0);
        ExportAviButton.IsEnabled = hasVideo;
        ExportMp4Button.IsEnabled = hasVideo;
        PlayPauseButton.Content = _isPlaying ? "Pause" : _isPaused ? "Resume" : "Play";
        UpdateThumbnailBrowserVisibility();

        if (!hasVideo)
        {
            OverlayTextBlock.IsVisible = true;
            OverlayTextBlock.Text = NoVideoText;
        }
    }

    private void UpdateThumbnailBrowserVisibility()
    {
        ThumbnailBrowserBorder.IsVisible = _thumbnailItems.Count > 0 && !_isPlaying && !_isTimelineSeekInProgress;
        ThumbnailHeaderTextBlock.Text = string.IsNullOrWhiteSpace(_thumbnailFolderPath)
            ? "Folder previews"
            : $"Folder previews | {Path.GetFileName(_thumbnailFolderPath)}";
    }

    private static PcmAudio? BuildBikAudio(BinkFile file)
    {
        AudioTrackInfo track = file.AudioTracks[0];
        using var audioReader = new BinkSequentialPacketReader(file);
        var decoder = new BinkRdfAudioDecoder(track);
        int channels = track.IsStereo ? 2 : 1;
        var samples = new List<float>(track.MaxDecodedSize > 0 ? (int)track.MaxDecodedSize : 16384);

        for (int frameIndex = 0; frameIndex < file.FrameIndex.Count; frameIndex++)
        {
            FramePacket packet = audioReader.ReadFramePacket(frameIndex);
            foreach (AudioPacket audioPacket in packet.AudioPackets)
            {
                if (audioPacket.Payload.Length > 0)
                {
                    samples.AddRange(decoder.DecodePacket(audioPacket.Payload));
                }
            }
        }

        return samples.Count == 0 ? null : PcmAudio.FromFloatSamples(samples, track.SampleRate, channels);
    }

    private void StopAudio()
    {
        if (_audioActive)
        {
            try
            {
                _audioOutput.Value?.Stop();
            }
            catch
            {
            }
        }

        _audioActive = false;
    }

    private static string BuildExceptionDetails(Exception ex)
    {
        var message = new StringBuilder(ex.ToString());
        for (Exception? inner = ex.InnerException; inner != null; inner = inner.InnerException)
        {
            message.AppendLine().AppendLine().AppendLine("Inner Exception:").Append(inner);
        }

        return message.ToString();
    }

    private void SetBusy(string title, string message) => StatusBanner.Set(StatusSeverity.Informational, title, message);

    private void SetReady(string message) => StatusBanner.Set(StatusSeverity.Success, "Ready", message);

    private void SetError(string message) => StatusBanner.Set(StatusSeverity.Error, "Error", message);

    private void TimelineSlider_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_bikFile == null || _bikFile.FrameIndex.Count == 0)
        {
            return;
        }

        _sliderPointerDown = true;
        BeginTimelineInteraction();
        _requestedTimelineFrameIndex = (int)Math.Round(TimelineSlider.Value);
    }

    private void BeginTimelineInteraction()
    {
        if (_timelinePointerActive)
        {
            return;
        }

        _resumePlaybackAfterTimelineSeek = _isPlaying;
        _timelinePointerActive = true;
        _isTimelineSeekInProgress = true;
        UpdateThumbnailBrowserVisibility();
        CancelScheduledTimelineSeek();
        _seekRequestVersion++;
        if (_isPlaying)
        {
            _pendingStartFrameIndex = GetPlaybackResumeFrameIndex();
            AbortPlayback();
            _isPaused = true;
            UpdatePlaybackUi();
        }
    }

    private void TimelineSlider_ValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_updatingTimeline || _bikFile == null || _bikFile.FrameIndex.Count == 0)
        {
            return;
        }

        BeginTimelineInteraction();
        int targetFrame = (int)Math.Round(e.NewValue);
        _requestedTimelineFrameIndex = targetFrame;
        _pendingStartFrameIndex = targetFrame;
        UpdateTimeDisplay(targetFrame / Math.Max(GetFramesPerSecond(_bikFile), 1.0));
        ScheduleTimelineSeek();
    }

    private async void TimelineSlider_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        _sliderPointerDown = false;
        await CommitTimelineSeekAsync();
    }

    private async void TimelineSlider_PointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (!_sliderPointerDown)
        {
            return;
        }

        _sliderPointerDown = false;
        await CommitTimelineSeekAsync();
    }

    private async Task CommitTimelineSeekAsync()
    {
        if (!_timelinePointerActive)
        {
            return;
        }

        if (_bikFile == null || _bikFile.FrameIndex.Count == 0)
        {
            _timelinePointerActive = false;
            _isTimelineSeekInProgress = false;
            UpdateThumbnailBrowserVisibility();
            return;
        }

        CancelScheduledTimelineSeek();
        await Task.Yield();
        int targetFrame = (int)Math.Round(TimelineSlider.Value);
        _requestedTimelineFrameIndex = targetFrame;
        _timelinePointerActive = false;
        bool resumePlayback = _resumePlaybackAfterTimelineSeek;
        _resumePlaybackAfterTimelineSeek = false;
        _seekRequestVersion++;
        try
        {
            await SeekToFrameAsync(targetFrame, resumePlayback);
        }
        finally
        {
            _isTimelineSeekInProgress = false;
            UpdateThumbnailBrowserVisibility();
        }
    }

    private void ScheduleTimelineSeek()
    {
        CancelScheduledTimelineSeek();
        var cancellation = new CancellationTokenSource();
        _timelineSeekCancellation = cancellation;
        _ = DebouncedTimelineSeekAsync(cancellation.Token);
    }

    private void CancelScheduledTimelineSeek()
    {
        CancellationTokenSource? cancellation = _timelineSeekCancellation;
        _timelineSeekCancellation = null;
        CancelAndDispose(cancellation);
    }

    private async Task DebouncedTimelineSeekAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(150, cancellationToken);
            if (cancellationToken.IsCancellationRequested || !_timelinePointerActive || _bikFile == null)
            {
                return;
            }

            if (!_sliderPointerDown)
            {
                // Keyboard or wheel changes have no release event: commit them right away.
                await CommitTimelineSeekAsync();
                return;
            }

            int targetFrame = _requestedTimelineFrameIndex >= 0 ? _requestedTimelineFrameIndex : (int)Math.Round(TimelineSlider.Value);
            _seekRequestVersion++;
            await SeekToFrameAsync(targetFrame, resumePlayback: false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task SeekToFrameAsync(int frameIndex, bool resumePlayback)
    {
        BinkFile? file = _bikFile;
        if (file == null)
        {
            return;
        }

        int requestVersion = _seekRequestVersion;
        try
        {
            frameIndex = Math.Clamp(frameIndex, 0, file.FrameIndex.Count - 1);
            _pendingStartFrameIndex = frameIndex;
            _requestedTimelineFrameIndex = frameIndex;
            UpdateTimeDisplay(frameIndex / Math.Max(GetFramesPerSecond(file), 1.0));
            SetBusy("Seeking", "Decoding requested frame...");
            PreparedPlaybackStart preparedStart = await Task.Run(() => PreparePlaybackStart(file, frameIndex));
            if (requestVersion != _seekRequestVersion || !ReferenceEquals(file, _bikFile))
            {
                preparedStart.Dispose();
                return;
            }

            DisposePreparedPlaybackStart();
            _preparedPlaybackStart = preparedStart;
            ShowBikFrame(preparedStart.FirstFrame);
            _pendingStartFrameIndex = preparedStart.FirstFrame.FrameIndex;
            _requestedTimelineFrameIndex = preparedStart.FirstFrame.FrameIndex;
            SetReady(resumePlayback ? "Seek completed." : GetFrameStatusText("Preview updated"));
            if (resumePlayback)
            {
                _isPaused = false;
                await StartPlaybackAsync(preparedStart.FirstFrame.FrameIndex);
                _requestedTimelineFrameIndex = -1;
            }
            else if (!_timelinePointerActive && !_isPaused)
            {
                _requestedTimelineFrameIndex = -1;
            }

            UpdatePlaybackUi();
        }
        catch (Exception ex)
        {
            SetError("Seeking failed.");
            await Dialogs.ShowMessageAsync(this, "Bik Player", ex.Message);
        }
    }

    private PreparedPlaybackStart? TakePreparedPlaybackStart(int startFrameIndex)
    {
        PreparedPlaybackStart? prepared = _preparedPlaybackStart;
        if (prepared == null)
        {
            return null;
        }

        _preparedPlaybackStart = null;
        if (prepared.FirstFrame.FrameIndex != startFrameIndex)
        {
            prepared.Dispose();
            return null;
        }

        return prepared;
    }

    private void DisposePreparedPlaybackStart()
    {
        PreparedPlaybackStart? prepared = _preparedPlaybackStart;
        _preparedPlaybackStart = null;
        prepared?.Dispose();
    }

    private void StartCheckpointBuild(BinkFile file)
    {
        CancelCheckpointBuild();
        ClearDecoderCheckpoints();
        if (TryLoadCheckpointCache(file.FilePath, out List<BikDecoderCheckpoint>? cached))
        {
            lock (_checkpointSync)
            {
                _decoderCheckpoints = cached;
            }

            return;
        }

        var cancellation = new CancellationTokenSource();
        _checkpointBuildCancellation = cancellation;
        int buildVersion = ++_checkpointBuildVersion;
        _ = Task.Run(() => BuildDecoderCheckpoints(file, buildVersion, cancellation.Token), cancellation.Token);
    }

    private void CancelCheckpointBuild()
    {
        CancellationTokenSource? cancellation = _checkpointBuildCancellation;
        _checkpointBuildCancellation = null;
        CancelAndDispose(cancellation);
    }

    private void ClearDecoderCheckpoints()
    {
        lock (_checkpointSync)
        {
            _decoderCheckpoints = new List<BikDecoderCheckpoint>();
        }
    }

    private void BuildDecoderCheckpoints(BinkFile file, int buildVersion, CancellationToken cancellationToken)
    {
        try
        {
            List<BikDecoderCheckpoint> checkpoints = BuildCheckpointList(file, cancellationToken, progress: null, out _);
            if (cancellationToken.IsCancellationRequested || buildVersion != _checkpointBuildVersion)
            {
                return;
            }

            lock (_checkpointSync)
            {
                _decoderCheckpoints = CloneCheckpointList(checkpoints);
            }

            StoreCheckpointCache(file.FilePath, checkpoints);
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            // Seeking falls back to sequential decoding without checkpoints.
        }
    }

    private void TryStoreDecoderCheckpoint(int frameIndex, byte[] state)
    {
        lock (_checkpointSync)
        {
            if (_decoderCheckpoints.Any(checkpoint => checkpoint.FrameIndex == frameIndex))
            {
                return;
            }

            _decoderCheckpoints.Add(new BikDecoderCheckpoint(frameIndex, state));
            _decoderCheckpoints.Sort(static (left, right) => left.FrameIndex.CompareTo(right.FrameIndex));
        }
    }

    private static void StoreCheckpointCache(string path, List<BikDecoderCheckpoint> checkpoints)
    {
        lock (s_checkpointCacheSync)
        {
            s_fileCheckpointCache[path] = CloneCheckpointList(checkpoints);
        }
    }

    private static bool TryLoadCheckpointCache(string path, out List<BikDecoderCheckpoint> checkpoints)
    {
        lock (s_checkpointCacheSync)
        {
            if (s_fileCheckpointCache.TryGetValue(path, out List<BikDecoderCheckpoint>? cached))
            {
                checkpoints = CloneCheckpointList(cached);
                return true;
            }
        }

        checkpoints = new List<BikDecoderCheckpoint>();
        return false;
    }

    private BikDecoderCheckpoint? GetNearestDecoderCheckpoint(int targetFrameIndex)
    {
        lock (_checkpointSync)
        {
            BikDecoderCheckpoint? best = null;
            foreach (BikDecoderCheckpoint checkpoint in _decoderCheckpoints)
            {
                if (checkpoint.FrameIndex > targetFrameIndex)
                {
                    break;
                }

                best = checkpoint;
            }

            return best;
        }
    }

    private static bool ShouldStoreCheckpoint(int frameIndex, int frameCount, int intervalFrames)
    {
        return frameIndex == 0 || frameIndex == frameCount - 1 || frameIndex % intervalFrames == 0;
    }

    private static int GetCheckpointIntervalFrames(BinkFile file)
    {
        return Math.Max(1, (int)Math.Round(GetFramesPerSecond(file) * SeekCheckpointIntervalSeconds, MidpointRounding.AwayFromZero));
    }

    private PreparedPlaybackStart PreparePlaybackStart(BinkFile file, int frameIndex)
    {
        var reader = new BinkSequentialPacketReader(file);
        try
        {
            BikDecoderCheckpoint? checkpoint = GetNearestDecoderCheckpoint(frameIndex);
            int startFrameIndex = checkpoint != null ? checkpoint.FrameIndex + 1 : 0;
            BinkVideoDecoder decoder = checkpoint != null
                ? new BinkVideoDecoder(file, checkpoint.State)
                : new BinkVideoDecoder(file);

            if (checkpoint != null && checkpoint.FrameIndex == frameIndex)
            {
                return new PreparedPlaybackStart(
                    reader,
                    decoder,
                    frameIndex + 1,
                    new BikQueuedFrame { FrameIndex = frameIndex, Yuv = checkpoint.State.ToArray() });
            }

            int interval = GetCheckpointIntervalFrames(file);
            for (int currentFrameIndex = startFrameIndex; currentFrameIndex <= frameIndex; currentFrameIndex++)
            {
                BinkDecodedVideoFrame decoded = decoder.Decode(reader.ReadFramePacket(currentFrameIndex));
                if (ShouldStoreCheckpoint(currentFrameIndex, file.FrameIndex.Count, interval))
                {
                    TryStoreDecoderCheckpoint(currentFrameIndex, decoder.CaptureReferenceFrameData());
                }

                if (currentFrameIndex == frameIndex)
                {
                    return new PreparedPlaybackStart(
                        reader,
                        decoder,
                        currentFrameIndex + 1,
                        new BikQueuedFrame { FrameIndex = currentFrameIndex, Yuv = decoded.Yuv });
                }
            }

            throw new InvalidOperationException("Could not decode requested BIK frame.");
        }
        catch
        {
            reader.Dispose();
            throw;
        }
    }

    private static List<BikDecoderCheckpoint> BuildCheckpointList(
        BinkFile file,
        CancellationToken cancellationToken,
        IProgress<ThumbnailBuildProgress>? progress,
        out BikQueuedFrame thumbnailFrame)
    {
        int checkpointIntervalFrames = GetCheckpointIntervalFrames(file);
        int frameCount = file.FrameIndex.Count;
        int targetFrameIndex = Math.Clamp((int)Math.Round((frameCount - 1) * (ThumbnailTargetFrameSamplePercent / 100.0)), 0, frameCount - 1);
        using var reader = new BinkSequentialPacketReader(file);
        var decoder = new BinkVideoDecoder(file);
        List<BikDecoderCheckpoint> checkpoints = new();
        BikQueuedFrame? bestThumbnailFrame = null;
        int bestThumbnailDistance = int.MaxValue;
        int lastReportedPercent = -1;
        for (int frameIndex = 0; frameIndex < frameCount; frameIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            BinkDecodedVideoFrame decoded = decoder.Decode(reader.ReadFramePacket(frameIndex));
            int percent = (int)Math.Round((frameIndex + 1) * 100.0 / Math.Max(frameCount, 1), MidpointRounding.AwayFromZero);
            if (progress != null && percent != lastReportedPercent && percent % 5 == 0)
            {
                lastReportedPercent = percent;
                progress.Report(new ThumbnailBuildProgress
                {
                    IsLoading = percent < 100,
                    Width = 0,
                    Height = 0,
                    PreviewPixels = Array.Empty<byte>()
                });
            }

            if (!ShouldStoreCheckpoint(frameIndex, frameCount, checkpointIntervalFrames))
            {
                continue;
            }

            checkpoints.Add(new BikDecoderCheckpoint(frameIndex, decoder.CaptureReferenceFrameData()));
            int distance = Math.Abs(frameIndex - targetFrameIndex);
            if (distance >= bestThumbnailDistance)
            {
                continue;
            }

            bestThumbnailDistance = distance;
            bestThumbnailFrame = new BikQueuedFrame { FrameIndex = frameIndex, Yuv = decoded.Yuv.ToArray() };
            if (progress != null)
            {
                byte[] bgraPixels = ConvertBikYuvToBgra(bestThumbnailFrame.Yuv, (int)file.Width, (int)file.Height);
                ScaledBitmapData scaled = ScaleBgraForThumbnail(bgraPixels, (int)file.Width, (int)file.Height, ThumbnailMaxWidth, ThumbnailMaxHeight);
                progress.Report(new ThumbnailBuildProgress
                {
                    IsLoading = percent < 100,
                    Width = scaled.Width,
                    Height = scaled.Height,
                    PreviewPixels = scaled.Pixels
                });
            }
        }

        thumbnailFrame = bestThumbnailFrame ?? DecodeBikFrame(file, 0);
        return checkpoints;
    }

    private static List<BikDecoderCheckpoint> CloneCheckpointList(IEnumerable<BikDecoderCheckpoint> checkpoints)
    {
        return checkpoints.Select(static checkpoint => new BikDecoderCheckpoint(checkpoint.FrameIndex, checkpoint.State.ToArray())).ToList();
    }

    private static void CancelAndDispose(CancellationTokenSource? cancellation)
    {
        if (cancellation == null)
        {
            return;
        }

        try
        {
            cancellation.Cancel();
        }
        catch
        {
        }
        finally
        {
            cancellation.Dispose();
        }
    }

    private sealed class BikQueuedFrame
    {
        public int FrameIndex { get; set; }
        public byte[] Yuv { get; set; } = Array.Empty<byte>();
        public byte[]? Bgra { get; set; }
    }

    private sealed class PreparedPlaybackStart : IDisposable
    {
        public PreparedPlaybackStart(BinkSequentialPacketReader reader, BinkVideoDecoder decoder, int nextFrameIndex, BikQueuedFrame firstFrame)
        {
            Reader = reader;
            Decoder = decoder;
            NextFrameIndex = nextFrameIndex;
            FirstFrame = firstFrame;
        }

        public BinkSequentialPacketReader Reader { get; }
        public BinkVideoDecoder Decoder { get; }
        public int NextFrameIndex { get; }
        public BikQueuedFrame FirstFrame { get; }

        public void Dispose()
        {
            Reader.Dispose();
        }
    }

    private sealed class BikDecoderCheckpoint
    {
        public BikDecoderCheckpoint(int frameIndex, byte[] state)
        {
            FrameIndex = frameIndex;
            State = state;
        }

        public int FrameIndex { get; }
        public byte[] State { get; }
    }

    private sealed class BikThumbnailData
    {
        public required int Width { get; init; }
        public required int Height { get; init; }
        public required byte[] Pixels { get; init; }
        public required string OverlayText { get; init; }
        public required string SummaryText { get; init; }
    }

    private sealed class ThumbnailBuildProgress
    {
        public required bool IsLoading { get; init; }
        public required int Width { get; init; }
        public required int Height { get; init; }
        public required byte[] PreviewPixels { get; init; }
    }

    private sealed class ScaledBitmapData
    {
        public required int Width { get; init; }
        public required int Height { get; init; }
        public required byte[] Pixels { get; init; }
    }
}
