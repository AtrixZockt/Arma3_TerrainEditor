using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Checks;
using DiGii.TerrainStudio.World;
using Dock.Model.Mvvm.Controls;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>An entry of the list on the left: all findings, one kind of them, or the ignored ones.</summary>
public sealed partial class CheckGroup(string name, CheckKind? kind, bool ignored = false) : ObservableObject
{
    public string Name { get; } = name;
    public CheckKind? Kind { get; } = kind;
    public bool IsIgnored { get; } = ignored;
    public bool IsAll => Kind is null && !IsIgnored;
    public bool IsError => Kind is { } k && Finding.LevelOf(k) == CheckLevel.Error;
    public bool IsWarning => Kind is { } k && Finding.LevelOf(k) == CheckLevel.Warning;
    public bool IsHint => Kind is { } k && Finding.LevelOf(k) == CheckLevel.Hint;

    /// <summary>How many there are; -1 before the first check.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CountText), nameof(IsEmpty))] private int count = -1;
    public string CountText => Count < 0 ? "" : Count.ToString("N0");
    public bool IsEmpty => Count <= 0 && !IsAll;
}

/// <summary>One finding in the table.</summary>
public sealed class FindingRow(in Finding finding, TerrainWorld world)
{
    public Finding Finding { get; } = finding;
    public string Name { get; } = world.Models[world.Objects[finding.Object].ModelIndex].Name;
    public MapSymbol Symbol { get; } = HierarchyViewModel.SymbolOf(world.Models[world.Objects[finding.Object].ModelIndex].Category);
    public string Text { get; } = Describe(finding, world);
    public string Layer { get; } = world.Layers.ElementAtOrDefault(world.Objects[finding.Object].Layer)?.Name ?? "";
    public string Position { get; } = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{world.Objects[finding.Object].Transform.M41:0}, {world.Objects[finding.Object].Transform.M43:0}");
    public bool IsError => Finding.Level == CheckLevel.Error;
    public bool IsWarning => Finding.Level == CheckLevel.Warning;
    public bool IsHint => Finding.Level == CheckLevel.Hint;
    public string Tip => $"{Name}: {Texts.LowerFirst(Text)}\n{world.Models[world.Objects[Finding.Object].ModelIndex].Path}\n{Layer}";

    private static string Describe(in Finding f, TerrainWorld world)
    {
        string m = f.Amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " m";
        return f.Kind switch
        {
            CheckKind.MissingModel => Tr("Model ") + (world.Models[world.Objects[f.Object].ModelIndex].Problem ?? Tr("is missing")),
            CheckKind.OutsideTerrain => Tr("Stands outside the terrain"),
            CheckKind.Duplicate => Tr("A second one stands in the same spot"),
            CheckKind.PlantInBuilding => Tr($"{m} inside {(f.Other >= 0 ? world.Models[world.Objects[f.Other].ModelIndex].Name : Tr("a building"))}"),
            CheckKind.PlantOnRoad or CheckKind.BuildingOnRoad => Tr($"{m} onto the road"),
            CheckKind.BuildingGap => Tr($"A gap of {m} under a wall"),
            CheckKind.InTheAir => Tr($"{m} over the ground"),
            CheckKind.UnderWater => Tr($"{m} under the sea"),
            CheckKind.Buried => Tr($"Its top is {m} under the ground"),
            CheckKind.ObjectOnRoad => Tr($"{m} onto the road, maybe on purpose"),
            _ => f.Kind.ToString(),
        };
    }
}

/// <summary>A button for what is picked: a fix, or ignoring (<paramref name="Fix"/> null).</summary>
public sealed record FixButton(string Name, CheckFix? Fix, bool IsMain, string Tip);

/// <summary>What the checks found, by kind. Picking a finding flies to it; the buttons do something about it.</summary>
public sealed partial class ChecksViewModel : Tool
{
    public EditorSession Session => session;
    private readonly EditorSession session;
    private bool acting;

