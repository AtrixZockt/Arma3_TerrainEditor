using System.Collections.ObjectModel;
using System.Globalization;
using System.Numerics;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Editing;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>One of the tools for the satellite picture, for the buttons in the scene.</summary>
public sealed partial class PictureToolItem(PictureTool tool, Geometry icon) : ObservableObject
{
    public PictureTool Tool { get; } = tool;
    public string Name { get; } = EditorSession.PictureToolName(tool);
    public Geometry Icon { get; } = icon;
    public string Tip => $"{Name} ({PictureSettings.Tools.ToList().IndexOf(Tool) + 1})";
    [ObservableProperty] private bool isActive;
}

/// <summary>The Ground panel's page for the satellite picture: the brush in use, where it may paint, and the picture itself.</summary>
public sealed partial class PictureViewModel : ObservableObject
{
    private readonly EditorSession session;
    private bool refreshing, posted;

    public PictureViewModel(EditorSession session)
    {
        this.session = session;
        session.PaintChanged += Refresh;
        session.PictureEdited += Refresh;
        session.SatelliteChanged += Refresh;
        session.SurfacesChanged += Refresh;
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(EditorSession.Terrain) or nameof(EditorSession.IsPicture) or nameof(EditorSession.IsGround) or nameof(EditorSession.IsPicking)) Refresh();
            else if (e.PropertyName is nameof(EditorSession.CursorText)) QueueCursor();
        };
        Refresh();
    }

    private PictureSettings S => session.Picture;
    private static PictureSettings First => PictureSettings.First;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ---- The tools ----

    public IReadOnlyList<PictureToolItem> Tools { get; } =
    [
        new(PictureTool.Colour, Icons.Drop), new(PictureTool.Copy, Icons.Stamp), new(PictureTool.Adjust, Icons.HalfSun),
        new(PictureTool.Soften, Icons.Blend), new(PictureTool.Ground, Icons.Ground), new(PictureTool.Restore, Icons.Reset),
    ];

    [RelayCommand]
    private void Pick(PictureTool tool) => session.SetPictureTool(tool);

    public string ToolName => EditorSession.PictureToolName(S.Tool);
    public bool IsColour => S.Tool == PictureTool.Colour;
    public bool IsCopy => S.Tool == PictureTool.Copy;
    public bool IsAdjust => S.Tool == PictureTool.Adjust;
    public bool IsSoften => S.Tool == PictureTool.Soften;
    public bool IsGround => S.Tool == PictureTool.Ground;
    public bool HasWhere => S.Tool != PictureTool.Restore;
    public bool HasTerrain => session.Terrain is not null;

    public string Radius { get => Text(S.Radius); set => Number(value, v => S.Radius = v); }
    public double RadiusSlider { get => S.Radius; set => Slide(value, RadiusSlider, v => S.Radius = MathF.Max(1, MathF.Round((float)v))); }
    public string Edge { get => Text(S.Edge); set => Number(value, v => S.Edge = v); }
    public double EdgeSlider { get => S.Edge; set => Slide(value, EdgeSlider, v => S.Edge = Fives(v)); }
    public bool EdgeChanged => S.Edge != PictureSettings.FirstEdge(S.Tool);
    public string Strength { get => Text(S.Strength); set => Number(value, v => S.Strength = v); }
    public double StrengthSlider { get => S.Strength; set => Slide(value, StrengthSlider, v => S.Strength = MathF.Max(5, Fives(v))); }
    public bool StrengthChanged => S.Strength != PictureSettings.FirstStrength(S.Tool);

    // ---- Paint a colour ----

    public string ColourText
    {
        get => S.Colour;
        set { if (SatelliteSettings.Read(value) is { } c) Set(() => S.Colour = SatelliteSettings.Text(c)); else OnPropertyChanged(); }
    }
    public Color Colour { get => SatelliteViewModel.ColorOf(SatelliteSettings.Read(S.Colour) ?? default); set { if (!refreshing && value != Colour) ColourText = SatelliteViewModel.TextOf(value); } }
    public string Detail { get => Text(S.Detail); set => Number(value, v => S.Detail = v); }
    public double DetailSlider { get => S.Detail; set => Slide(value, DetailSlider, v => S.Detail = Fives(v)); }
    public bool DetailChanged => S.Detail != First.Detail;
    public string Variation { get => Text(S.Variation); set => Number(value, v => S.Variation = v); }
    public double VariationSlider { get => S.Variation; set => Slide(value, VariationSlider, v => S.Variation = Fives(v)); }
    public bool VariationChanged => S.Variation != First.Variation;
    public string Grain { get => Text(S.Grain); set => Number(value, v => S.Grain = v); }
    public double GrainSlider { get => (S.Grain - 1) / 0.39; set => Slide(value, GrainSlider, v => S.Grain = MathF.Round((float)(1 + v * 0.39))); }
    public bool GrainChanged => S.Grain != First.Grain;

    // ---- Copy ----

    public string SourceText => session.CopySourceText;
    public bool Picking { get => session.IsPicking; set { if (!refreshing) session.IsPicking = value; } }
    public bool Along { get => S.Along; set => Set(() => S.Along = value); }
    public string AlongText => S.Along ? "with the brush" : "starts there each time";
    public bool AlongChanged => S.Along != First.Along;
    public bool Match { get => IsGround ? S.GroundMatch : S.Match; set => Set(() => { if (IsGround) S.GroundMatch = value; else S.Match = value; }); }
    public bool MatchChanged => !Match;
    public bool HasMatch => IsCopy || IsGround;

    // ---- Lighten, darken, tint; soften ----

    public string Brightness { get => Text(S.Brightness); set => Number(value, v => S.Brightness = v); }
    public double BrightnessSlider { get => Half(S.Brightness); set => Slide(value, BrightnessSlider, v => S.Brightness = Fives(v * 2 - 100)); }
    public bool BrightnessChanged => S.Brightness != 0;
    public string Contrast { get => Text(S.Contrast); set => Number(value, v => S.Contrast = v); }
    public double ContrastSlider { get => Half(S.Contrast); set => Slide(value, ContrastSlider, v => S.Contrast = Fives(v * 2 - 100)); }
    public bool ContrastChanged => S.Contrast != 0;
    public string Saturation { get => Text(S.Saturation); set => Number(value, v => S.Saturation = v); }
    public double SaturationSlider { get => Half(S.Saturation); set => Slide(value, SaturationSlider, v => S.Saturation = Fives(v * 2 - 100)); }
    public bool SaturationChanged => S.Saturation != 0;
    public string Warmth { get => Text(S.Warmth); set => Number(value, v => S.Warmth = v); }
    public double WarmthSlider { get => Half(S.Warmth); set => Slide(value, WarmthSlider, v => S.Warmth = Fives(v * 2 - 100)); }
    public bool WarmthChanged => S.Warmth != 0;
    public string Softness { get => Text(S.Softness); set => Number(value, v => S.Softness = v); }
    public double SoftnessSlider { get => (S.Softness - 1) / 0.29; set => Slide(value, SoftnessSlider, v => S.Softness = MathF.Round((float)(1 + v * 0.29))); }
    public bool SoftnessChanged => S.Softness != First.Softness;

    // ---- Only where ----

    public bool BySlope { get => S.Where.BySlope; set => Set(() => S.Where = S.Where with { BySlope = value }); }
    public string SlopeFrom { get => Text(S.Where.SlopeFrom); set => Number(value, v => S.Where = S.Where with { SlopeFrom = v }); }
    public string SlopeTo { get => Text(S.Where.SlopeTo); set => Number(value, v => S.Where = S.Where with { SlopeTo = v }); }
    public bool SlopeChanged => S.Where.BySlope || S.Where.SlopeFrom != First.Where.SlopeFrom || S.Where.SlopeTo != First.Where.SlopeTo;
    public bool BySurface { get => S.Where.BySurface; set => Set(() => S.Where = S.Where with { BySurface = value }); }
    public bool SurfaceChanged => S.Where.BySurface || S.Where.Over.Count > 0;
    public ObservableCollection<SurfaceChoice> Over { get; } = [];
    public string OverText => Over.Where(o => o.IsOn).Select(o => o.Name).ToList() is { Count: > 0 } on ? on[0] + string.Concat(on.Skip(1).Select(n => ", " + n.ToLowerInvariant())) : "All";
    public bool HasMask => session.Mask is not null;

    private void SetOver(string id, bool on)
    {
        if (refreshing) return;
        Set(() => S.Where = S.Where with { BySurface = true, Over = on ? [.. S.Where.Over.Where(o => !Same(o, id)), id] : [.. S.Where.Over.Where(o => !Same(o, id))] });
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // ---- The picture ----

    public string SizeText => session.Terrain is not { } t ? "" : t.Satellite is null ? "none yet" : session.Mask is { } m ? string.Create(Inv, $"{m.Size:#,0} px, {m.Resolution:0.##} m a pixel") : "";
    public string TilesText { get; private set; } = "";

    [RelayCommand] private Task Import() => session.AskSatelliteAsync();
    [RelayCommand] private Task ChangeGround() => session.AskSatelliteAsync(fromGround: true);
    [RelayCommand] private Task Export() => session.AskExportSatelliteAsync();

    private string CountTiles()
    {
        if (session.Terrain is not { Satellite: not null } t) return "";
        int n = 0;
        if (t.World.NewSatellite is { Sheet: { } sheet, Tiles: var l })
            for (int k = 0; k < l.Count * l.Count; k++)
                if (sheet.Touches(k % l.Count * l.StepPx - l.OverlapPx / 2, k / l.Count * l.StepPx - l.OverlapPx / 2, l.TileSizePx, l.TileSizePx)) n++;
        return n == 0 ? "none to write" : string.Create(Inv, $"{n:#,0} to write when you pack");
    }

    // ---- What the scene shows ----

    public bool AsInGame { get => !S.Only; set => Set(() => S.Only = false); }
    public bool Only { get => S.Only; set => Set(() => S.Only = true); }

    [RelayCommand]
    private void Reset(string what) => Set(() =>
    {
        switch (what)
        {
            case "edge": S.Edge = PictureSettings.FirstEdge(S.Tool); break;
            case "strength": S.Strength = PictureSettings.FirstStrength(S.Tool); break;
            case "detail": S.Detail = First.Detail; break;
            case "vary": S.Variation = First.Variation; break;
            case "grain": S.Grain = First.Grain; break;
            case "along": S.Along = First.Along; break;
            case "match": if (IsGround) S.GroundMatch = true; else S.Match = true; break;
            case "bright": S.Brightness = 0; break;
            case "contrast": S.Contrast = 0; break;
            case "colour": S.Saturation = 0; break;
            case "warm": S.Warmth = 0; break;
            case "size": S.Softness = First.Softness; break;
            case "slope": S.Where = S.Where with { BySlope = false, SlopeFrom = First.Where.SlopeFrom, SlopeTo = First.Where.SlopeTo }; break;
            case "over": S.Where = S.Where with { BySurface = false, Over = [] }; break;
        }
    });

    // ---- Under the cursor ----

    public string CursorColour { get; private set; } = "";
    public IBrush? CursorPatch { get; private set; }
    public string CursorSurface { get; private set; } = "";

    private void QueueCursor()
    {
        if (posted || !session.IsPicture) return;
        posted = true;
        Dispatcher.UIThread.Post(() => { posted = false; RefreshCursor(); }, DispatcherPriority.Input);
    }

    private void RefreshCursor()
    {
        (CursorColour, CursorPatch, CursorSurface) = ("", null, "");
        if (session is { IsPicture: true, CursorGround: { } g })
        {
            if (session.PictureColourAt(g) is { } c)
            {
                CursorColour = SatelliteSettings.Text(c);
                CursorPatch = new ImmutableSolidColorBrush(SatelliteViewModel.ColorOf(c));
            }
            if (session.Mask is { } mask)
            {
                var (x, y) = mask.PixelAt(g.X, g.Z);
                CursorSurface = mask[x, y] is var s && s < mask.Surfaces.Count ? EditorSession.Nice(mask.Surfaces[s].Name, mask) : "not known";
            }
            if (IsCopy) OnPropertyChanged(nameof(SourceText));
        }
        foreach (var name in new[] { nameof(CursorColour), nameof(CursorPatch), nameof(CursorSurface) }) OnPropertyChanged(name);
    }

    // ---- Values ----

    private static string Text(float v) => v.ToString("0.##", Inv);
    private static float Fives(double v) => (float)Math.Round(v / 5) * 5;
    private static double Half(float v) => (v + 100) / 2;

    private void Set(Action change)
    {
        if (refreshing) return;
        change();
        session.PaintEdited();
    }

    private void Number(string text, Action<float> set)
    {
        if (text.Length > 0 && InspectorViewModel.TryParse(text, out double v)) Set(() => set((float)v));
        else OnPropertyChanged(string.Empty); // not a number: the field shows the value in force
    }

    private void Slide(double value, double was, Action<double> set)
    {
        if (Math.Abs(value - was) > 0.3) Set(() => set(value));
    }

    private void Refresh()
    {
        refreshing = true;
        try
        {
            foreach (var t in Tools) t.IsActive = session.IsPicture && t.Tool == S.Tool;
            var ids = session.Mask?.Surfaces.Select(s => s.Name).ToList() ?? [];
            if (!ids.SequenceEqual(Over.Select(o => o.Id)))
            {
                Over.Clear();
                foreach (var id in ids) Over.Add(new SurfaceChoice(id, EditorSession.Nice(id, session.Mask!), false, SetOver));
            }
            foreach (var o in Over) o.IsOn = S.Where.Over.Any(n => Same(n, o.Id));
            TilesText = session.IsPicture ? CountTiles() : "";
            OnPropertyChanged(string.Empty);
        }
        finally { refreshing = false; }
        RefreshCursor();
    }
}
