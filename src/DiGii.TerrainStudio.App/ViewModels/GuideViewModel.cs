using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>A line of the manual's contents: a page, or the name of a group of them.</summary>
public sealed record GuideEntry(string Title, GuidePage? Page)
{
    public bool IsPage => Page is not null;
    public bool IsGroup => Page is null;
}

/// <summary>Help › Manual.</summary>
public sealed partial class GuideViewModel : ObservableObject
{
    private readonly Guide guide;
    private readonly IFileDialogs? dialogs;

    public GuideViewModel(EditorSession session, IFileDialogs? dialogs, Guide? guide = null)
    {
        this.dialogs = dialogs;
        this.guide = guide ?? Guide.Load(Texts.Language);
        Session = session;
        page = this.guide.Pages[0];
        Contents = List();
    }

    /// <summary>For the keys as they are set.</summary>
    public EditorSession Session { get; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Selected), nameof(PreviousText), nameof(NextText), nameof(HasPrevious), nameof(HasNext))]
    private GuidePage page;

    [ObservableProperty] private string find = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Selected), nameof(FindsNothing))]
    private IReadOnlyList<GuideEntry> contents;

    public bool FindsNothing => Contents.Count == 0;

    partial void OnFindChanged(string value) => Contents = List();

    /// <summary>The pages that hold what is looked for, in their title or anywhere on them, with their groups.</summary>
    private List<GuideEntry> List()
    {
        var sought = Find.Trim();
        var list = new List<GuideEntry>();
        foreach (var group in guide.Pages.Where(p => p.Title.Contains(sought, StringComparison.CurrentCultureIgnoreCase) || p.Words.Contains(sought, StringComparison.CurrentCultureIgnoreCase)).GroupBy(p => p.Group))
        {
            list.Add(new(group.Key, null));
            list.AddRange(group.Select(p => new GuideEntry(p.Title, p)));
        }
        return list;
    }

    public GuideEntry? Selected
    {
        get => Contents.FirstOrDefault(e => e.Page == Page);
        set { if (value?.Page is { } p) Page = p; }
    }

    private GuidePage? Beside(int step) => guide.Pages.ElementAtOrDefault(guide.Pages.ToList().IndexOf(Page) + step);
    public bool HasPrevious => Beside(-1) is not null;
    public bool HasNext => Beside(1) is not null;
    public string PreviousText => "‹ " + Beside(-1)?.Title;
    public string NextText => Beside(1)?.Title + " ›";

    [RelayCommand] private void Previous() => Page = Beside(-1) ?? Page;
    [RelayCommand] private void Next() => Page = Beside(1) ?? Page;

    /// <summary>Goes to a page by its name or by a link, or opens a web page. What was looked for is forgotten if it is not there.</summary>
    [RelayCommand]
    public void Go(string target)
    {
        if (guide.Find(target) is not { } p) { dialogs?.OpenPage(target); return; }
        if (Contents.All(e => e.Page != p)) Find = "";
        Page = p;
    }

    /// <summary>The page about what the user is doing.</summary>
    public static string PageFor(EditorSession s, bool showsEditor) =>
        !showsEditor ? "first-terrain"
        : s.IsFill ? "filling-an-area"
        : s.IsRiver ? "rivers"
        : s.IsSelect && s.IsFinding ? "finding-and-selecting"
        : s.IsGround && s.IsPicture ? "satellite-picture"
        : s.IsGround && s.ShowsPlantPanel ? "plants"
        : s.Tool switch
        {
            EditTool.Brush => "object-brush",
            EditTool.Zone => "zones",
            EditTool.Line => "lines",
            EditTool.Names => "place-names",
            EditTool.Measure => "measuring",
            EditTool.Airfields => "airfields",
            EditTool.Sculpt => "shaping-the-ground",
            EditTool.Ground => "surfaces",
            EditTool.Roads => "roads",
            _ => "placing-and-moving",
        };
}
