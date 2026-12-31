using Avalonia;
using Avalonia.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Editing;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>Linked prefabs in the scene: a double click opens one, Enter and Escape close it.</summary>
public sealed partial class TerrainViewport
{
    /// <summary>What the outlines of placed prefabs show changed.</summary>
    public event Action? LinkedMoved;

    private void OnLinkedMoved() => LinkedMoved?.Invoke();
    private void OnLinkedMoved(ObjectChange change) => LinkedMoved?.Invoke();

    private void SubscribeLinked(EditorSession s)
    {
        s.LinkedChanged += OnLinkedMoved;
        s.SelectionChanged += OnLinkedMoved;
        s.ObjectsChanged += OnLinkedMoved;
        CameraMoved += OnLinkedMoved;
    }

    private void UnsubscribeLinked(EditorSession s)
    {
        s.LinkedChanged -= OnLinkedMoved;
        s.SelectionChanged -= OnLinkedMoved;
        s.ObjectsChanged -= OnLinkedMoved;
        CameraMoved -= OnLinkedMoved;
    }

    /// <summary>The second press of a double click on a placed prefab: it opens, with the object under the mouse picked.</summary>
    private bool OpenLinked(Point at)
    {
        if (Session is not { IsTransformTool: true, IsEditingPrefab: false } s || PickAt(at) is not { } k || !s.IsLinked(k)) return false;
        if (s.LinkedOf(EditWorld!.Objects[k].Group) is not { } p || !s.EditPrefab(p)) return false;
        s.Select([k]);
        return true;
    }

    private bool LinkedKey(EditorSession s, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.None || dragKind != DragKind.None || !s.CanApplyToAll) return false;
        s.ApplyToAll();
        return true;
    }
}
