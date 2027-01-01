using System.Numerics;

namespace DiGii.TerrainStudio.Rendering;

/// <summary>The light in the 3D view: from where the sun shines, and how bright and in which colour.</summary>
/// <param name="ToSun">Direction towards the sun, or at night the moon (Arma axes).</param>
/// <param name="Sun">Its light; 1 is the usual.</param>
/// <param name="Sky">The light from all around, which reaches the shade too; 1 is the usual.</param>
/// <param name="Air">The colour of the sky and of the haze.</param>
public sealed record DayLight(Vector3 ToSun, Vector3 Sun, Vector3 Sky, Vector3 Air)
{
    /// <summary>The light to work in: a high sun in the south-west that never moves.</summary>
    public static DayLight Usual { get; } = new(Vector3.Normalize(new Vector3(-0.45f, 0.75f, -0.35f)), Vector3.One, Vector3.One, new(0.60f, 0.70f, 0.80f));

    private static readonly Vector3 ToMoon = Vector3.Normalize(new(0.35f, 0.8f, 0.3f));

    // Colours by how high the sun stands, in degrees.
    private static readonly (float At, Vector3 Sun, Vector3 Sky, Vector3 Air)[] Heights =
    [
        (-12, new(0.30f, 0.37f, 0.52f), new(0.48f, 0.58f, 0.86f), new(0.09f, 0.12f, 0.20f)),
        (-6, new(0), new(1.05f, 1.10f, 1.42f), new(0.22f, 0.27f, 0.40f)),
        (-1, new(0), new(1.30f, 1.24f, 1.40f), new(0.50f, 0.46f, 0.50f)),
        (3, new(0.95f, 0.55f, 0.28f), new(1.12f, 1.06f, 1.14f), new(0.68f, 0.58f, 0.53f)),
        (10, new(1.10f, 0.82f, 0.54f), new(1.05f, 1.03f, 1.08f), new(0.66f, 0.67f, 0.70f)),
        (25, new(1.05f, 0.96f, 0.84f), new(1.00f, 1.00f, 1.03f), new(0.61f, 0.70f, 0.79f)),
        (45, new(1.05f, 1.02f, 0.97f), new(1), new(0.60f, 0.70f, 0.80f)),
    ];

    /// <summary>The light at an hour of a day: the hour by the sun, which stands highest at 12.</summary>
    /// <param name="latitude">Degrees north; south is negative.</param>
    public static DayLight At(double hour, double latitude, int dayOfYear)
    {
        var sun = SunAt(hour, latitude, dayOfYear);
        float high = MathF.Asin(Math.Clamp(sun.Y, -1, 1)) * 180 / MathF.PI;
        int k = 1;
        while (k < Heights.Length - 1 && high > Heights[k].At) k++;
        var (a, b) = (Heights[k - 1], Heights[k]);
        float t = Math.Clamp((high - a.At) / (b.At - a.At), 0, 1);
        // The change to the moon falls into the time when neither of them shines.
        return new(high < -3 ? ToMoon : Vector3.Normalize(sun with { Y = MathF.Max(sun.Y, 0.02f) }), Vector3.Lerp(a.Sun, b.Sun, t), Vector3.Lerp(a.Sky, b.Sky, t), Vector3.Lerp(a.Air, b.Air, t));
    }

    /// <summary>When the sun comes up and goes down, in hours; both null when it does not that day.</summary>
    public static (double? Up, double? Down) SunTimes(double latitude, int dayOfYear)
    {
        double x = -Math.Tan(latitude * Math.PI / 180) * Math.Tan(Lean(dayOfYear));
        if (Math.Abs(x) >= 1) return (null, null);
        double half = Math.Acos(x) * 12 / Math.PI;
        return (12 - half, 12 + half);
    }

    private static double Lean(int dayOfYear) => 23.44 * Math.PI / 180 * Math.Sin(2 * Math.PI * (284 + dayOfYear) / 365);

    /// <summary>The direction to the sun, below the horizon too.</summary>
    public static Vector3 SunAt(double hour, double latitude, int dayOfYear)
    {
        double lean = Lean(dayOfYear), north = latitude * Math.PI / 180, turn = (hour - 12) * Math.PI / 12;
        var (sl, cl) = Math.SinCos(lean);
        var (sn, cn) = Math.SinCos(north);
        var (st, ct) = Math.SinCos(turn);
        return new((float)(-cl * st), (float)(sn * sl + cn * cl * ct), (float)(cn * sl - sn * cl * ct));
    }

    public void Apply(ViewSettings view) => (view.SunDirection, view.SunLight, view.SkyLight, view.SkyColor) = (ToSun, Sun, Sky, Air);
}
