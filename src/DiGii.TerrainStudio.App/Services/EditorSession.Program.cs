using CommunityToolkit.Mvvm.ComponentModel;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>The settings of the program: which key does what, how the views look, how the camera flies.</summary>
public sealed partial class EditorSession
{
    private KeyMap? keyMap;

    /// <summary>Which key does what. Another map each time a key is set, so what is bound to it follows.</summary>
    public KeyMap Keys
    {
        get => keyMap ??= new KeyMap(Settings.Keys);
        set
        {
            keyMap = value;
            Settings.Keys = value.Changed;
            Settings.Save();
            OnPropertyChanged();
            foreach (var name in new[] { nameof(UndoTip), nameof(RedoTip), nameof(TerrainLevelTip), nameof(SeaLevelTip), nameof(SurfacesTip) }) OnPropertyChanged(name);
        }
    }

    public string TerrainLevelTip => Tr($"Objects keep their height above the terrain; a prefab follows the slope. {Keys.Text(StudioKey.VerticalMode)} switches, or hold Ctrl while placing.");
    public string SeaLevelTip => Tr($"Objects keep their height above the sea; a prefab stands exactly as it was built, whatever the slope. {Keys.Text(StudioKey.VerticalMode)} switches, or hold Ctrl while placing.");
    public string SurfacesTip => Tr($"Objects stand on floors, roofs and piers, not only on the ground. {Keys.Text(StudioKey.SurfaceSnapping)} switches, or hold Shift to do without.");

    /// <summary>The graphics settings changed.</summary>
    public event Action? GraphicsChanged;

    /// <summary>Gives the views what the graphics settings say now.</summary>
    public void ApplyGraphics()
    {
        Settings.Graphics.Quality.Apply(View);
        GraphicsChanged?.Invoke();
        OnPropertyChanged(nameof(PlantsTip));
        ViewChanged?.Invoke();
    }

    /// <summary>The camera settings changed.</summary>
    public void ApplyCamera()
    {
        Shared.SceneCamera.FieldOfView = Settings.Camera.FieldOfView * MathF.PI / 180;
        ViewChanged?.Invoke();
    }

    /// <summary>What the last frames of the scene cost, for the settings: "2.7 ms a frame, 13,504 objects in view, 203 MB on the graphics card".</summary>
    [ObservableProperty] private string frameText = "";

    /// <summary>The terrain to open at the start: the one used last, if the settings say so and it is still there.</summary>
    public string? LastTerrain => Settings.OpenLastTerrain && Settings.Recent.FirstOrDefault()?.Path is { } last && File.Exists(last) ? last : null;

    /// <summary>The game is another one now, or in another place: what was found of it is looked for again.</summary>
    public void ArmaFolderChanged()
    {
        Packers = null;
        finding = null;
        OnPropertyChanged(nameof(Arma));
    }
}
