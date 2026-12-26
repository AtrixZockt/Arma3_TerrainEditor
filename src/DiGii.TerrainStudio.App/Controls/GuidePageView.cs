using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using DiGii.TerrainStudio.App.Services;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>Draws one page of the manual.</summary>
public sealed class GuidePageView : StackPanel
{
    public static readonly StyledProperty<GuidePage?> PageProperty = AvaloniaProperty.Register<GuidePageView, GuidePage?>(nameof(Page));
    public static readonly StyledProperty<KeyMap?> KeysProperty = AvaloniaProperty.Register<GuidePageView, KeyMap?>(nameof(Keys));
    /// <summary>Is lit up where it stands on the page.</summary>
    public static readonly StyledProperty<string?> SoughtProperty = AvaloniaProperty.Register<GuidePageView, string?>(nameof(Sought));

    private const double Size = 13.5, Line = 21;
    private static readonly IBrush Rule = new SolidColorBrush(Color.Parse("#232323")), Lit = new SolidColorBrush(Color.Parse("#7A5A20")),
        KeyBack = new SolidColorBrush(Color.Parse("#3A3A3A")), KeyEdge = new SolidColorBrush(Color.Parse("#555555")), CodeBack = new SolidColorBrush(Color.Parse("#232323"));

    public GuidePage? Page { get => GetValue(PageProperty); set => SetValue(PageProperty, value); }
    public KeyMap? Keys { get => GetValue(KeysProperty); set => SetValue(KeysProperty, value); }
    public string? Sought { get => GetValue(SoughtProperty); set => SetValue(SoughtProperty, value); }

