using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>Pictures of the terrain as a map, for a briefing, a web page or another program.</summary>
public sealed partial class EditorSession
{
    private string? picturesFolder;

    /// <summary>Where a picture was saved last; at first beside the project.</summary>
    internal string PicturesFolder
    {
        get => picturesFolder ?? (Terrain is { } t ? Path.GetDirectoryName(ProjectPath ?? DefaultProjectFile(t.World.Name))! : "");
        set => picturesFolder = value;
    }

    public async Task AskTerrainPictureAsync()
    {
        if (Dialogs is not { } d || IsLoading || IsBuilding || IsGroundWorking || Terrain is null) return;
        FinishPending();
        using var form = new TerrainPictureViewModel(this);
        await d.TerrainPictureAsync(form);
        Settings.TerrainPicture = form.Settings;
        Settings.Save();
    }
}
