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
            desktop.Exit += (_, _) => model.Updates.Finish();

            // A WRP or project given on the command line (or dropped on the exe) opens right away.
            var file = desktop.Args?.FirstOrDefault(a => a.EndsWith(".wrp", StringComparison.OrdinalIgnoreCase) || a.EndsWith(".dtsproj", StringComparison.OrdinalIgnoreCase));
            window.Opened += async (_, _) =>
            {
                session.ApplySafety();
                _ = model.Updates.StartAsync();
                await model.FirstStartAsync();
                if (await session.OfferSafetyCopiesAsync()) return;
                if ((file ?? session.LastTerrain) is { } open) await session.OpenAsync(open);
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
