namespace DiGii.TerrainStudio.App.Services;

/// <summary>What to do with unsaved changes before the terrain is replaced or closed.</summary>
public enum SaveChoice { Save, Discard, Cancel }

/// <summary>Open and save dialogs and short questions, behind an interface so view models work in tests without a window.</summary>
public interface IFileDialogs
{
    /// <summary>A file to open, or null when cancelled.</summary>
    Task<string?> OpenFileAsync(string title, string filterName, IReadOnlyList<string> patterns);

    /// <summary>A file to save to, or null when cancelled.</summary>
    Task<string?> SaveFileAsync(string title, string suggestedPath, string filterName, string pattern);

    /// <summary>"Save the changes to Meravos?" (or to a brush) Save, don't save, or cancel.</summary>
    Task<SaveChoice> AskSaveChangesAsync(string what);

    /// <summary>A line of text (a layer's name), or null when cancelled.</summary>
    Task<string?> AskTextAsync(string title, string label, string initial);

    /// <summary>A yes-or-no question whose yes does something that needs saying (deleting a layer).</summary>
    Task<bool> ConfirmAsync(string title, string message, string confirmText);

    /// <summary>The window that describes a new terrain; done when it is closed.</summary>
    Task NewTerrainAsync(ViewModels.NewTerrainViewModel form);

    /// <summary>The window that asks what to replace objects with; done when it is closed.</summary>
    Task ReplaceAsync(ViewModels.ReplaceViewModel form);

    /// <summary>Shows a file in the Windows Explorer.</summary>
    void ShowFolder(string file);
}
