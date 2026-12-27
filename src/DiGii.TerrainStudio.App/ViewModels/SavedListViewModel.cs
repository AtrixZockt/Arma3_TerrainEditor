using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>Settings that are kept under names: brushes, and recipes of zones.</summary>
public interface ISavedSettings
{
    /// <summary>"brush" or "recipe".</summary>
    string Kind { get; }
    string Example { get; }
    IEnumerable<string> Names { get; }
    /// <summary>The name of the saved one in use; it may be saved no longer, or empty.</summary>
    string Current { get; }
    /// <summary>What is in use differs from the saved one, or is saved nowhere.</summary>
    bool HasChanges { get; }
    /// <summary>There is something in it worth saving.</summary>
    bool HasContent { get; }
    /// <summary>Taking another one can be undone, so nobody needs to be asked about changes first.</summary>
    bool CanUndo { get; }
    void Load(string name);
    void SaveAs(string name);
    void New();
    void Delete(string name);
}

/// <summary>
/// The list of saved brushes or recipes with its Save button and menu. What is saved changes only by saving it
/// again; until then the name has a star.
/// </summary>
public sealed partial class SavedListViewModel(EditorSession session, ISavedSettings settings) : ObservableObject
{
    private bool refreshing, blankName;

    public string Title => char.ToUpperInvariant(settings.Kind[0]) + settings.Kind[1..];
    public string RevertText => Tr("Back to the saved ") + settings.Kind;
    public string NewText => Tr("New ") + settings.Kind;

    public ObservableCollection<string> Names { get; } = new();

    public string? SavedName
    {
        get => blankName ? null : Names.FirstOrDefault(n => string.Equals(n, settings.Current, StringComparison.OrdinalIgnoreCase));
        set { if (value is not null && !refreshing && value != SavedName) _ = SwitchTo(() => settings.Load(value)); }
    }

    public bool HasSavedName => SavedName is not null;
    public bool IsChanged => settings.HasChanges;
    public bool CanRevert => HasSavedName && IsChanged;
    public bool HasContent => settings.HasContent;
    public bool CanSave => IsChanged && HasContent;

    /// <summary>The name as the list shows it, with a star while it differs from the saved one.</summary>
    public string ShownName => (SavedName ?? NewText) + (IsChanged ? "*" : "");

    public void Refresh()
    {
        refreshing = true;
        try
        {
            var names = settings.Names.ToList();
            if (!names.SequenceEqual(Names))
            {
                Names.Clear();
                foreach (var n in names) Names.Add(n);
            }
        }
        finally { refreshing = false; }
        OnPropertyChanged(string.Empty);
    }

    /// <summary>A setting changed; the names are still the same.</summary>
    public void RefreshState()
    {
        OnPropertyChanged(nameof(IsChanged));
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(CanRevert));
        OnPropertyChanged(nameof(ShownName));
        OnPropertyChanged(nameof(HasContent));
    }

    /// <summary>Goes to another one, after asking what to do with changes that are saved nowhere.</summary>
    private async Task SwitchTo(Action other)
    {
        if (settings is { HasChanges: true, CanUndo: false } && session.Dialogs is { } dialogs)
        {
            var choice = await dialogs.AskSaveChangesAsync(SavedName is { } name ? Tr($"the {settings.Kind} \"{name}\"") : Tr($"the new {settings.Kind}"));
            if (choice == SaveChoice.Cancel || choice == SaveChoice.Save && !await SaveNow())
            {
                // The list shows the one that was asked for; put it back once the list is done choosing.
                Dispatcher.UIThread.Post(ShowSavedName);
                return;
            }
        }
        other();
    }

    private void ShowSavedName()
    {
        // A binding does not write a value the source had all along, so the list is told something else first.
        blankName = true;
        OnPropertyChanged(nameof(SavedName));
        blankName = false;
        OnPropertyChanged(nameof(SavedName));
    }

    [RelayCommand]
    private Task SaveAs() => SaveUnderNewName();

    private async Task<bool> SaveUnderNewName()
    {
        if (session.Dialogs is null) return false;
        var name = (await session.Dialogs.AskTextAsync(Tr($"Save as a new {settings.Kind}"), Tr($"Name, for example \"{settings.Example}\""), ""))?.Trim();
        if (string.IsNullOrEmpty(name)) return false;
        if (settings.Names.FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) is { } other
            && !await session.Dialogs.ConfirmAsync(Tr($"Replace saved {settings.Kind}"), Tr($"A {settings.Kind} \"{other}\" is saved already. Replace it with this one?"), Tr("Replace"))) return false;
        settings.SaveAs(name);
        return true;
    }

    /// <summary>Saves the changes to the one they were made to; a new one gets its name first.</summary>
    [RelayCommand]
    private Task Save() => SaveNow();

    private async Task<bool> SaveNow()
    {
        if (SavedName is not { } name) return await SaveUnderNewName();
        settings.SaveAs(name);
        return true;
    }

    [RelayCommand]
    private void Revert()
    {
        if (SavedName is { } name) settings.Load(name);
    }

    [RelayCommand]
    private Task New() => SwitchTo(settings.New);

    [RelayCommand]
    private async Task DeleteSaved()
    {
        if (session.Dialogs is null || SavedName is not { } name) return;
        if (await session.Dialogs.ConfirmAsync(Tr($"Delete saved {settings.Kind}"), Tr($"Delete the saved {settings.Kind} \"{name}\"? Nothing on the terrain changes."), Tr("Delete"))) settings.Delete(name);
    }
}
