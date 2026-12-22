using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

public partial class AssetsView : UserControl
{
    private PointerPressedEventArgs? press;
    private AssetItem? pressed;
    private Point pressPoint;

    public AssetsView()
    {
        InitializeComponent();
        // Before the list takes the press to select the item.
        AddHandler(PointerPressedEvent, OnPress, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnMove, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, (_, _) => press = null, RoutingStrategies.Tunnel);
        ContextRequested += OnMenu;
        foreach (var list in new[] { Tiles, Table })
        {
            list.SelectionChanged += (_, _) =>
            {
                // The hidden one of the two follows with the first item only.
                if (list.IsEffectivelyVisible && DataContext is AssetsViewModel { IsPicker: true } vm) vm.Pick(list.SelectedItems!.OfType<AssetItem>());
            };
            list.DoubleTapped += (_, e) => { if ((e.Source as StyledElement)?.DataContext is AssetItem && DataContext is AssetsViewModel { IsPicker: true } vm) vm.PickTwice(); };
        }
    }

    public void FocusSearch() => SearchBox.Focus();

    /// <summary>The menu last opened, for tests.</summary>
    internal MenuFlyout? Menu { get; private set; }

    /// <summary>The menu of the model or prefab under the mouse, with only what applies to it.</summary>
    private void OnMenu(object? sender, ContextRequestedEventArgs e)
    {
        if (DataContext is not AssetsViewModel { IsPanel: true } vm || (e.Source as StyledElement)?.DataContext is not AssetItem item) return;
        var menu = new MenuFlyout();
        void Add(string text, System.Windows.Input.ICommand command) => menu.Items.Add(new MenuItem { Header = text, Command = command, CommandParameter = item });
        if (item.IsPrefab)
        {
            Add("Rename\u2026", vm.RenamePrefabCommand);
            Add("Show its file", vm.ShowPrefabFileCommand);
            menu.Items.Add(new Separator());
            Add("Delete\u2026", vm.DeletePrefabCommand);
        }
        else
        {
            Add("Add to the object brush", vm.AddToBrushCommand);
            menu.Items.Add(new Separator());
            if (vm.CanReplaceSelection) Add("Replace the selected objects with it", vm.ReplaceSelectionCommand);
            if (item is { ModelIndex: >= 0, Count: > 0 }) Add(item.Count == 1 ? "Replace the one placed\u2026" : $"Replace all {item.CountText} placed\u2026", vm.ReplaceAllCommand);
        }
        if (menu.Items[^1] is Separator) menu.Items.RemoveAt(menu.Items.Count - 1);
        Menu = menu;
        menu.ShowAt(this, true);
        e.Handled = true;
    }

    private void OnPress(object? sender, PointerPressedEventArgs e)
    {
        press = null;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || (e.Source as StyledElement)?.DataContext is not AssetItem item) return;
        press = e;
        pressed = item;
        pressPoint = e.GetPosition(this);
    }

    /// <summary>A few pixels of movement with the button down: the model is dragged towards the scene.</summary>
    private async void OnMove(object? sender, PointerEventArgs e)
    {
        if (press is not { } start || DataContext is not AssetsViewModel { IsPanel: true } vm || Point.Distance(e.GetPosition(this), pressPoint) < 6) return;
        press = null;
        vm.Drag(pressed);
        try
        {
            var data = new DataTransfer();
            data.Add(DataTransferItem.CreateText(pressed!.Path));
            await DragDrop.DoDragDropAsync(start, data, DragDropEffects.Copy);
        }
        finally
        {
            vm.Drag(null);
        }
    }
}
