using System.Globalization;
using Avalonia;
using DiGii.TerrainStudio.App.Services;

namespace DiGii.TerrainStudio.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        VelopackUpdates.AtStart(); // the installer calls the program for a moment, without a window
        AppDomain.CurrentDomain.UnhandledException += (_, e) => EditorSession.LogCrash(e.ExceptionObject);
        // Arma's files use '.' as decimal separator whatever the Windows region is.
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Texts.Use(Texts.For(AppSettings.Load().Language, WindowsLanguage)); // before anything makes a text
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    internal static string WindowsLanguage { get; } = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
