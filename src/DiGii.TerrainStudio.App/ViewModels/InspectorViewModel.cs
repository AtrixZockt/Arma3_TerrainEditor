using System.Collections.ObjectModel;
using System.Globalization;
using System.Numerics;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Objects;
using Dock.Model.Mvvm.Controls;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>Details of the selected object, or of the selected model.</summary>
public sealed partial class InspectorViewModel : Tool
{
    private readonly EditorSession session;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public InspectorViewModel(EditorSession session)
    {
        this.session = session;
        Template = new TemplateViewModel(session);
        Linked = new LinkedViewModel(session);
        Group.PickedChanged += () => { foreach (var name in new[] { nameof(KeepText), nameof(CanKeep) }) OnPropertyChanged(name); };
        Id = "Inspector";
        Title = Tr("Inspector");
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(EditorSession.SelectedObject) or nameof(EditorSession.SelectedModel) or nameof(EditorSession.Terrain))
                Refresh();
        };
        session.SelectionChanged += Refresh;
        session.LayersChanged += Refresh;
        session.TemplatesSelected += Refresh;
        session.ModelsArrived += Refresh;
        session.LinkedChanged += Refresh;
        session.ObjectsChanged += change =>
        {
            // Only when the shown object moved (a drag moves it many times a second: just the fields then).
            int k = session.SelectedObject;
            if (HasTemplate && change.Structure) { Template.Refresh(); return; }
            if (HasLinked && !change.Structure && !change.Layers) { Linked.RefreshPlace(); return; }
            if (k < 0) return;
            if (change.Structure || change.Layers) Refresh();
            else if (change.Objects.Contains(k)) RefreshFields();
        };
        session.Thumbnails.Ready += (path, bitmap) =>
        {
            if (string.Equals(path, picturePath, StringComparison.OrdinalIgnoreCase)) ShowPictureNow(bitmap);
        };
        Refresh();
    }

    public EditorSession Session => session;

    /// <summary>The templates picked in the Assets panel; shown instead of an object or model while there are some.</summary>
    public TemplateViewModel Template { get; }
    public bool HasTemplate => Template.HasAny;

    /// <summary>One model has a picture and a path: that of an object, of a model, or of a template.</summary>
    public bool ShowPicture => ShowModel || Template.IsOne || HasLinked || ShowsOpen;

    /// <summary>A linked prefab, selected as a whole or open for changes.</summary>
    public LinkedViewModel Linked { get; }
    public bool HasLinked => Linked.IsOne && !HasTemplate;

    /// <summary>A prefab is open and none of its objects is picked.</summary>
    private bool ShowsOpen => Linked.IsEditing && !HasModelPicked && !HasTemplate;
    private bool HasModelPicked => HasGroup || HasObject;

    /// <summary>The buttons for objects of their own; a linked prefab has others.</summary>
    public bool ShowPlacement => CanEdit && !HasLinked;

    /// <summary>The model is in a library, whose template can be shown.</summary>
    public bool HasLibraries { get; private set; }

    /// <summary>Goes to the model's template in the Assets panel.</summary>
    [RelayCommand]
    private void ShowTemplate()
    {
        if (session.Terrain?.World is not { } world || session.SelectedModel < 0) return;
        var path = world.Models[session.SelectedModel].Path;
        foreach (var l in world.Libraries)
            if (l.Templates.Find(t => string.Equals(t.ModelPath, path, StringComparison.OrdinalIgnoreCase)) is { } t) { session.ShowTemplate(l, t); return; }
    }

    private string? picturePath;

    /// <summary>The selected model's thumbnail, once made.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasPicture))] private Bitmap? picture;
    public bool HasPicture => Picture is not null;

    /// <summary>The same picture in full size, for the preview at the bottom.</summary>
    [ObservableProperty] private Bitmap? largePicture;

    private void ShowPictureNow(Bitmap? tile)
    {
        Picture = tile;
        LargePicture = tile is null || picturePath is null ? null : session.Thumbnails.Large(picturePath) ?? tile;
    }

    /// <summary>The preview at the bottom is unfolded (kept while the program runs).</summary>
    [ObservableProperty] private bool previewOpen = true;

    public string Heading { get; private set; } = "";
    public string Hint { get; private set; } = "";
    public string Path { get; private set; } = "";

    /// <summary>The end of the path, which tells more than its beginning: "…\house_big01\i_house_big_01_v2_f.p3d".</summary>
    public string ShortPath { get; private set; } = "";
    public string TypeText { get; private set; } = "";
    public string PlacedText { get; private set; } = "";
    public string TemplateText { get; private set; } = "";
    public string SizeText { get; private set; } = "";
    public string Coordinates { get; private set; } = "";
    public string EastingText { get; private set; } = "";
    public string NorthingText { get; private set; } = "";
    public string HeightNote { get; private set; } = "";
    public string GroupNote { get; private set; } = "";
    public string LockedText { get; private set; } = "";
    public bool IsLocked => LockedText.Length > 0;

    /// <summary>The models of several objects; one can be picked to keep only its objects.</summary>
    public ModelListViewModel Group { get; } = new(Tr("Click to pick it"));
    public bool CanKeep => HasGroup && Group.Picked >= 0 && Group.Kinds > 1;
    public string KeepText => CanKeep ? Tr("Keep only ") + Group.PickedName : Tr("Keep only one model");

    [RelayCommand]
    private void Keep()
    {
        if (!CanKeep || session.Terrain?.World is not { } world) return;
        int model = Group.Picked;
        session.TakeDrawn([.. session.Selection.Where(k => world.Objects[k].ModelIndex == model)], SelectMode.Replace);
    }

    [RelayCommand] private Task SaveSelection() => session.AskSaveSelectionAsync();

    // ---- Layer: a list to pick from; picking another one moves the selection there. ----

    public ObservableCollection<string> LayerNames { get; } = new();
    public bool HasLayer { get; private set; }
    private int layerIndex = -1;

    /// <summary>The layer all of the selection is in; -1 when it is in several.</summary>
    public int LayerIndex
    {
        get => layerIndex;
        set
        {
            if (refreshing || value < 0 || value == layerIndex) return;
            session.MoveSelectionToLayer(value);
            Refresh();
        }
    }

    /// <summary>The list goes back to the layer in force when the move was refused or undone.</summary>
    private bool refreshing;

    [RelayCommand]
    private void Unlock()
    {
        if (session.Terrain?.World is not { } world) return;
        foreach (int l in session.Selection.Select(k => world.Objects[k].Layer).Distinct().ToList())
            if ((uint)l < (uint)world.Layers.Count && world.Layers[l].Locked) session.SetLayerLocked(l, false);
    }

    /// <summary>One object is selected: its transform fields are shown.</summary>
    public bool HasObject { get; private set; }

    /// <summary>Several objects are selected: a summary instead of fields.</summary>
    public bool HasGroup { get; private set; }
    public bool HasModel { get; private set; }

    /// <summary>The model section: for one object or a model picked in the hierarchy, not for several objects.</summary>
    public bool ShowModel => HasModel && !HasGroup && !HasTemplate && !HasLinked && !ShowsOpen;

    /// <summary>The shown object can be changed (its layer is not locked).</summary>
    public bool CanEdit { get; private set; }
    public bool IsReadOnly => !CanEdit;

    // ---- Transform fields: map metres, Z the height of the model's zero point over the ground. ----

    private enum Field { X, Y, Z, Heading, Pitch, Roll, Scale }
    private string posX = "", posY = "", posZ = "", heading = "", pitch = "", roll = "", scale = "";

    public string PosX { get => posX; set => Commit(Field.X, value); }
    public string PosY { get => posY; set => Commit(Field.Y, value); }
    public string PosZ { get => posZ; set => Commit(Field.Z, value); }
    public string HeadingValue { get => heading; set => Commit(Field.Heading, value); }
    public string PitchValue { get => pitch; set => Commit(Field.Pitch, value); }
    public string RollValue { get => roll; set => Commit(Field.Roll, value); }
    public string ScaleValue { get => scale; set => Commit(Field.Scale, value); }

    [RelayCommand]
    private void SelectAll()
    {
        if (session.SelectedModel >= 0) session.SelectAllOf(session.SelectedModel);
    }

    /// <summary>Another model for the selected objects, or for every object of the model picked in the hierarchy.</summary>
    [RelayCommand]
    private Task Replace() => HasLayer ? session.AskReplaceAsync(session.Selection.ToArray())
        : session.SelectedModel >= 0 ? session.AskReplaceAllAsync(session.SelectedModel) : Task.CompletedTask;

    [RelayCommand] private Task SavePrefab() => session.SaveSelectionAsPrefabAsync();

    /// <summary>There is something to replace that is not locked.</summary>
    public bool CanReplace => HasLayer ? CanEdit : HasModel && PlacedText != "0";

    [RelayCommand] private void ToGround() => session.PutOnGround();
    [RelayCommand] private void OntoGrid() => session.PutOnGrid();
    [RelayCommand] private void Upright() => session.StandUpright();
    [RelayCommand] private void Tilt() => session.TiltWithGround();

    private void Commit(Field field, string text)
    {
        if (session.Terrain is not { } t || session.SelectedObject < 0 || !TryParse(text, out double v))
        {
            RefreshFields(); // not a number: show the value again
            return;
        }
        int k = session.SelectedObject;
        if (!session.CanEdit(k)) { RefreshFields(); return; }
        var world = t.World;
        var m = world.Objects[k].Transform;
        var c = session.CenterOf(k);
        var a = ObjectRotation.Angles(m);
        Matrix4x4 after;
        string what;
        switch (field)
        {
            case Field.X:
            case Field.Y:
            {
                var delta = field == Field.X ? new Vector3((float)v - m.M41, 0, 0) : new Vector3(0, 0, (float)v - m.M43);
                after = Placement.MoveBy(m, c, delta, world.Heights, session.StandOnGround, session.StandOnGround && session.TiltWithSlope);
                what = Tr("Move object");
                break;
            }
            case Field.Z:
                after = Placement.SetHeightAboveGround(m, c, (float)v, world.Heights);
                what = Tr("Set height of object");
                break;
            case Field.Heading:
                after = Placement.WithRotation(m, c, ((v % 360) + 360) % 360, a.Pitch, a.Roll, a.Scale);
                what = Tr("Rotate object");
                break;
            case Field.Pitch:
                after = Placement.WithRotation(m, c, a.Heading, Math.Clamp(v, -89.9, 89.9), a.Roll, a.Scale);
                what = Tr("Tilt object");
                break;
            case Field.Roll:
                after = Placement.WithRotation(m, c, a.Heading, a.Pitch, Math.Clamp(v, -89.9, 89.9), a.Scale);
                what = Tr("Tilt object");
                break;
            default:
                after = Placement.WithRotation(m, c, a.Heading, a.Pitch, a.Roll, Math.Clamp(v, 0.05, 20));
                what = Tr("Scale object");
                break;
        }
        if (after == m) { RefreshFields(); return; }
        session.SetTransforms(what, [k], [after]);
    }

    /// <summary>Reads "4812.4", "4 812,40" or "-3.5°" alike.</summary>
    internal static bool TryParse(string? text, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = new string(text.Where(ch => !char.IsWhiteSpace(ch) && ch != '°' && ch != 'm').ToArray()).Replace(',', '.');
        return double.TryParse(s, NumberStyles.Float, Inv, out value) && double.IsFinite(value);
    }

    private void Refresh()
    {
        refreshing = true;
        try { Fill(); }
        finally { refreshing = false; }
        RefreshFields();
        foreach (var name in new[] { nameof(Heading), nameof(Hint), nameof(Path), nameof(ShortPath), nameof(HasObject), nameof(HasGroup), nameof(HasModel),
                     nameof(HasLayer), nameof(LayerIndex), nameof(CanEdit), nameof(CanReplace), nameof(IsReadOnly), nameof(ShowModel), nameof(TypeText), nameof(PlacedText),
                     nameof(TemplateText), nameof(SizeText), nameof(GroupNote), nameof(LockedText), nameof(IsLocked), nameof(HasNothing),
                     nameof(HasTemplate), nameof(ShowPicture), nameof(HasLibraries), nameof(KeepText), nameof(CanKeep), nameof(HasLinked), nameof(ShowPlacement) })
            OnPropertyChanged(name);
    }

    public bool HasNothing => !HasModel && !HasGroup && !HasTemplate && !ShowsOpen;

    private void Fill()
    {
        Template.Refresh();
        Linked.Refresh();
        var world = session.Terrain?.World;
        var selection = session.Selection;
        HasGroup = world is not null && selection.Count > 1 && !HasTemplate && !HasLinked;
        Group.Show(world, HasGroup ? selection : [], Group.Picked);
        HasObject = world is not null && session.SelectedObject >= 0 && !HasGroup && !HasTemplate && !HasLinked;
        HasLibraries = false;
        HasModel = world is not null && session.SelectedModel >= 0;
        HasLayer = HasGroup || HasObject || HasLinked;
        CanEdit = false;
        Path = ShortPath = TypeText = PlacedText = TemplateText = SizeText = GroupNote = LockedText = Hint = "";

        var names = world?.Layers.Select(l => l.Name).ToList() ?? [];
        if (!names.SequenceEqual(LayerNames))
        {
            LayerNames.Clear();
            foreach (var n in names) LayerNames.Add(n);
        }
        layerIndex = -1;

        if (HasTemplate)
        {
            Heading = Template.Heading;
            Path = Template.ModelPath;
            ShortPath = Short(Path);
            SizeText = Template.SizeText;
            ShowPictureOf(Template.IsOne ? Path : null);
            return;
        }
        if (world is not null && (HasLinked || ShowsOpen))
        {
            Heading = Linked.Name;
            Path = ShortPath = Linked.Summary;
            SizeText = Linked.SizeText;
            ShowPictureOf(Linked.File);
            if (!HasLinked) return;
            var used = selection.Select(k => world.Objects[k].Layer).Distinct().ToList();
            if (used.Count == 1) layerIndex = used[0];
            CanEdit = Linked.CanEdit;
            if (!CanEdit) LockedText = Tr("This layer is locked.");
            return;
        }
        if (!HasModel || HasGroup)
        {
            picturePath = null;
            ShowPictureNow(null);
        }
        if (world is null)
        {
            Heading = "";
            Hint = Tr("No terrain open.");
            return;
        }
        if (HasGroup)
        {
            Heading = Tr($"{selection.Count:N0} objects selected");
            var layers = selection.Select(k => world.Objects[k].Layer).Distinct().ToList();
            if (layers.Count == 1) layerIndex = layers[0];
            int editable = session.EditableSelection().Length;
            CanEdit = editable > 0;
            if (editable < selection.Count)
                LockedText = editable == 0 ? (layers.Count == 1 ? Tr("This layer is locked.") : Tr("These layers are locked.")) : Tr($"{selection.Count - editable:N0} are in locked layers.");
            GroupNote = Group.Kinds == 1 ? Tr("1 model") : Tr($"{Group.Kinds} models");
            return;
        }
        if (!HasModel)
        {
            Heading = "";
            Hint = Tr("Nothing selected.");
            return;
        }

        var m = world.Models[session.SelectedModel];
        ShowPictureOf(m.Path);
        Heading = m.Name;
        Path = m.Path;
        ShortPath = Short(m.Path);
        TypeText = HierarchyViewModel.CategoryName(m.Category);
        int layer = -1;
        if (HasObject)
        {
            layer = layerIndex = world.Objects[session.SelectedObject].Layer;
            CanEdit = session.CanEdit(session.SelectedObject);
            if (!CanEdit) LockedText = Tr("This layer is locked.");
        }
        int all = 0, here = 0;
        foreach (var o in world.Objects)
        {
            if (o.Deleted || o.ModelIndex != session.SelectedModel) continue;
            all++;
            if (o.Layer == layer) here++;
        }
        PlacedText = layer < 0 || here == all ? $"{all:N0}" : Tr($"{here:N0} here, {all:N0} in all");
        TemplateText = string.Join(", ", world.Libraries.Where(l => l.Templates.Any(t => string.Equals(ModelLibrary.Normalize(t.File), m.Path, StringComparison.OrdinalIgnoreCase))).Select(l => l.Name));
        HasLibraries = TemplateText.Length > 0;
        if (!HasLibraries) TemplateText = Tr("in no library");
        if (m.HasBounds)
        {
            var size = m.BoundsMax!.Value - m.BoundsMin!.Value;
            SizeText = $"{size.X:0.0} × {size.Z:0.0} × {size.Y:0.0} m";
        }
        else SizeText = m.Problem ?? Tr("size not read");
    }

    private static string Short(string path) => path.Split('\\') is { Length: > 2 } parts ? "…\\" + string.Join('\\', parts[^2..]) : path;

    /// <summary>The picture of a model, asked for when it is not made yet.</summary>
    private void ShowPictureOf(string? path)
    {
        if (string.Equals(picturePath, path, StringComparison.OrdinalIgnoreCase))
        {
            // A prefab that was changed: its old picture stays until the new one is there.
            if (path is not null && !session.Thumbnails.TryGet(path, out _)) session.Thumbnails.RequestFirst(path, session.Terrain?.Drive);
            return;
        }
        picturePath = path;
        Bitmap? bitmap = null;
        if (path is not null) session.Thumbnails.TryGet(path, out bitmap);
        ShowPictureNow(bitmap);
        if (path is not null && bitmap is null) session.Thumbnails.RequestFirst(path, session.Terrain?.Drive);
    }

    /// <summary>The transform fields of the one selected object.</summary>
    private void RefreshFields()
    {
        var world = session.Terrain?.World;
        int k = session.SelectedObject;
        if (world is null || k < 0 || k >= world.Objects.Count || HasGroup || HasLinked)
        {
            posX = posY = posZ = heading = pitch = roll = scale = Coordinates = EastingText = NorthingText = HeightNote = "";
        }
        else
        {
            var t = world.Objects[k].Transform;
            var a = ObjectRotation.Angles(t);
            float height = Placement.HeightAboveGround(t, session.CenterOf(k), world.Heights);
            posX = t.M41.ToString("0.00", Inv);
            posY = t.M43.ToString("0.00", Inv);
            posZ = (Math.Abs(height) < 0.005f ? 0 : height).ToString("0.00", Inv);
            heading = a.Heading.ToString("0.##", Inv);
            pitch = NoMinusZero(a.Pitch).ToString("0.##", Inv);
            roll = NoMinusZero(a.Roll).ToString("0.##", Inv);
            scale = a.Scale.ToString("0.###", Inv);
            EastingText = (t.M41 + world.Mapframe.Easting).ToString("0.000", Inv);
            NorthingText = (t.M43 + world.Mapframe.Northing).ToString("0.000", Inv);
            Coordinates = EastingText + ", " + NorthingText;
            HeightNote = Math.Abs(height) < 0.005f ? Tr("on the ground") : height > 0 ? Tr($"{height:0.00} m above the ground") : Tr($"{-height:0.00} m below the ground");
        }
        foreach (var name in new[] { nameof(PosX), nameof(PosY), nameof(PosZ), nameof(HeadingValue), nameof(PitchValue), nameof(RollValue),
                     nameof(ScaleValue), nameof(Coordinates), nameof(EastingText), nameof(NorthingText), nameof(HeightNote) })
            OnPropertyChanged(name);
    }

    /// <summary>Rounded for the field, without showing "-0".</summary>
    private static double NoMinusZero(double v)
    {
        v = Math.Round(v, 2);
        return v == 0 ? 0 : v;
    }
}
