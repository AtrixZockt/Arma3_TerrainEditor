using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Layers;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>One of the game's surfaces to choose.</summary>
public sealed partial class GameSurface(GroundSurface surface) : ObservableObject
{
    public GroundSurface Surface { get; } = surface;
    public string Name { get; } = char.ToUpperInvariant(surface.Name[0]) + surface.Name[1..].Replace('_', ' ');
    public string Tip { get; } = surface.Texture ?? "";
    [ObservableProperty] private Bitmap? picture;
}

/// <summary>Adds a surface to the terrain, or changes the picture and mask colour of one.</summary>
public sealed partial class SurfaceFormViewModel : ObservableObject
{
    private readonly IReadOnlyList<GroundSurface> others;
    private readonly GroundSurface? edited;

    /// <param name="index">The surface to change, or -1 for a new one.</param>
    public SurfaceFormViewModel(IReadOnlyList<GroundSurface> surfaces, int index, ProjectDrive? drive)
    {
        edited = surfaces.ElementAtOrDefault(index);
        others = [.. surfaces.Where((_, i) => i != index)];
        if (drive is not null) foreach (var s in SurfaceMaskFiles.OfTheGame(drive)) Choices.Add(new GameSurface(s));
        var (r, g, b) = edited is { } e ? (e.Red, e.Green, e.Blue) : FreeColour(others);
        (name, red, green, blue) = (edited?.Name ?? "", r.ToString(), g.ToString(), b.ToString());
        texture = edited?.Texture ?? "";
        material = edited?.Material ?? "";
        choice = Choices.FirstOrDefault(c => string.Equals(c.Surface.Texture, edited?.Texture, StringComparison.OrdinalIgnoreCase));
        if (drive is not null) Pictures = ReadPicturesAsync(drive);
    }

    internal Task Pictures { get; } = Task.CompletedTask;

    private async Task ReadPicturesAsync(ProjectDrive drive)
    {
        foreach (var c in Choices.ToList()) c.Picture = await Task.Run(() => SurfacePictures.Read(drive, c.Surface.Texture!));
    }

    /// <summary>Asks for a picture and makes one of the terrain's own out of it; given what the surface is called.</summary>
    internal Func<string, Task<(string? Path, string File, string? Problem)?>>? AskPicture { get; init; }

