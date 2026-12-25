using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

public partial class FindView : UserControl
{
    private FindViewModel? shown;

    public FindView()
    {
        InitializeComponent();
        NameField.AddHandler(KeyDownEvent, OnNameKey, RoutingStrategies.Tunnel);
        SurfaceList.DropDownOpened += (_, _) => shown?.WantSurfaces();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (shown is not null) shown.NameWanted -= TypeName;
        shown = DataContext as FindViewModel;
        if (shown is null) return;
        shown.NameWanted += TypeName;
        TypeName();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        TypeName();
    }

    /// <summary>The keyboard goes to the name after Ctrl+F, once the panel is there.</summary>
    private void TypeName() => Dispatcher.UIThread.Post(() =>
    {
        if (shown is not { NameIsWanted: true } m || TopLevel.GetTopLevel(this) is null || !NameField.IsEffectivelyVisible) return;
        m.NameIsWanted = false;
        NameField.Focus();
        NameField.SelectAll();
    }, DispatcherPriority.Background);

    /// <summary>Enter selects what was found; either key gives the keyboard back to the scene.</summary>
    private void OnNameKey(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape) || shown is not { } m) return;
        if (e.Key == Key.Enter && m.HasFound) m.TakeCommand.Execute(null);
        e.Handled = true;
        (TopLevel.GetTopLevel(this) as MainWindow)?.FocusScene();
    }
}
