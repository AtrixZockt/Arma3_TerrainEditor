using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>The window that puts another model, or a mix of several, in the place of objects.</summary>
public sealed partial class ReplaceViewModel : ObservableObject, IDisposable
{
    private readonly EditorSession session;
    private readonly int[] objects;
    private readonly string? oldPath;

    /// <param name="objects">The objects to replace; all of them can be changed.</param>
    /// <param name="left">How many more were meant but lie in hidden or locked layers.</param>
    public ReplaceViewModel(EditorSession session, int[] objects, int left)
    {
        this.session = session;
        this.objects = objects;
        var world = session.Terrain!.World;
        var kinds = objects.GroupBy(k => world.Objects[k].ModelIndex).OrderByDescending(g => g.Count()).ToList();
        var model = world.Models[kinds[0].Key];
        string count = objects.Length.ToString("N0", CultureInfo.InvariantCulture);
        OldName = kinds.Count == 1 ? model.Name : Tr($"{kinds.Count} models");
        OldNote = objects.Length == 1 ? Tr("1 object") : count + Tr(" objects");
        if (kinds.Count == 1)
        {
            oldPath = model.Path;
            if (model.HasBounds) OldNote += ", " + AssetsViewModel.SizeText(model.BoundsMin!.Value, model.BoundsMax!.Value);
        }
        OldSymbol = HierarchyViewModel.SymbolOf(model.Category);
        Title = objects.Length == 1 ? Tr("Replace ") + model.Name : Tr($"Replace {count} {(kinds.Count == 1 ? model.Name : Tr("objects"))}");
        LeftText = left == 0 ? "" : left == 1 ? Tr("1 more is in a hidden or locked layer and stays.") : Tr($"{left.ToString("N0", CultureInfo.InvariantCulture)} more are in hidden or locked layers and stay.");

        Assets = new AssetsViewModel(session, picker: true);
        Assets.ShowType(HierarchyViewModel.CategoryName(model.Category));
        Assets.PickedChanged += OnPicked;
        Assets.PickedTwice += OnPickedTwice;
        session.Thumbnails.Ready += OnThumbnail;
        ShowPictures();
        if (oldPath is not null && OldPicture is null) session.Thumbnails.RequestFirst(oldPath, session.Terrain.Drive);
    }

    public string Title { get; }
    public AssetsViewModel Assets { get; }

    public string OldName { get; }
    public string OldNote { get; }
    public MapSymbol OldSymbol { get; }
    public string LeftText { get; }
    public bool HasLeft => LeftText.Length > 0;
    [ObservableProperty] private Bitmap? oldPicture;

    public string NewName => Assets.Picked.Count switch { 0 => Tr("Pick a model"), 1 => Assets.Picked[0].Name, var n => Tr($"{n} models, mixed evenly") };
    public string NewNote => Assets.Picked.Count switch
    {
        0 => Tr("Ctrl picks several, to mix them"),
        1 => Assets.Picked[0].Size == "—" ? Assets.Picked[0].Category : Assets.Picked[0].Size,
        _ => string.Join(", ", Assets.Picked.Select(p => p.Name)),
    };
    public Bitmap? NewPicture => Assets.Picked.Count > 0 ? Assets.Picked[0].Thumbnail : null;

    /// <summary>The objects keep their scale; otherwise they get the size the template asks for, or the model's own.</summary>
    [ObservableProperty] private bool keepSize = true;

    private float turn;

    /// <summary>Degrees to turn each object on its spot, for models that face another way.</summary>
    public string Turn
    {
        get => turn.ToString("0.##", CultureInfo.InvariantCulture);
        set
        {
            if (InspectorViewModel.TryParse(value, out double v)) turn = (float)(((v % 360) + 360) % 360);
            OnPropertyChanged();
        }
    }

    /// <summary>Done: the window closes.</summary>
    public event Action? Done;

    private bool CanReplace() => Assets.Picked.Count > 0;

    [RelayCommand(CanExecute = nameof(CanReplace))]
    private void Replace()
    {
        // When a model cannot be read the console says so and the window stays, to pick another one.
        if (session.Replace(objects, Assets.Picked.Select(p => new Replacement(p.Path, p.Template)).ToList(), KeepSize, turn)) Done?.Invoke();
        else Problem = session.LastMessage;
    }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasProblem))] private string problem = "";
    public bool HasProblem => Problem.Length > 0;

    private void OnPicked()
    {
        Problem = "";
        OnPropertyChanged(nameof(NewName));
        OnPropertyChanged(nameof(NewNote));
        OnPropertyChanged(nameof(NewPicture));
        ReplaceCommand.NotifyCanExecuteChanged();
    }

    private void OnPickedTwice()
    {
        if (ReplaceCommand.CanExecute(null)) ReplaceCommand.Execute(null);
    }

    private void OnThumbnail(string path, Bitmap? bitmap) => ShowPictures();

    private void ShowPictures()
    {
        if (oldPath is not null && session.Thumbnails.TryGet(oldPath, out var b)) OldPicture = b;
        OnPropertyChanged(nameof(NewPicture));
    }

    public void Dispose()
    {
        session.Thumbnails.Ready -= OnThumbnail;
        Assets.Dispose();
    }
}
