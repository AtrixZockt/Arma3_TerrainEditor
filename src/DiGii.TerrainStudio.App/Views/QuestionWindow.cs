using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace DiGii.TerrainStudio.App.Views;

/// <summary>A small modal question in the studio's look: a message, perhaps a text field, and buttons.</summary>
public sealed class QuestionWindow : Window
{
    private readonly TextBox? input;
    private int answer = -1;

    private QuestionWindow(string title, string message, string[] buttons, int primary, string? text)
    {
        Title = title;
        Width = 420;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Bind(BackgroundProperty, this.GetResourceObservable("StudioPanelBrush"));

        var panel = new StackPanel { Margin = new Thickness(16, 14), Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
        if (text is not null)
        {
            input = new TextBox { Text = text };
            input.AttachedToVisualTree += (_, _) => { input.Focus(); input.SelectAll(); };
            panel.Children.Add(input);
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
        for (int i = 0; i < buttons.Length; i++)
        {
            int index = i;
            var b = new Button { Content = buttons[i], MinWidth = 76, MinHeight = 24, HorizontalContentAlignment = HorizontalAlignment.Center };
            if (i == primary) b.Classes.Add("primary");
            b.Click += (_, _) => { answer = index; Close(); };
            row.Children.Add(b);
        }
        panel.Children.Add(row);
        Content = panel;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { answer = primary; Close(); e.Handled = true; }
            else if (e.Key == Key.Escape) { answer = -1; Close(); e.Handled = true; }
        };
    }

    /// <summary>The index of the button pressed, or -1 (Escape, window closed).</summary>
    public static async Task<int> AskAsync(Window owner, string title, string message, string[] buttons, int primary)
    {
        var w = new QuestionWindow(title, message, buttons, primary, null);
        await w.ShowDialog(owner);
        return w.answer;
    }

    public static async Task<string?> AskTextAsync(Window owner, string title, string message, string initial)
    {
        var w = new QuestionWindow(title, message, ["OK", Tr("Cancel")], 0, initial);
        await w.ShowDialog(owner);
        return w.answer == 0 ? w.input!.Text : null;
    }
}
