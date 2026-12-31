using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace PharaohGameTools.Desktop.Audio;

/// <summary>
/// Decoded 16-bit little-endian interleaved PCM.
/// </summary>
internal sealed class PcmAudio
{
    public required byte[] Pcm16 { get; init; }
    public required int SampleRate { get; init; }
    public required int Channels { get; init; }

    public int BlockAlign => Channels * 2;

    public double DurationSeconds => Pcm16.Length / (double)(SampleRate * BlockAlign);

    public static PcmAudio FromFloatSamples(IReadOnlyList<float> samples, int sampleRate, int channels)
    {
        byte[] pcm = new byte[samples.Count * 2];
        for (int i = 0; i < samples.Count; i++)
        {
            float value = Math.Clamp(samples[i], -1f, 1f);
            short sample = (short)Math.Round(value * short.MaxValue);
            pcm[i * 2] = (byte)sample;
            pcm[i * 2 + 1] = (byte)(sample >> 8);
        }

        return new PcmAudio { Pcm16 = pcm, SampleRate = sampleRate, Channels = channels };
    }

    /// <summary>
    /// Builds a RIFF/WAVE file holding the audio from <paramref name="startSeconds"/> to the end.
    /// </summary>
    public byte[] BuildWave(double startSeconds = 0)
    {
        long startByte = (long)Math.Round(Math.Max(0, startSeconds) * SampleRate) * BlockAlign;
        int offset = (int)Math.Min(startByte, Pcm16.Length);
        int dataLength = Pcm16.Length - offset;

        using var stream = new MemoryStream(44 + dataLength);
        using var writer = new BinaryWriter(stream);
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + dataLength);
        writer.Write(Encoding.ASCII.GetBytes("WAVE"));
        writer.Write(Encoding.ASCII.GetBytes("fmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)Channels);
        writer.Write(SampleRate);
        writer.Write(SampleRate * BlockAlign);
        writer.Write((short)BlockAlign);
        writer.Write((short)16);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(dataLength);
        writer.Write(Pcm16, offset, dataLength);
        writer.Flush();
        return stream.ToArray();
    }
}

internal interface IAudioOutput : IDisposable
{
    string Name { get; }

    bool IsPlaying { get; }

    void Play(PcmAudio audio, double startSeconds);

    void Stop();

    bool TryGetPositionSeconds(out double seconds);
}

internal static class AudioOutputFactory
{
    /// <summary>
    /// Returns the audio output for this platform, or null when nothing can play sound.
    /// </summary>
    public static IAudioOutput? Create()
    {
        if (OperatingSystem.IsWindows())
        {
            return new MciAudioOutput();
        }

        return ProcessAudioOutput.TryCreate();
    }

    internal static string CreateTempPath(string extension)
    {
        string folder = Path.Combine(Path.GetTempPath(), "PharaohGameTools");
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, Guid.NewGuid().ToString("N") + extension);
    }

    internal static void TryDelete(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            File.Delete(path);
        }
        catch
        {
            // A player that has not released the file yet keeps it; the temp folder is cleaned by the OS.
        }
    }
}

/// <summary>
/// Windows multimedia (MCI) playback of a temporary WAV file, with exact position reporting.
/// </summary>
internal sealed class MciAudioOutput : IAudioOutput
{
    private const string Alias = "PharaohGameToolsBikAudio";
    private PcmAudio? _preparedAudio;
    private string? _wavePath;
    private bool _isOpen;

    public string Name => "Windows multimedia";

