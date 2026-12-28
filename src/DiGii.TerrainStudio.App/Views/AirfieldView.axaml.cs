using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

public partial class AirfieldView : UserControl
{
    public AirfieldView()
    {
        InitializeComponent();
        NameField.GotFocus += (_, _) => { if (DataContext is AirfieldViewModel m) m.Session.IsTypingAirfield = true; };
        NameField.LostFocus += (_, _) => EndTyping();
        NameField.AddHandler(KeyDownEvent, OnNameKey, RoutingStrategies.Tunnel);
    }

    private void EndTyping()
    {
        if (DataContext is not AirfieldViewModel { Session: { IsTypingAirfield: true } s }) return;
        s.IsTypingAirfield = false;
        s.CommitAirfield();
    }

    private void OnNameKey(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape)) return;
        e.Handled = true;
        EndTyping();
        if (TopLevel.GetTopLevel(this) is not MainWindow editor || !editor.FocusScene()) NameField.SelectAll();
    }
}
