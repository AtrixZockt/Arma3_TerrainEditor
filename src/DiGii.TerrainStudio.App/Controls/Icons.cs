using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>The line icons of the editor, on a 16 × 16 grid.</summary>
public static class Icons
{
    public static Geometry Play { get; } = Geometry.Parse("M5 3.500l6 4.500-6 4.500z");
    public static Geometry Running { get; } = Geometry.Parse("M8 3a5 5 0 1 0 5 5");
    public static Geometry Waiting { get; } = Geometry.Parse("M4 8v.010M8 8v.010M12 8v.010");
    public static Geometry Cross { get; } = Geometry.Parse("M4 4l8 8M12 4l-8 8");
    public static Geometry Select { get; } = Geometry.Parse("M4 2l8.500 7.200-3.900.5 2.100 4-1.900.9-1.900-4L4 13z");
    public static Geometry SelectBox { get; } = Geometry.Parse("M2.500 5V2.500H5M7 2.500h2M11 2.500h2.500V5M13.500 7v2M13.500 11v2.500H11M9 13.500H7M5 13.500H2.500V11M2.500 9V7");
    public static Geometry Lasso { get; } = Geometry.Parse("M8 2.500c3.300 0 6 1.700 6 3.900s-2.700 3.900-6 3.900-6-1.700-6-3.900 2.700-3.900 6-3.900zM4.500 9.600c-1.200.6-1.300 2.100 0 2.400s1.500 1 .7 2");
    public static Geometry Move { get; } = Geometry.Parse("M8 1.500v13M1.500 8h13M6.300 3.300L8 1.500l1.700 1.800M6.300 12.700L8 14.500l1.700-1.800M3.300 6.300L1.500 8l1.800 1.700M12.700 6.300L14.500 8l-1.800 1.700");
    public static Geometry Rotate { get; } = Geometry.Parse("M13 8a5 5 0 1 1-1.600-3.700M13 2.200v2.800h-2.800");
    public static Geometry Scale { get; } = Geometry.Parse("M2.500 9.500v4h4M13.500 6.500v-4h-4M3 13L13 3");
    public static Geometry Brush { get; } = Geometry.Parse("M13.500 2.500L7.500 9M7.500 9.200c-2-.9-3.700.2-3.800 1.900-.1 1.400-.9 1.900-1.700 2.100 2 1.200 5.800.6 6.200-1.900.2-.9 0-1.600-.7-2.100z");
    public static Geometry Zone { get; } = Geometry.Parse("M4 5.200L9.200 3.300M10.800 4l2 3.200M12.500 9L11 11.800M9 12.600l-5-.9M2.900 6.500v4M2 4.500h2v2H2zM9 2h2v2H9zM12 7h2v2h-2zM9.500 11.700h2v2h-2zM2 10.500h2v2H2z");
    public static Geometry Line { get; } = Geometry.Parse("M3.800 11L6.300 6.800M7.700 6.500l2.200 2.300M11.200 8.300l1.700-3.600M2 11h2.500v2.500H2zM5.800 4.300h2.500v2.500H5.800zM9.300 8.500h2.500V11H9.300zM12 2.200h2.500v2.500H12z");
    public static Geometry Clearing { get; } = Geometry.Parse("M8 3.5c3.600 0 6 2 6 4.500s-2.400 4.500-6 4.500-6-2-6-4.500 2.400-4.500 6-4.500zM5.800 8h4.400");
    public static Geometry Photo { get; } = Geometry.Parse("M2 3h12v10H2zM2 11l3.500-4 3 3 2-2 3.500 3.500");
    public static Geometry House { get; } = Geometry.Parse("M2.500 8L8 3l5.500 5M4 7v6h8V7");
    public static Geometry Water { get; } = Geometry.Parse("M1.500 6c1.600-1.600 2.700-1.600 4.300 0s2.700 1.600 4.300 0 2.700-1.600 4.400 0M1.500 10.500c1.600-1.600 2.700-1.600 4.300 0s2.700 1.600 4.300 0 2.700-1.600 4.400 0");
    public static Geometry Road { get; } = Geometry.Parse("M5.500 2L3 14M10.500 2L13 14M8 2.500v2M8 7v2M8 11.500v2");
    public static Geometry Grid { get; } = Geometry.Parse("M2 2h12v12H2zM6 2v12M10 2v12M2 6h12M2 10h12");
    public static Geometry Hill { get; } = Geometry.Parse("M1.500 12.500L6 4.500l3 5 1.800-2.500 3.700 5.500z");
    public static Geometry Ground { get; } = Geometry.Parse("M2 5.500L8 2.500l6 3-6 3zM2 8.500l6 3 6-3M2 11l6 3 6-3");
    public static Geometry Surfaces { get; } = Geometry.Parse("M5 2.500h6v5H5zM1.500 7.500h13M3.500 7.500v6M12.500 7.500v6");
    public static Geometry Ends { get; } = Geometry.Parse("M1.500 5.500H7v5H1.500zM9 5.500h5.500v5H9zM8 2.500v11");
    public static Geometry Magnet { get; } = Geometry.Parse("M4 2.500v5.500a4 4 0 0 0 8 0V2.500H9.500V8a1.500 1.500 0 0 1-3 0V2.500zM4 5h2.500M9.500 5H12");
    public static Geometry Folder { get; } = Geometry.Parse("M2 4h4.500L8 5.500h6V13H2z");
    public static Geometry Prefab { get; } = Geometry.Parse("M2.5 2.5h4.500v4.500H2.500zM9 2.500h4.500v4.500H9zM2.500 9h4.500v4.500H2.500zM9 9h4.500v4.500H9z");
    public static Geometry ArrowRight { get; } = Geometry.Parse("M2.500 8h11M9.500 4l4 4-4 4");
    public static Geometry Star { get; } = Geometry.Parse("M8 2.500l1.700 3.500 3.800.5-2.800 2.700.7 3.800L8 11.200 4.600 13l.7-3.800L2.500 6.500 6.300 6z");
    public static Geometry Erase { get; } = Geometry.Parse("M6 13.500l-3.500-3.500L9 3.500 13 7.500l-6 6zM6 6.500l4 4M6 13.500h7.500");
    public static Geometry Auto { get; } = Geometry.Parse("M9 1.500L3.500 9H8l-1 5.500L12.500 7H8z");
    public static Geometry Down { get; } = Geometry.Parse("M4 6l4 4 4-4");
    public static Geometry Up { get; } = Geometry.Parse("M4 10l4-4 4 4");
    public static Geometry Person { get; } = Geometry.Parse("M8 2.500a2.500 2.500 0 1 1 0 5 2.500 2.500 0 0 1 0-5zM3 13.500c0-2.800 2-4.500 5-4.500s5 1.700 5 4.500");
    public static Geometry Cloud { get; } = Geometry.Parse("M4.500 12.500a2.750 2.750 0 0 1-.3-5.480 4 4 0 0 1 7.700.9 2.350 2.350 0 0 1-.4 4.580z");
    public static Geometry Layers { get; } = Geometry.Parse("M8 2.500l5.500 2.750L8 8 2.500 5.250zM2.500 8L8 10.750 13.500 8M2.500 10.750L8 13.500l5.500-2.750");
    public static Geometry OpenPage { get; } = Geometry.Parse("M9 3h4v4M13 3L7.500 8.500M11 9.500V13H3V5h3.500");
    public static Geometry AddToDrive { get; } = Geometry.Parse("M8 2.500v7M5 6.500l3 3 3-3M2.500 11v2.500h11V11");
    public static Geometry Copy { get; } = Geometry.Parse("M6 6h7.500v7.500H6zM10 6V2.500H2.500V10H6");
    public static Geometry Right { get; } = Geometry.Parse("M6 4l4 4-4 4");
    public static Geometry Left { get; } = Geometry.Parse("M10 4L6 8l4 4");
    public static Geometry Eye { get; } = Geometry.Parse("M1.500 8C3 5.200 5.300 3.800 8 3.800S13 5.200 14.500 8C13 10.800 10.700 12.200 8 12.200S3 10.800 1.500 8zM8 6.200a1.800 1.800 0 1 0 0 3.600 1.800 1.800 0 0 0 0-3.600z");
    public static Geometry List { get; } = Geometry.Parse("M2.500 4h1M6 4h7.500M2.500 8h1M6 8h7.500M2.500 12h1M6 12h7.500");
    public static Geometry Lock { get; } = Geometry.Parse("M4 7.500h8v6H4zM5.500 7.500V5a2.500 2.500 0 0 1 5 0v2.500");
    public static Geometry Undo { get; } = Geometry.Parse("M6 3L2.5 6.5 6 10M3 6.5h6.5a3.5 3.5 0 0 1 0 7H7");
    public static Geometry Redo { get; } = Geometry.Parse("M10 3l3.5 3.5L10 10M13 6.5H6.5a3.5 3.5 0 0 0 0 7H9");
    public static Geometry Plus { get; } = Geometry.Parse("M8 3v10M3 8h10");
    public static Geometry Close { get; } = Geometry.Parse("M4 4l8 8M12 4l-8 8");
    public static Geometry Check { get; } = Geometry.Parse("M3.5 8.5l3 3 6-7");
    public static Geometry Tick { get; } = Geometry.Parse("M2.5 8.5l3.5 3.5 7.5-8");
    public static Geometry Search { get; } = Geometry.Parse("M7 2.5a4.5 4.5 0 1 0 0 9 4.5 4.5 0 0 0 0-9zM10.3 10.3L14 14");
    public static Geometry Reset { get; } = Geometry.Parse("M3 8a5 5 0 1 0 1.6-3.7M3 2.2v2.8h2.8");
    public static Geometry More { get; } = Geometry.Parse("M4 8v.01M8 8v.01M12 8v.01");
    public static Geometry MoreVertical { get; } = Geometry.Parse("M8 4v.01M8 8v.01M8 12v.01");
    public static Geometry Box { get; } = Geometry.Parse("M2 5l6-3 6 3v6l-6 3-6-3zM2 5l6 3 6-3M8 8v6");
    public static Geometry Minimise { get; } = Geometry.Parse("M3 8.5h10");
    public static Geometry Maximise { get; } = Geometry.Parse("M3.5 3.5h9v9h-9z");
    public static Geometry Restore { get; } = Geometry.Parse("M3.5 5.5h7v7h-7zM5.5 5.5v-2h7v7h-2");
    public static Geometry WindowClose { get; } = Geometry.Parse("M3.5 3.5l9 9M12.500 3.500l-9 9");
    public static Geometry NewFile { get; } = Geometry.Parse("M4 2h5.500L12.500 5v9h-8.500zM9.500 2v3h3");
    public static Geometry OpenFolder { get; } = Geometry.Parse("M2 12.500V4h4L7.500 5.500H13V7M2 12.500L4 7h10.500l-2 5.500z");
    public static Geometry Save { get; } = Geometry.Parse("M2.500 2.500h9L13.500 4.500v9h-11zM5 2.500v3.500h5.500V2.500M5 13.500V9h6v4.500");
    public static Geometry Warning { get; } = Geometry.Parse("M8 2.500L14.500 13.500h-13zM8 6.500v3.500M8 11.800v.01");
    public static Geometry Info { get; } = Geometry.Parse("M8 2a6 6 0 1 0 0 12A6 6 0 0 0 8 2zM8 7.300v3.700M8 5v.01");
    public static Geometry Error { get; } = Geometry.Parse("M8 2a6 6 0 1 0 0 12A6 6 0 0 0 8 2zM5.800 5.800l4.400 4.400M10.200 5.800l-4.400 4.400");
    public static Geometry Raise { get; } = Geometry.Parse("M1.500 13.500c3.200 0 3.600-5 6.500-5s3.300 5 6.500 5M8 6.300V1.800M6 3.700l2-2 2 2");
    public static Geometry Smooth { get; } = Geometry.Parse("M1.500 5.500c1.700-3 3-3 4.300 0s2.700 3 4.400 0 2.700-3 4.300 0M1.500 11.500c4-1.600 9-1.600 13 0");
    public static Geometry Flatten { get; } = Geometry.Parse("M1.500 9.500h13M4 13h8M8 1.800v5M6 4.900l2 2 2-2");
    public static Geometry Ramp { get; } = Geometry.Parse("M1.500 13h13V4.500z");
    public static Geometry Roughen { get; } = Geometry.Parse("M1.500 12.500l2.500-5 2 3 3-7 2 5.500 1.500-2.500 2 6");
    public static Geometry Erode { get; } = Geometry.Parse("M4 1.800v2.400M8 1.800v2.400M12 1.800v2.400M1.500 7.500c3.300 0 3.300 6 6.500 6s3.200-6 6.500-6");
    public static Geometry Terrace { get; } = Geometry.Parse("M1.500 13.500H5V10h3.500V6.500H12V3h2.500");
    public static Geometry Contours { get; } = Geometry.Parse("M8 2.500c3.500 0 6 2 6 5.300s-2.700 5.700-6 5.700-6-2-6-5.300 2.500-5.700 6-5.700zM8.300 5.300c1.700 0 2.900 1 2.900 2.500S9.800 10.500 8 10.500 5 9.400 5 7.900s1.500-2.600 3.300-2.600z");
    public static Geometry Shapes { get; } = Geometry.Parse("M2.500 3h5v4.500h-5zM9.500 9h4v4.500h-4zM11.500 2.500a2.200 2.200 0 1 1-.01 0zM5 10a1.900 1.900 0 1 1-.01 0z");
    public static Geometry Name { get; } = Geometry.Parse("M3.500 13L8 3l4.500 10M5.200 9.500h5.600");
    public static Geometry Minus { get; } = Geometry.Parse("M3 8h10");
    public static Geometry FullScreen { get; } = Geometry.Parse("M9.500 6.500l4-4M10 2.500h3.500V6M6.500 9.500l-4 4M6 13.500H2.500V10");
    public static Geometry Whole { get; } = Geometry.Parse("M2.500 6v-3.500H6M10 2.500h3.500V6M13.500 10v3.500H10M6 13.500H2.500V10");
    public static Geometry Camera { get; } = Geometry.Parse("M8 8.500L5 2.500h6zM8 9.500a2 2 0 1 0 .01 0z");
    public static Geometry Stamp { get; } = Geometry.Parse("M6 9c.500-1.500-1-2.800-1-4.500a3 3 0 0 1 6 0C11 6.200 9.500 7.500 10 9h3v2.500H3V9zM3 14h10");
    public static Geometry Sun { get; } = Geometry.Parse("M8 5a3 3 0 1 1 0 6 3 3 0 0 1 0-6zM8 1v1.800M8 13.200V15M1 8h1.800M13.200 8H15M3.050 3.050l1.300 1.300M11.650 11.650l1.300 1.300M12.950 3.050l-1.300 1.300M4.350 11.650l-1.300 1.300");
    public static Geometry HalfSun { get; } = Geometry.Parse("M8 3a5 5 0 1 0 0 10A5 5 0 0 0 8 3zM8 3v10M9.500 5v6M11 6v4");
    public static Geometry Drop { get; } = Geometry.Parse("M8 2c2.300 3 4 5.200 4 7.300a4 4 0 0 1-8 0C4 7.200 5.700 5 8 2z");
    public static Geometry Blend { get; } = Geometry.Parse("M8 2v3c0 1.500-2 1.500-2 3s2 1.500 2 3v3M2 4h3M2 8h1.500M2 12h3M11 4h3M12.500 8H14M11 12h3");
    public static Geometry Bucket { get; } = Geometry.Parse("M7 2.500l6 6-5.500 5a1.500 1.500 0 0 1-2 0L2.500 10.500a1.500 1.500 0 0 1 0-2zM3 8.500h9.500M14 11v2");
    public static Geometry Along { get; } = Geometry.Parse("M6 14L7.200 2M10 14L8.800 2M3 14l1-4M13 14l-1-4M4.700 7l.5-2M11.300 7l-.5-2");
    public static Geometry Pen { get; } = Geometry.Parse("M3 13l.8-3L11 2.800l2.200 2.200L6 12.200zM9.500 4.300l2.200 2.200");
    public static Geometry Way { get; } = Geometry.Parse("M3 13.500a1.500 1.500 0 1 0-.01 0zM13 5a1.500 1.500 0 1 0-.01 0zM4.500 12h6a2 2 0 0 0 0-4h-5a2 2 0 0 1 0-4H11.500");
    public static Geometry Cut { get; } = Geometry.Parse("M4 4.500a1.500 1.500 0 1 0-.01 0zM4 14a1.500 1.500 0 1 0-.01 0zM5.200 4.800L13.500 11.500M5.200 11.300L13.500 4.500");
    public static Geometry Rules { get; } = Geometry.Parse("M2 4h7M12.500 4H14M2 8h2.500M8 8h6M2 12h6M11.500 12H14M11 2.500v3M6 6.500v3M10 10.500v3");
    public static Geometry Plant { get; } = Geometry.Parse("M8 14V7.500M8 10C8 6 5.500 4 2 3.500 2.300 7.500 4.500 10 8 10zM8 8.500c0-3 2-5.500 6-6 0 4-2.500 6-6 6zM3 14h10");
    public static Geometry Tiles { get; } = Geometry.Parse("M2 2h5v5H2zM9 2h5v5H9zM2 9h5v5H2zM9 9h5v5H9z");
    public static Geometry EyeOff { get; } = Geometry.Parse("M1.500 8C3 5.200 5.300 3.800 8 3.800S13 5.200 14.500 8C13 10.800 10.700 12.200 8 12.200S3 10.800 1.500 8zM3 13L13 3");
    public static Geometry PlaceName { get; } = Geometry.Parse("M2 3h12v7.500H9.800L8 13.500l-1.800-3H2zM5 6.800h6");
    public static Geometry Ruler { get; } = Geometry.Parse("M1.800 10.500L10.500 1.800l3.700 3.700-8.700 8.700zM4.300 8l1.500 1.500M6.500 5.800L8.700 8M8.700 3.600l1.500 1.500");
    public static Geometry Airfield { get; } = Geometry.Parse("M8 1.800c.7 0 1.100.8 1.100 1.700v2.900l5 3v1.400l-5-1.500v2.700l1.600 1.200v1L8 13.500l-2.700.7v-1L6.900 12V9.300l-5 1.500V9.400l5-3V3.500C6.900 2.600 7.300 1.800 8 1.800z");
    public static Geometry FlightPath { get; } = Geometry.Parse("M1.500 3.500L10 11M10 11L6.800 10.600M10 11L9.600 7.800M8 13.500h6.500");
    public static Geometry River { get; } = Geometry.Parse("M5.500 1.500c-2.500 3.300 3 4.500 1 7.500-1 1.500-3 2.500-3.500 5.500M10.500 1.500c-1.500 3.500 3 5 1.500 8.300-.8 1.700-2.500 2.700-2.800 4.700");
    public static Geometry Area { get; } = Geometry.Parse("M3.500 4.500L10 3l3.500 5.500-3 4.500-7-1.500zM5.500 7.500l3-1M6 10l4.500-1.500");
    public static Geometry Oval { get; } = Geometry.Parse("M8 4c3.600 0 6 1.800 6 4s-2.400 4-6 4-6-1.800-6-4 2.400-4 6-4z");
    public static Geometry Peak { get; } = Geometry.Parse("M1.500 13L6 5l3 4.500L10.500 7l4 6zM12.500 1.500v4M10.500 3.500h4");
    public static Geometry Windows { get; } = Geometry.Parse("M2 3h12v10H2zM6 3v10M6 9.500h8");
}

