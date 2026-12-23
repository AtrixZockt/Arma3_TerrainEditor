using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats.Arma;
using DiGii.TerrainStudio.Formats.Models;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Prefabs;

namespace DiGii.TerrainStudio.Formats.Compositions;

/// <summary>Why an object of a composition does not become one of the terrain.</summary>
public enum LeftOut
{
    No,
    /// <summary>Its model's file is not on the project drive, so it can be neither shown nor packed.</summary>
    NotOnDrive,
    /// <summary>No addon that can be read defines its class: the mod is not installed, or it is an encrypted DLC.</summary>
    Unknown,
    /// <summary>A vehicle, a weapon, an animal, an item lying about: a terrain has only things that stand still.</summary>
    Vehicle,
    /// <summary>Nothing to see: helpers, and what was hidden in the editor.</summary>
    Invisible,
    /// <summary>Left behind far away from everything else; on a terrain nobody would notice where it went.</summary>
    Stray,
}

/// <summary>
/// A mod or DLC the objects of a composition come from: the one that has the model, which is what a terrain needs. A mod can
/// define or change the class of an object without having its model, as ACE does with chairs and fuel pumps of CUP Terrains.
/// </summary>
/// <param name="Objects">How many of its objects are from it.</param>
/// <param name="OnDrive">Of these, how many have their model on the project drive.</param>
/// <param name="Installed">False when it is not on this computer, or cannot be read.</param>
/// <param name="ToAdd">Of these, how many could be used if their model were on the project drive.</param>
public sealed record CompositionNeed(string Name, ulong WorkshopId, bool IsGame, int Objects, int OnDrive, bool Installed, int ToAdd = 0);

/// <summary>What of a composition can become a prefab on this computer, and what it needs.</summary>
public sealed class CompositionReport
{
    private readonly (string? Model, LeftOut Why, ArmaMod? Source)[] objects;

    public Composition Composition { get; }
    public IReadOnlyList<CompositionNeed> Needs { get; }

    /// <summary>Classes nobody here defines, the most used first.</summary>
    public IReadOnlyList<(string Class, int Count)> UnknownClasses { get; }

    public int Usable => Count(LeftOut.No);
    public int Count(LeftOut why) => objects.Count(o => o.Why == why);

