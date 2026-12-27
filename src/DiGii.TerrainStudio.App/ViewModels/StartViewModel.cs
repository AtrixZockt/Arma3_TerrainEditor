using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>Something known of a terrain: "Size", "10.24 km square".</summary>
public sealed record FactRow(string Label, string Value);

/// <summary>A terrain on the start screen's list, with what was known of it when it was last opened.</summary>
public sealed class RecentItem
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public RecentItem(RecentTerrain entry)
    {
        Entry = entry;
        if (entry.Thumbnail is { } t && File.Exists(t))
        {
            try { Map = new Bitmap(t); }
            catch (Exception) { Map = null; } // a broken cache file only loses the picture
        }
        // Entries of older versions: "10.24 km · 204,311 objects · 22 Dec".
        var old = entry.Detail.Split(" · ");
        SizeText = entry.SizeMeters > 0 ? (entry.SizeMeters / 1000).ToString("0.###", Inv) + " km" : old.Length > 1 ? old[0] : "";
        ObjectsText = entry.SizeMeters > 0 ? entry.Objects.ToString("N0", Inv) : old.Length > 1 ? old[1].Replace(" objects", "") : "";
        var facts = new List<FactRow> { new(Tr("Size"), SizeText.Length > 0 ? SizeText + Tr(" square") : "") };
        if (entry.SizeMeters > 0)
        {
            facts.Add(new(Tr("Heights"), Tr($"{entry.HeightGrid} × {entry.HeightGrid} at {entry.HeightCell:0.###} m")));
            facts.Add(new(Tr("Lowest, highest"), Tr($"{entry.Lowest:0.0} to {entry.Highest:0.0} m").Replace('-', '−')));
            if (entry.Tiles > 0) facts.Add(new(Tr("Satellite tiles"), $"{entry.Tiles} × {entry.Tiles}"));
        }
        facts.Add(new(Tr("Objects"), ObjectsText));
        if (entry.Layers > 0 && !IsWrp) facts.Add(new(Tr("Object layers"), entry.Layers.ToString(Inv)));
        if (entry.Libraries > 0) facts.Add(new(Tr("Template libraries"), entry.Libraries.ToString(Inv)));
        facts.Add(new(Tr("File"), entry.Path));
        Facts = facts.Where(f => f.Value.Length > 0).ToArray();
    }

    public RecentTerrain Entry { get; }
    private bool IsWrp => Entry.Path.EndsWith(".wrp", StringComparison.OrdinalIgnoreCase);

    /// <summary>A project goes by its terrain's name, other files by their own.</summary>
    public string Name => Entry.Path.EndsWith(".dtsproj", StringComparison.OrdinalIgnoreCase) ? Entry.Name : System.IO.Path.GetFileName(Entry.Path);
    public string Path => Entry.Path;
    public Bitmap? Map { get; }
    public double Meters => Entry.SizeMeters;
    public string SizeText { get; }
    public string ObjectsText { get; }
    public string Kind => System.IO.Path.GetExtension(Entry.Path).ToLowerInvariant() switch
    {
        ".dtsproj" => Tr("Terrain Studio project"),
        ".tv4p" => Tr("Terrain Builder project"),
        _ => "WRP",
    };
    public string OpenedText => (DateTime.Today - Entry.Opened.Date).Days switch
    {
        0 => Tr("Today, ") + Entry.Opened.ToString("HH:mm", Inv),
        1 => Tr("Yesterday, ") + Entry.Opened.ToString("HH:mm", Inv),
        _ => Entry.Opened.ToString(Entry.Opened.Year == DateTime.Today.Year ? Tr("d MMM") : Tr("d MMM yyyy"), Texts.Culture),
    };
    public IReadOnlyList<FactRow> Facts { get; }
}

/// <summary>The start screen: the terrains opened before, with a map of the one picked.</summary>
public sealed partial class StartViewModel : ObservableObject
{
    private readonly EditorSession session;
    private readonly IFileDialogs? dialogs;

    public StartViewModel(EditorSession session, IFileDialogs? dialogs)
    {
        this.session = session;
        this.dialogs = dialogs;
        NewTerrain = new NewTerrainViewModel(session, dialogs);
        session.RecentChanged += RefreshRecent;
        RefreshRecent();
    }

    public NewTerrainViewModel NewTerrain { get; }

    /// <summary>All of them, newest first.</summary>
    public ObservableCollection<RecentItem> Recent { get; } = new();

    /// <summary>Those the search finds.</summary>
    public ObservableCollection<RecentItem> Shown { get; } = new();

    public bool HasRecent => Recent.Count > 0;

    [ObservableProperty] private string search = "";
    partial void OnSearchChanged(string value) => Filter();

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSelected))] private RecentItem? selected;
    public bool HasSelected => Selected is not null;

    public string Version { get; } = "Terrain Studio " + UpdatesViewModel.Version;

    public string DriveText => session.Settings.EffectiveProjectDrive() is { } d
        ? (d.Length > 3 ? d.TrimEnd('\\', '/') : d) : Tr("not found");
    public bool DriveFound => session.Settings.EffectiveProjectDrive() is not null;

    public void RefreshRecent()
    {
        var keep = Selected?.Path;
        Recent.Clear();
        foreach (var r in session.Settings.Recent.Where(r => File.Exists(r.Path)))
            Recent.Add(new RecentItem(r));
        Filter();
        Selected = Shown.FirstOrDefault(r => r.Path == keep) ?? Shown.FirstOrDefault();
        OnPropertyChanged(nameof(HasRecent));
        OnPropertyChanged(nameof(DriveText));
        OnPropertyChanged(nameof(DriveFound));
    }

    private void Filter()
    {
        var keep = Selected;
        Shown.Clear();
        foreach (var r in Recent.Where(r => r.Path.Contains(Search.Trim(), StringComparison.OrdinalIgnoreCase) || r.Name.Contains(Search.Trim(), StringComparison.OrdinalIgnoreCase)))
            Shown.Add(r);
        Selected = keep is not null && Shown.Contains(keep) ? keep : Shown.FirstOrDefault();
    }

    /// <summary>Opens a terrain of the list, or the one picked.</summary>
    [RelayCommand]
    private Task OpenRecent(RecentItem? item) => (item ?? Selected) is { } r ? session.OpenAsync(r.Path) : Task.CompletedTask;

    [RelayCommand]
    private void ShowFolder()
    {
        if (Selected is { } r) dialogs?.ShowFolder(r.Path);
    }

    /// <summary>Takes a terrain off the list; its file stays.</summary>
    [RelayCommand]
    private void Forget()
    {
        if (Selected is not { } r) return;
        session.Settings.Recent.RemoveAll(e => string.Equals(e.Path, r.Path, StringComparison.OrdinalIgnoreCase));
        session.Settings.Save();
        RefreshRecent();
    }
}
