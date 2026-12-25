using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

/// <summary>File › Settings. It stays open beside the main window, so a change can be seen at once.</summary>
public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        // Before anything else sees the key: it may be Tab's neighbour or a letter for the search field.
        AddHandler(KeyDownEvent, OnKeyDownFirst, RoutingStrategies.Tunnel);
        KeyDown += (_, e) => { if (e.Key == Key.Escape && !e.Handled) { Close(); e.Handled = true; } };
        AddHandler(PointerPressedEvent, OnPressedFirst, RoutingStrategies.Tunnel);
        Deactivated += (_, _) => Form?.StopWaiting();
        Closed += (_, _) => { Form?.StopWaiting(); Form?.Flush(); };
    }

    private SettingsViewModel? Form => DataContext as SettingsViewModel;

    private void OnKeyDownFirst(object? sender, KeyEventArgs e)
    {
        if (Form?.Press(e.PhysicalKey, e.Key, e.KeyModifiers) == true) e.Handled = true;
    }

    /// <summary>A click anywhere but on the button that waits gives up waiting.</summary>
    private void OnPressedFirst(object? sender, PointerPressedEventArgs e)
    {
        if (Form is not { Waiting: { } row } form) return;
        if ((e.Source as Avalonia.Visual)?.FindAncestorOfType<Button>(includeSelf: true) is { } b && b.DataContext == row && b.Classes.Contains("key")) return;
        form.StopWaiting();
    }
}
