using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>A model and how many objects have it; the last row, for all the rest, has no model.</summary>
public sealed record ModelRow(int Model, string Name, string Count, MapSymbol? Symbol, bool IsPicked)
{
    public string Tip { get; init; } = "";
}

/// <summary>The models of some objects, the commonest first. One of them can be picked.</summary>
public sealed partial class ModelListViewModel(string tip) : ObservableObject
{
    private const int Few = 12;
    private List<(int Model, int Count)> models = [];
    private TerrainWorld? world;
    private bool all;

    public ObservableCollection<ModelRow> Rows { get; } = [];
    public int Kinds => models.Count;

    /// <summary>The model picked, or -1.</summary>
    public int Picked { get; private set; } = -1;
    public string PickedName => Picked >= 0 && world is not null ? world.Models[Picked].Name : "";

    /// <summary>A row was clicked.</summary>
    public event Action? PickedChanged;

    public void Show(TerrainWorld? of, IReadOnlyList<int> objects, int picked)
    {
        if (of != world) all = false;
        world = of;
        var counts = new Dictionary<int, int>();
        if (of is not null)
            foreach (int k in objects) counts[of.Objects[k].ModelIndex] = counts.GetValueOrDefault(of.Objects[k].ModelIndex) + 1;
        models = [.. counts.OrderByDescending(p => p.Value).ThenBy(p => of!.Models[p.Key].Name, StringComparer.OrdinalIgnoreCase).Select(p => (p.Key, p.Value))];
        Picked = counts.ContainsKey(picked) ? picked : -1;
        Fill();
    }

    private void Fill()
    {
        // One more row than fits would only hold one model: then it can be that model as well.
        var some = all || models.Count <= Few + 1 ? models : models.Take(Few).ToList();
        if (Picked >= 0 && some.All(m => m.Model != Picked)) some = [.. some, models.First(m => m.Model == Picked)];
        var rows = some.Select(m => new ModelRow(m.Model, world!.Models[m.Model].Name, $"{m.Count:N0}", HierarchyViewModel.SymbolOf(world.Models[m.Model].Category), m.Model == Picked) { Tip = $"{world.Models[m.Model].Path}\n{tip}" }).ToList();
        if (some.Count < models.Count) rows.Add(new(-1, Tr($"{models.Count - some.Count:N0} other models"), $"{models.Sum(m => m.Count) - some.Sum(m => m.Count):N0}", null, false) { Tip = Tr("Show them all") });
        else if (all && models.Count > Few + 1) rows.Add(new(-1, Tr("Show fewer"), "", null, false));
        if (rows.SequenceEqual(Rows)) return;
        Rows.Clear();
        foreach (var r in rows) Rows.Add(r);
    }

    [RelayCommand]
    private void Pick(ModelRow row)
    {
        if (row.Model < 0) all = !all;
        else Picked = Picked == row.Model ? -1 : row.Model;
        Fill();
        if (row.Model >= 0) PickedChanged?.Invoke();
    }
}
