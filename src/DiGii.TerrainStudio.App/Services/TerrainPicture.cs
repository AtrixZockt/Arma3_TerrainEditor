using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using DiGii.TerrainStudio.Formats.Images;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using SkiaSharp;

namespace DiGii.TerrainStudio.App.Services;

public enum PictureGround { Heights, Grey, Shade, Slope, Satellite }

public enum PictureType { Png, Jpg, Tif }

/// <summary>What a picture of the terrain shows and how it is saved; kept for the next one.</summary>
public sealed record TerrainPictureSettings
{
    public PictureGround Ground { get; init; }

    /// <summary>How strong light and shade are, 0 to 1.</summary>
    public float Shade { get; init; } = 0.7f;

    /// <summary>Where the light comes from, in degrees clockwise from the north.</summary>
    public int Light { get; init; } = 315;
    public bool Contours { get; init; } = true;
    public int ContourStep { get; init; } = 20;

    /// <summary>The sea in one blue instead of by its depth.</summary>
    public bool PlainSea { get; init; }
    public bool Roads { get; init; }
    public bool Names { get; init; }
    public bool Legend { get; init; } = true;

    /// <summary>Pixels of the longer side.</summary>
    public int Pixels { get; init; } = 4096;
    public PictureType Type { get; init; }

    public TerrainPictureSettings Clamped() => this with
    {
        Ground = Enum.IsDefined(Ground) ? Ground : default, Type = Enum.IsDefined(Type) ? Type : default, Shade = float.IsFinite(Shade) ? Math.Clamp(Shade, 0, 1) : 0.7f,
        Light = Light is 45 or 135 or 225 ? Light : 315, ContourStep = ContourStep is 10 or 50 ? ContourStep : 20, Pixels = Pixels is 2048 or 8192 ? Pixels : 4096,
    };
}

/// <summary>A part of a terrain in metres from its south-west corner.</summary>
public readonly record struct PicturePart(float West, float South, float Width, float Height)
{
    public float North => South + Height;

    /// <summary>The size in pixels when the longer side has so many.</summary>
    public (int Width, int Height, float Metres) At(int pixels)
    {
        float metres = MathF.Max(Width, Height) / pixels;
        return (Math.Max(1, (int)MathF.Round(Width / metres)), Math.Max(1, (int)MathF.Round(Height / metres)), metres);
    }
}

/// <summary>B, G, R, A rows, north on top.</summary>
public sealed record DrawnPicture(byte[] Pixels, int Width, int Height);

/// <summary>Draws a terrain from above as a map, without the graphics card, at any size. Lines and text grow with it, so a small one shows how a large one will look.</summary>
public static class TerrainPicture
{
    /// <summary>The longer side at which a line is one pixel wide.</summary>
    private const float Design = 1024;
    private const float Raised = 1.5f; // slopes are drawn steeper than they are, or hills would hardly show
    private static readonly Vector3 OneBlue = new(0.66f, 0.79f, 0.86f), LineInk = new(0.24f, 0.17f, 0.10f), LineOnPhoto = new(0.94f, 0.88f, 0.76f);

