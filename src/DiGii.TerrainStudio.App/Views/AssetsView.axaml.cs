using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.Objects;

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
        SourceList.KeyDown += OnSourceKey;
        DragDrop.SetAllowDrop(SourceList, true);
        SourceList.AddHandler(DragDrop.DragOverEvent, OnDragOver);
        SourceList.AddHandler(DragDrop.DragLeaveEvent, (_, _) => Mark(null));
        SourceList.AddHandler(DragDrop.DropEvent, OnDrop);
        foreach (var list in new[] { Tiles, Table })
        {
            list.SelectionChanged += (_, _) =>
            {
                // The hidden one of the two follows with the first item only.
                if (list.IsEffectivelyVisible && DataContext is AssetsViewModel vm) vm.Pick(list.SelectedItems!.OfType<AssetItem>());
            };
            list.KeyDown += OnKey;
            list.DoubleTapped += (_, e) => { if ((e.Source as StyledElement)?.DataContext is AssetItem && DataContext is AssetsViewModel { IsPicker: true } vm) vm.PickTwice(); };
        }
    }

    public void FocusSearch() => SearchBox.Focus();

    /// <summary>The menu last opened, for tests.</summary>
    internal MenuFlyout? Menu { get; private set; }

    /// <summary>The menu of the model or prefab under the mouse, with only what applies to it.</summary>
    private void OnMenu(object? sender, ContextRequestedEventArgs e)
    {
        if (DataContext is not AssetsViewModel { IsPanel: true } vm) return;
        var under = (e.Source as StyledElement)?.DataContext;
        if (under is AssetSource source) { if (LibraryMenu(vm, source) is { } of) Open(of, e); return; }
        if (under is not AssetItem item) return;
        var menu = new MenuFlyout();
        MenuItem Add(string text, System.Windows.Input.ICommand command, Key key = Key.None)
        {
            var made = new MenuItem { Header = text, Command = command, CommandParameter = item };
            if (key != Key.None) made.InputGesture = new KeyGesture(key);
            menu.Items.Add(made);
            return made;
        }
        if (item.IsPrefab)
        {
            Add(Tr("Rename\u2026"), vm.RenamePrefabCommand);
            Add(Tr("Show its file"), vm.ShowPrefabFileCommand);
            menu.Items.Add(new Separator());
            Add(Tr("Delete\u2026"), vm.DeletePrefabCommand);
        }
        else
        {
            Add(Tr("Add to the object brush"), vm.AddToBrushCommand);
            menu.Items.Add(new MenuItem { Header = item.Template is null ? Tr("Add to library") : Tr("Copy to library"), ItemsSource = ToLibrary(vm, item) });
            menu.Items.Add(new Separator());
            if (item.Template is not null)
            {
                bool one = vm.Picked.Count <= 1 || !vm.Picked.Contains(item);
                if (one) Add(Tr("Rename\u2026"), vm.RenameTemplateCommand, Key.F2);
                Add(Tr("Duplicate"), vm.DuplicateTemplatesCommand);
                if (one) Add(Tr("Another model\u2026"), vm.PickModelCommand);
                Add(one ? Tr("Delete") : Tr($"Delete {vm.Picked.Count} templates"), vm.DeleteTemplatesCommand, Key.Delete);
                menu.Items.Add(new Separator());
            }
            if (vm.CanReplaceSelection) Add(Tr("Replace the selected objects with it"), vm.ReplaceSelectionCommand);
            if (item is { ModelIndex: >= 0, Count: > 0 }) Add(item.Count == 1 ? Tr("Replace the one placed\u2026") : Tr($"Replace all {item.CountText} placed\u2026"), vm.ReplaceAllCommand);
        }
        Open(menu, e);
    }

    private void Open(MenuFlyout menu, ContextRequestedEventArgs e)
    {
        if (menu.Items[^1] is Separator) menu.Items.RemoveAt(menu.Items.Count - 1);
        Menu = menu;
        menu.ShowAt(this, true);
        e.Handled = true;
    }

    /// <summary>The libraries a model can be added to, and a new one.</summary>
    private static List<Control> ToLibrary(AssetsViewModel vm, AssetItem item)
    {
        var items = new List<Control>();
        foreach (var library in vm.Libraries.Where(l => item.Template is null || !l.Templates.Contains(item.Template, ReferenceEqualityComparer.Instance)))
        {
            var entry = new MenuItem { Header = new TextBlock { Text = library.Name } }; // as text: an underscore is part of the name
            entry.Click += async (_, _) => await vm.AddToLibraryAsync(library, item);
            items.Add(entry);
        }
        if (items.Count > 0) items.Add(new Separator());
        var fresh = new MenuItem { Header = Tr("New library\u2026") };
        fresh.Click += async (_, _) => await vm.AddToLibraryAsync(null, item);
        items.Add(fresh);
        return items;
    }

    /// <summary>The menu of a library in the list on the left; the models in use and the prefabs have none.</summary>
    private static MenuFlyout? LibraryMenu(AssetsViewModel vm, AssetSource source)
    {
        if (source.Library is not { } library) return null;
        var menu = new MenuFlyout();
        void Add(string text, System.Windows.Input.ICommand command, bool enabled = true, Key key = Key.None)
        {
            var made = new MenuItem { Header = text, Command = command, CommandParameter = source, IsEnabled = enabled };
            if (key != Key.None) made.InputGesture = new KeyGesture(key);
            menu.Items.Add(made);
        }
        Add(Tr("Rename\u2026"), vm.RenameLibraryCommand, key: Key.F2);
        Add(Tr("Add a folder of models\u2026"), vm.AddFolderCommand);
        int idle = vm.NotPlaced(source);
        Add(idle == 0 ? Tr("Delete templates not placed") : Tr($"Delete {idle:N0} templates not placed"), vm.DeleteNotPlacedCommand, idle > 0);
        menu.Items.Add(new Separator());
        Add(library.Path is null ? Tr("Save as .tml\u2026") : Tr("Save to ") + System.IO.Path.GetFileName(library.Path).Replace("_", "__"), vm.SaveLibraryCommand);
        if (library.Path is not null)
        {
            Add(Tr("Save as\u2026"), vm.SaveLibraryAsCommand);
            Add(Tr("Show its file"), vm.ShowLibraryFileCommand);
        }
        menu.Items.Add(new Separator());
        int at = vm.Libraries.ToList().IndexOf(library);
        Add(Tr("Move up"), vm.LibraryUpCommand, at > 0);
        Add(Tr("Move down"), vm.LibraryDownCommand, at < vm.Libraries.Count - 1);
        menu.Items.Add(new Separator());
        Add(Tr("Take out of the terrain"), vm.RemoveLibraryCommand);
        return menu;
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (DataContext is not AssetsViewModel { IsPanel: true, IsLibrary: true, Selected: { } item } vm) return;
        if (e.Key == Key.Delete) vm.DeleteTemplatesCommand.Execute(item);
        else if (e.Key == Key.F2) vm.RenameTemplateCommand.Execute(item);
        else return;
        e.Handled = true;
    }

    private void OnSourceKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.F2 || DataContext is not AssetsViewModel { IsPanel: true } vm || SourceList.SelectedItem is not AssetSource { Library: not null } source) return;
        vm.RenameLibraryCommand.Execute(source);
        e.Handled = true;
    }

    // ---- Models dropped onto a library ----

    private ListBoxItem? marked;

    private void Mark(ListBoxItem? row)
    {
        if (row == marked) return;
        marked?.Classes.Remove("drop");
        marked = row;
        marked?.Classes.Add("drop");
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var row = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        bool takes = dragged.Count > 0 && DataContext is AssetsViewModel vm && vm.TakesDrop(row?.DataContext as AssetSource, dragged[0]);
        Mark(takes ? row : null);
        e.DragEffects = takes ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        var library = (marked?.DataContext as AssetSource)?.Library;
        var items = dragged;
        Mark(null);
        e.Handled = true;
        if (library is not null && DataContext is AssetsViewModel vm) await vm.AddToLibraryAsync(library, items);
    }

    /// <summary>What a drag that began in this panel carries: into the scene the first goes, onto a library all.</summary>
    private IReadOnlyList<AssetItem> dragged = [];
    private IReadOnlyList<AssetItem> pressedAmong = [];

    private void OnPress(object? sender, PointerPressedEventArgs e)
    {
        press = null;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || (e.Source as StyledElement)?.DataContext is not AssetItem item) return;
        press = e;
        pressed = item;
        // The press picks only this one; a drag of several that were picked before still takes them all.
        pressedAmong = e.KeyModifiers == KeyModifiers.None && DataContext is AssetsViewModel { Picked: { Count: > 1 } picked } && picked.Contains(item) ? picked : [item];
        pressPoint = e.GetPosition(this);
    }

    /// <summary>A few pixels of movement with the button down: the model is dragged towards the scene.</summary>
    private async void OnMove(object? sender, PointerEventArgs e)
    {
        if (press is not { } start || DataContext is not AssetsViewModel { IsPanel: true } vm || Point.Distance(e.GetPosition(this), pressPoint) < 6) return;
        press = null;
        dragged = pressedAmong;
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
            dragged = [];
            Mark(null);
        }
    }
}
