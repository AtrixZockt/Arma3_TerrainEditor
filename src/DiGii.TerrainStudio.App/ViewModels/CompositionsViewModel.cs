using System.Collections.ObjectModel;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Arma;
using DiGii.TerrainStudio.Formats.Compositions;
using DiGii.TerrainStudio.Formats.Models;
using DiGii.TerrainStudio.Formats.Prefabs;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Prefabs;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>Where compositions are taken from: everything, a profile, the Workshop, a folder; or a heading between them.</summary>
public sealed class CompositionSource(string name, Geometry? icon, int count, Func<FoundComposition, bool>? has)
{
    public string Name { get; } = name;
    public Geometry? Icon { get; } = icon;
    public string CountText { get; } = count.ToString("N0", CultureInfo.InvariantCulture);
    public bool IsEmpty { get; } = count == 0 && has is not null;
    public bool IsHeading => has is null;
    public bool IsSource => has is not null;
    public bool Has(FoundComposition c) => has?.Invoke(c) == true;
}

/// <summary>A composition in the list.</summary>
public sealed partial class CompositionRow : ObservableObject
{
    public CompositionRow(FoundComposition found, CompositionReport report, bool imported)
    {
        Found = found;
        this.report = report;
        isImported = imported;
    }

    public FoundComposition Found { get; }
    private Composition Composition => Found.Composition;
    public string Name => Composition.Name;
    public string Author => Composition.Author;
    public bool IsWorkshop => Found.Profile is null;
    public Geometry Icon => IsWorkshop ? Icons.Cloud : Icons.Person;
    public string FromText => IsWorkshop ? "Steam Workshop" : Found.Profile!.Name;
    public string DateText => Found.Changed.ToString(Tr("d MMM yyyy"), Texts.Culture);

    /// <summary>What of it can be used; made anew when mods were added to the project drive.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CountText), nameof(CountTip), nameof(IsFew), nameof(CanImport), nameof(NeedText), nameof(NeedTip), nameof(HasGap))]
    private CompositionReport report;

    /// <summary>It is a prefab already.</summary>
    [ObservableProperty] private bool isImported;
    [ObservableProperty] private bool isTicked;

    public int Total => Composition.Objects.Count;
    public int Usable => Report.Usable;

    /// <summary>Something of it can be used, or could once an installed mod is on the project drive; that is asked when importing.</summary>
    public bool CanImport => Usable > 0 || Lacking > 0;

    /// <summary>Objects that could be used as well if their mod were on the project drive.</summary>
    public int Lacking => Mods.Sum(n => n.ToAdd);
    public bool IsComplete => Total > 0 && Usable == Total;
    public bool IsFew => Total > 0 && Usable * 2 < Total;
    public string CountText => Total == 0 ? Tr("units only") : IsComplete ? Number(Total) : Tr($"{Number(Usable)} of {Number(Total)}");
    public string CountTip => Tr($"{Number(Usable)} of {Number(Total)} objects can be imported");

    /// <summary>The mods it is made with; the game itself goes without saying.</summary>
    public IEnumerable<CompositionNeed> Mods => Report.Needs.Where(n => !n.IsGame);
    private static bool IsGap(CompositionNeed n) => n.ToAdd > 0 || !n.Installed;
    public bool HasGap => Mods.Any(IsGap);
    public string NeedText
    {
        get
        {
            var show = HasGap ? Mods.Where(IsGap).ToList() : Mods.ToList();
            return show.Count == 0 ? "" : show.Count == 1 ? show[0].Name : $"{show[0].Name} +{show.Count - 1}";
        }
    }
    public string? NeedTip => Mods.Any() ? string.Join("\n", Mods.Select(n => $"{n.Name}: {Number(n.Objects)} {(n.Objects == 1 ? Tr("object") : Tr("objects"))}{(!n.Installed ? Tr(", missing or encrypted") : n.ToAdd > 0 ? Tr($", {Number(n.ToAdd)} not on the project drive") : "")}")) : null;

    public bool Matches(string words) => Name.Contains(words, StringComparison.OrdinalIgnoreCase) || Author.Contains(words, StringComparison.OrdinalIgnoreCase) || Report.Needs.Any(n => n.Name.Contains(words, StringComparison.OrdinalIgnoreCase));