    public static DrawnPicture Draw(TerrainWorld world, SatelliteTextures? satellite, TerrainPictureSettings s, PicturePart part, int pixels, CancellationToken cancel = default)
    {
        var (w, h, metres) = part.At(pixels);
        var px = new byte[checked(w * h * 4)];
        Ground(px, w, h, metres, world.Heights, satellite, s, part, pixels / Design, cancel);
        if (s.Ground != PictureGround.Grey && (s.Roads || s.Names || s.Legend))
        {
            var pin = GCHandle.Alloc(px, GCHandleType.Pinned);
            try
            {
                using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque), pin.AddrOfPinnedObject(), w * 4);
                var sheet = new Sheet(surface.Canvas, part, metres, w, h, pixels / Design);
                if (s.Roads) Roads(sheet, world, s.Ground == PictureGround.Satellite);
                var taken = new List<SKRect>();
                if (s.Legend) Legend(sheet, world, s, taken);
                if (s.Names) Names(sheet, world, s.Ground == PictureGround.Satellite, taken);
                surface.Canvas.Flush();
            }
            finally { pin.Free(); }
        }
        cancel.ThrowIfCancellationRequested();
        return new(px, w, h);
    }

    /// <summary>The colours of the ground, light and shade, and contour lines.</summary>
    private static void Ground(byte[] px, int w, int h, float metres, HeightField hf, SatelliteTextures? satellite, TerrainPictureSettings s, PicturePart part, float scale, CancellationToken cancel)
    {
        var stops = StopsOf(s.Ground, hf);
        var sea = GroundStop.Heights(Math.Min(hf.MinHeight, -0.1f), hf.MaxHeight);
        var (low, span) = (hf.MinHeight, Math.Max(1e-6f, hf.MaxHeight - hf.MinHeight));
        var (sin, cos) = MathF.SinCos(s.Light * MathF.PI / 180);
        float up = MathF.Sqrt(0.5f); // the sun stands at 45°
        var sun = new Vector3(sin * up, up, cos * up);
        float d = MathF.Max(hf.CellSize, metres);
        var options = new ParallelOptions { CancellationToken = cancel };

        // In bands, so of a satellite picture only the tiles just needed are held unpacked.
        const int band = 512;
        for (int from = 0; from < h; from += band)
        {
            int rows = Math.Min(band, h - from);
            var photo = s.Ground == PictureGround.Satellite && satellite is not null
                ? SatellitePicture.Render(satellite, part.West, part.North - from * metres, metres, w, rows) : null;
            int first = from;
            Parallel.For(0, rows, options, r =>
            {
                int y = first + r;
                float z = part.North - (y + 0.5f) * metres;
                for (int x = 0; x < w; x++)
                {
                    float wx = part.West + (x + 0.5f) * metres, height = hf.Sample(wx, z);
                    Vector3 c;
                    if (s.Ground == PictureGround.Grey) c = new Vector3(Math.Clamp((height - low) / span, 0, 1));
                    else
                    {
                        var slope = new Vector2(hf.Sample(wx + d, z) - hf.Sample(wx - d, z), hf.Sample(wx, z + d) - hf.Sample(wx, z - d)) / (2 * d);
                        bool water = height < 0;
                        if (photo is not null) { int q = (r * w + x) * 4; c = new Vector3(photo[q], photo[q + 1], photo[q + 2]) / 255; }
                        else if (water) c = s.PlainSea ? OneBlue : GroundStop.ColourOf(sea, height);
                        else c = s.Ground switch
                        {
                            PictureGround.Heights => GroundStop.ColourOf(stops, height),
                            PictureGround.Slope => GroundStop.ColourOf(stops, MathF.Atan(slope.Length()) * 180 / MathF.PI),
                            _ => Vector3.One,
                        };
                        if (s.Shade > 0 && !(water && s.PlainSea && photo is null))
                        {
                            float lit = MathF.Max(0, Vector3.Dot(Vector3.Normalize(new(-slope.X * Raised, 1, -slope.Y * Raised)), sun)) / up;
                            // A satellite picture is dark already: level ground keeps its colour there and slopes in the sun get brighter.
                            c *= photo is not null ? 1 + s.Shade * (0.12f + 0.88f * lit - 1) : 1 - s.Shade * (1 - (0.12f + 0.86f * MathF.Min(1, lit * 0.92f)));
                        }
                        if (s.Contours && height > 0.5f) c = Vector3.Lerp(c, photo is null ? LineInk : LineOnPhoto, Line(height, slope.Length(), s.ContourStep, metres, scale));
                    }
                    int i = (y * w + x) * 4;
                    (px[i], px[i + 1], px[i + 2], px[i + 3]) = ((byte)Math.Clamp(c.Z * 255 + 0.5f, 0, 255), (byte)Math.Clamp(c.Y * 255 + 0.5f, 0, 255), (byte)Math.Clamp(c.X * 255 + 0.5f, 0, 255), 255);
                }
            });
        }
    }

    /// <summary>How much of a contour line covers a pixel. Every fifth is stronger; level ground at the height of a line has none.</summary>
    private static float Line(float height, float slope, float step, float metres, float scale)
    {
        float g = (height - 0.01f) / step, apart = MathF.Max(slope * metres * scale / step, 1e-6f); // lines in a pixel of the design
        int nearest = (int)MathF.Round(g);
        if (nearest < 1) return 0;
        bool strong = nearest % 5 == 0;
        float away = MathF.Abs(g - nearest) / apart;
        float cover = Math.Clamp(0.5f + ((strong ? 0.75f : 0.5f) - away) * MathF.Max(1, scale), 0, 1);
        // On cliffs the lines would run into each other: the thin ones go first.
        float room = Math.Clamp(strong ? (2.2f - apart) * 2 : (0.45f - apart) * 5, 0, 1);
        return cover * room * (strong ? 0.8f : 0.42f) * Math.Clamp((slope - 0.0006f) / 0.0024f, 0, 1);
    }

    /// <summary>What the colours of a ground stand for; empty when they stand for nothing.</summary>
    internal static IReadOnlyList<GroundStop> StopsOf(PictureGround ground, HeightField hf) => ground switch
    {
        PictureGround.Heights => GroundStop.Heights(hf.MinHeight, hf.MaxHeight), PictureGround.Slope => GroundStop.Slopes, _ => [],
    };

    // ---- What is drawn on top ----

    /// <param name="Scale">Pixels to one of the design.</param>
    private readonly record struct Sheet(SKCanvas Canvas, PicturePart Part, float Metres, int Width, int Height, float Scale)
    {
        public SKPoint At(float x, float z) => new((x - Part.West) / Metres, (Part.North - z) / Metres);
    }

    private static SKTypeface Face(SKFontStyleWeight weight = SKFontStyleWeight.Normal, SKFontStyleSlant slant = SKFontStyleSlant.Upright) =>
        SKTypeface.FromFamilyName("Segoe UI", weight, SKFontStyleWidth.Normal, slant) ?? SKTypeface.Default;

    private static void Roads(Sheet m, TerrainWorld world, bool photo)
    {
        using var pen = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeJoin = SKStrokeJoin.Round, StrokeCap = SKStrokeCap.Round, Color = SKColor.Parse(photo ? "#EFE2C4" : "#7A5A45") };
        foreach (var r in (world.Roads?.Roads ?? []).OrderByDescending(r => r.Type))
        {
            if (r.Points.Length < 2) continue;
            using var path = new SKPath();
            path.MoveTo(m.At(r.Points[0].X, r.Points[0].Y));
            foreach (var p in r.Points.AsSpan(1)) path.LineTo(m.At(p.X, p.Y));
            pen.StrokeWidth = MathF.Max((r.Type <= 5 ? 2.6f : 1.8f) * m.Scale, r.Width / m.Metres);
            m.Canvas.DrawPath(path, pen);
        }
    }

    private static void Names(Sheet m, TerrainWorld world, bool photo, List<SKRect> taken)
    {
        using SKTypeface plain = Face(), bold = Face(SKFontStyleWeight.SemiBold), italic = Face(slant: SKFontStyleSlant.Italic);
        using var halo = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeJoin = SKStrokeJoin.Round, StrokeWidth = 4 * m.Scale, Color = photo ? new SKColor(0, 0, 0, 160) : new SKColor(255, 255, 255, 190) };
        using var ink = new SKPaint { IsAntialias = true };
        foreach (var (p, rank) in world.Places.Where(p => p.Name.Length > 0).Select(p => (Place: p, Rank: MapMarks.RankOf(p.Type))).OrderBy(p => p.Rank))
        {
            var at = m.At(p.X, p.Z);
            if (at.X < 0 || at.Y < 0 || at.X > m.Width || at.Y > m.Height) continue;
            using var font = new SKFont(rank <= 2 ? bold : rank <= 5 ? italic : plain, (rank switch { 0 => 26, 1 => 21, _ => 18 }) * m.Scale);
            float wide = font.MeasureText(p.Name), high = font.Size, gap = 4 * m.Scale;
            // Whole on the picture, also at its edge.
            float left = Math.Clamp(at.X - wide / 2, gap, Math.Max(gap, m.Width - wide - gap)), top = Math.Clamp(at.Y - high / 2, gap, Math.Max(gap, m.Height - high * 1.3f));
            var room = new SKRect(left - gap, top, left + wide + gap, top + high * 1.2f);
            if (taken.Any(t => t.IntersectsWith(room))) continue;
            taken.Add(room);
            bool water = p.Type.Equals("NameMarine", StringComparison.OrdinalIgnoreCase);
            ink.Color = SKColor.Parse(photo ? water ? "#CFE6F5" : "#FFFFFF" : water ? "#123A5C" : "#1D1B18");
            m.Canvas.DrawText(p.Name, left, top + high * 0.92f, font, halo);
            m.Canvas.DrawText(p.Name, left, top + high * 0.92f, font, ink);
        }
    }

    /// <summary>A scale, and beside it what the colours mean when they mean something.</summary>
    private static void Legend(Sheet m, TerrainWorld world, TerrainPictureSettings s, List<SKRect> taken)
    {
        float u = m.Scale * 1.6f; // a unit is a pixel on the screen when the picture stands in the window
        using var face = Face();
        using var font = new SKFont(face, 11 * u);
        using var ink = new SKPaint { IsAntialias = true, Color = SKColor.Parse("#1D1B18") };
        using var pen = new SKPaint { IsAntialias = true, Color = ink.Color, Style = SKPaintStyle.Stroke, StrokeWidth = u };
        using var plate = new SKPaint { Color = new SKColor(255, 255, 255, 219) };
        float metres = MapMarks.BarFor(m.Metres, m.Width * 0.24f), bar = metres / m.Metres;
        string says = metres >= 1000 ? $"{metres / 1000:0} km" : $"{metres:0} m";

        var stops = StopsOf(s.Ground, world.Heights);
        if (s.Ground == PictureGround.Heights && s.PlainSea) stops = [.. stops.Where(p => p.Value >= 0)];
        float colours = 0;
        const float high = 104;
        List<(float Value, string Text)> labels = [];
        if (stops.Count > 1)
        {
            labels = MapMarks.LabelsOf(s.Ground == PictureGround.Slope ? GroundColour.Slope : GroundColour.Height, stops, high);
            colours = 12 * u + 7 * u + labels.Max(l => font.MeasureText(l.Text)) + 14 * u;
        }
        float width = 9 * u + colours + bar + 9 * u, height = (stops.Count > 1 ? high + 14 : 30) * u, gap = 10 * u;
        float left = stops.Count > 1 ? m.Width - gap - width : gap, top = m.Height - gap - height;
        var room = new SKRect(left, top, left + width, top + height);
        taken.Add(room);
        m.Canvas.DrawRect(room, plate);

        if (stops.Count > 1)
        {
            float low = stops[0].Value, span = stops[^1].Value - low, x = left + 9 * u, y = top + 7 * u;
            using var shader = SKShader.CreateLinearGradient(new(0, y + high * u), new(0, y),
                [.. stops.Select(p => new SKColor((byte)(p.Colour.X * 255), (byte)(p.Colour.Y * 255), (byte)(p.Colour.Z * 255)))], [.. stops.Select(p => (p.Value - low) / span)], SKShaderTileMode.Clamp);
            using var fill = new SKPaint { Shader = shader };
            m.Canvas.DrawRect(x, y, 12 * u, high * u, fill);
            foreach (var (value, text) in labels)
                m.Canvas.DrawText(text, x + 19 * u, Math.Clamp(y + high * u * (1 - (value - low) / span) + 4 * u, y + 8 * u, y + high * u), font, ink);
        }
        float line = room.Bottom - 8 * u, start = left + 9 * u + colours;
        m.Canvas.DrawText(says, start, line - 6 * u, font, ink);
        m.Canvas.DrawPoints(SKPointMode.Polygon, [new(start, line - 3 * u), new(start, line), new(start + bar, line), new(start + bar, line - 3 * u)], pen);
    }

    // ---- Files ----

    public static string Extension(PictureType type) => type switch { PictureType.Jpg => ".jpg", PictureType.Tif => ".tif", _ => ".png" };

    /// <summary>Draws the picture and saves it; heights in grey get 16 bits. A file already there is replaced once the new one is complete.</summary>
    public static void Save(string path, TerrainWorld world, SatelliteTextures? satellite, TerrainPictureSettings s, PicturePart part)
    {
        var (w, h, metres) = part.At(s.Pixels);
        double west = world.Mapframe.Easting + part.West, north = world.Mapframe.Northing + part.North;
        var half = path + ".saving";
        try
        {
            if (s.Ground == PictureGround.Grey)
            {
                var hf = world.Heights;
                float low = hf.MinHeight, span = Math.Max(1e-6f, hf.MaxHeight - low);
                var grey = new ushort[w * h];
                Parallel.For(0, h, y =>
                {
                    for (int x = 0; x < w; x++)
                        grey[x + y * w] = (ushort)MathF.Round(Math.Clamp((hf.Sample(part.West + (x + 0.5f) * metres, part.North - (y + 0.5f) * metres) - low) / span, 0, 1) * ushort.MaxValue);
                });
                if (s.Type == PictureType.Tif) TiffPicture.WriteGray16(half, grey, w, h, west, north, metres);
                else PngWriter.WriteGray16(half, grey, w, h);
            }
            else
            {
                var px = Draw(world, satellite, s, part, s.Pixels).Pixels;
                void Row(int y, byte[] row)
                {
                    for (int x = 0, i = y * w * 4; x < w; x++, i += 4) (row[x * 3], row[x * 3 + 1], row[x * 3 + 2]) = (px[i + 2], px[i + 1], px[i]);
                }
                switch (s.Type)
                {
                    case PictureType.Tif: TiffPicture.WriteRgb(half, w, h, west, north, metres, Row); break;
                    case PictureType.Jpg:
                        var pin = GCHandle.Alloc(px, GCHandleType.Pinned);
                        try
                        {
                            using var map = new SKPixmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque), pin.AddrOfPinnedObject(), w * 4);
                            using var file = File.Create(half);
                            if (!map.Encode(file, SKEncodedImageFormat.Jpeg, 93)) throw new IOException(Tr("The file cannot be written."));
                        }
                        finally { pin.Free(); }
                        break;
                    default: PngWriter.WriteRgb(half, w, h, Row); break;
                }
            }
            File.Move(half, path, overwrite: true);
        }
        catch { File.Delete(half); throw; }
    }
}
