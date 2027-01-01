using System.Text.Json;

namespace PharaohGameTools.Desktop.Infrastructure;

internal sealed class LayoutSettings
{
    public int Version { get; set; }
    public MainWindowLayoutSettings MainWindow { get; set; } = new();
    public SgToolLayoutSettings SgTool { get; set; } = new();
    public PakToolLayoutSettings PakTool { get; set; } = new();
    public EmpToolLayoutSettings EmpTool { get; set; } = new();
}

internal sealed class MainWindowLayoutSettings
{
    public bool HasSavedBounds { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public double Width { get; set; } = 1180;
    public double Height { get; set; } = 760;
    public bool IsMaximized { get; set; }
}

/// <summary>
/// Relative (star) sizes of the SG tool panes.
/// </summary>
internal sealed class SgToolLayoutSettings
{
    public bool HasSavedLayout { get; set; }
    public double LeftPaneRatio { get; set; }
    public double MiddlePaneRatio { get; set; }
    public double RightPaneRatio { get; set; }
    public double PreviewPaneRatio { get; set; }
    public double DetailsPaneRatio { get; set; }
}

/// <summary>
/// Relative (star) sizes of the PAK tool panes.
/// </summary>
internal sealed class PakToolLayoutSettings
{
    public bool HasSavedLayout { get; set; }
    public double ListPaneRatio { get; set; }
    public double MissionPaneRatio { get; set; }
}

internal sealed class EmpToolLayoutSettings
{
    public bool HasSavedLayout { get; set; }
    public double ListPaneRatio { get; set; }
    public double MapPaneRatio { get; set; }
    public double EditorPaneRatio { get; set; }
}

internal static class LayoutSettingsStore
{
    // Version 3 is the first Avalonia layout: pane sizes are stored as ratios.
    private const int CurrentLayoutVersion = 3;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private static readonly string SettingsDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PharaohGameTools");

    private static readonly string SettingsPath = Path.Combine(SettingsDirectory, "layout.json");

    public static LayoutSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
            {
                return new LayoutSettings();
            }

            string json = File.ReadAllText(SettingsPath);
            LayoutSettings settings = JsonSerializer.Deserialize<LayoutSettings>(json, JsonOptions) ?? new LayoutSettings();
            if (settings.Version < CurrentLayoutVersion)
            {
                // Older files came from the WinUI build and stored pixel sizes.
                return new LayoutSettings();
            }

            return settings;
        }
        catch
        {
            return new LayoutSettings();
        }
    }

    public static void Save(LayoutSettings settings)
    {
        try
        {
            Directory.CreateDirectory(SettingsDirectory);
            settings.Version = CurrentLayoutVersion;
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(settings, JsonOptions));
        }
        catch
        {
            // Layout persistence must never crash the app.
        }
    }
}