    public ChecksViewModel(EditorSession session)
    {
        this.session = session;
        Id = "Checks";
        Title = Tr("Checks");
        Groups =
        [
            new(Tr("All findings"), null),
            new(Tr("Missing model"), CheckKind.MissingModel), new(Tr("Outside the terrain"), CheckKind.OutsideTerrain), new(Tr("Twice in one spot"), CheckKind.Duplicate),
            new(Tr("Plant in a building"), CheckKind.PlantInBuilding), new(Tr("Plant or rock on a road"), CheckKind.PlantOnRoad), new(Tr("Building on a road"), CheckKind.BuildingOnRoad),
            new(Tr("Gap under a building"), CheckKind.BuildingGap), new(Tr("In the air"), CheckKind.InTheAir), new(Tr("Under the sea"), CheckKind.UnderWater),
            new(Tr("Under the ground"), CheckKind.Buried), new(Tr("Something on a road"), CheckKind.ObjectOnRoad),
            new(Tr("Ignored"), null, ignored: true),
        ];
        session.FindingsChanged += Refresh;
        session.LayersChanged += Refresh; // their names stand in the table
        session.SelectionChanged += OnSelection;
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(EditorSession.IsChecking) or nameof(EditorSession.IsChecked) or nameof(EditorSession.CheckProgress) or nameof(EditorSession.Terrain))
            {
                OnPropertyChanged(nameof(CheckText));
                OnPropertyChanged(nameof(ProgressText));
                OnPropertyChanged(nameof(NothingText));
                CheckCommand.NotifyCanExecuteChanged();
            }
        };
        Refresh();
    }

    public IReadOnlyList<CheckGroup> Groups { get; }

    [ObservableProperty] private int groupIndex;
    [ObservableProperty] private string search = "";
    private CheckGroup Group => Groups[Math.Clamp(GroupIndex, 0, Groups.Count - 1)];

    partial void OnGroupIndexChanged(int value) { if (value >= 0) Refresh(); }
    partial void OnSearchChanged(string value) => Refresh();

    public string CheckText => session.IsChecked ? Tr("Check again") : Tr("Check");
    public string ProgressText => session.IsChecking ? Tr($"Checking, {session.CheckProgress * 100:0} %") : "";

    /// <summary>Why the table is empty.</summary>
    public string NothingText => Rows.Count > 0 ? ""
        : !session.IsChecked ? session.IsChecking ? "" : Tr("Not checked yet.")
        : Search.Length > 0 ? Tr("No finding matches.")
        : Group.IsIgnored ? Tr("Nothing is ignored.")
        : Groups[0].Count == 0 ? Tr("Nothing found.")
        : Tr("Nothing of this kind.");

    public IReadOnlyList<FindingRow> Rows { get; private set; } = [];

    /// <summary>The picked rows, the last one picked last.</summary>
    public IReadOnlyList<FindingRow> Picked { get; private set; } = [];

    /// <summary>The panel picked other rows by itself; the table has to follow.</summary>
    public event Action? PickedChanged;

    public ObservableCollection<FixButton> Fixes { get; } = new();

    private bool CanCheck() => session is { Terrain: not null, IsChecking: false, IsLoading: false };

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private Task Check() => session.CheckAsync();

    /// <summary>Rows were clicked or reached with the arrow keys: the scene shows the last one.</summary>
    public void Pick(IReadOnlyList<FindingRow> rows)
    {
        if (rows.SequenceEqual(Picked)) return;
        SetPicked(rows);
        ShowPicked();
    }

    /// <summary>Flies to what is picked, again if need be.</summary>
    public void ShowPicked()
    {
        if (Picked.Count == 0) return;
        acting = true;
        try { session.ShowFindings(Picked.Select(r => r.Finding).ToList()); }
        finally { acting = false; }
    }

    private void SetPicked(IReadOnlyList<FindingRow> rows)
    {
        Picked = rows;
        Fixes.Clear();
        if (rows.Count == 0) return;
        if (Group.IsIgnored)
        {
            Fixes.Add(new(Tr("Report again"), null, false, Tr("It is no longer ignored")));
            return;
        }
        var kinds = rows.Select(r => r.Finding.Kind).Distinct().ToList();
        bool one = rows.Count == 1;
        foreach (var fix in CheckFixes.For(kinds[0]).Where(f => kinds.All(k => CheckFixes.For(k).Contains(f))))
            Fixes.Add(new(NameOf(fix, kinds, one), fix, Fixes.Count == 0 && kinds.All(k => Finding.LevelOf(k) != CheckLevel.Hint), TipOf(fix)));
        Fixes.Add(new(Tr("Ignore"), null, false, Tr("Meant to be so: not reported again")));
    }

    private static string NameOf(CheckFix fix, List<CheckKind> kinds, bool one) => fix switch
    {
        CheckFix.Delete => one && kinds[0] == CheckKind.Duplicate ? Tr("Delete one") : Tr("Delete"),
        CheckFix.Replace => Tr("Replace…"),
        CheckFix.MoveOffRoad => Tr("Move off the road"),
        CheckFix.Lower => one ? Tr("Lower it") : Tr("Lower them"),
        _ => kinds is [CheckKind.Buried] ? one ? Tr("Raise it") : Tr("Raise them") : Tr("Put on the ground"),
    };

    private static string TipOf(CheckFix fix) => fix switch
    {
        CheckFix.MoveOffRoad => Tr("The shortest way to the side; Ctrl+Z takes it back"),
        CheckFix.Lower => Tr("By the width of the gap; Ctrl+Z takes it back"),
        CheckFix.Replace => Tr("Another model in its place"),
        _ => Tr("Ctrl+Z takes it back"),
    };

    [RelayCommand]
    private async Task Fix(FixButton? button)
    {
        if (button is null || Picked.Count == 0) return;
        var findings = Picked.Select(r => r.Finding).ToList();
        await Act(() =>
        {
            if (button.Fix is { } fix) return session.FixAsync(findings, fix);
            session.Ignore(findings, !Group.IsIgnored);
            return Task.CompletedTask;
        });
    }

    /// <summary>The Delete key in the table.</summary>
    public Task DeletePicked() => Picked.Count == 0 || Group.IsIgnored ? Task.CompletedTask : Act(() => session.FixAsync(Picked.Select(r => r.Finding).ToList(), CheckFix.Delete));

    /// <summary>Does something about the picked rows. When that made them go, the next row is picked and shown, so the list can be worked through.</summary>
    private async Task Act(Func<Task> action)
    {
        int at = Rows.ToList().IndexOf(Picked[0]);
        acting = true;
        try { await action(); }
        finally { acting = false; }
        if (Picked.Count > 0 || Rows.Count == 0) return;
        SetPicked([Rows[Math.Clamp(at, 0, Rows.Count - 1)]]);
        PickedChanged?.Invoke();
        ShowPicked();
    }

    /// <summary>Something else was selected in the scene: its findings are the picked ones now.</summary>
    private void OnSelection()
    {
        if (acting || Rows.Count == 0 && Picked.Count == 0) return;
        var selected = session.Selection.ToHashSet();
        var rows = selected.Count == 0 ? [] : Rows.Where(r => selected.Contains(r.Finding.Object)).ToList();
        if (rows.SequenceEqual(Picked)) return;
        SetPicked(rows);
        PickedChanged?.Invoke();
    }

    private void Refresh()
    {
        var world = session.Terrain?.World;
        var open = new List<Finding>();
        var ignored = new List<Finding>();
        foreach (var f in session.Findings) (session.IsIgnored(f) ? ignored : open).Add(f);
        var counts = open.GroupBy(f => f.Kind).ToDictionary(g => g.Key, g => g.Count());
        foreach (var g in Groups)
            g.Count = !session.IsChecked ? -1 : g.IsAll ? open.Count : g.IsIgnored ? ignored.Count : counts.GetValueOrDefault(g.Kind!.Value);
        Title = session.IsChecked && open.Count > 0 ? Tr($"Checks {open.Count:N0}") : Tr("Checks");

        var picked = Picked.Select(r => (r.Finding.Kind, r.Finding.Object)).ToHashSet();
        var shown = Group.IsIgnored ? ignored : open.Where(f => Group.IsAll || f.Kind == Group.Kind);
        var rows = world is null ? [] : shown.OrderBy(f => f.Kind).ThenByDescending(f => f.Amount).ThenBy(f => f.Object).Select(f => new FindingRow(f, world));
        if (Search.Length > 0)
            rows = rows.Where(r => r.Name.Contains(Search, StringComparison.OrdinalIgnoreCase) || r.Layer.Contains(Search, StringComparison.OrdinalIgnoreCase) || r.Text.Contains(Search, StringComparison.OrdinalIgnoreCase));
        var list = rows.ToList();
        var still = list.Where(r => picked.Contains((r.Finding.Kind, r.Finding.Object))).ToList();
        SetPicked([]); // the table empties while it gets the new rows
        Rows = list;
        OnPropertyChanged(nameof(Rows));
        SetPicked(still);
        PickedChanged?.Invoke();
        OnPropertyChanged(nameof(NothingText));
        OnPropertyChanged(nameof(CheckText));
    }
}