    internal static string Number(int n) => n.ToString("N0", CultureInfo.InvariantCulture);
}

/// <summary>How many objects of the shown composition are imported, or are not and why.</summary>
public sealed record CompositionCount(string Count, string Text, string? Tip = null, bool IsGap = false, bool IsMinor = false);

/// <summary>A mod the shown composition is made with.</summary>
/// <param name="Add">Its files can be put on the project drive.</param>
public sealed record CompositionMod(string Count, string Name, string Gap = "", string? Tip = null, string? Page = null, bool Add = false)
{
    public bool HasGap => Gap.Length > 0;
    public bool HasPage => Page is not null;
}

public enum CompositionFilter { All, Complete, New }
public enum CompositionOrder { Name, Author, Objects, Mods, Date }

/// <summary>The window that turns compositions of the game's editor into prefabs.</summary>
public sealed partial class CompositionsViewModel : ObservableObject, IDisposable
{
    private readonly EditorSession session;
    private readonly CancellationTokenSource stop = new();
    private readonly List<CompositionRow> all = new();
    private readonly List<string> folders;
    private readonly Dictionary<string, ModelInfo> models = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<ArmaProfile> profiles = [];
    private GameClasses? classes;

    public CompositionsViewModel(EditorSession session)
    {
        this.session = session;
        folders = session.Settings.CompositionFolders;
        session.Thumbnails.Ready += OnThumbnail;
        Loaded = LoadAsync();
    }

    /// <summary>Reading everything; the list is there when it is done.</summary>
    public Task Loaded { get; }

    // ---- Reading ----

    /// <summary>What it is busy with; empty once the list is there.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsBusy), nameof(NothingText))] private string busyText = Tr("Reading the addons of the game and the mods…");
    [ObservableProperty] private double busyPart;
    public bool IsBusy => BusyText.Length > 0;

