using Avalonia.Controls;
using Avalonia.Interactivity;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

/// <summary>The bar over the scene and the map while a linked prefab is edited, or when placed ones are older than their prefab.</summary>
public partial class PrefabBarView : UserControl
{
    public PrefabBarView() => InitializeComponent();

    private EditorSession? Session => (DataContext as ToolDocumentViewModel)?.Session;

    private void OnCancel(object? sender, RoutedEventArgs e) => Session?.CancelPrefabEdit();
    private void OnOne(object? sender, RoutedEventArgs e) => Session?.KeepForThisOne();
    private void OnAll(object? sender, RoutedEventArgs e) => Session?.ApplyToAll();
    private void OnLeave(object? sender, RoutedEventArgs e) => Session?.LeaveOlder();
    private void OnUpdate(object? sender, RoutedEventArgs e) => Session?.UpdateOlder();
}