    /// <summary>A link was clicked; with its target as it stands in the page.</summary>
    public event Action<string>? LinkClicked;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PageProperty || change.Property == KeysProperty || change.Property == SoughtProperty) Build();
    }

    private void Build()
    {
        Children.Clear();
        if (Page is not { } page) return;
        var title = Words([new GuideText(page.Title)], 22, 30);
        title.Classes.Add("strong");
        title.Margin = new(0, 0, 0, 8);
        Children.Add(title);
        foreach (var block in page.Blocks) Children.Add(Draw(block));
    }

    private Control Draw(GuideBlock block)
    {
        switch (block)
        {
            case GuideHeading h:
                var heading = Words(h.Text, h.Level == 2 ? 15 : Size, Line);
                heading.Classes.Add("strong");
                heading.Margin = new(0, 14, 0, 4);
                return heading;
            case GuideParagraph p:
                var text = Words(p.Text);
                text.Margin = new(0, 0, 0, 8);
                return text;
            case GuideList l:
                return List(l);
            case GuideTable t:
                return Table(t);
            case GuidePicture p:
                return Picture(p);
            default:
                throw new ArgumentOutOfRangeException(nameof(block));
        }
    }

    private StackPanel List(GuideList list)
    {
        var rows = new StackPanel { Margin = new(0, 0, 0, 8), Spacing = 2 };
        for (int i = 0; i < list.Items.Count; i++)
        {
            var body = new StackPanel();
            foreach (var part in list.Items[i])
            {
                var c = Draw(part);
                c.Margin = default;
                body.Children.Add(c);
            }
            Grid.SetColumn(body, 1);
            var mark = new TextBlock { Text = list.Numbered ? $"{i + 1}." : "•", FontSize = Size, LineHeight = Line, Classes = { "muted" } };
            rows.Children.Add(new Grid { ColumnDefinitions = new(list.Numbered ? "24,*" : "16,*"), Children = { mark, body } });
        }
        return rows;
    }

    private Grid Table(GuideTable table)
    {
        int columns = table.Rows.Max(r => r.Count);
        var grid = new Grid { Margin = new(0, 2, 0, 12) };
        for (int c = 0; c < columns; c++)
        {
            // Short columns take what they need, the others share the rest by how much stands in them.
            int longest = table.Rows.Skip(1).Max(r => c < r.Count ? r[c].Sum(Length) : 0);
            grid.ColumnDefinitions.Add(new ColumnDefinition(longest > 24 || c == columns - 1 ? new GridLength(Math.Clamp(longest, 12, 60), GridUnitType.Star) : GridLength.Auto));
        }
        for (int r = 0; r < table.Rows.Count; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var rule = new Border { BorderBrush = Rule, BorderThickness = new(0, 0, 0, 1) };
            Grid.SetRow(rule, r);
            Grid.SetColumnSpan(rule, columns);
            grid.Children.Add(rule);
            for (int c = 0; c < table.Rows[r].Count; c++)
            {
                var cell = Words(table.Rows[r][c]);
                cell.Margin = new(0, 4, 20, 4);
                if (r == 0) cell.Classes.Add("muted");
                Grid.SetRow(cell, r);
                Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        }
        return grid;
    }

    private static int Length(GuideInline part) => part switch { GuideText t => t.Text.Length, GuideKey k => k.Name.Length + 2, GuideLink l => l.Text.Length, _ => 0 };

    private static Border Picture(GuidePicture picture)
    {
        using var file = AssetLoader.Open(Guide.PictureAt(picture.File));
        var image = new Image { Source = new Bitmap(file), Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, MaxHeight = 440 };
        AutomationProperties.SetName(image, picture.Description);
        return new Border { Child = image, CornerRadius = new(3), ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 4, 0, 14) };
    }

    private TextBlock Words(IReadOnlyList<GuideInline> parts, double size = Size, double line = Line)
    {
        var text = new TextBlock { FontSize = size, LineHeight = line, TextWrapping = TextWrapping.Wrap, Inlines = [] };
        foreach (var part in parts)
        {
            switch (part)
            {
                case GuideText t:
                    AddLit(text.Inlines, t);
                    break;
                case GuideKey k:
                    text.Inlines.Add(In(Key(GuideKeys.Shown(k.Name, Keys ?? KeyMap.Default)), 13.5));
                    break;
                case GuideLink l:
                    var link = new Button { Classes = { "link" }, Content = l.Text, FontSize = size, MinHeight = 0, Tag = l.Target };
                    link.Click += (_, _) => LinkClicked?.Invoke(l.Target);
                    text.Inlines.Add(In(link, 15));
                    break;
            }
        }
        return text;
    }

    /// <summary>A control within the text; its writing stands on the same line as the words.</summary>
    private static InlineUIContainer In(Control control, double baseline)
    {
        TextBlock.SetBaselineOffset(control, baseline);
        return new InlineUIContainer(control);
    }

    private static Border Key(string name) => new()
    {
        Background = KeyBack, BorderBrush = KeyEdge, BorderThickness = new(1), CornerRadius = new(3), Padding = new(5, 0), Height = 18, Margin = new(1, 0),
        Child = new TextBlock { Text = name, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Classes = { "key" } },
    };

    /// <summary>The words, those looked for on a brown ground.</summary>
    private void AddLit(InlineCollection to, GuideText part)
    {
        int at = 0;
        if (Sought is { Length: > 1 } sought)
            for (int hit; (hit = part.Text.IndexOf(sought, at, StringComparison.CurrentCultureIgnoreCase)) >= 0; at = hit + sought.Length)
            {
                if (hit > at) to.Add(Run(part.Text[at..hit], part, null));
                to.Add(Run(part.Text[hit..(hit + sought.Length)], part, Lit));
            }
        if (at < part.Text.Length) to.Add(Run(part.Text[at..], part, null));
    }

    private static Run Run(string words, GuideText like, IBrush? ground)
    {
        var run = new Run(words);
        if (like.Bold) run.FontWeight = FontWeight.SemiBold;
        if (like.Bold) run.Foreground = new SolidColorBrush(Color.Parse("#F0F0F0"));
        if (like.Italic) run.FontStyle = FontStyle.Italic;
        if (like.Code) (run.FontFamily, run.FontSize) = (new FontFamily("Consolas"), 12.5);
        if (like.Code || ground is not null) run.Background = ground ?? CodeBack;
        return run;
    }
}
