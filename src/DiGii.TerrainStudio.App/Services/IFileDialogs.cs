namespace DiGii.TerrainStudio.App.Services;

/// <summary>What to do with unsaved changes before the terrain is replaced or closed.</summary>
public enum SaveChoice { Save, Discard, Cancel }

/// <summary>Open and save dialogs and short questions, behind an interface so view models work in tests without a window.</summary>
public interface IFileDialogs
{
    /// <summary>A file to open, or null when cancelled.</summary>
    Task<string?> OpenFileAsync(string title, string filterName, IReadOnlyList<string> patterns);

    /// <summary>Several files to open; none when cancelled.</summary>
    Task<IReadOnlyList<string>> OpenFilesAsync(string title, string filterName, IReadOnlyList<string> patterns);

    /// <summary>A file to save to, or null when cancelled.</summary>
    Task<string?> SaveFileAsync(string title, string suggestedPath, string filterName, string pattern);

    /// <summary>"Save the changes to Meravos?" (or to a brush) Save, don't save, or cancel.</summary>
    Task<SaveChoice> AskSaveChangesAsync(string what);

    /// <summary>A line of text (a layer's name), or null when cancelled.</summary>
    Task<string?> AskTextAsync(string title, string label, string initial);

    /// <summary>A yes-or-no question whose yes does something that needs saying (deleting a layer).</summary>
    Task<bool> ConfirmAsync(string title, string message, string confirmText);

    /// <summary>A question with two ways to go on; null when cancelled.</summary>
    Task<bool?> ChooseAsync(string title, string message, string yes, string no);

    /// <summary>The window that describes a new terrain; done when it is closed.</summary>
    Task NewTerrainAsync(ViewModels.NewTerrainViewModel form);

    /// <summary>The window that asks what to replace objects with; done when it is closed.</summary>
    Task ReplaceAsync(ViewModels.ReplaceViewModel form);

    /// <summary>The window that adds or changes a ground surface; what came of it is in its Result.</summary>
    Task SurfaceAsync(ViewModels.SurfaceFormViewModel form);
    Task PlantsAsync(ViewModels.PlantsWindowViewModel form);

    /// <summary>The window that makes a ground material out of the pictures of a texture; what came of it is in its Result.</summary>
    Task MaterialAsync(ViewModels.MaterialFormViewModel form);

    /// <summary>Adds a kind of road, or changes one.</summary>
    Task RoadTypeAsync(ViewModels.RoadTypeFormViewModel form);

    /// <summary>A folder, or null when cancelled.</summary>
    Task<string?> OpenFolderAsync(string title);

    /// <summary>The window with the compositions to import; done when it is closed.</summary>
    Task CompositionsAsync(ViewModels.CompositionsViewModel form);

    /// <summary>The window that asks how much of the mods to put on the project drive, and does it.</summary>
    Task UnpackAsync(ViewModels.UnpackViewModel form);

    /// <summary>The window with the mods and DLCs the terrain uses.</summary>
    Task UsedContentAsync(ViewModels.UsedContentViewModel form);

    /// <summary>Opens the settings of the program, or brings them to the front. They stay open while one works on.</summary>
    void ShowSettings(ViewModels.SettingsViewModel form);

    /// <summary>The window with what the game wants to know about the terrain; it writes config.cpp and the files beside it.</summary>
    Task TerrainSettingsAsync(ViewModels.TerrainSettingsViewModel form);

    /// <summary>The window that imports a satellite picture or makes one; what came of it is in its Result.</summary>
    Task SatelliteAsync(ViewModels.SatelliteViewModel form);

    /// <summary>The window that generates a terrain; what came of it is in its Result.</summary>
    Task GenerateAsync(ViewModels.GeneratorViewModel form);

    /// <summary>The window that crops or enlarges the terrain; what to make is in its Result.</summary>
    Task CropAsync(ViewModels.CropViewModel form);

    /// <summary>The window for shapefiles; it does what it is asked to by itself.</summary>
    Task ShapesAsync(ViewModels.ShapesViewModel form);

    /// <summary>The window that draws the terrain as a map; it saves and copies by itself.</summary>
    Task TerrainPictureAsync(ViewModels.TerrainPictureViewModel form);

    /// <summary>What was found on this PC, at the first start.</summary>
    Task FirstStartAsync(ViewModels.FirstStartViewModel form);

    /// <summary>The manual, in a window that stays open beside this one. Asked for again it comes to the front.</summary>
    void ShowGuide(ViewModels.GuideViewModel form);

    /// <summary>Help › About.</summary>
    Task AboutAsync(ViewModels.AboutViewModel form);

    Task CopyTextAsync(string text);
    Task CopyPictureAsync(Avalonia.Media.Imaging.Bitmap picture);

    /// <summary>Opens a web page in the browser.</summary>
    void OpenPage(string address);

    /// <summary>Shows a file in the Windows Explorer.</summary>
    void ShowFolder(string file);
}