    /// <summary>The pictures made that way.</summary>
    internal List<string> Made { get; } = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Problem))] private string? trouble;

    [RelayCommand]
    private async Task OwnPicture()
    {
        bool suggested = CanName && (Name.Length == 0 || Name == Suggested(Choice));
        if (AskPicture is not { } ask || await ask(suggested ? "" : Name.Trim()) is not { } made) return;
        Trouble = made.Problem;
        if (made.Path is not { } path) return;
        Made.Add(path);
        Choice = null;
        (Texture, Material) = (path, ""); // a material of the game's names the game's picture
        if (!suggested) return;
        var wanted = System.Text.RegularExpressions.Regex.Replace(System.IO.Path.GetFileNameWithoutExtension(made.File).ToLowerInvariant(), "[^a-z0-9]+", "_").Trim('_');
        Name = FreeName(wanted, others);
    }

    /// <summary>A material out of several pictures is wanted instead: the window closes for the one that makes it.</summary>
    public bool WantsMaterial { get; private set; }

    [RelayCommand]
    private void OwnMaterial()
    {
        WantsMaterial = true;
        Done?.Invoke();
    }

    public string Title => edited is null ? Tr("Add surface") : Tr("Edit surface");
    public string OkText => edited is null ? Tr("Add") : Tr("Apply");

    /// <summary>The project knows a surface by its name, so that of one already in use stays.</summary>
    public bool CanName => edited is null;
    public ObservableCollection<GameSurface> Choices { get; } = [];
    public bool HasChoices => Choices.Count > 0;

    [ObservableProperty] private GameSurface? choice;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Problem), nameof(HasProblem))] private string name;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Problem), nameof(HasProblem))] private string texture;
    [ObservableProperty] private string material;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Problem), nameof(HasProblem), nameof(Colour))] private string red;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Problem), nameof(HasProblem), nameof(Colour))] private string green;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Problem), nameof(HasProblem), nameof(Colour))] private string blue;

    /// <summary>Picking one fills in the rest; a name typed by hand stays.</summary>
    partial void OnChoiceChanged(GameSurface? oldValue, GameSurface? newValue)
    {
        if (newValue is null) return;
        Trouble = null;
        if (CanName && (Name.Length == 0 || Name == Suggested(oldValue))) Name = Suggested(newValue);
        Texture = newValue.Surface.Texture ?? "";
        Material = newValue.Surface.Material ?? "";
        ApplyCommand.NotifyCanExecuteChanged();
    }

    private string Suggested(GameSurface? of)
    {
        if (of is null) return "";
        // As the terrain's other surfaces are called: meravos_dirt.
        var start = others.Select(s => s.Name.IndexOf('_') is > 0 and var i ? s.Name[..(i + 1)] : "").GroupBy(p => p).MaxBy(g => g.Count());
        var wanted = (start is { Key.Length: > 0 } && start.Count() * 2 > others.Count && others.Count > 1 ? start.Key : "") + of.Surface.Name;
        var made = wanted;
        for (int n = 2; others.Any(s => Same(s.Name, made)); n++) made = $"{wanted}_{n}";
        return made;
    }

    /// <summary>A name as the game takes it that no other surface has.</summary>
    internal static string FreeName(string wanted, IReadOnlyList<GroundSurface> others)
    {
        if (wanted.Length == 0 || char.IsDigit(wanted[0])) wanted = "own_" + wanted;
        var made = wanted;
        for (int n = 2; others.Any(s => Same(s.Name, made)); n++) made = $"{wanted}_{n}";
        return made;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public Color Colour
    {
        get => Rgb is { } c ? Color.FromRgb(c.R, c.G, c.B) : Colors.Black;
        set { if (value != Colour) (Red, Green, Blue) = (value.R.ToString(), value.G.ToString(), value.B.ToString()); }
    }
    private (byte R, byte G, byte B)? Rgb => byte.TryParse(Red, out var r) && byte.TryParse(Green, out var g) && byte.TryParse(Blue, out var b) ? (r, g, b) : null;

    /// <summary>A strong colour no other surface has.</summary>
    internal static (byte R, byte G, byte B) FreeColour(IReadOnlyList<GroundSurface> others)
    {
        byte[] steps = [0, 128, 255, 64, 192];
        return (from r in steps from g in steps from b in steps select (r, g, b))
            .MaxBy(c => others.Count == 0 ? 0 : others.Min(s => Math.Min(150, Math.Abs(s.Red - c.r) + Math.Abs(s.Green - c.g) + Math.Abs(s.Blue - c.b))));
    }

    /// <summary>A picture that did not work is told, but does not spoil the rest.</summary>
    public string? Problem => Trouble ?? Lacking;

    private string? Lacking
    {
        get
        {
            if (Name.Trim().Length == 0) return HasChoices ? Tr("Choose a surface") : Tr("It needs a name");
            if (Rgb is not { } c) return Tr("The colour needs three numbers from 0 to 255");
            return Wrong(Name.Trim(), CanName, c, others) ?? (Texture.Trim().Length == 0 ? Tr("It needs a picture") : null);
        }
    }

    /// <summary>What is wrong with the name or the mask colour of a surface; null when nothing is.</summary>
    internal static string? Wrong(string name, bool isNew, (byte R, byte G, byte B) colour, IReadOnlyList<GroundSurface> others)
    {
        if (name.Length == 0) return Tr("It needs a name");
        if (isNew && !System.Text.RegularExpressions.Regex.IsMatch(name, "^[A-Za-z_][A-Za-z0-9_]*$")) return Tr("Letters, digits and _ only: the name is a class in layers.cfg");
        if (others.Any(s => Same(s.Name, name))) return Tr("There is a surface with this name");
        return others.FirstOrDefault(s => (s.Red, s.Green, s.Blue) == colour) is { } same ? Tr($"{same.Name} has this colour in the mask") : null;
    }
    public bool HasProblem => Lacking is not null;

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(HasProblem)) ApplyCommand.NotifyCanExecuteChanged();
    }

    public GroundSurface? Result { get; private set; }
    public event Action? Done;

    private bool CanApply() => !HasProblem;
    [RelayCommand(CanExecute = nameof(CanApply))]
    private void Apply()
    {
        var (r, g, b) = Rgb!.Value;
        static string? Path(string s) => s.Trim().TrimStart('\\') is { Length: > 0 } p ? p : null;
        Result = new GroundSurface(edited?.Name ?? Name.Trim(), Path(Material), Path(Texture), r, g, b, Own: true);
        Done?.Invoke();
    }
}
