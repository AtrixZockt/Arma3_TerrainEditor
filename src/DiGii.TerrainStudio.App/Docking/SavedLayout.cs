using System.Text.Json.Serialization;

namespace DiGii.TerrainStudio.App.Docking;

/// <summary>How the panels lie in the window, as it is kept in the settings: names only, no panels.</summary>
public sealed class PanelLayout
{
    public LayoutNode Main { get; set; } = new();
    public List<LayoutWindow> Windows { get; set; } = [];
}

/// <summary>A part of the window: others side by side, or tabs.</summary>
public sealed class LayoutNode
{
    [JsonConverter(typeof(JsonStringEnumConverter<LayoutKind>))]
    public LayoutKind Kind { get; set; }
    public string? Id { get; set; }

    /// <summary>Its share of the row or column it is in; 0 when it takes what is left.</summary>
    public double Share { get; set; }

    /// <summary>For rows and columns.</summary>
    public List<LayoutNode>? Parts { get; set; }

    /// <summary>For tabs: the ids of the panels or views, also of those that come only with their tool.</summary>
    public List<string>? Tabs { get; set; }
    public string? Front { get; set; }

    /// <summary>The edge panels are docked at.</summary>
    public string? Side { get; set; }

    public IEnumerable<LayoutNode> All() => (Parts ?? []).SelectMany(p => p.All()).Prepend(this);
}

public enum LayoutKind { Row, Column, Panels, Views }

/// <summary>Panels in a window of their own.</summary>
public sealed class LayoutWindow
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public LayoutNode Main { get; set; } = new();
}

/// <summary>A layout saved under a name.</summary>
public sealed record NamedLayout(string Name, PanelLayout Layout);