    private async Task LoadAsync()
    {
        var token = stop.Token;
        try
        {
            var said = new Progress<double>(p => BusyPart = 100 * p);
            classes = await session.Arma.LoadAsync(said, token);
            BusyText = Tr("Reading the compositions…");
            var problems = new List<string>();
            var (found, own) = await Task.Run(() =>
            {
                var from = session.Arma.Profiles();
                var list = from.SelectMany(p => CompositionFinder.InProfile(p, problems)).Concat(CompositionFinder.InWorkshop(session.Arma.WorkshopItems(), problems)).ToList();
                foreach (var f in folders.ToList()) list.AddRange(CompositionFinder.InFolder(f, problems));
                return (list, from);
            }, token);
            profiles = own;
            foreach (var p in problems) session.Warn(Tr("Composition ") + p);
            await AddAsync(found, token);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { session.Error(Tr("Could not read the compositions: ") + e.Message); }
        BusyText = "";
        ShowSources();
        Fill();
        Selected ??= Rows.FirstOrDefault();
    }

    private async Task AddAsync(IReadOnlyList<FoundComposition> found, CancellationToken token)
    {
        var reports = await ReportsAsync(found.Select(f => f.Composition).ToList(), token);
        for (int i = 0; i < found.Count; i++)
        {
            var row = new CompositionRow(found[i], reports[i], IsPrefab(found[i]));
            row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(CompositionRow.IsTicked)) TellTicked(); };
            all.Add(row);
        }
    }

    private Task<List<CompositionReport>> ReportsAsync(IReadOnlyList<Composition> list, CancellationToken token)
    {
        var drive = session.Drive;
        return Task.Run(() =>
        {
            var there = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            bool OnDrive(string m) => there.TryGetValue(m, out bool t) ? t : there[m] = drive?.Exists(m) == true;
            return list.Select(c => { token.ThrowIfCancellationRequested(); return new CompositionReport(c, classes!, OnDrive); }).ToList();
        }, token);
    }

    private bool IsPrefab(FoundComposition f)
    {
        var made = new Prefab { Name = "", Author = string.IsNullOrWhiteSpace(f.Composition.Author) ? null : f.Composition.Author, WorkshopId = f.WorkshopId == 0 ? null : f.WorkshopId, Composition = f.Composition.Name };
        return session.Prefabs.All.Any(p => p.Prefab.SameOrigin(made));
    }

    /// <summary>Counts anew what can be used, after files came to the project drive.</summary>
    private async Task RecountAsync()
    {
        var token = stop.Token;
        var reports = await ReportsAsync(all.Select(r => r.Found.Composition).ToList(), token);
        for (int i = 0; i < all.Count; i++) all[i].Report = reports[i];
        foreach (var m in models.Where(m => m.Value.Center is null).Select(m => m.Key).ToList()) models.Remove(m);
        Fill();
        ShowDetails();
        TellTicked();
    }

    // ---- Where from ----

    public ObservableCollection<CompositionSource> Sources { get; } = new();
    [ObservableProperty] private CompositionSource? source;
    partial void OnSourceChanged(CompositionSource? value) { if (value is not null) Fill(); }

    private void ShowSources(string? pick = null)
    {
        int Count(Func<FoundComposition, bool> has) => all.Count(r => has(r.Found));
        CompositionSource Of(string name, Geometry icon, Func<FoundComposition, bool> has) => new(name, icon, Count(has), has);
        pick ??= Source?.Name;
        Sources.Clear();
        Sources.Add(Of(Tr("Everything"), Icons.Layers, _ => true));
        Sources.Add(new(Tr("Arma 3 profiles"), null, 0, null));
        foreach (var p in profiles) Sources.Add(Of(p.Name, Icons.Person, c => c.Profile == p));
        Sources.Add(new("Steam", null, 0, null));
        Sources.Add(Of("Workshop", Icons.Cloud, c => c.Profile is null));
        if (folders.Count > 0) Sources.Add(new(Tr("Folders"), null, 0, null));
        foreach (var f in folders) Sources.Add(Of(FolderName(f), Icons.Folder, c => c.Profile?.Folder == f));
        Source = Sources.FirstOrDefault(s => s.IsSource && s.Name == pick) ?? Sources[0];
    }

    private static string FolderName(string folder) => Path.GetFileName(folder.TrimEnd('\\', '/')) is { Length: > 0 } name ? name : folder;

    /// <summary>Compositions from another place, a download for example. The folder is remembered.</summary>
    [RelayCommand]
    private async Task AddFolder()
    {
        if (IsBusy || session.Dialogs is not { } d || await d.OpenFolderAsync(Tr("A folder with compositions")) is not { } folder) return;
        if (folders.Contains(folder, StringComparer.OrdinalIgnoreCase)) { ShowSources(FolderName(folder)); return; }
        BusyText = Tr("Reading the compositions…");
        try
        {
            var problems = new List<string>();
            var found = await Task.Run(() => CompositionFinder.InFolder(folder, problems), stop.Token);
            foreach (var p in problems) session.Warn(Tr("Composition ") + p);
            if (found.Count == 0) { Note = Tr($"There are no compositions in {folder}."); return; }
            folders.Add(folder);
            session.Settings.Save();
            await AddAsync(found, stop.Token);
            ShowSources(FolderName(folder));
        }
        catch (OperationCanceledException) { }
        finally { BusyText = ""; }
    }

    // ---- The list ----

    public ObservableCollection<CompositionRow> Rows { get; } = new();
    [ObservableProperty] private CompositionRow? selected;
    partial void OnSelectedChanged(CompositionRow? value) => ShowDetails();

    [ObservableProperty] private string search = "";
    partial void OnSearchChanged(string value) => Fill();

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsAll), nameof(IsOnlyComplete), nameof(IsOnlyNew))] private CompositionFilter filter;
    partial void OnFilterChanged(CompositionFilter value) => Fill();
    public bool IsAll => Filter == CompositionFilter.All;
    public bool IsOnlyComplete => Filter == CompositionFilter.Complete;
    public bool IsOnlyNew => Filter == CompositionFilter.New;
    [RelayCommand] private void Show(CompositionFilter which) => Filter = which;

    private CompositionOrder order = CompositionOrder.Date;
    private bool down = true;

    /// <summary>The arrow beside the heading of the column the list is in order of.</summary>
    public Geometry? NameArrow => ArrowOf(CompositionOrder.Name);
    public Geometry? AuthorArrow => ArrowOf(CompositionOrder.Author);
    public Geometry? ObjectsArrow => ArrowOf(CompositionOrder.Objects);
    public Geometry? ModsArrow => ArrowOf(CompositionOrder.Mods);
    public Geometry? DateArrow => ArrowOf(CompositionOrder.Date);
    private Geometry? ArrowOf(CompositionOrder o) => o != order ? null : down ? Icons.Down : Icons.Up;

    [RelayCommand]
    private void Sort(CompositionOrder by)
    {
        down = by == order ? !down : by is not (CompositionOrder.Name or CompositionOrder.Author); // names from A, numbers from the top
        order = by;
        foreach (var name in new[] { nameof(NameArrow), nameof(AuthorArrow), nameof(ObjectsArrow), nameof(ModsArrow), nameof(DateArrow) }) OnPropertyChanged(name);
        Fill();
    }

    private void Fill()
    {
        var keep = Selected;
        var words = Search.Trim();
        var list = all.Where(r => (Source?.Has(r.Found) ?? true) && (Filter == CompositionFilter.All || (Filter == CompositionFilter.Complete ? r.IsComplete : !r.IsImported)) && (words.Length == 0 || r.Matches(words)));
        IOrderedEnumerable<CompositionRow> By<T>(Func<CompositionRow, T> of, IComparer<T>? how = null) => down ? list.OrderByDescending(of, how) : list.OrderBy(of, how);
        var sorted = order switch
        {
            CompositionOrder.Name => By(r => r.Name, StringComparer.CurrentCultureIgnoreCase),
            CompositionOrder.Author => By(r => r.Author, StringComparer.CurrentCultureIgnoreCase),
            CompositionOrder.Objects => By(r => r.Total),
            CompositionOrder.Mods => By(r => r.Mods.Count()),
            _ => By(r => r.Found.Changed.Date),
        };
        Rows.Clear();
        foreach (var r in sorted.ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)) Rows.Add(r);
        Selected = keep is not null && Rows.Contains(keep) ? keep : keep is null ? null : Rows.FirstOrDefault();
        OnPropertyChanged(nameof(ShownText));
        OnPropertyChanged(nameof(NothingText));
        OnPropertyChanged(nameof(AllTicked));
    }

    public string ShownText => IsBusy ? "" : Rows.Count == 1 ? Tr("1 composition") : Tr($"{CompositionRow.Number(Rows.Count)} compositions");
    public string NothingText => IsBusy || Rows.Count > 0 ? "" : all.Count == 0 ? Tr("No compositions found in your Arma 3 profiles or among your Workshop items.") : Tr("No composition matches.");

    /// <summary>The box above the list: everything in it that can be imported is ticked, nothing is, or some (null).</summary>
    public bool? AllTicked
    {
        get
        {
            var can = Rows.Where(r => r.CanImport).ToList();
            int n = can.Count(r => r.IsTicked);
            return n == 0 ? false : n == can.Count ? true : null;
        }
        set
        {
            bool tick = Rows.Any(r => r.CanImport && !r.IsTicked);
            ticking = true;
            foreach (var r in Rows.Where(r => r.CanImport)) r.IsTicked = tick;
            ticking = false;
            TellTicked();
        }
    }
    private bool ticking;

    private IReadOnlyList<CompositionRow> Ticked => all.Where(r => r.IsTicked && r.CanImport).ToList();

    private void TellTicked()
    {
        if (ticking) return;
        Note = "";
        OnPropertyChanged(nameof(AllTicked));
        OnPropertyChanged(nameof(TickedText));
        OnPropertyChanged(nameof(ImportText));
        OnPropertyChanged(nameof(NoteText));
        ImportCommand.NotifyCanExecuteChanged();
    }

    public string TickedText => Ticked is { Count: > 0 } t ? Tr($"{t.Count} ticked, {CompositionRow.Number(t.Sum(r => r.Usable))} objects{(t.Sum(r => r.Lacking) is > 0 and var more ? Tr($", {CompositionRow.Number(more)} more with their mods") : "")}") : Tr("Nothing ticked");
    public string ImportText => Ticked.Count > 1 ? Tr($"Import {Ticked.Count} as prefabs") : Tr("Import as prefab");

    /// <summary>What just happened; else what to know about the ticked ones.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoteText))] private string note = "";
    public string NoteText => Note.Length > 0 ? Note
        : session.Drive is null ? Tr("There is no project drive, so no model can be found.")
        : Ticked.Count(r => r.IsImported) is > 0 and var again ? Tr($"{again} already {(again > 1 ? Tr("prefabs") : Tr("a prefab"))}, will be replaced")
        : Ticked.Any(r => r.IsWorkshop) ? Tr("Workshop compositions are other people\u2019s work: ask before you release a terrain with them") : "";

    // ---- The one shown on the right ----

    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoPictureText))] private Bitmap? picture;
    private string? pictureFile;
    private bool pictureComes;
    public string NoPictureText => Picture is not null || Selected is null ? "" : Selected.Usable == 0 ? Tr("Nothing in it can be shown") : pictureComes ? "" : Tr("No picture");

    public string AboutText => Selected is not { } r ? "" : string.Join("  \u00b7  ", new[] { Tr("by ") + (r.Author.Length > 0 ? r.Author : Tr("unknown")), CategoryText(r.Found.Composition.Category), r.DateText }.Where(s => s.Length > 0));
    public string PlaceText => Selected?.IsWorkshop == true ? Tr("Open in Workshop") : Tr("Show folder");
    public Geometry PlaceIcon => Selected?.IsWorkshop == true ? Icons.OpenPage : Icons.Folder;
    public string? PlaceTip => Selected is not { } r ? null : r.IsWorkshop ? ArmaFolders.WorkshopPage(r.Found.WorkshopId) : r.Found.Composition.Folder;
    public string SumText => Selected is not { } r ? "" : r.Total == 0 ? Tr("none") : r.IsComplete ? Tr($"all {CompositionRow.Number(r.Total)}") : Tr($"{CompositionRow.Number(r.Usable)} of {CompositionRow.Number(r.Total)}");
    public ObservableCollection<CompositionCount> Counts { get; } = new();
    public ObservableCollection<CompositionMod> MadeWith { get; } = new();

    /// <summary>The game files compositions under classes like EdSubcat_Residential_Village; its names for them are not worth reading another config for.</summary>
    internal static string CategoryText(string category) =>
        GameCategory().Match(category) is { Success: true } m && m.Groups[1].Value is var name && !name.Equals("Default", StringComparison.OrdinalIgnoreCase) ? name.Replace('_', ' ') : "";

    [GeneratedRegex("^EdSubcat_([A-Za-z_]+)$", RegexOptions.IgnoreCase)]
    private static partial Regex GameCategory();

    [RelayCommand]
    private void OpenPlace()
    {
        if (Selected is not { } r) return;
        if (r.IsWorkshop) session.Dialogs?.OpenPage(ArmaFolders.WorkshopPage(r.Found.WorkshopId));
        else session.Dialogs?.ShowFolder(Path.Combine(r.Found.Composition.Folder, Composition.FileName));
    }

    [RelayCommand] private void OpenPage(string? page) { if (page is not null) session.Dialogs?.OpenPage(page); }

    private void ShowDetails()
    {
        foreach (var name in new[] { nameof(AboutText), nameof(PlaceText), nameof(PlaceIcon), nameof(PlaceTip), nameof(SumText) }) OnPropertyChanged(name);
        Counts.Clear();
        MadeWith.Clear();
        Picture = null;
        pictureFile = null;
        pictureComes = false;
        if (Selected is not { } row || classes is null) { OnPropertyChanged(nameof(NoPictureText)); return; }
        var r = row.Report;
        static string N(int n) => CompositionRow.Number(n);
        void Left(LeftOut why, string one, string more, string tip, bool gap = false)
        {
            if (r.Count(why) is > 0 and var n) Counts.Add(new(N(n), n == 1 ? one : more, tip, gap, !gap));
        }
        Counts.Add(new(N(r.Usable), Tr("will be imported")));
        Left(LeftOut.NotOnDrive, Tr("model is not on the project drive"), Tr("models are not on the project drive"), Tr("They can be used once their mod is on the project drive."), true);
        Left(LeftOut.Unknown, Tr("mod is missing or encrypted"), Tr("mods are missing or encrypted"), Tr("Without the mod there is no way to tell which model it is:\n") + string.Join("\n", r.UnknownClasses.Take(12).Select(u => $"{u.Count} × {u.Class}")) + (r.UnknownClasses.Count > 12 ? Tr($"\nand {r.UnknownClasses.Count - 12} more") : ""), true);
        Left(LeftOut.Vehicle, Tr("vehicle, weapon or item"), Tr("vehicles, weapons or items"), Tr("Not part of a terrain."));
        Left(LeftOut.Invisible, Tr("invisible object"), Tr("invisible, such as triggers and sounds"), Tr("Not part of a terrain."));
        Left(LeftOut.Stray, Tr("left behind far from the rest"), Tr("left behind far from the rest"), Tr("It would stand somewhere on the terrain, unnoticed."));

        var game = r.Needs.Where(n => n.IsGame).ToList();
        if (game.Count > 0) MadeWith.Add(new(N(game.Sum(n => n.Objects)), Tr("Arma 3 and its DLCs"), game.Sum(n => n.ToAdd) is > 0 and var lack ? Tr($"{N(lack)} not on the project drive") : "", string.Join("\n", game.Select(n => $"{n.Name}: {N(n.Objects)}")) + (game.Any(n => n.ToAdd > 0) ? Tr("\nUnpack the game's data again, with Arma3P or the Arma 3 Tools.") : "")));
        foreach (var n in r.Needs.Where(n => !n.IsGame).OrderByDescending(n => n.Objects))
        {
            bool encrypted = !n.Installed && classes.Mods.Any(m => m.IsCreatorDlc && m.Name == n.Name);
            MadeWith.Add(new(N(n.Objects), n.Name,
                encrypted ? Tr("encrypted, cannot be read") : !n.Installed ? Tr("not installed") : n.ToAdd == 0 ? "" : n.ToAdd == n.Objects ? Tr("not on the project drive") : Tr($"{N(n.ToAdd)} not on the project drive"),
                encrypted ? Tr("The addons of this DLC are encrypted, so the editor cannot tell which models they have.") : null,
                n.WorkshopId > 0 ? ArmaFolders.WorkshopPage(n.WorkshopId) : null, n.ToAdd > 0));
        }
        // Classes of mods that are not here: the composition itself names the addons it was made with.
        int strange = r.UnknownClasses.Where(u => CreatorDlcs.OfClass(u.Class) is null).Sum(u => u.Count);
        var absent = row.Found.Composition.RequiredAddons.Where(a => classes.OwnerOf(a) is null && CreatorDlcs.OfClass(a) is null).ToList();
        if (strange > 0) MadeWith.Add(new(N(strange), absent.Count == 0 ? Tr("A mod that is not installed") : string.Join(", ", absent.Take(3)) + (absent.Count > 3 ? $" +{absent.Count - 3}" : ""), Tr("not installed"), absent.Count == 0 ? null : Tr("Addons it was made with that are not on this computer:\n") + string.Join("\n", absent.Take(30))));
        if (row.Usable > 0) _ = PictureAsync(row);
        OnPropertyChanged(nameof(NoPictureText));
    }

    /// <summary>The picture is that of the prefab it would become, which is written to the cache for it.</summary>
    private async Task PictureAsync(CompositionRow row)
    {
        if (session.Drive is not { } drive) return;
        pictureComes = true;
        try
        {
            var token = stop.Token;
            var folder = Path.Combine(Path.GetDirectoryName(session.Settings.FilePath) ?? AppSettings.Folder, "cache", "compositions");
            var file = Path.Combine(folder, Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(row.Found.Composition.Folder.ToLowerInvariant()))) + PrefabFile.Extension);
            var prefab = (await MakeAsync([row], token))[0];
            if (prefab.Items.Count == 0 || token.IsCancellationRequested) return;
            await Task.Run(() =>
            {
                // The same content keeps its file, and with that its picture.
                var fresh = Path.ChangeExtension(file, ".new" + PrefabFile.Extension);
                PrefabFile.Write(fresh, prefab);
                if (File.Exists(file) && File.ReadAllBytes(file).AsSpan().SequenceEqual(File.ReadAllBytes(fresh))) File.Delete(fresh);
                else { File.Move(fresh, file, overwrite: true); session.Thumbnails.Forget(file); }
            }, token);
            if (Selected != row || token.IsCancellationRequested) return;
            pictureFile = file;
            if (session.Thumbnails.TryGet(file, out var small)) OnThumbnail(file, small);
            else session.Thumbnails.RequestFirst(file, drive);
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or UnauthorizedAccessException) { if (Selected == row) NoPicture(); }
    }

    private void NoPicture() { pictureComes = false; OnPropertyChanged(nameof(NoPictureText)); }

    private void OnThumbnail(string path, Bitmap? bitmap)
    {
        if (pictureFile is null || !string.Equals(path, pictureFile, StringComparison.OrdinalIgnoreCase)) return;
        if (bitmap is null) NoPicture();
        else Picture = session.Thumbnails.Large(path) ?? bitmap;
    }

    // ---- Importing ----

    private bool CanImport() => !IsImporting && !IsBusy && Ticked.Count > 0;
    [ObservableProperty] private bool isImporting;

    /// <summary>The ticked ones become prefabs. When models are missing that an installed mod has, it is asked first whether to add them.</summary>
    [RelayCommand(CanExecute = nameof(CanImport))]
    private async Task Import()
    {
        var rows = Ticked;
        IsImporting = true;
        try
        {
            if (await session.AskUnpackAsync(classes!, Lacking(rows), Tr("import")) is var answer && answer == UnpackOutcome.Cancelled) { if (session.Drive is not null) await RecountAsync(); return; }
            if (answer == UnpackOutcome.Done) await RecountAsync();
            var made = (await MakeAsync(rows, stop.Token)).Where(p => p.Items.Count > 0).ToList();
            if (made.Count == 0 || !session.ImportPrefabs(made)) { Note = made.Count == 0 ? Tr("None of the models could be read.") : session.LastMessage; return; }
            ticking = true;
            foreach (var r in rows) r.IsTicked = false;
            ticking = false;
            foreach (var r in all) r.IsImported = IsPrefab(r.Found);
            TellTicked();
            Fill();
            Note = made.Count == 1 ? Tr($"{made[0].Name} is in Assets \u203a Prefabs now.") : Tr($"{made.Count} prefabs are in Assets \u203a Prefabs now.");
        }
        catch (OperationCanceledException) { }
        finally
        {
            IsImporting = false;
            ImportCommand.NotifyCanExecuteChanged();
        }
    }

    private static List<string> Lacking(IEnumerable<CompositionRow> rows, string? mod = null) =>
        rows.SelectMany(r => r.Report.ModelsNotOnDrive(mod)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Puts what the shown composition and the ticked ones need of a mod on the project drive.</summary>
    [RelayCommand]
    private async Task AddMod(CompositionMod? mod)
    {
        if (mod is null || Selected is not { } row || classes is null) return;
        try { if (await session.AskUnpackAsync(classes, Lacking(Ticked.Append(row), mod.Name)) != UnpackOutcome.Nothing) await RecountAsync(); }
        catch (OperationCanceledException) { }
    }

    private async Task<List<Prefab>> MakeAsync(IReadOnlyList<CompositionRow> rows, CancellationToken token)
    {
        if (session.Drive is not { } drive) return [];
        var need = new ModelLibrary();
        foreach (var m in rows.SelectMany(r => r.Report.Models)) if (!models.ContainsKey(m)) need.GetOrAdd(m);
        if (need.Count > 0) await Task.Run(() => ModelBoundsReader.ReadAll(need, drive, session.BoundsCache), token);
        foreach (var m in need.Models) models[m.Path] = m;
        var known = new Dictionary<string, ModelInfo>(models, StringComparer.OrdinalIgnoreCase); // another may be added meanwhile
        return await Task.Run(() => rows.Select(r => r.Report.ToPrefab(m => known.GetValueOrDefault(m)?.Center, r.Found.WorkshopId)).ToList(), token);
    }

    public void Dispose()
    {
        stop.Cancel();
        session.Thumbnails.Ready -= OnThumbnail;
    }
}
