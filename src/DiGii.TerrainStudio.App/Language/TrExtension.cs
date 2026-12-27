using Avalonia.Metadata;

[assembly: XmlnsDefinition("https://github.com/avaloniaui", "DiGii.TerrainStudio.App.Language")]

namespace DiGii.TerrainStudio.App.Language;

/// <summary>A text in the language of the program, for the windows: <c>Header="{Tr 'Open…'}"</c>. See <see cref="Texts"/>.</summary>
public sealed class TrExtension(string text)
{
    public string ProvideValue() => Tr(text);
}