    public bool IsPlaying
    {
        get
        {
            if (!_isOpen)
            {
                return false;
            }

            string mode = Query("status " + Alias + " mode");
            return string.Equals(mode, "playing", StringComparison.OrdinalIgnoreCase);
        }
    }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "mciSendStringW")]
    private static extern int MciSendString(string command, StringBuilder? returnValue, int returnLength, IntPtr callback);

    public void Play(PcmAudio audio, double startSeconds)
    {
        Stop();
        if (!ReferenceEquals(audio, _preparedAudio) || _wavePath == null || !File.Exists(_wavePath))
        {
            AudioOutputFactory.TryDelete(_wavePath);
            _wavePath = AudioOutputFactory.CreateTempPath(".wav");
            File.WriteAllBytes(_wavePath, audio.BuildWave());
            _preparedAudio = audio;
        }

        long startMs = Math.Max(0, (long)Math.Round(startSeconds * 1000.0));
        Execute("open \"" + _wavePath + "\" type waveaudio alias " + Alias);
        _isOpen = true;
        Execute("set " + Alias + " time format milliseconds");
        Execute("play " + Alias + " from " + startMs);
    }

    public void Stop()
    {
        if (!_isOpen)
        {
            return;
        }

        Execute("stop " + Alias, throwOnError: false);
        Execute("close " + Alias, throwOnError: false);
        _isOpen = false;
    }

    public bool TryGetPositionSeconds(out double seconds)
    {
        seconds = 0;
        if (!_isOpen)
        {
            return false;
        }

        if (long.TryParse(Query("status " + Alias + " position"), out long positionMs))
        {
            seconds = positionMs / 1000.0;
            return true;
        }

        return false;
    }

    public void Dispose()
    {
        Stop();
        AudioOutputFactory.TryDelete(_wavePath);
        _wavePath = null;
        _preparedAudio = null;
    }

    private static string Query(string command)
    {
        var output = new StringBuilder(64);
        return MciSendString(command, output, output.Capacity, IntPtr.Zero) == 0 ? output.ToString().Trim() : string.Empty;
    }

    private static void Execute(string command, bool throwOnError = true)
    {
        int result = MciSendString(command, null, 0, IntPtr.Zero);
        if (result != 0 && throwOnError)
        {
            throw new InvalidOperationException("Audio command failed: " + command);
        }
    }
}

/// <summary>
/// Plays audio through a command-line player (PipeWire, PulseAudio, ALSA, ffplay or afplay).
/// The position is tracked with a clock because these players do not report it.
/// </summary>
internal sealed class ProcessAudioOutput : IAudioOutput
{
    private static readonly (string Command, string[] Arguments)[] Candidates = OperatingSystem.IsMacOS()
        ? new[] { ("afplay", Array.Empty<string>()) }
        : new[]
        {
            ("pw-play", Array.Empty<string>()),
            ("paplay", Array.Empty<string>()),
            ("aplay", new[] { "-q" }),
            ("ffplay", new[] { "-nodisp", "-autoexit", "-loglevel", "quiet" })
        };

    private readonly string _executable;
    private readonly string[] _arguments;
    private readonly Stopwatch _clock = new();
    private Process? _process;
    private string? _segmentPath;
    private double _startSeconds;
    private double _durationSeconds;

    private ProcessAudioOutput(string name, string executable, string[] arguments)
    {
        Name = name;
        _executable = executable;
        _arguments = arguments;
    }

    public string Name { get; }

    public bool IsPlaying
    {
        get
        {
            Process? process = _process;
            if (process == null)
            {
                return false;
            }

            try
            {
                return !process.HasExited;
            }
            catch
            {
                return false;
            }
        }
    }

    public static ProcessAudioOutput? TryCreate()
    {
        foreach ((string command, string[] arguments) in Candidates)
        {
            string? path = FindOnPath(command);
            if (path != null)
            {
                return new ProcessAudioOutput(command, path, arguments);
            }
        }

        return null;
    }

    public void Play(PcmAudio audio, double startSeconds)
    {
        Stop();
        startSeconds = Math.Clamp(startSeconds, 0, audio.DurationSeconds);
        _segmentPath = AudioOutputFactory.CreateTempPath(".wav");
        File.WriteAllBytes(_segmentPath, audio.BuildWave(startSeconds));

        var startInfo = new ProcessStartInfo(_executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = false,
            RedirectStandardOutput = false,
            RedirectStandardError = false
        };
        foreach (string argument in _arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        startInfo.ArgumentList.Add(_segmentPath);
        _process = Process.Start(startInfo) ?? throw new InvalidOperationException("Audio player could not be started: " + Name);
        _startSeconds = startSeconds;
        _durationSeconds = audio.DurationSeconds;
        _clock.Restart();
    }

    public void Stop()
    {
        Process? process = _process;
        _process = null;
        _clock.Reset();
        if (process != null)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                    process.WaitForExit(500);
                }
            }
            catch
            {
                // The player already exited.
            }
            finally
            {
                process.Dispose();
            }
        }

        AudioOutputFactory.TryDelete(_segmentPath);
        _segmentPath = null;
    }

    public bool TryGetPositionSeconds(out double seconds)
    {
        seconds = 0;
        if (_process == null)
        {
            return false;
        }

        seconds = Math.Min(_durationSeconds, _startSeconds + _clock.Elapsed.TotalSeconds);
        return true;
    }

    public void Dispose()
    {
        Stop();
    }

    private static string? FindOnPath(string command)
    {
        string? pathVariable = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathVariable))
        {
            return null;
        }

        foreach (string folder in pathVariable.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = Path.Combine(folder, command);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
