using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.App.Views;

namespace DiGii.TerrainStudio.App;

public sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var session = new EditorSession();
            session.Info("DiGii Terrain Studio " + UpdatesViewModel.Version);
            var window = new MainWindow();
            var model = new MainWindowViewModel(session, window, new VelopackUpdates());
            window.DataContext = model;
            desktop.MainWindow = window;
            desktop.Exit += (_, _) =>
            {
                if (!model.Updates.Finish() && model.Updates.WantsRestart) StartAgain(session.ProjectPath);
            };

            // A WRP or project given on the command line (or dropped on the exe) opens right away.
            var file = desktop.Args?.FirstOrDefault(a => a.EndsWith(".wrp", StringComparison.OrdinalIgnoreCase) || a.EndsWith(".dtsproj", StringComparison.OrdinalIgnoreCase));
            window.Opened += async (_, _) =>
            {
                session.ApplySafety();
                _ = model.Updates.StartAsync();
                if (!await model.FirstStartAsync()) return;
                if (await session.OfferSafetyCopiesAsync()) return;
                if ((file ?? session.LastTerrain) is { } open) await session.OpenAsync(open);
            };
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Another language counts from the next start: the program starts anew with the terrain that was open.</summary>
    private static void StartAgain(string? project)
    {
        if (Environment.ProcessPath is not { } program) return;
        var start = new System.Diagnostics.ProcessStartInfo(program) { UseShellExecute = false };
        if (File.Exists(project)) start.ArgumentList.Add(project);
        System.Diagnostics.Process.Start(start)?.Dispose();
    }
}
