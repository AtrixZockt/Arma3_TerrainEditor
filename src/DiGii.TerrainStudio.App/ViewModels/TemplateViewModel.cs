using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Objects;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>A colour to pick for templates on Terrain Builder's map.</summary>
public sealed record TemplateColour(string Hex)
{
    public IBrush Brush { get; } = new SolidColorBrush(Color.Parse(Hex));
}

/// <summary>
/// The settings of the templates picked in the Assets panel. With several, a field shows the value they share and is
/// empty when they differ; typing sets it for all of them, as one undo step.
/// </summary>
public sealed partial class TemplateViewModel(EditorSession session) : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private TemplateLibrary? library;
    private IReadOnlyList<ObjectTemplate> templates = [];
    private int placed;

    public bool HasAny => templates.Count > 0;
    public bool IsOne => templates.Count == 1;
    public ObjectTemplate? One => IsOne ? templates[0] : null;
    public string Heading => One?.Name ?? Tr($"{templates.Count:N0} templates");
    public string LibraryText => library is null ? "" : (IsOne ? Tr("Template in ") : Tr("Templates in ")) + library.Name;
    public string SizeText { get; private set; } = "";

    /// <summary>The model's file name, with the folder in the tip.</summary>
    public string ModelText => One is { } t ? System.IO.Path.GetFileName(t.ModelPath) : "";
    public string ModelPath => One?.ModelPath ?? "";

    /// <summary>The model is not on the project drive (asked in the background).</summary>
    [ObservableProperty] private bool isMissing;

    public string PlacedText => placed.ToString("N0");
    public bool IsPlaced => placed > 0;

    /// <summary>Takes over what is selected in the session.</summary>
    public void Refresh()
    {
        library = session.SelectedLibrary;
        templates = session.SelectedTemplates;
        placed = 0;
        SizeText = "";
        if (session.Terrain?.World is { } world && templates.Count > 0)
        {
            var models = templates.Select(t => world.Models.TryGetIndex(t.ModelPath, out int m) ? m : -1).Where(m => m >= 0).ToHashSet();
            if (models.Count > 0) foreach (var o in world.Objects) if (!o.Deleted && models.Contains(o.ModelIndex)) placed++;
            if (One is { BoundingMin: { } lo, BoundingMax: { } hi, KnownCenter: not null }) SizeText = AssetsViewModel.SizeText(lo, hi);
            LookForModel();
        }
        else IsMissing = false;
        OnPropertyChanged(string.Empty); // all of them
    }

    private async void LookForModel()
    {
        if (library is not { } l || One is not { } t) { IsMissing = false; return; }
        var missing = await session.MissingModelsAsync(l);
        if (ReferenceEquals(One, t)) IsMissing = missing.Contains(t.ModelPath);
    }

    // ---- Name and model ----

    public string Name
    {
        get => One?.Name ?? "";
        set
        {
            if (library is null || One is not { } t || !session.RenameTemplate(library, t, value ?? "")) OnPropertyChanged();
        }
    }

    [RelayCommand] private Task PickModel() => library is not null && One is { } t ? session.PickModelAsync(library, t) : Task.CompletedTask;

    /// <summary>Selects the objects that have the templates' models.</summary>
    [RelayCommand]
    private void SelectPlaced()
    {
        if (session.Terrain?.World is not { } world) return;
        var models = templates.Select(t => world.Models.TryGetIndex(t.ModelPath, out int m) ? m : -1).Where(m => m >= 0).ToHashSet();
        session.Select(Enumerable.Range(0, world.Objects.Count).Where(k => !world.Objects[k].Deleted && models.Contains(world.Objects[k].ModelIndex)).ToArray());
    }

    // ---- How it is placed ----

    /// <summary>The value all of them share, or nothing.</summary>
    private string Shared(Func<ObjectTemplate, float> of, string format = "0.###")
    {
        if (templates.Count == 0) return "";
        float v = of(templates[0]);
        return templates.All(t => of(t) == v) ? (v == 0 ? 0 : v).ToString(format, Inv) : "";
    }

    private void Set(string what, string? text, float min, float max, Func<ObjectTemplate, float, ObjectTemplate> set, [System.Runtime.CompilerServices.CallerMemberName] string property = "")
    {
        if (library is not null && InspectorViewModel.TryParse(text, out double v))
            session.ChangeTemplates(library, templates, Tr($"{what} of {(One is { } t ? t.Name : Tr($"{templates.Count} templates"))}"), x => set(x, Math.Clamp((float)v, min, max)));
        OnPropertyChanged(property);
    }

    public string Scale { get => Shared(t => t.Scale); set => Set(Tr("Scale||value"), value, 0.05f, 20, (t, v) => t with { Scale = v }); }

    // The ends of a range push each other along, so the first is never above the second.
    public string SizeFrom { get => Shared(t => t.ScaleRandMin); set => Set(Tr("Random size"), value, -10, 10, (t, v) => t with { ScaleRandMin = v, ScaleRandMax = Math.Max(v, t.ScaleRandMax) }); }
    public string SizeTo { get => Shared(t => t.ScaleRandMax); set => Set(Tr("Random size"), value, -10, 10, (t, v) => t with { ScaleRandMax = v, ScaleRandMin = Math.Min(v, t.ScaleRandMin) }); }
    public string TurnFrom { get => Shared(t => t.YawRandMin); set => Set(Tr("Random turn"), value, -360, 360, (t, v) => t with { YawRandMin = v, YawRandMax = Math.Max(v, t.YawRandMax) }); }
    public string TurnTo { get => Shared(t => t.YawRandMax); set => Set(Tr("Random turn"), value, -360, 360, (t, v) => t with { YawRandMax = v, YawRandMin = Math.Min(v, t.YawRandMin) }); }
    public string PitchFrom { get => Shared(t => t.PitchRandMin); set => Set(Tr("Random pitch"), value, -89, 89, (t, v) => t with { PitchRandMin = v, PitchRandMax = Math.Max(v, t.PitchRandMax) }); }
    public string PitchTo { get => Shared(t => t.PitchRandMax); set => Set(Tr("Random pitch"), value, -89, 89, (t, v) => t with { PitchRandMax = v, PitchRandMin = Math.Min(v, t.PitchRandMin) }); }
    public string RollFrom { get => Shared(t => t.RollRandMin); set => Set(Tr("Random roll"), value, -89, 89, (t, v) => t with { RollRandMin = v, RollRandMax = Math.Max(v, t.RollRandMax) }); }
    public string RollTo { get => Shared(t => t.RollRandMax); set => Set(Tr("Random roll"), value, -89, 89, (t, v) => t with { RollRandMax = v, RollRandMin = Math.Min(v, t.RollRandMin) }); }

    /// <summary>Laid on the slope; null when only some of them are.</summary>
    public bool? FollowsSlope
    {
        get => templates.Count == 0 ? false : templates.All(t => t.FollowsSlope) ? true : templates.Any(t => t.FollowsSlope) ? null : false;
        set
        {
            if (library is null || value is not { } on) return;
            session.ChangeTemplates(library, templates, Tr($"Follow slope of {(One is { } t ? t.Name : Tr($"{templates.Count} templates"))}"), x => x.FollowsSlope == on ? x : x with { Placement = on ? ObjectTemplate.OnSlope : "" });
        }
    }

    // ---- Colours on Terrain Builder's map ----

    public static IReadOnlyList<TemplateColour> Colours { get; } =
        new[] { "#000000", "#808080", "#FFFFFF", "#800000", "#FF0000", "#FF8000", "#FFFF00", "#808000", "#008000", "#00FF00", "#008080", "#00FFFF", "#000080", "#0000FF", "#800080", "#FF00FF" }.Select(h => new TemplateColour(h)).ToArray();

    private int? SharedColour(Func<ObjectTemplate, int> of) => templates.Count > 0 && templates.All(t => of(t) == of(templates[0])) ? of(templates[0]) : null;
    private static string Hex(int? c) => c is { } v ? $"#{v & 0xFFFFFF:X6}" : "";
    private static IBrush? Swatch(int? c) => c is { } v ? new SolidColorBrush(Color.FromUInt32((uint)v | 0xFF000000)) : null;

    public string Fill { get => Hex(SharedColour(t => t.Fill)); set => SetColour(Tr("Fill colour"), value, t => t.Fill, (t, c) => t with { Fill = c }); }
    public string Outline { get => Hex(SharedColour(t => t.Outline)); set => SetColour(Tr("Outline colour"), value, t => t.Outline, (t, c) => t with { Outline = c }); }
    public IBrush? FillBrush => Swatch(SharedColour(t => t.Fill));
    public IBrush? OutlineBrush => Swatch(SharedColour(t => t.Outline));

    private void SetColour(string what, string? hex, Func<ObjectTemplate, int> of, Func<ObjectTemplate, int, ObjectTemplate> set, [System.Runtime.CompilerServices.CallerMemberName] string property = "")
    {
        var digits = (hex ?? "").Trim().TrimStart('#');
        if (library is not null && digits.Length == 6 && int.TryParse(digits, NumberStyles.HexNumber, Inv, out int rgb))
            session.ChangeTemplates(library, templates, Tr($"{what} of {(One is { } t ? t.Name : Tr($"{templates.Count} templates"))}"),
                x => set(x, unchecked((int)(((uint)of(x) & 0xFF000000) | (uint)rgb))));
        OnPropertyChanged(property);
    }

    [RelayCommand] private void PickFill(TemplateColour? c) { if (c is not null) Fill = c.Hex; }
    [RelayCommand] private void PickOutline(TemplateColour? c) { if (c is not null) Outline = c.Hex; }
}
