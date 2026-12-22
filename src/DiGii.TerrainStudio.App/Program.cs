using System.Globalization;
using Avalonia;

namespace DiGii.TerrainStudio.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Arma's files use '.' as decimal separator whatever the Windows region is.
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
