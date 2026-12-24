using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

public partial class PlaceView : UserControl
{
    private PlaceViewModel? shown;

    public PlaceView()
    {
        InitializeComponent();
        NameField.AddHandler(KeyDownEvent, OnNameKey, RoutingStrategies.Tunnel);
        NameField.GotFocus += (_, _) => { if (shown is { } m) m.Session.IsTypingPlace = true; };
        NameField.LostFocus += (_, _) => EndTyping();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (shown is not null) shown.NameWanted -= TypeName;
        shown = DataContext as PlaceViewModel;
        if (shown is null) return;
        shown.NameWanted += TypeName;
        TypeName();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        TypeName();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        EndTyping();
    }

    /// <summary>The keyboard goes to the name once the click that asked for it is over, with all of it marked.</summary>
    private void TypeName() => Dispatcher.UIThread.Post(() =>
    {
        if (shown is not { NameIsWanted: true } m || TopLevel.GetTopLevel(this) is null || !NameField.IsEffectivelyVisible) return;
        m.NameIsWanted = false;
        NameField.Focus();
        NameField.SelectAll();
    }, DispatcherPriority.Background);

    private void EndTyping()
    {
        if (shown is not { Session: { IsTypingPlace: true } s }) return;
        s.IsTypingPlace = false;
        s.CommitPlace();
    }

    private void OnNameKey(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape) || shown is not { } m) return;
        if (e.Key == Key.Escape) m.Session.RevertPlace();
        else m.Session.CommitPlace();
        e.Handled = true;
        if (TopLevel.GetTopLevel(this) is not MainWindow editor || !editor.FocusScene()) NameField.SelectAll();
    }
}
