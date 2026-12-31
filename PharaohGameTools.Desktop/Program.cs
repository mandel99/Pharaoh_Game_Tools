using Avalonia;
using System.Text;

namespace PharaohGameTools.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // ENG/TXT resources use Windows code pages.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
    }
}
