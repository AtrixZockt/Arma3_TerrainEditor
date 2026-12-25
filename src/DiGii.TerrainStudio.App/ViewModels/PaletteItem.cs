using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using DiGii.TerrainStudio.App.Services;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>A tool of one of the modes, for its button in the scene.</summary>
public abstract partial class PaletteItem(string name, Geometry icon) : ObservableObject
{
    public string Name { get; } = name;
    public Geometry Icon { get; } = icon;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Tip))] private string keyText = "";
    [ObservableProperty] private bool isActive;

    /// <summary>"Smooth (2)"</summary>
    public string Tip => $"{Name} ({KeyText})";

    /// <summary>Names the keys that pick these tools, now and whenever others are set.</summary>
    public static void Follow(EditorSession session, IReadOnlyList<PaletteItem> tools)
    {
        void Name() { for (int k = 0; k < tools.Count; k++) tools[k].KeyText = session.Keys.ToolText(k); }
        session.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(EditorSession.Keys)) Name(); };
        Name();
    }
}
