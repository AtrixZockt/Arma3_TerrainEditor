using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Editing;
using Dock.Model.Mvvm.Controls;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>The object brush's panel: what it paints with, how, and only where.</summary>
public sealed partial class ObjectBrushViewModel : Tool
{
    private readonly EditorSession session;
    private bool editing; // the change comes from this panel: the rows stay as they are

    public ObjectBrushViewModel(EditorSession session)
    {
        this.session = session;
        Id = "Brush";
        Title = Tr("Brush");
        Saved = new SavedListViewModel(session, new Brushes(session));
        Scatter = new ScatterViewModel(session, () => session.Brush, () => session.SavedBrush, Edited);
        session.BrushChanged += () => { if (!editing) Refresh(); };
        session.LayersChanged += RefreshLayers;
        session.SurfacesLoaded += Refresh;
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EditorSession.Terrain)) Refresh();
            else if (e.PropertyName == nameof(EditorSession.ActiveLayer)) RefreshLayers();
        };
        session.Thumbnails.Ready += Scatter.ShowThumbnail;
        Refresh();
    }

    public EditorSession Session => session;
    private BrushSettings Brush => session.Brush;

    /// <summary>What the brush paints with, how, and only where.</summary>
    public ScatterViewModel Scatter { get; }

    // ---- Layers ----

    public ObservableCollection<string> Layers { get; } = new();

    public int LayerIndex
    {
        get => Layers.Count > 0 ? session.ActiveLayer : -1;
        set { if (value >= 0 && !refreshing) session.ActiveLayer = value; }
    }

    /// <summary>The saved brushes, with Save and the menu.</summary>
    public SavedListViewModel Saved { get; }

    private bool refreshing;

    private void RefreshLayers()
    {
        refreshing = true;
        try
        {
            var names = session.Terrain?.World.Layers.Select(l => l.Name + (l.Locked ? Tr("  (locked)") : l.Visible ? "" : Tr("  (hidden)"))).ToList() ?? [];
            if (!names.SequenceEqual(Layers))
            {
                Layers.Clear();
                foreach (var n in names) Layers.Add(n);
            }
        }
        finally { refreshing = false; }
        OnPropertyChanged(nameof(LayerIndex));
    }

    private void Refresh()
    {
        RefreshLayers();
        Saved.Refresh();
        OnPropertyChanged(string.Empty);
        Scatter.Refresh();
    }

    private void Edited()
    {
        editing = true;
        try { session.BrushEdited(); }
        finally { editing = false; }
        Saved.RefreshState();
    }

    private sealed class Brushes(EditorSession session) : ISavedSettings
    {
        public string Kind => Tr("brush");
        public string Example => Tr("Pine forest");
        public IEnumerable<string> Names => session.Settings.Brushes.Select(b => b.Name);
        public string Current => session.Brush.Name;
        public bool HasChanges => session.BrushHasChanges;
        public bool HasContent => session.Brush.Items.Count > 0;
        public bool CanUndo => false;
        public void Load(string name) => session.LoadBrush(name);
        public void SaveAs(string name) => session.SaveBrushAs(name);
        public void New() => session.NewBrush();
        public void Delete(string name) => session.DeleteBrush(name);
    }

    // ---- The size. Its slider runs on a log scale, 1 to 200 m. ----

    public double RadiusSlider
    {
        get => 100 * Math.Log(Brush.Radius / BrushSettings.MinRadius) / Math.Log(BrushSettings.MaxRadius / BrushSettings.MinRadius);
        set => Set(b => b.Radius = ScatterViewModel.Nice(BrushSettings.MinRadius * Math.Pow(BrushSettings.MaxRadius / BrushSettings.MinRadius, value / 100)), Math.Abs(value - RadiusSlider) > 0.3);
    }

    public string Radius
    {
        get => ScatterViewModel.Text(Brush.Radius);
        set
        {
            if (InspectorViewModel.TryParse(value, out double v)) Set(b => b.Radius = (float)v, true);
            else OnPropertyChanged(nameof(Radius)); // not a number: the field shows the value in force
        }
    }

    private void Set(Action<BrushSettings> change, bool changed)
    {
        if (!changed || refreshing) return;
        change(Brush);
        Edited();
        OnPropertyChanged(string.Empty);
    }
}
