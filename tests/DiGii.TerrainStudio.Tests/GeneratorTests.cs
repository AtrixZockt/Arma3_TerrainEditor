using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Terrain;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

public class GeneratorTests
{
    /// <summary>On request (DTS_TEST_SHOTS): pictures of generated terrains, with what is said about each.</summary>
    [Fact]
    public void Pictures_of_generated_terrains()
    {
        var folder = Environment.GetEnvironmentVariable("DTS_TEST_SHOTS");
        Assert.SkipUnless(folder is { Length: > 0 }, "only on request");
        var stop = TestContext.Current.CancellationToken;
        var made = new List<string>();
        var all = new (string Name, GeneratorSettings S)[]
        {
            ("island", new()), ("island2", new() { Seed = 5, Coast = 0.8f, Valleys = 0.8f, Mountains = 0.6f, Highest = 600, Flat = 0.2f }), ("flat", new() { Seed = 3, Flat = 0.7f, Mountains = 0.1f, Highest = 120, Valleys = 0.2f }),
            ("islands", new() { Kind = LandKind.Islands, Seed = 2, Land = 0.25f }), ("coast", new() { Kind = LandKind.Coast, Seed = 4, Land = 0.6f }), ("inland", new() { Kind = LandKind.Inland, Seed = 6 }),
        };
        foreach (var (name, s) in all)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var tiny = TerrainGenerator.Make(s, 256, 40, GeneratorDetail.Suggestion, cancel: stop).Heights;
            double tinyTime = clock.Elapsed.TotalSeconds;
            clock.Restart();
            var small = TerrainGenerator.Make(s, 512, 20, GeneratorDetail.Preview, cancel: stop).Heights;
            double quick = clock.Elapsed.TotalSeconds;
            clock.Restart();
            var h = TerrainGenerator.Make(s, 2048, 5, cancel: stop).Heights;
            made.Add($"{name}: suggestion {tinyTime:0.00} s, preview {quick:0.0} s, whole {clock.Elapsed.TotalSeconds:0.0} s, {h.MinHeight:0} to {h.MaxHeight:0} m, {Slopes(h)}");
            foreach (var (f, end) in new[] { (tiny, "-tiny"), (small, "-small"), (h, "") })
            {
                var px = TerrainThumbnail.Render(f, 640);
                for (int i = 0; i < px.Length; i += 4) (px[i], px[i + 2]) = (px[i + 2], px[i]);
                Photo.Save(Path.Combine(folder!, $"gen-{name}{end}.png"), px, 640, 640);
            }
        }
        File.WriteAllLines(Path.Combine(folder!, "gen.txt"), made);
    }

    /// <summary>On request: the pictures of the mockup, six suggestions for each shape and landscape, from above, by slope and from the side.</summary>
    [Fact]
    public void Suggestion_sheets()
    {
        var folder = Environment.GetEnvironmentVariable("DTS_TEST_SHOTS");
        Assert.SkipUnless(folder is { Length: > 0 }, "only on request");
        const int side = 560;
        string[] names = ["map", "slope", "side"];
        var said = new System.Collections.Concurrent.ConcurrentBag<string>();
        var jobs = (from kind in Enum.GetValues<LandKind>() from look in Enum.GetValues<Landscape>() select (kind, look)).ToArray();
        Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = 4 }, job =>
        {
            var sheets = new[] { new byte[side * 3 * side * 2 * 4], new byte[side * 3 * side * 2 * 4], new byte[side * 3 * side * 2 * 4] };
            for (int seed = 0; seed < 6; seed++)
            {
                var s = new GeneratorSettings { Kind = job.kind, Seed = 11 + seed * 7, Land = job.kind switch { LandKind.Islands => 0.25f, LandKind.Coast => 0.6f, _ => 0.4f } }.With(job.look);
                var h = TerrainGenerator.Make(s, 512, 20, GeneratorDetail.Preview).Heights;
                var map = TerrainThumbnail.Render(h, 1024);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var relief = ReliefPicture.Render(h, map, 1024, side, side, 28, 38, 1.06f);
                double took = clock.Elapsed.TotalMilliseconds;
                var pictures = new[] { TerrainThumbnail.Render(h, side), SlopeOf(h, side), relief };
                for (int k = 0; k < 3; k++)
                    for (int y = 0; y < side; y++)
                        Array.Copy(pictures[k], y * side * 4, sheets[k], ((seed / 3 * side + y) * side * 3 + seed % 3 * side) * 4, side * 4);
                said.Add($"{job.kind} {job.look} {seed}: side view {took:0} ms, {Slopes(h)}");
            }
            for (int k = 0; k < 3; k++)
            {
                var px = sheets[k];
                for (int i = 0; i < px.Length; i += 4) (px[i], px[i + 2], px[i + 3]) = (px[i + 2], px[i], 255);
                Photo.Save(Path.Combine(folder!, $"gs-{job.kind}-{job.look}-{names[k]}.png"), px, side * 3, side * 2);
            }
        });
        File.WriteAllLines(Path.Combine(folder!, "gs.txt"), said.Order());
    }

    /// <summary>Green where one can build, then yellow, and red where it is too steep.</summary>
    private static byte[] SlopeOf(HeightField h, int side)
    {
        var px = new byte[side * side * 4];
        float step = h.SizeX / side;
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                float wx = (x + 0.5f) * step, wz = h.SizeX - (y + 0.5f) * step;
                var n = h.Normal(wx, wz);
                double angle = Math.Acos(Math.Clamp(n.Y, -1, 1)) * 180 / Math.PI;
                (int, int, int) c = h.Sample(wx, wz) < 0 ? (38, 72, 96) : angle < 3 ? (96, 160, 92) : angle < 8 ? (148, 180, 92) : angle < 18 ? (206, 180, 84) : angle < 30 ? (204, 126, 62) : (170, 62, 54);
                int i = (y * side + x) * 4;
                (px[i], px[i + 1], px[i + 2], px[i + 3]) = ((byte)c.Item3, (byte)c.Item2, (byte)c.Item1, 255);
            }
        return px;
    }

    /// <summary>On request: generated terrains of several sizes, all at 16 m a pixel, to be held against the game's own.</summary>
    [Fact]
    public void Terrains_of_several_sizes()
    {
        var folder = Environment.GetEnvironmentVariable("DTS_TEST_SHOTS");
        Assert.SkipUnless(folder is { Length: > 0 }, "only on request");
        var said = new System.Collections.Concurrent.ConcurrentBag<string>();
        var jobs = new List<Action>();
        foreach (var (name, s, grid, cell) in new[]
        {
            ("small", new GeneratorSettings { Seed = 32, Cliffs = true, Islets = true }.With(Landscape.Hills, 5120), 1024, 5f),
            ("usual", new GeneratorSettings { Seed = 32, Cliffs = true, Islets = true, Airfield = true }.With(Landscape.Hills), 2048, 5f),
            ("steep", new GeneratorSettings { Seed = 18, Coast = 0.7f }.With(Landscape.Mountains), 2048, 5f),
            ("usual2", new GeneratorSettings { Seed = 11, Islets = true }.With(Landscape.Hills), 2048, 5f),
            ("usual3", new GeneratorSettings { Seed = 25, Coast = 0.8f, Cliffs = true }.With(Landscape.Hills), 2048, 5f),
            ("large", new GeneratorSettings { Seed = 32, Islets = true, Airfield = true, Coast = 0.7f }.With(Landscape.Hills, 25600), 4096, 6.25f),
        })
            jobs.Add(() =>
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var quick = TerrainGenerator.Make(s, 512, grid * cell / 512, GeneratorDetail.Preview);
                double preview = clock.Elapsed.TotalSeconds;
                clock.Restart();
                var g = TerrainGenerator.Make(s, grid, cell);
                said.Add($"{name}: preview {preview:0.0} s, whole {clock.Elapsed.TotalSeconds:0.0} s, runway {g.Airfield}");
                Draw("gen-" + name, g.Heights);
            });
        Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = 3 }, j => j());
        File.WriteAllLines(Path.Combine(folder!, "beside.txt"), said.Order());

        void Draw(string name, HeightField h)
        {
            int side = (int)(h.SizeX / 16);
            var px = TerrainThumbnail.Render(h, side);
            for (int i = 0; i < px.Length; i += 4) (px[i], px[i + 2]) = (px[i + 2], px[i]);
            Photo.Save(Path.Combine(folder!, $"beside-{name}.png"), px, side, side);
            said.Add($"{name}: {h.SizeX:0} m, {h.MinHeight:0} to {h.MaxHeight:0} m, {Slopes(h)}");
        }
    }

    private static readonly GeneratorSettings[] Kinds =
    [
        new(), new() { Seed = 5, Coast = 0.8f, Valleys = 0.8f, Mountains = 0.6f, Highest = 600, Flat = 0.2f },
        new() { Kind = LandKind.Islands, Seed = 2, Land = 0.25f }, new() { Kind = LandKind.Coast, Seed = 4, Land = 0.6f, SeaSide = 90 }, new() { Kind = LandKind.Inland, Seed = 6, Highest = 300 },
    ];

    [Fact]
    public void A_terrain_is_as_high_and_has_as_much_land_as_asked_for()
    {
        foreach (var s in Kinds)
        {
            var h = TerrainGenerator.Make(s, 512, 20, GeneratorDetail.Preview, cancel: TestContext.Current.CancellationToken).Heights;
            Assert.Equal(s.Highest, h.MaxHeight, 1f);
            var all = All(h);
            Assert.All(all, v => Assert.True(float.IsFinite(v)));
            double land = all.Count(v => v > 0) / (double)all.Length;
            if (s.Kind == LandKind.Inland) Assert.Equal(s.Lowest, h.MinHeight, 0.5f);
            else
            {
                Assert.InRange(land, s.Land - 0.04, s.Land + 0.04);
                Assert.InRange(h.MinHeight, -1.4f * s.SeaDepth, -0.4f * s.SeaDepth);
            }
        }
    }

    /// <summary>Land that goes on past the edge must not slope down to it as to a shore.</summary>
    [Fact]
    public void The_land_goes_on_at_the_edge()
    {
        var h = TerrainGenerator.Make(new() { Kind = LandKind.Coast, Land = 0.6f, SeaSide = 180 }, 512, 20, GeneratorDetail.Preview, cancel: TestContext.Current.CancellationToken).Heights;
        double edge = 0, inside = 0;
        for (int i = 0; i < 512; i++) { edge += h[i, 511]; inside += h[i, 440]; }
        Assert.True(edge > inside * 0.5, $"{edge / 512:0} m at the edge, {inside / 512:0} m inside");
    }

    [Fact]
    public void The_same_settings_give_the_same_terrain_and_another_number_another()
    {
        var stop = TestContext.Current.CancellationToken;
        var a = All(TerrainGenerator.Make(new(), 256, 40, GeneratorDetail.Suggestion, cancel: stop).Heights);
        Assert.Equal(a, All(TerrainGenerator.Make(new(), 256, 40, GeneratorDetail.Suggestion, cancel: stop).Heights));
        Assert.NotEqual(a, All(TerrainGenerator.Make(new() { Seed = 2 }, 256, 40, GeneratorDetail.Suggestion, cancel: stop).Heights));
    }

    [Fact]
    public void The_preview_shows_what_the_terrain_becomes()
    {
        var stop = TestContext.Current.CancellationToken;
        foreach (var s in Kinds)
        {
            var quick = TerrainGenerator.Make(s, 512, 20, GeneratorDetail.Preview, cancel: stop).Heights;
            var whole = TerrainGenerator.Make(s, 2048, 5, cancel: stop).Heights;
            double off = 0;
            int n = 0;
            for (float z = 100; z < 10100; z += 100) for (float x = 100; x < 10100; x += 100, n++) off += Math.Abs(quick.Sample(x, z) - whole.Sample(x, z));
            Assert.True(off / n < 0.05 * s.Highest, $"{s.Kind}: {off / n:0.0} m");

            // What the window says about the preview holds for the terrain too.
            var (a, b) = (GeneratedPicture.Facts(quick), GeneratedPicture.Facts(whole));
            var said = $"{s.Kind}: preview {a}, whole {b}";
            TestContext.Current.TestOutputHelper?.WriteLine(said);
            Assert.True(Math.Abs(a.Land - b.Land) < 0.02 && Math.Abs(a.Under3 - b.Under3) < 0.08 && Math.Abs(a.Under6 - b.Under6) < 0.08 && Math.Abs(a.Over30 - b.Over30) < 0.1, said);
        }
    }

    private static float[] All(HeightField h) => [.. Enumerable.Range(0, h.SamplesX * h.SamplesZ).Select(i => h[i % h.SamplesX, i / h.SamplesX])];

    /// <summary>How steep the land is: shares under 3, 6, 15 and over 30 degrees, measured over about 15 m.</summary>
    private static string Slopes(HeightField h)
    {
        int all = 0, a = 0, b = 0, c = 0, d = 0;
        for (float z = 40; z < h.SizeX - 40; z += h.SizeX / 700)
            for (float x = 40; x < h.SizeX - 40; x += h.SizeX / 700)
            {
                if (h.Sample(x, z) < 0.5f) continue;
                float dx = (h.Sample(x + 7.5f, z) - h.Sample(x - 7.5f, z)) / 15, dz = (h.Sample(x, z + 7.5f) - h.Sample(x, z - 7.5f)) / 15;
                double angle = Math.Atan(Math.Sqrt(dx * dx + dz * dz)) * 180 / Math.PI;
                all++;
                if (angle < 3) a++;
                if (angle < 6) b++;
                if (angle < 15) c++;
                if (angle > 30) d++;
            }
        return $"land {100.0 * all / 490000:0} %, under 3 deg {100.0 * a / all:0} %, under 6 {100.0 * b / all:0} %, under 15 {100.0 * c / all:0} %, over 30 {100.0 * d / all:0.0} %";
    }
}
