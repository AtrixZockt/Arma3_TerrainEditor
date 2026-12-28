using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Layers;
using DiGii.TerrainStudio.Formats.Textures;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>What the window that makes ground materials works with.</summary>
/// <param name="Index">The surface to change, or -1 for a new one.</param>
/// <param name="Material">What its picture was made from; null when it is not a material yet.</param>
/// <param name="Grows">What is on it now; null when the terrain cannot say anything about plants.</param>
/// <param name="OwnConfig">That is because config.cpp was written by hand.</param>
/// <param name="Keeps">The project is saved, so the pictures are copied beside it.</param>
/// <param name="Save">Writes it. Returns what went wrong, or null.</param>
public sealed record MaterialWork(
    IReadOnlyList<GroundSurface> Surfaces, int Index, GroundMaterial? Material, ProjectDrive Drive, IFileDialogs Dialogs, PlantCatalogue Plants, SurfacePlants? Grows,
    bool OwnConfig, bool Keeps, Func<MadeMaterial, Task<string?>> Save);

/// <summary>A finished ground material. The path of its picture is not known yet.</summary>
public sealed record MadeMaterial(GroundSurface Surface, GroundMaterial How, GroundMaterialSource Source, SurfacePlants? Plants);

/// <summary>One of the pictures a material is made from: the file, or how the program makes do without it.</summary>
public sealed partial class MaterialTile(MaterialFormViewModel form, MaterialPart part, string title, string need, string without, string tip) : ObservableObject
{
    public MaterialPart Part { get; } = part;
    public string Title { get; } = title;

    /// <summary>Needed, optional or not used.</summary>
    public string Need { get; } = need;
    public bool IsNeeded => Part == MaterialPart.Colour && File is null;
    public string Tip { get; } = tip;
    public bool CanChoose => Part != MaterialPart.Other;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFile), nameof(IsNeeded), nameof(CanRemove))] private string? file;
    public bool HasFile => File is not null;
    public bool CanRemove => HasFile && (Part is MaterialPart.Relief or MaterialPart.Height);

    /// <summary>The name of the file, or where the layer comes from without one.</summary>
    [ObservableProperty] private string line = without;
    [ObservableProperty] private Bitmap? picture;
    internal string Without { get; } = without;

    [RelayCommand] private Task Choose() => form.ChooseAsync(Part);
    [RelayCommand] private Task Remove() => form.SetAsync(Part, null);
}

/// <summary>A texture found in a folder with several.</summary>
public sealed record FoundTexture(string Name, MaterialFiles Files);

/// <summary>What can grow on the new ground.</summary>
public sealed record GroundPlants(string Name, IReadOnlyList<PlantShare> Plants);

/// <summary>Makes a ground of the terrain's own out of the pictures of a texture, and shows it as one stands on it.</summary>
public sealed partial class MaterialFormViewModel : ObservableObject
{
    private readonly MaterialWork work;
    private readonly IReadOnlyList<GroundSurface> others;
    private readonly GroundSurface? edited;
    private readonly List<GroundSurface> game;
    private string? suggested;