    /// <param name="onDrive">Whether a model's file is on the project drive.</param>
    public CompositionReport(Composition composition, GameClasses classes, Func<string, bool> onDrive)
    {
        Composition = composition;
        objects = new (string?, LeftOut, ArmaMod?)[composition.Objects.Count];
        var needs = new Dictionary<string, CompositionNeed>(StringComparer.OrdinalIgnoreCase);
        var unknown = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < objects.Length; i++)
        {
            var o = composition.Objects[i];
            var info = classes.Find(o.Class);
            bool there = info?.Model is { } m && onDrive(m);
            objects[i] = (info?.Model, o.Hidden ? LeftOut.Invisible
                : info is null ? LeftOut.Unknown
                : info.Kind == GameClassKind.Vehicle ? LeftOut.Vehicle
                : info.Kind == GameClassKind.Logic || info.Model is null ? LeftOut.Invisible
                : there ? LeftOut.No : LeftOut.NotOnDrive, null);
            var source = objects[i].Why is LeftOut.No or LeftOut.NotOnDrive ? classes.Locate(info!.Model!)?.Addon.Mod ?? info.Source : info?.Source;
            objects[i].Source = source;
            if (info is null) unknown[o.Class] = unknown.GetValueOrDefault(o.Class) + 1;
            var (name, id, game) = source is not null ? (source.Name, source.WorkshopId, source.IsGame) : (CreatorDlcs.OfClass(o.Class) ?? "", 0ul, false);
            if (name.Length == 0) continue;
            var n = needs.GetValueOrDefault(name) ?? new CompositionNeed(name, id, game, 0, 0, info is not null);
            needs[name] = n with { Objects = n.Objects + 1, OnDrive = n.OnDrive + (there ? 1 : 0), ToAdd = n.ToAdd + (objects[i].Why == LeftOut.NotOnDrive ? 1 : 0) };
        }
        LeaveStrays();
        Needs = needs.Values.OrderByDescending(n => n.IsGame).ThenByDescending(n => n.Objects).ToList();
        UnknownClasses = unknown.OrderByDescending(u => u.Value).ThenBy(u => u.Key, StringComparer.OrdinalIgnoreCase).Select(u => (u.Key, u.Value)).ToList();
    }

    /// <summary>
    /// Finds single objects that stand much further out than the group reaches. Of 142 compositions one had any: an ammunition
    /// box 1.3 km from its checkpoint. A long wall or a scattered set is none: most of its objects are spread as far.
    /// </summary>
    private void LeaveStrays()
    {
        const int enough = 10;
        const float farther = 6, atLeast = 100, mostOf = 0.05f;
        var used = Enumerable.Range(0, objects.Length).Where(i => objects[i].Why == LeftOut.No).ToList();
        if (used.Count < enough) return;
        Vector2 Place(int i) => new(Composition.Objects[i].Position.X, Composition.Objects[i].Position.Z);
        float Median(Func<Vector2, float> of) => used.Select(i => of(Place(i))).Order().ElementAt(used.Count / 2);
        var middle = new Vector2(Median(p => p.X), Median(p => p.Y));
        float reach = used.Select(i => Vector2.Distance(Place(i), middle)).Order().ElementAt(used.Count * 4 / 5);
        var strays = used.Where(i => Vector2.Distance(Place(i), middle) > MathF.Max(reach * farther, atLeast)).ToList();
        if (strays.Count > used.Count * mostOf && strays.Count > 1) return;
        foreach (int i in strays) objects[i].Why = LeftOut.Stray;
    }

    /// <summary>The models that would be used, each once.</summary>
    public IEnumerable<string> Models => objects.Where(o => o.Why == LeftOut.No).Select(o => o.Model!).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>The models that would be used as well if their files were on the project drive, each once.</summary>
    /// <param name="mod">Only those of this mod.</param>
    public IEnumerable<string> ModelsNotOnDrive(string? mod = null) =>
        objects.Where(o => o.Why == LeftOut.NotOnDrive && (mod is null || o.Source!.Name.Equals(mod, StringComparison.OrdinalIgnoreCase))).Select(o => o.Model!).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The composition as a prefab, of what can be used. Checked against compositions built on the game's own maps: the
    /// place in the file is the middle of the model's box, angles turn the other way round than Terrain Builder's about
    /// the two level axes, and the height over the ground is that of the model's zero point.
    /// </summary>
    /// <param name="center">The zero point offset (<see cref="ModelInfo.Center"/>) of a model; null when its file cannot be read.</param>
    /// <param name="workshopId">Where it came from, kept with the prefab; 0 for a composition of a profile.</param>
    public Prefab ToPrefab(Func<string, Vector3?> center, ulong workshopId = 0)
    {
        var used = new List<(CompositionObject Object, string Model, Vector3 Zero)>();
        const double degrees = 180 / Math.PI;
        for (int i = 0; i < objects.Length; i++)
        {
            if (objects[i] is not { Why: LeftOut.No, Model: { } model } || center(model) is not { } c) continue;
            var o = Composition.Objects[i];
            used.Add((o, model, Placement.ZeroPoint(ObjectRotation.Compose(o.Position, o.Angles.Y * degrees, -o.Angles.X * degrees, -o.Angles.Z * degrees, o.Scale), c)));
        }
        var prefab = new Prefab
        {
            Name = Composition.Name, Author = string.IsNullOrWhiteSpace(Composition.Author) ? null : Composition.Author, WorkshopId = workshopId == 0 ? null : workshopId, Composition = Composition.Name,
        };
        if (used.Count == 0) return prefab;
        var ground = BuiltOn.Of(used.Select(u => (new Vector2(u.Zero.X, u.Zero.Z), u.Zero.Y - u.Object.OverGround)).ToList());
        var middle = new Vector2(used.Min(u => u.Zero.X) + used.Max(u => u.Zero.X), used.Min(u => u.Zero.Z) + used.Max(u => u.Zero.Z)) / 2;
        float level = ground.At(middle);
        foreach (var (o, model, zero) in used)
        {
            var at = new Vector2(zero.X, zero.Z);
            prefab.Items.Add(new PrefabItem
            {
                Model = model, X = at.X - middle.X, Y = at.Y - middle.Y,
                Height = ground.Height(at, zero.Y, o.OverGround), Rise = zero.Y - level,
                Heading = (float)((o.Angles.Y * degrees % 360 + 360) % 360), Pitch = (float)(-o.Angles.X * degrees), Roll = (float)(-o.Angles.Z * degrees), Scale = o.Scale,
            });
        }
        return prefab;
    }

    /// <summary>
    /// The ground a composition was built on, which its file does not hold: worked out from the objects. Each tells the level
    /// of what it stands on, and that is the ground for most, but the top of another object for a sack on a pile.
    /// </summary>
    internal readonly struct BuiltOn
    {
        /// <summary>On uneven ground, metres from the fitted plane up to which something counts as standing on the ground.</summary>
        private const float Uneven = 0.75f;

        private readonly Vector2 slope;
        private readonly float level;
        public bool IsFlat { get; }

        private BuiltOn(float level, Vector2 slope, bool flat) => (this.level, this.slope, IsFlat) = (level, slope, flat);

        public float At(Vector2 p) => level + Vector2.Dot(slope, p);

        /// <summary>Height over the ground of a zero point; the file's own number (<paramref name="overGround"/>) counts from the top of what is under the object.</summary>
        public float Height(Vector2 p, float zero, float overGround)
        {
            float over = zero - At(p);
            return IsFlat || MathF.Abs(over - overGround) > Uneven ? over : overGround;
        }

        public static BuiltOn Of(IReadOnlyList<(Vector2 At, float Under)> stands)
        {
            // Flat, as on the empty map most are built on: the level most of them share.
            var levels = stands.Select(s => s.Under).Order().ToArray();
            int best = 0, from = 0, start = 0;
            for (int i = 0; i < levels.Length; i++)
            {
                while (levels[i] - levels[start] > 0.02f) start++;
                if (i - start + 1 > best) (best, from) = (i - start + 1, start);
            }
            float common = levels[from + best / 2];
            if (best >= Math.Max(2, levels.Length * 0.25f) || levels.Length < 4) return new BuiltOn(common, Vector2.Zero, true);

            // Else a slope: a plane through them, without those that stand far off it.
            var use = stands.ToList();
            var plane = new BuiltOn(levels[levels.Length / 2], Vector2.Zero, false);
            for (int round = 0; round < 8; round++)
            {
                if (Fit(use) is not { } fit) break;
                plane = fit;
                float off = use.Select(s => MathF.Abs(s.Under - fit.At(s.At))).Order().ElementAt(use.Count / 2);
                var keep = stands.Where(s => MathF.Abs(s.Under - fit.At(s.At)) <= MathF.Max(0.3f, off * 2.5f)).ToList();
                if (keep.Count < 4 || keep.Count == use.Count) break;
                use = keep;
            }
            return plane;
        }

        private static BuiltOn? Fit(List<(Vector2 At, float Under)> s)
        {
            Vector2 m = Vector2.Zero;
            double h = 0;
            foreach (var (at, under) in s) { m += at; h += under; }
            m /= s.Count;
            h /= s.Count;
            double xx = 0, xy = 0, yy = 0, xh = 0, yh = 0;
            foreach (var (at, under) in s)
            {
                double x = at.X - m.X, y = at.Y - m.Y, d = under - h;
                xx += x * x; xy += x * y; yy += y * y; xh += x * d; yh += y * d;
            }
            double det = xx * yy - xy * xy;
            if (det < 1e-3 * (xx + yy) * (xx + yy) + 1e-9) return null; // all in a line
            var slope = new Vector2((float)((xh * yy - yh * xy) / det), (float)((yh * xx - xh * xy) / det));
            return new BuiltOn((float)h - Vector2.Dot(slope, m), slope, false);
        }
    }
}
