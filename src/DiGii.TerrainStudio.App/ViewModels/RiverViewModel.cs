using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Checks;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Rivers;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>The page of the Terrain panel for rivers: the one worked on, or what the next one starts with, and what is good and bad about it.</summary>
public sealed partial class RiverViewModel : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly EditorSession session;
    private bool refreshing, posted, filling;

    public RiverViewModel(EditorSession session)
    {
        this.session = session;
        session.RiversChanged += Queue;
        session.RiverLineChanged += () =>
        {
            if (!IsActive) return;
            OnPropertyChanged(nameof(LengthText));
            OnPropertyChanged(nameof(Width));
            OnPropertyChanged(nameof(Reach));
            OnPropertyChanged(nameof(DryText));
        };
        session.SurfacesChanged += Queue;
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(EditorSession.IsRiver) or nameof(EditorSession.Terrain) or nameof(EditorSession.DrawsRiver) or nameof(EditorSession.RedigRivers)) Refresh();
        };
        Refresh();
    }

    public EditorSession Session => session;
    public bool IsActive => session.IsRiver;
    private River R => session.RiverNow;
    private static River First => AppSettings.FirstRiver;
    private bool Picked => session.SelectedRiver is not null;
    public bool HasRiver => Picked;

    // ---- The options over the scene: two buttons, one of them always down ----

    public bool Edits { get => !session.DrawsRiver; set => session.DrawsRiver = !value; }
    public bool Draws { get => session.DrawsRiver; set => session.DrawsRiver = value; }

    // ---- The river ----

    public string? Name
    {
        get => session.SelectedRiver?.Name;
        set { if (session.SelectedRiver is { } r && !string.IsNullOrWhiteSpace(value) && value.Trim() != r.Name) session.RenameRiver(r.Id, value); else OnPropertyChanged(); }
    }

    public string LengthText
    {
        get
        {
            if (session.DrawsRiver)
                return session.RiverDrawing.Count switch { 0 => Tr("click the first point"), 1 => Tr("1 point so far"), var n => Tr($"{n} points so far") };
            if (session.SelectedBed is not { } b) return Tr("none picked");
            float top = b.Height[b.Source], end = b.Height[b.Mouth];
            return top - end > 0.05f ? Tr($"{b.Length:0} m, falls from {Metres(top)} to {Metres(end)} m") : Tr($"{b.Length:0} m, level");
        }
    }

    private int Point => Picked ? session.RiverPoint : -1;
    public string WidthLabel => Point >= 0 ? Tr("Point ") + (Point + 1) : Tr("Width");
    public bool HasPoint => Point >= 0;

    /// <summary>At the point picked, or of the whole river; empty where it is not the same everywhere.</summary>
    public string Width
    {
        get => Point >= 0 ? Text(R.Widths[Point]) : R.Widths is [var w, .. var more] && more.All(o => o == w) ? Text(w) : "";
        set
        {
            if (!Picked) { if (Parse(value) is { } wide) session.SetNextRiverWidth(wide); else OnPropertyChanged(); return; }
            int k = Point;
            Number(value, (r, v) => r with { Widths = [.. r.Widths.Select((w, i) => k < 0 || i == k ? v : w)] });
        }
    }
    public string WidthTip => Picked && !HasPoint && Width.Length == 0 ? Tr("Not the same everywhere. A number here makes it so.") : Tr("How wide the bed is, without its banks. Shift and dragging a point changes it too.");
    [RelayCommand]
    private void SameForAll() { if (Point >= 0 && R.Widths[Point] is var w) Set(r => r with { Widths = [.. r.Widths.Select(_ => w)] }); }

    // ---- The bed ----

    public string Depth { get => Text(R.Depth); set => Number(value, (r, v) => r with { Depth = v }); }
    public bool DepthChanged => R.Depth != First.Depth;
    public string Banks { get => Text(R.Banks); set => Number(value, (r, v) => r with { Banks = v }); }
    public bool BanksChanged => R.Banks != First.Banks;
    public bool Falls { get => R.Falls; set => Set(r => r with { Falls = value }); }
    public string FallsText => R.Falls ? Tr("never uphill on the way down") : Tr("follows the ground up and down");

    // ---- The water ----

    public bool FromSea { get => R.FromSea; set => Set(r => r with { FromSea = value }); }
    public string Reach { get => Text(R.Reach); set => Number(value, (r, v) => r with { Reach = v }); }
    public string Deep { get => Text(R.Deep); set => Number(value, (r, v) => r with { Deep = v }); }
    public bool DeepChanged => R.Deep != First.Deep;
    public string DryText => session.SelectedBed is not { } b || session.DrawsRiver ? R.FromSea ? "" : Tr("a dry bed")
        : b.Wet <= 0 ? Tr("All of it is a dry bed") : b.Length - b.Wet < 1 ? Tr("It has water all along") : Tr($"The other {b.Length - b.Wet:0} m are a dry bed");
    public bool HasDryText => DryText.Length > 0;

    // ---- The ground ----

    public ObservableCollection<string> Surfaces { get; } = [];
    public bool HasBed { get => R.Bed is not null; set => Set(r => r with { Bed = value ? lastBed : null }); }
    public bool HasBank { get => R.Bank is not null; set => Set(r => r with { Bank = value ? lastBank : null }); }
    public int BedIndex { get => filling ? -1 : IndexOf(session.BedSurface(R.Bed)); set => Surface(value, (r, name) => r with { Bed = name }); }
    public int BankIndex { get => filling ? -1 : IndexOf(session.BankSurface(R.Bank)); set => Surface(value, (r, name) => r with { Bank = name }); }
    private string lastBed = "stony", lastBank = "dirt";
    public string BankWidth { get => Text(R.BankWidth); set => Number(value, (r, v) => r with { BankWidth = v }); }

    private int IndexOf(string? name)
    {
        if (name is null || session.Mask is not { } mask) return -1;
        for (int i = 0; i < mask.Surfaces.Count; i++) if (string.Equals(mask.Surfaces[i].Name, name, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    private void Surface(int index, Func<River, string, River> set)
    {
        if (session.Mask is { } mask && index >= 0 && index < mask.Surfaces.Count) Set(r => set(r, mask.Surfaces[index].Name));
    }

    // ---- Plants and stones ----

    public bool Clear { get => R.Clear; set => Set(r => r with { Clear = value }); }
    public string ClearText => !R.Clear ? Tr("they stay where they are") : session.SelectedRiver is { Dug: true } r ? r.Cleared.Count == 0 ? Tr("nothing was in the way") : Tr($"{r.Cleared.Count:N0} taken away") : Tr("trees, bushes and rocks");

    private RiverStones lastStones = RiverStones.Round;
    public static IReadOnlyList<string> StoneKinds { get; } = [Tr("Stream stones"), Tr("Sharp stones")];
    public bool HasStones { get => R.Stones != RiverStones.None; set => Set(r => r with { Stones = value ? lastStones : RiverStones.None }); }
    public int StonesIndex { get => (int)(HasStones ? R.Stones : lastStones) - 1; set { if (value >= 0) Set(r => r with { Stones = (RiverStones)(value + 1) }); } }
    public string StonesPer100 { get => Text(R.StonesPer100); set => Number(value, (r, v) => r with { StonesPer100 = v }); }
    public bool StonesPer100Changed => R.StonesPer100 != First.StonesPer100;
    public string StonesText { get; private set; } = "";

    /// <summary>The arrow beside a changed value.</summary>
    [RelayCommand]
    private void Reset(string what) => Set(r => what switch
    {
        "depth" => r with { Depth = First.Depth },
        "banks" => r with { Banks = First.Banks },
        "deep" => r with { Deep = First.Deep },
        "stones" => r with { StonesPer100 = First.StonesPer100 },
        _ => r,
    });

    // ---- What is good and what is not ----

    public IReadOnlyList<AirfieldCheckRow> Checks { get; private set; } = [];
    public string CheckNote => Checks.Count(c => c.IsWarning) switch { 0 => Tr("All good"), 1 => Tr("1 warning"), var n => Tr($"{n} warnings") };

    private IEnumerable<AirfieldCheckRow> Look(TerrainWorld world, RiverBed bed)
    {
        foreach (var c in RiverChecks.Crossings(world, session.Index, bed))
        {
            string where = c.FromMouth < 1000 ? Tr($"{c.FromMouth:0} m from the mouth") : Tr($"{(c.FromMouth / 1000).ToString("0.0", Inv)} km from the mouth");
            var show = new RelayCommand(() => session.FocusPlace(c.At));
            if (c.Bridge) yield return new(null, Tr($"{c.Road.Title} crosses it on a bridge"), where, Tr("Show"), show);
            else if (c.FromMouth < bed.Wet) yield return new(CheckLevel.Warning, Tr($"{c.Road.Title} crosses it"), where + Tr(". It needs a bridge there"), Tr("Show"), show);
            else yield return new(CheckLevel.Hint, Tr($"{c.Road.Title} goes through the dry bed"), where + Tr(". A bridge is better there"), Tr("Show"), show);
        }

        if (RiverChecks.NearestBuilding(world, session.Index, bed) is { } near && near.Distance < 2)
        {
            var at = world.Objects[near.Object].Transform.Translation;
            yield return new(CheckLevel.Warning, Tr("A building stands in the way"), world.Models[world.Objects[near.Object].ModelIndex].Name + Tr(". The ground under it stays as it is"), Tr("Show"), new RelayCommand(() => session.FocusPlace(new(at.X, at.Z))));
        }
        else yield return new(null, Tr("Nothing stands in the way"), Tr($"No building within {(RiverChecks.NearestBuilding(world, session.Index, bed) is { } n ? n.Distance : RiverChecks.Around):0} m"));

        if (!bed.River.FromSea || bed.Wet <= 0) yield return new(null, Tr("A dry bed"), Tr("No water comes up from the sea"));
        else if (session.GroundWithoutRivers is { } ground && RiverChecks.ReachesSea(bed, ground)) yield return new(null, Tr("The water reaches the sea"), Tr($"The mouth lies {(-bed.Height[bed.Mouth]).ToString("0.0", Inv)} m below it"));
        else yield return new(CheckLevel.Warning, Tr("It does not reach the sea"), Tr("Drag its lower end into the water"), Tr("Show"), new RelayCommand(() => session.FocusPlace(bed.Way.At[bed.Mouth])));

        var (deep, k) = bed.Deepest;
        if (deep > MathF.Max(R.Depth, R.Deep) + 5) yield return new(CheckLevel.Hint, Tr("It is cut deep into the ground"), Tr($"Up to {deep:0} m, where it goes through a rise"), Tr("Show"), new RelayCommand(() => session.FocusPlace(bed.Way.At[k])));
    }

    // ---- The buttons at the bottom ----

    public bool IsDone => session.SelectedRiver is { Dug: true } && !session.RiverIsStale;
    public string TurnText => IsDone ? Tr("Take back") : session.DrawsRiver || session.SelectedRiver is not { Dug: true } ? Tr("Dig it") : Tr("Dig it again");
    public string TurnTip => IsDone ? Tr("The ground, the plants and the surfaces as they were before; its line and settings stay") : Tr("Dig it as it is set here (Enter)");
    public bool CanTurn => Picked || session.DrawsRiver && session.RiverDrawing.Count > 1;
    [RelayCommand]
    private void Turn()
    {
        if (session.DrawsRiver) session.FinishRiver();
        else if (IsDone) session.TakeBackRiver();
        else session.DigRiver();
    }
    public bool CanRelease => session.SelectedRiver is { Dug: true };
    [RelayCommand]
    private void Release() { if (session.SelectedRiver is { } r) session.ReleaseRiver(r.Id); }

    // ---- Values ----

    private static string Text(float v) => v.ToString("0.##", Inv);
    private static string Metres(float v) => v.ToString("0.0", Inv).Replace('-', '−');
    private static float? Parse(string text) => text.Length > 0 && InspectorViewModel.TryParse(text, out double v) ? (float)v : null;

    private void Set(Func<River, River> change)
    {
        if (refreshing || !IsActive) return;
        session.EditRiver(change);
    }

    private void Number(string text, Func<River, float, River> set)
    {
        if (Parse(text) is { } v) Set(r => set(r, v));
        OnPropertyChanged(string.Empty); // not a number or out of range: the field shows the value in force
    }

    /// <summary>Several changes in a row are shown once.</summary>
    private void Queue()
    {
        if (posted || !IsActive) return;
        posted = true;
        Dispatcher.UIThread.Post(() => { posted = false; Refresh(); }, DispatcherPriority.Background);
    }

    private void Refresh()
    {
        if (refreshing) return;
        refreshing = true;
        try
        {
            if (IsActive)
            {
                lastBed = R.Bed ?? lastBed;
                lastBank = R.Bank ?? lastBank;
                if (HasStones) lastStones = R.Stones;
                var names = session.Mask is { } mask ? mask.Surfaces.Select(s => EditorSession.Nice(s.Name, mask)).ToList() : [];
                if (!Surfaces.SequenceEqual(names))
                {
                    // A box loses what it had picked with its list, and takes the same number again only after another one.
                    filling = true;
                    OnPropertyChanged(nameof(BedIndex));
                    OnPropertyChanged(nameof(BankIndex));
                    Surfaces.Clear();
                    foreach (var n in names) Surfaces.Add(n);
                    filling = false;
                }
                StonesText = session.SelectedRiver is { Dug: true } r && HasStones ? Tr($"{session.StonesOf(r):N0} placed") : "";
                Checks = session is { Terrain.World: { } world, SelectedBed: { } bed } ? [.. Look(world, bed)] : [];
            }
            OnPropertyChanged(string.Empty);
        }
        finally { refreshing = false; }
    }
}