    public MaterialFormViewModel(MaterialWork work)
    {
        this.work = work;
        edited = work.Surfaces.ElementAtOrDefault(work.Index);
        others = [.. work.Surfaces.Where((_, i) => i != work.Index)];
        colour = edited is { } e ? Color.FromRgb(e.Red, e.Green, e.Blue) : FreeColour();
        name = edited?.Name ?? "";
        Tiles =
        [
            new(this, MaterialPart.Colour, Tr("Colour"), Tr("needed"), "PNG, JPG, TIFF, BMP, EXR", Tr("What the ground looks like from above, lit evenly.\nIn the name of its file: diff, color, albedo, basecolor")),
            new(this, MaterialPart.Relief, Tr("Relief"), Tr("optional"), Tr("Without: made from height or colour"), Tr("Also called normal map, mostly blue. It gives bumps their light and shade.\nWithout one it is made from the height, else guessed from the colour.\nIn the name of its file: nor, normal, nrm")),
            new(this, MaterialPart.Height, Tr("Height"), Tr("optional"), Tr("Without: made from relief or colour"), Tr("Also called displacement, black and white. Stones and leaves stand out by it, and it decides what shows first where two surfaces meet.\nWithout one it is worked out from the relief, else guessed from the colour.\nIn the name of its file: disp, height, bump")),
            new(this, MaterialPart.Other, Tr("Roughness and others"), Tr("not used"), Tr("The game's ground has no place for them"), Tr("Roughness, ambient occlusion, metalness and so on. The ground in Arma 3 is always matt, so leave them where they are.")),
        ];
        game = [.. SurfaceMaskFiles.OfTheGame(work.Drive).OrderBy(NameOf)];
        Beside = [Tr("Nothing"), .. game.Select(NameOf)];
        GameNames = [.. game.Select(NameOf)];
        matchIndex = Math.Max(0, game.FindIndex(s => s.Name == "mud"));
        ReadPlants();

        if (work.Material is not { } m) return;
        (brightness, colourfulness, strength, down, copies, even) = (m.Brightness, m.Colourfulness, m.Strength, m.Down, m.Copies, m.Even);
        string? At(string? file) => file is null ? null : Path.GetFullPath(Path.Combine(m.Folder, file));
        var files = new MaterialFiles(At(m.Colour), At(m.Relief), At(m.Height), []);
        var gone = new[] { files.Colour, files.Relief, files.Height }.OfType<string>().Where(f => !File.Exists(f)).Select(Path.GetFileName).ToList();
        if (gone.Count == 0) Loading = TakeAsync(files);
        else Trouble = Tr($"No longer where it was: {string.Join(", ", gone)}. Choose the pictures again; the settings are kept.");
    }

    private static string NameOf(GroundSurface s) => new GameSurface(s).Name;
    private Color FreeColour() { var (r, g, b) = SurfaceFormViewModel.FreeColour(others); return Color.FromRgb(r, g, b); }

    public string Title => work.Material is null ? Tr("Custom material") : Tr("Custom material: ") + edited!.Name;
    public string OkText => edited is null ? Tr("Add surface") : Tr("Apply");

    // ---- The pictures ----

    public IReadOnlyList<MaterialTile> Tiles { get; }
    private MaterialTile Tile(MaterialPart part) => Tiles[(int)part];
    private GroundMaterialSource? source;
    private int reading;

