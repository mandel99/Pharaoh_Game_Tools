using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace PharaohGameTools.Desktop.Infrastructure;

public enum StatusSeverity
{
    Informational,
    Success,
    Warning,
    Error
}

/// <summary>
/// Inline status strip shown at the top of each tool (title in bold, message after it).
/// </summary>
public sealed class StatusBanner : Border
{
    private readonly TextBlock _glyph;
    private readonly TextBlock _title;
    private readonly TextBlock _message;

    public StatusBanner()
    {
        _glyph = new TextBlock
        {
            FontWeight = FontWeight.Bold,
            Width = 18,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        _title = new TextBlock
        {
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(6, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        _message = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.9,
            VerticalAlignment = VerticalAlignment.Center
        };

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*") };
        Grid.SetColumn(_title, 1);
        Grid.SetColumn(_message, 2);
        grid.Children.Add(_glyph);
        grid.Children.Add(_title);
        grid.Children.Add(_message);

        Child = grid;
        Padding = new Thickness(10, 6);
        CornerRadius = new CornerRadius(6);
        BorderThickness = new Thickness(1);
        Set(StatusSeverity.Informational, "Ready", string.Empty);
    }

    public StatusSeverity Severity { get; private set; }

    public string Title => _title.Text ?? string.Empty;

    public string Message => _message.Text ?? string.Empty;

    public void Set(StatusSeverity severity, string title, string message)
    {
        Severity = severity;
        _title.Text = title;
        _message.Text = message;
        (string glyph, Color accent, Color background) = severity switch
        {
            StatusSeverity.Success => ("✓", Color.Parse("#FF6CCB5F"), Color.Parse("#FF1F2E22")),
            StatusSeverity.Warning => ("!", Color.Parse("#FFFCE100"), Color.Parse("#FF33301A")),
            StatusSeverity.Error => ("✕", Color.Parse("#FFFF99A4"), Color.Parse("#FF3A2226")),
            _ => ("i", Color.Parse("#FF60CDFF"), Color.Parse("#FF1E2A36"))
        };
        _glyph.Text = glyph;
        _glyph.Foreground = new SolidColorBrush(accent);
        Background = new SolidColorBrush(background);
        BorderBrush = new SolidColorBrush(accent, 0.35);
    }
}