/// <summary>A filled map symbol with its colour: what a layer holds is seen without reading its name.</summary>
public sealed record MapSymbol(Geometry Shape, IBrush Colour)
{
    public static MapSymbol Conifer { get; } = new(Geometry.Parse("M8 1L12 7.500h-2l3 4.700H9V15H7v-2.800H3l3-4.700H4z"), new ImmutableSolidColorBrush(Color.Parse("#86a95f")));
    public static MapSymbol Bush { get; } = new(Geometry.Parse("M8 3.500a3 3 0 0 1 3 2.400A2.900 2.900 0 0 1 10.700 12H5.300A2.900 2.900 0 0 1 5 5.900a3 3 0 0 1 3-2.400z"), new ImmutableSolidColorBrush(Color.Parse("#a9bd74")));
    public static MapSymbol Rock { get; } = new(Geometry.Parse("M1.500 13L4.500 7l3 1.800L10.500 4.500 14.500 13z"), new ImmutableSolidColorBrush(Color.Parse("#aaa297")));
    public static MapSymbol House { get; } = new(Geometry.Parse("M2.500 13.500V7.200L8 3l5.500 4.200v6.300z"), new ImmutableSolidColorBrush(Color.Parse("#d08a70")));
    public static MapSymbol Pole { get; } = new(Geometry.Parse("M7.300 1.500h1.400v13H7.300zM3 3.500h10v1.300H3zM4.500 6.500h7v1.200h-7z"), new ImmutableSolidColorBrush(Color.Parse("#b7a6cf")));
    public static MapSymbol Plane { get; } = new(Geometry.Parse("M7.200 1.500h1.600V6l6 3.500V11l-6-2v3.500l2 1.500v1L8 14.300 5.200 15v-1l2-1.500V9l-6 2V9.500l6-3.500z"), new ImmutableSolidColorBrush(Color.Parse("#bdbdbd")));
    public static MapSymbol Tent { get; } = new(Geometry.Parse("M8 3l6.500 10.500H9.800L8 10l-1.800 3.500H1.500z"), new ImmutableSolidColorBrush(Color.Parse("#b5b27c")));
    public static MapSymbol Pier { get; } = new(Geometry.Parse("M1.500 5.500h13v2.200h-13zM3.500 7.700H5v5H3.500zM11 7.700h1.500v5H11z"), new ImmutableSolidColorBrush(Color.Parse("#7fb0cc")));
    public static MapSymbol Cross { get; } = new(Geometry.Parse("M7 2h2v3.500h3v2H9V14H7V7.500H4v-2h3z"), new ImmutableSolidColorBrush(Color.Parse("#bdbdbd")));
    public static MapSymbol Fuel { get; } = new(Geometry.Parse("M3 2.500h6.500v11H3zM10.500 5L13 7.200v5.300h-1.300V8l-1.200-1z"), new ImmutableSolidColorBrush(Color.Parse("#bdbdbd")));
    public static MapSymbol Layer { get; } = new(Geometry.Parse("M8 3l6 3-6 3-6-3zM2 8.800l6 3 6-3v1.600l-6 3-6-3z"), new ImmutableSolidColorBrush(Color.Parse("#a3a3a3")));
    public static MapSymbol Folder { get; } = new(Geometry.Parse("M1.500 3.500h5L8 5h6.500v8h-13z"), new ImmutableSolidColorBrush(Color.Parse("#9a9a9a")));
    public static MapSymbol Heights { get; } = new(Geometry.Parse("M1 13.500L6 5l3 4.500L11 7l4 6.500z"), new ImmutableSolidColorBrush(Color.Parse("#c9b27a")));
    public static MapSymbol Stack { get; } = new(Geometry.Parse("M8 2.500l6 2.800-6 2.800-6-2.800zM2 8l6 2.800L14 8v1.800l-6 2.800-6-2.800z"), new ImmutableSolidColorBrush(Color.Parse("#c9b27a")));
    public static MapSymbol Paint { get; } = new(Geometry.Parse("M8 2c2.300 3 4 5.200 4 7.300a4 4 0 0 1-8 0C4 7.200 5.700 5 8 2z"), new ImmutableSolidColorBrush(Color.Parse("#c9b27a")));
    public static MapSymbol Photo { get; } = new(Geometry.Parse("M2 3h12v10H2zM3.300 11.700h9.400L9.800 7.200 7.600 10 6 8.300z"), new ImmutableSolidColorBrush(Color.Parse("#7FA3BD")));
    public static MapSymbol Mask { get; } = new(Geometry.Parse("M2 2h5v5H2zM9 9h5v5H9zM9 2h5v5H9zM2 9h5v5H2z"), new ImmutableSolidColorBrush(Color.Parse("#c9b27a")));
    public static MapSymbol Road { get; } = new(Geometry.Parse("M4.800 2h2.400v12H2.200zM8.800 2h2.400l2.600 12H8.800z"), new ImmutableSolidColorBrush(Color.Parse("#c9c2b4")));
    public static MapSymbol Wall { get; } = new(Geometry.Parse("M1.500 4h4.500v3.500H1.500zM7 4h7.500v3.500H7zM1.500 8.500h7.500V12H1.500zM10 8.500h4.500V12H10z"), new ImmutableSolidColorBrush(Color.Parse("#B9B2A4")));
    public static MapSymbol Line { get; } = new(Geometry.Parse("M1.500 11.500L6 5.500l4 4 4-6.500 1 .7-5 8-4-4-3.400 4.600z"), new ImmutableSolidColorBrush(Color.Parse("#FF9D3C")));
    public static MapSymbol Prefab { get; } = new(Geometry.Parse("M8 1.5l5.500 3v6.500L8 14.500 2.500 11V4.500zM8 3l-3.800 2.100L8 7.200l3.800-2.100zM3.800 6.200v4.100l3.500 2.100V8.200zM12.200 6.200L8.700 8.200v4.200l3.500-2.100z"), new ImmutableSolidColorBrush(Color.Parse("#62bdf5")));
    public static MapSymbol Zone { get; } = new(Geometry.Parse("M3 5l6.500-2.500L13.500 8l-3 5L3 12z"), new ImmutableSolidColorBrush(Color.Parse("#ff9d3c")));
    public static MapSymbol Water { get; } = new(Geometry.Parse("M8 2c2.300 3 4 5.200 4 7.300a4 4 0 0 1-8 0C4 7.200 5.700 5 8 2z"), new ImmutableSolidColorBrush(Color.Parse("#5fb3d9")));
    public static MapSymbol Stream { get; } = new(Geometry.Parse("M6.500 1.500C4 4.500 9 6 7 9c-1 1.500-3 2.500-3.500 5.500h6c.3-2 2-3 2.800-4.700C13.800 6.500 9 5 10.500 1.500z"), new ImmutableSolidColorBrush(Color.Parse("#5fb3d9")));
    public static MapSymbol Glade { get; } = new(Geometry.Parse("M8 3.500c3.600 0 6 2 6 4.500s-2.400 4.500-6 4.500S2 10.500 2 8s2.400-4.500 6-4.500zm0 1.500C5.400 5 3.500 6.300 3.500 8S5.400 11 8 11s4.500-1.300 4.500-3S10.600 5 8 5z"), new ImmutableSolidColorBrush(Color.Parse("#dcdcdc")));
    public static MapSymbol Capital { get; } = new(Geometry.Parse("M8 1.500l1.900 4.200 4.600.5-3.400 3 1 4.500L8 11.400l-4.100 2.300 1-4.500-3.400-3 4.600-.5z"), new ImmutableSolidColorBrush(Color.Parse("#d9b36a")));
    public static MapSymbol City { get; } = new(Geometry.Parse("M2 13.500V7h4V2.500h5V6h3v7.500z"), new ImmutableSolidColorBrush(Color.Parse("#d08a70")));
    public static MapSymbol Pin { get; } = new(Geometry.Parse("M8 1.500a4.300 4.300 0 0 1 4.300 4.300C12.300 9 8 14.500 8 14.500S3.700 9 3.700 5.800A4.300 4.300 0 0 1 8 1.500zM8 4.200a1.600 1.600 0 1 0 0 3.200 1.600 1.600 0 0 0 0-3.200z"), new ImmutableSolidColorBrush(Color.Parse("#c2bba9")));
    public static MapSymbol Sea { get; } = new(Geometry.Parse("M1.500 5.500c2-2 3.500-2 5 0s3 2 4.500 0 2.500-1.500 3.500-.5v2c-1-1-2-1-3.500.5s-3 2-4.500 0-3-2-5 0zM1.500 10.500c2-2 3.500-2 5 0s3 2 4.500 0 2.500-1.500 3.500-.5v2c-1-1-2-1-3.500.5s-3 2-4.500 0-3-2-5 0z"), new ImmutableSolidColorBrush(Color.Parse("#7fb0cc")));
    public static MapSymbol View { get; } = new(Geometry.Parse("M8 3.500C4.500 3.500 2 6 1 8c1 2 3.500 4.500 7 4.500S14 10 15 8c-1-2-3.500-4.500-7-4.500zM8 5.500a2.500 2.500 0 1 1 0 5 2.500 2.500 0 0 1 0-5z"), new ImmutableSolidColorBrush(Color.Parse("#c97a72")));
    public static MapSymbol Names { get; } = new(Geometry.Parse("M2 3h12v7H9.500L8 13l-1.500-3H2z"), new ImmutableSolidColorBrush(Color.Parse("#c2bba9")));

    /// <summary>The symbol of a kind of place, by Arma's type.</summary>
    public static MapSymbol OfPlace(string type) => type.ToLowerInvariant() switch
    {
        "namecitycapital" => Capital,
        "namecity" => City,
        "namevillage" => House,
        "namemarine" => Sea,
        "airport" => Plane,
        "hill" => Heights,
        "viewpoint" => View,
        _ => Pin,
    };
}