    /// <summary>The reading that is going on, for the tests.</summary>
    internal Task Loading { get; private set; } = Task.CompletedTask;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsEmpty), nameof(IsFirstReading), nameof(Footer)), NotifyCanExecuteChangedFor(nameof(ApplyCommand))] private bool isReading;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Footer), nameof(HasTrouble))] private string? trouble;
    public bool HasTrouble => Trouble is not null || source is not null && Lacking is not null;
    public bool HasPictures => source is not null;
    public bool IsEmpty => source is null && !IsReading;
    public bool IsFirstReading => source is null && IsReading;

    /// <summary>The textures of a folder with several, to choose one.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasTextures))] private IReadOnlyList<FoundTexture> textures = [];
    public bool HasTextures => Textures.Count > 1;
    [ObservableProperty] private FoundTexture? texture;
    partial void OnTextureChanged(FoundTexture? value) { if (value is not null) Loading = TakeAsync(value.Files); }

    [RelayCommand]
    private async Task ChooseFolder()
    {
        if (await work.Dialogs.OpenFolderAsync(Tr("Folder with the pictures of a texture")) is { } folder) await OpenAsync([folder]);
    }

    [RelayCommand] private Task ChoosePicture() => ChooseAsync(null);

    internal async Task ChooseAsync(MaterialPart? part)
    {
        var title = part switch { MaterialPart.Relief => Tr("Relief (normal map)"), MaterialPart.Height => Tr("Height (displacement)"), _ => Tr("Colour picture") };
        if (await work.Dialogs.OpenFileAsync(title, Tr("Pictures (PNG, JPG, TIFF, BMP, EXR)"), MaterialFiles.Patterns) is not { } file) return;
        if (part is { } p && (p != MaterialPart.Colour || source is not null)) await SetAsync(p, file);
        else await OpenAsync([file]);
    }

    /// <summary>Takes what was chosen or dropped: a folder, a picture with those that belong to it, or several pictures.</summary>
    internal Task OpenAsync(IReadOnlyList<string> paths)
    {
        try
        {
            if (paths.Count == 0) return Task.CompletedTask;
            if (Directory.Exists(paths[0]))
            {
                var found = MaterialFiles.In(paths[0]);
                if (found.Count == 0) { Trouble = Tr("No colour picture was found in this folder. Its name should have diff, color or albedo in it; or choose the picture itself."); return Task.CompletedTask; }
                Texture = null;
                Textures = [.. found.Select(f => new FoundTexture(MaterialFiles.Of(f.Colour!).Texture, f))];
                Texture = Textures[0]; // takes it
                return Loading;
            }
            var pictures = paths.Where(p => MaterialFiles.Patterns.Any(e => p.EndsWith(e[1..], StringComparison.OrdinalIgnoreCase))).ToList();
            if (pictures.Count == 0) { Trouble = Tr("Only PNG, JPG, TIFF, BMP and EXR pictures can be read"); return Task.CompletedTask; }
            if (pictures.Count == 1)
            {
                var part = MaterialFiles.Of(pictures[0]).Part;
                if (part == MaterialPart.Other) { Trouble = Tr($"{Path.GetFileName(pictures[0])} is not used on the ground"); return Task.CompletedTask; }
                if (source is not null && part is (MaterialPart.Relief or MaterialPart.Height)) return SetAsync(part.Value, pictures[0]);
                Textures = [];
                return Loading = TakeAsync(MaterialFiles.Around(pictures[0]));
            }
            string? Of(MaterialPart part) => pictures.FirstOrDefault(p => MaterialFiles.Of(p).Part == part);
            Textures = [];
            return Loading = TakeAsync(new(Of(MaterialPart.Colour) ?? pictures.FirstOrDefault(p => MaterialFiles.Of(p).Part is null) ?? Tile(MaterialPart.Colour).File, Of(MaterialPart.Relief), Of(MaterialPart.Height), []));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble = e.Message; return Task.CompletedTask; }
    }

    /// <summary>One of the pictures, the others stay.</summary>
    internal Task SetAsync(MaterialPart part, string? file)
    {
        string? Now(MaterialPart p) => p == part ? file : Tile(p).File;
        return Loading = TakeAsync(new(Now(MaterialPart.Colour), Now(MaterialPart.Relief), Now(MaterialPart.Height), Tile(MaterialPart.Other).File is { } o ? [o] : []));
    }

    private async Task TakeAsync(MaterialFiles files)
    {
        Trouble = null;
        if (files.Colour is not { } colourFile) { Trouble = Tr("The colour picture is needed first"); return; }
        int run = ++reading;
        IsReading = true;
        try
        {
            var (read, small) = await Task.Run(() =>
            {
                var r = GroundMaterialSource.Read(colourFile, files.Relief, files.Height);
                return (r, new[] { MaterialPart.Colour, MaterialPart.Relief, MaterialPart.Height }.Select(p => r.Small(p, 88)).ToArray());
            });
            if (run != reading) return;
            if (Tile(MaterialPart.Relief).File is { } before && before != files.Relief) down = null;
            source = read;
            for (int i = 0; i < 3; i++) Tiles[i].Picture = SurfacePictures.Plain(small[i], 88, 88);
            (Tiles[0].File, Tiles[1].File, Tiles[2].File, Tiles[3].File) = (files.Colour, files.Relief, files.Height, files.Others.FirstOrDefault());
            Tiles[0].Line = Path.GetFileName(files.Colour);
            Tiles[1].Line = files.Relief is { } r ? Path.GetFileName(r) : read.ReliefFrom == MaterialOrigin.Height ? Tr("Made from the height") : Tr("Guessed from the colour");
            Tiles[2].Line = files.Height is { } h ? Path.GetFileName(h) : read.HeightFrom == MaterialOrigin.Relief ? Tr("Worked out from the relief") : Tr("Guessed from the colour");
            Tiles[3].Line = files.Others.Count switch { 0 => Tiles[3].Without, 1 => Path.GetFileName(files.Others[0]), var n => Tr($"{n} pictures, left out") };
            Suggest(MaterialFiles.Of(files.Colour).Texture);
        }
        catch (InvalidDataException e)
        {
            if (run == reading) Trouble = e.Message;
        }
        finally
        {
            if (run == reading) IsReading = false;
        }
        OnPropertyChanged(string.Empty);
        ApplyCommand.NotifyCanExecuteChanged();
        Redraw();
    }

    /// <summary>A name and a sound after the texture, as long as nothing else was chosen.</summary>
    private void Suggest(string texture)
    {
        if (edited is not null) return;
        if (Name.Length == 0 || Name == suggested)
        {
            var plain = Regex.Replace(Regex.Replace(texture, "_?[0-9]+k$", ""), "_0*[0-9]$", "");
            Name = suggested = SurfaceFormViewModel.FreeName(Regex.Replace(plain, "[^a-z0-9]+", "_").Trim('_'), others);
        }
        if (soundChosen) return;
        (string Word, string Sound)[] known =
        [
            ("asphalt", "asphalt_exp"), ("tarmac", "asphalt_exp"), ("concrete", "concrete"), ("pav", "concrete"), ("gravel", "gravel"), ("pebble", "gravel"), ("sand", "sand"), ("beach", "sand"), ("rock", "rock"), ("cliff", "rock"),
            ("stone", "stony"), ("wood", "wood"), ("plank", "wood"), ("mud", "dirt"), ("dirt", "dirt"), ("soil", "dirt"), ("forest", "forest_exp"), ("leaves", "forest_exp"), ("needle", "forest_exp"), ("grass", "grass"),
        ];
        var sound = known.FirstOrDefault(k => texture.Contains(k.Word, StringComparison.OrdinalIgnoreCase)).Sound ?? "dirt";
        sounds = sound;
        OnPropertyChanged(nameof(FootstepsIndex));
    }

    // ---- The view ----

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsStanding))] private bool isAbove;
    public bool IsStanding => !IsAbove;
    [RelayCommand] private void Stand() { IsAbove = false; Redraw(); }
    [RelayCommand] private void FromAbove() { IsAbove = true; Redraw(); }

    public IReadOnlyList<string> Beside { get; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasBeside), nameof(BesideText))] private int besideIndex;
    partial void OnBesideIndexChanged(int value)
    {
        if (value > 0) MatchIndex = value - 1; // what lies beside it is what it is to go with
        Redraw();
    }
    public bool HasBeside => BesideIndex > 0;
    public string BesideText => HasBeside ? Tr("The game's: ") + Beside[BesideIndex] : "";

    [ObservableProperty] private Bitmap? view;
    private int width = 620, height = 430;
    private bool drawing, again, closed;
    private (int Index, GroundPreview? Look) neighbour = (-1, null);

    /// <summary>The space for the picture, in pixels of the screen.</summary>
    internal void Fit(int w, int h)
    {
        (w, h) = (Math.Clamp(w, 16, 2400), Math.Clamp(h, 16, 1600));
        if ((w, h) == (width, height)) return;
        (width, height) = (w, h);
        Redraw();
    }

    /// <summary>The drawing that is going on, for the tests.</summary>
    internal Task Drawing { get; private set; } = Task.CompletedTask;

    /// <summary>Draws it anew. While one drawing goes on, only the newest wish is kept.</summary>
    private void Redraw()
    {
        again = true;
        if (!drawing && source is not null) Drawing = DrawAsync();
    }

    private async Task DrawAsync()
    {
        drawing = true;
        try
        {
            while (again && !closed && source is { } now)
            {
                again = false;
                var (how, w, h, above, beside, known) = (How(""), width, height, IsAbove, BesideIndex - 1, neighbour);
                var (rgba, seen) = await Task.Run(() =>
                {
                    var own = GroundPreview.Of(now, how).Draw(w, h, above, how.Copies);
                    if (beside < 0) return (own, known);
                    if (known.Index != beside) known = (beside, GroundPreview.Of(work.Drive, game[beside].Texture!));
                    if (known.Look is not { } look) return (own, known);
                    var other = look.Draw(w, h, above);
                    int half = w / 2;
                    for (int y = 0; y < h; y++)
                    {
                        Array.Copy(other, (y * w + half) * 4, own, (y * w + half) * 4, (w - half) * 4);
                        for (int k = 0; k < 3; k++) own[(y * w + half) * 4 + k] = 28;
                    }
                    return (own, known);
                });
                neighbour = seen;
                if (!closed) View = SurfacePictures.Plain(rgba, w, h);
            }
        }
        finally { drawing = false; }
    }

    /// <summary>The window is gone.</summary>
    internal void Close() => closed = true;

    // ---- How it is treated ----

    private float brightness = 1, colourfulness = 1, strength = 1;
    private bool? down;
    private int copies = 1;
    private bool even;
    private (float Brightness, float Colourfulness)? beforeMatch;

    private GroundMaterial How(string picture)
    {
        var folder = Path.GetDirectoryName(Tiles[0].File) ?? "";
        string? Of(string? file) => file is null ? null : Path.GetDirectoryName(file) == folder ? Path.GetFileName(file) : file;
        return new(picture, folder, Of(Tiles[0].File) ?? "", Of(Tiles[1].File), Of(Tiles[2].File)) { Brightness = brightness, Colourfulness = colourfulness, Strength = strength, Down = down, Copies = copies, Even = even };
    }

    private static string Percent(float v) => Math.Round(v * 100).ToString(CultureInfo.InvariantCulture);

    private void Number(string? text, float least, float most, Action<float> set, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (PlantsViewModel.Parsed(text) is { } v) Set(Math.Clamp((float)v / 100, least, most), set, name!);
        else OnPropertyChanged(name);
    }

    private void Slide(double value, float now, float least, Action<float> set, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (!double.IsNaN(value) && Math.Abs(value - now * 100) > 0.4) Set(Math.Max(least, (float)Math.Round(value) / 100), set, name!);
    }

    private void Set(float value, Action<float> set, string name)
    {
        set(value);
        var plain = name.Replace("Slider", "");
        if (plain is nameof(Brightness) or nameof(Colourfulness)) { beforeMatch = null; OnPropertyChanged(nameof(MatchText)); }
        OnPropertyChanged(plain);
        OnPropertyChanged(plain + "Slider");
        Redraw();
    }

    // The sliders go from 0 to 100, the values to 200 %.
    public string Brightness { get => Percent(brightness); set => Number(value, GroundMaterials.LeastBrightness, GroundMaterials.MostBrightness, v => brightness = v); }
    public double BrightnessSlider { get => brightness * 50; set => Slide(value * 2, brightness, GroundMaterials.LeastBrightness, v => brightness = v); }
    public string Colourfulness { get => Percent(colourfulness); set => Number(value, 0, GroundMaterials.MostColourfulness, v => colourfulness = v); }
    public double ColourfulnessSlider { get => colourfulness * 50; set => Slide(value * 2, colourfulness, 0, v => colourfulness = v); }
    public string Strength { get => Percent(strength); set => Number(value, 0, GroundMaterials.MostStrength, v => strength = v); }
    public double StrengthSlider { get => strength * 50; set => Slide(value * 2, strength, 0, v => strength = v); }

    public IReadOnlyList<string> GameNames { get; }
    public bool HasGame => game.Count > 0;
    [ObservableProperty] private int matchIndex;
    partial void OnMatchIndexChanged(int value) { beforeMatch = null; OnPropertyChanged(nameof(MatchText)); }
    public string MatchText => beforeMatch is null ? Tr("Match||colours") : Tr("Undo");

    /// <summary>Makes it on the whole as bright and as colourful as a ground of the game, or takes that back.</summary>
    [RelayCommand]
    private async Task Match()
    {
        if (source is not { } now || game.ElementAtOrDefault(MatchIndex) is not { } other) return;
        if (beforeMatch is { } back) ((brightness, colourfulness), beforeMatch) = (back, null);
        else
        {
            if (await Task.Run(() => GroundPreview.Of(work.Drive, other.Texture!)) is not { } look) { Trouble = Tr("This picture of the game cannot be read"); return; }
            if (source != now) return;
            beforeMatch = (brightness, colourfulness);
            var (b, c) = now.Matching(look.Mean);
            (brightness, colourfulness) = (MathF.Round(b, 2), MathF.Round(c, 2));
        }
        foreach (var p in new[] { nameof(Brightness), nameof(BrightnessSlider), nameof(Colourfulness), nameof(ColourfulnessSlider), nameof(MatchText) }) OnPropertyChanged(p);
        Redraw();
    }

    /// <summary>Only a relief from a file can be made one way or the other.</summary>
    public bool HasDirection => source is { ReliefFrom: MaterialOrigin.File };
    public bool IsDirectX => source is { } s && (down ?? s.PointsDown);
    public bool IsOpenGl => source is not null && !IsDirectX;
    public string DirectionText => down is not null ? Tr("Chosen by you") : Tiles[1].File is { } f && MaterialFiles.PointsDown(f) is not null ? Tr("Going by the name of the file") : Tr("Told from the picture");
    [RelayCommand] private void OpenGl() => Turn(false);
    [RelayCommand] private void DirectX() => Turn(true);
    private void Turn(bool to)
    {
        if (source is not { } s) return;
        down = to == s.PointsDown ? null : to;
        foreach (var p in new[] { nameof(IsDirectX), nameof(IsOpenGl), nameof(DirectionText) }) OnPropertyChanged(p);
        Redraw();
    }

    public bool Is4 => copies == 1;
    public bool Is2 => copies == 2;
    public bool Is1 => copies == 4;
    [RelayCommand]
    private void Cover(string metres)
    {
        copies = 4 / int.Parse(metres, CultureInfo.InvariantCulture);
        foreach (var p in new[] { nameof(Is4), nameof(Is2), nameof(Is1) }) OnPropertyChanged(p);
        Redraw();
    }

    public bool Even { get => even; set { if (SetProperty(ref even, value)) Redraw(); } }

    // ---- Walking, driving, plants ----

    public bool HasPlants => work.Grows is not null;
    public bool HasNoPlants => !HasPlants;
    public string PlantNote => work.OwnConfig ? Tr("Your config.cpp was written by hand: sounds and plants are set in it.") : Tr("The files of the game's maps are not on the project drive, so sounds and plants are not known.");
    public IReadOnlyList<string> Footsteps { get; private set; } = [];
    private string sounds = "dirt";
    private bool soundChosen;
    private float dust;
    public int FootstepsIndex
    {
        get => Array.FindIndex(PlantsViewModel.Sounds, s => s.Id.Equals(sounds, StringComparison.OrdinalIgnoreCase)) is >= 0 and var i ? i : PlantsViewModel.Sounds.Length;
        set { if (value >= 0 && value < PlantsViewModel.Sounds.Length && value != FootstepsIndex) { sounds = PlantsViewModel.Sounds[value].Id; soundChosen = true; OnPropertyChanged(); } }
    }
    public string Dust { get => Percent(dust); set => Number(value, 0, 1, v => dust = v); }
    public double DustSlider { get => dust * 100; set => Slide(value, dust, 0, v => dust = v); }

    public ObservableCollection<GroundPlants> Mixes { get; } = [];
    [ObservableProperty] private GroundPlants? mix;

    private void ReadPlants()
    {
        if (work.Grows is not { } grows) return;
        (dust, soundChosen) = (grows.Dust, edited is not null);
        if (edited is not null) sounds = grows.Footsteps;
        var names = PlantsViewModel.Sounds.Select(s => s.Name).ToList();
        if (FootstepsIndex == names.Count) names.Add(sounds); // one the list does not have
        Footsteps = names;
        Mixes.Add(new(Tr("Nothing"), []));
        if (grows.Plants.Count > 0) Mixes.Add(new(Tr("What grows there now"), grows.Plants));
        var same = new HashSet<string>();
        foreach (var m in work.Plants.Mixes.Where(m => m.Plants.Count > 0).OrderBy(m => PlantNames.OfMix(m.Name)).ThenBy(m => m.Map))
            if (same.Add(PlantNames.OfMix(m.Name) + string.Concat(m.Plants.OrderBy(p => p.Plant).Select(p => $"|{p.Plant.ToLowerInvariant()} {p.Share}"))))
                Mixes.Add(new(PlantNames.OfMix(m.Name) + (m.Map is { } map ? $" ({map})" : ""), m.Plants));
        Mix = Mixes[grows.Plants.Count > 0 ? 1 : 0];
    }

    // ---- The surface ----

    public bool CanName => edited is null;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Footer), nameof(HasTrouble)), NotifyCanExecuteChangedFor(nameof(ApplyCommand))] private string name;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Footer), nameof(HasTrouble), nameof(ColourText)), NotifyCanExecuteChangedFor(nameof(ApplyCommand))] private Color colour;
    public string ColourText => others.Any(s => (s.Red, s.Green, s.Blue) == (Colour.R, Colour.G, Colour.B)) ? Tr("another surface has it") : Tr("one no other surface has");

    private string? Lacking => SurfaceFormViewModel.Wrong(Name.Trim(), CanName, (Colour.R, Colour.G, Colour.B), others);

    /// <summary>What is wrong, else what comes of it.</summary>
    public string Footer => Trouble ?? (IsReading ? Tr("Reading the pictures…") : IsSaving ? Tr("Writing the ground picture and its relief…") : source is null ? Tr("Only the colour picture is needed, the rest is made when it is missing")
        : Lacking ?? Tr($"Writes a ground picture and a relief of {source.Size} × {source.Size} into data\\gdt.") + " " + (work.Keeps ? Tr("Your pictures are copied beside the project.") : Tr("Your pictures stay where they are.")));

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Footer), nameof(CanEdit)), NotifyCanExecuteChangedFor(nameof(ApplyCommand))] private bool isSaving;
    public bool CanEdit => !IsSaving;
    public event Action? Done;

    /// <summary>It was written.</summary>
    public bool IsDone { get; private set; }

    private bool CanApply() => source is not null && !IsReading && !IsSaving && Lacking is null;
    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task Apply()
    {
        Trouble = null;
        IsSaving = true;
        var plants = work.Grows is not { } grows ? null : grows with { Plants = Mix?.Plants ?? [], Footsteps = sounds, Dust = dust };
        var surface = new GroundSurface(edited?.Name ?? Name.Trim(), edited?.Material, edited?.Texture, Colour.R, Colour.G, Colour.B, Own: true);
        var problem = await work.Save(new(surface, How(""), source!, plants));
        IsSaving = false;
        if (problem is not null) { Trouble = Tr("It could not be written: ") + problem; return; }
        IsDone = true;
        Done?.Invoke();
    }
}
