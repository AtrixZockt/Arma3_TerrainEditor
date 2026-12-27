using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.VisualTree;

namespace DiGii.TerrainStudio.Tests;

/// <summary>
/// Writes the texts that do not fit where they stand into the file DTS_CUT_TEXTS, from every window the tests show.
/// Run once in English and once with DTS_LANGUAGE=de: what only the second one lists is too long in German.
/// </summary>
internal static class CutTexts
{
    private static readonly string? Out = Environment.GetEnvironmentVariable("DTS_CUT_TEXTS");
    private static readonly HashSet<string> Seen = [];
    private static readonly List<WeakReference<Window>> Windows = [];

    static CutTexts()
    {
        if (Out is { Length: > 0 }) Window.WindowOpenedEvent.AddClassHandler<Window>((w, _) => Windows.Add(new(w)));
    }

    public static void Look()
    {
        if (Out is not { Length: > 0 }) return;
        foreach (var known in Windows.ToArray())
        {
            if (!known.TryGetTarget(out var w) || !w.IsVisible) { Windows.Remove(known); continue; }
            foreach (var t in w.GetVisualDescendants().OfType<TextBlock>())
            {
                if (t.Text is not { Length: > 1 } text || !t.IsEffectivelyVisible || t.TextWrapping != TextWrapping.NoWrap || t.GetTransformedBounds() is not { } at || at.Clip.Height < 4) continue;
                using var whole = new TextLayout(text, new Typeface(t.FontFamily, t.FontStyle, t.FontWeight), t.FontSize, null);
                double room = Math.Min(at.Clip.Width, t.Bounds.Width) - t.Padding.Left - t.Padding.Right;
                if (whole.Width < room + 1) continue;
                var place = string.Join('<', t.GetVisualAncestors().OfType<Control>().Where(c => c.Name is { Length: > 0 } n && !n.StartsWith("PART_") || c is UserControl or Window).Take(2).Select(c => c.Name ?? c.GetType().Name));
                var line = $"{text.ReplaceLineEndings(" ")}\t{whole.Width:0} > {room:0}\t{place}";
                if (Seen.Add(text + place)) File.AppendAllText(Out, line + "\n");
            }
        }
    }
}
