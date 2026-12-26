using System.Globalization;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>Help › About: which version this is, and where to go with questions.</summary>
public sealed partial class AboutViewModel(EditorSession session, IFileDialogs? dialogs, Action<string?>? guide = null) : ObservableObject
{
    public string VersionText { get; } = "Version " + UpdatesViewModel.Version;

    [ObservableProperty] private string copyText = "Copy version and PC details";

    [RelayCommand] private void Guide() => guide?.Invoke("what-you-need");
    [RelayCommand] private void Source() => dialogs?.OpenPage(VelopackUpdates.Project);
    [RelayCommand] private void Report() => dialogs?.OpenPage(VelopackUpdates.Project + "/issues/new/choose");
    [RelayCommand] private void Licences() => dialogs?.OpenPage(VelopackUpdates.Project + "/blob/master/THIRD-PARTY-NOTICES.md");

    /// <summary>What a report of a problem needs to say: nothing that tells who somebody is, no folders and no names.</summary>
    public string Details => string.Join(Environment.NewLine,
        "Terrain Studio " + UpdatesViewModel.Version,
        "Windows: " + RuntimeInformation.OSDescription,
        "Graphics card: " + (session.GpuText is { Length: > 0 } gpu ? gpu : "not used yet (no terrain was open)"),
        string.Create(CultureInfo.InvariantCulture, $"Memory: {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1073741824.0:0} GB, {Environment.ProcessorCount} threads"),
        "Project drive: " + (session.Settings.EffectiveProjectDrive() is { } d ? Directory.Exists(Path.Combine(d, "a3")) ? "found, with a3" : "found, without a3" : "not found"),
        "Packers: " + (session.Packers is { } t ? string.Join(", ", new[] { t.PboProject is { } p ? "pboProject " + p.Version : null, t.Hemtt is { } h ? "HEMTT " + h.Version : null }.OfType<string>().DefaultIfEmpty("none")) : "not looked for yet"));

    [RelayCommand]
    private async Task Copy()
    {
        if (dialogs is null) return;
        await dialogs.CopyTextAsync(Details);
        CopyText = "Copied";
    }
}
