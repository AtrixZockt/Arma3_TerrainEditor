using System.Numerics;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.App.Views;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Images;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Formats.Textures;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Ground materials made out of the pictures of a texture.</summary>
public class MaterialTests
{
    private const int Side = 256;

    /// <summary>Bumps that can be repeated: how high the ground is at a pixel, and how it rises to the right and down.</summary>
    private static (double Height, double Right, double Down) Bump(int x, int y)
    {
        double a = Math.Tau * 3 / Side, b = Math.Tau * 5 / Side, c = Math.Tau * 2 / Side;
        double p = a * x + c * y, q = b * y - c * x;
        return (Math.Sin(p) + Math.Cos(q), a * Math.Cos(p) + c * Math.Sin(q), c * Math.Cos(p) - b * Math.Sin(q));
    }

    /// <summary>A texture as sites give it: a brown ground, light where it is high.</summary>
    internal static string Texture(TempFolder t, string name = "brown_mud_01", string relief = "nor_gl", bool height = true, bool rough = true, byte red = 150)
    {
        var folder = t.File(name);
        Directory.CreateDirectory(folder);
        void Write(string part, Func<int, int, (double, double, double)> of) => PngWriter.WriteRgb(Path.Combine(folder, $"{name}_{part}_4k.png"), Side, Side, (y, row) =>
        {
            for (int x = 0; x < Side; x++)
            {
                var (r, g, b) = of(x, y);
                (row[x * 3], row[x * 3 + 1], row[x * 3 + 2]) = ((byte)Math.Clamp(r, 0, 255), (byte)Math.Clamp(g, 0, 255), (byte)Math.Clamp(b, 0, 255));
            }
        });
        Write("diff", (x, y) => Bump(x, y).Height * 20 is var h ? (red + h, 110 + h, 80 + h) : default);
        if (relief.Length > 0) Write(relief, (x, y) =>
        {
            var (_, right, down) = Bump(x, y);
            var n = Vector3.Normalize(new((float)-right * 4, (float)-down * 4, 1));
            return (127.5 + n.X * 127.5, 127.5 + n.Y * (relief.Contains("gl") ? -127.5 : 127.5), 127.5 + n.Z * 127.5);
        });
        if (height) Write("disp", (x, y) => Bump(x, y).Height * 50 + 127 is var h ? (h, h, h) : default);
        if (rough) Write("rough", (_, _) => (200, 200, 200));
        return folder;
    }

    private static double Alike(IReadOnlyList<double> a, IReadOnlyList<double> b)
    {
        double ma = a.Average(), mb = b.Average(), ab = 0, aa = 0, bb = 0;
        for (int i = 0; i < a.Count; i++) { ab += (a[i] - ma) * (b[i] - mb); aa += (a[i] - ma) * (a[i] - ma); bb += (b[i] - mb) * (b[i] - mb); }
        return ab / Math.Sqrt(aa * bb);
    }

    // ---- Files ----

    [Fact]
    public void Exr_pictures_are_read_in_every_packing()
    {
        string At(string name) => Path.Combine(AppContext.BaseDirectory, "Exr", name + ".exr");
        var (w, h, n, plain) = ExrReader.Read(At("none"));
        Assert.Equal((48, 72, 3, 48 * 72 * 3), (w, h, n, plain.Length));
        Assert.True(plain.Max() - plain.Min() > 0.1f);
        foreach (var (name, off) in new[] { ("rle", 0f), ("zips", 0), ("zip", 0), ("piz", 0), ("pxr24", 0.001f), ("dwaa", 0.03f), ("dwab", 0.03f) })
        {
            var read = ExrReader.Read(At(name));
            Assert.Equal((w, h, n), (read.Width, read.Height, read.Channels));
            Assert.True(read.Values.Zip(plain, (a, b) => Math.Abs(a - b)).Max() <= off, name);
        }
        var small = ExrReader.Read(At("zip"), 40);
        Assert.Equal((24, 36), (small.Width, small.Height));
        Assert.Equal(plain.Average(), small.Values.Average(), 0.001);

        using var t = new TempFolder();
        var broken = File.ReadAllBytes(At("piz"));
        File.WriteAllBytes(t.File("cut.exr"), broken[..(broken.Length / 2)]);
        Assert.Throws<InvalidDataException>(() => ExrReader.Read(t.File("cut.exr")));
        File.WriteAllText(t.File("no.exr"), "this is not one at all");
        Assert.Throws<InvalidDataException>(() => ExrReader.Read(t.File("no.exr")));
    }

    [Fact]
    public void The_names_of_the_files_tell_which_picture_is_which()
    {
        (string, MaterialPart?, string)[] names =
        [
            ("brown_mud_leaves_01_diff_4k.jpg", MaterialPart.Colour, "brown_mud_leaves_01"), ("brown_mud_leaves_01_nor_gl_4k.exr", MaterialPart.Relief, "brown_mud_leaves_01"), ("brown_mud_leaves_01_disp_4k.png", MaterialPart.Height, "brown_mud_leaves_01"),
            ("brown_mud_leaves_01_rough_4k.exr", MaterialPart.Other, "brown_mud_leaves_01"), ("Ground037_2K-JPG_Color.jpg", MaterialPart.Colour, "ground037_2k_jpg"), ("Ground037_2K-JPG_NormalDX.jpg", MaterialPart.Relief, "ground037_2k_jpg"),
            ("Ground037_2K-JPG_Displacement.jpg", MaterialPart.Height, "ground037_2k_jpg"), ("Ground037_2K-JPG_AmbientOcclusion.jpg", MaterialPart.Other, "ground037_2k_jpg"), ("moss_Base_Color.png", MaterialPart.Colour, "moss"), ("lawn.png", null, "lawn"),
        ];
        foreach (var (file, part, texture) in names) Assert.Equal((part, texture), MaterialFiles.Of(file));
        Assert.Equal([false, true, false, null], new[] { "a_nor_gl_4k.exr", "G_2K_NormalDX.jpg", "G_NormalGL.png", "a_normal.png" }.Select(MaterialFiles.PointsDown));

        using var t = new TempFolder();
        var folder = Texture(t);
        var set = Assert.Single(MaterialFiles.In(folder));
        Assert.Equal(["brown_mud_01_diff_4k.png", "brown_mud_01_nor_gl_4k.png", "brown_mud_01_disp_4k.png"], new[] { set.Colour, set.Relief, set.Height }.Select(Path.GetFileName));
        Assert.Single(set.Others);
        // One picture brings those that belong to it along, and the folder above finds it too.
        Assert.Equal(set.Relief, MaterialFiles.Around(set.Colour!).Relief);
        Texture(t, "sand_02", relief: "", height: false, rough: false);
        Assert.Equal(2, MaterialFiles.In(t.Path).Count);
    }

    [Theory]
    [InlineData("nor_gl", true)]
    [InlineData("nor_dx", true)]
    [InlineData("nor", true)] // its name does not say it: DirectX here, told from the picture
    [InlineData("nor_gl", false)]
    [InlineData("", true)]
    [InlineData("", false)]
    public void What_is_missing_is_made_and_the_relief_points_the_right_way(string relief, bool height)
    {
        using var t = new TempFolder();
        var set = MaterialFiles.In(Texture(t, relief: relief, height: height))[0];
        var source = GroundMaterialSource.Read(set.Colour!, set.Relief, set.Height);
        Assert.Equal(relief.Length > 0 ? MaterialOrigin.File : height ? MaterialOrigin.Height : MaterialOrigin.Colour, source.ReliefFrom);
        Assert.Equal(height ? MaterialOrigin.File : relief.Length > 0 ? MaterialOrigin.Relief : MaterialOrigin.Colour, source.HeightFrom);
        if (relief.Length > 0) Assert.Equal(!relief.Contains("gl"), source.PointsDown);

        var (colour, nopx) = source.Finish(new("", "", ""));
        var c = PaaImage.Read(new MemoryStream(colour));
        var r = PaaImage.Read(new MemoryStream(nopx));
        Assert.Equal((PaaFormat.Dxt1, PaaFormat.Dxt5, source.Size, source.Size), (c.Format, r.Format, c.Width, r.Width));
        // As the game stores it: x turned round in the alpha, y down in the green, the height in the red.
        var pixels = BlockColours.Decode(r.Mips[0], r.Width, r.Height, BlockFormat.Bc3);
        var (x, y, h, right, down, high) = (new List<double>(), new List<double>(), new List<double>(), new List<double>(), new List<double>(), new List<double>());
        int step = r.Width / Side;
        for (int j = 0; j < Side; j += 3)
            for (int i = 0; i < Side; i += 3)
            {
                int o = (j * step * r.Width + i * step) * 4;
                x.Add(255 - pixels[o + 3]); y.Add(pixels[o + 1]); h.Add(pixels[o]);
                var bump = Bump(i, j);
                right.Add(-bump.Right); down.Add(-bump.Down); high.Add(bump.Height);
            }
        Assert.True(Alike(x, right) > 0.9, $"x {Alike(x, right)}");
        Assert.True(Alike(y, down) > 0.9, $"y {Alike(y, down)}");
        Assert.True(Alike(h, high) > 0.9, $"height {Alike(h, high)}");
    }

    [Fact]
    public void Colours_strength_and_size_are_as_asked()
    {
        using var t = new TempFolder();
        var set = MaterialFiles.In(Texture(t))[0];
        var source = GroundMaterialSource.Read(set.Colour!, set.Relief, set.Height);
        var plain = new GroundMaterial("", "", "");
        static Vector3 Mean((Vector3[] Colour, Vector3[]) l) => l.Colour.Aggregate((a, b) => a + b) / l.Colour.Length;
        var own = Mean(source.Layers(plain, 128));
        Assert.True(Vector3.Distance(own, source.Mean) < 0.01f);
        Assert.True(Vector3.Distance(Mean(source.Layers(plain with { Brightness = 0.5f }, 128)), own / 2) < 0.01f);
        var grey = Mean(source.Layers(plain with { Colourfulness = 0 }, 128));
        Assert.True(Math.Abs(grey.X - grey.Z) < 0.005f);
        Assert.All(source.Layers(plain with { Strength = 0 }, 64).Relief, n => Assert.True(Math.Abs(n.X) + Math.Abs(n.Y) < 1e-4));

        // Like another ground: the same light and as colourful.
        var other = new Vector3(0.25f, 0.22f, 0.18f);
        var (b, c) = source.Matching(other);
        Assert.True(Vector3.Distance(Mean(source.Layers(plain with { Brightness = b, Colourfulness = c }, 128)), other) < 0.05f);

        // Twice over in one picture: its quarters are alike.
        var paa = PaaImage.Read(new MemoryStream(source.Finish(plain with { Copies = 2 }).Colour));
        var px = BlockColours.Decode(paa.Mips[0], paa.Width, paa.Height, BlockFormat.Bc1);
        int half = paa.Width / 2;
        for (int i = 0; i < half; i += 7) Assert.InRange(px[(i * paa.Width + i) * 4] - px[((i + half) * paa.Width + i + half) * 4], -2, 2);

        File.WriteAllText(t.File("bad_diff.png"), "no");
        Assert.StartsWith("bad_diff.png", Assert.Throws<InvalidDataException>(() => GroundMaterialSource.Read(t.File("bad_diff.png"))).Message);
    }

    [Fact]
    public void The_project_keeps_what_a_material_was_made_from()
    {
        using var t = new TempFolder();
        var set = MaterialFiles.In(Texture(t))[0];
        var from = Path.GetDirectoryName(set.Colour)!;
        var made = new GroundMaterial(@"z\a\data\gdt\a_mud_co.paa", from, Path.GetFileName(set.Colour)!, Path.GetFileName(set.Relief), Path.GetFileName(set.Height)) { Brightness = 0.7f, Down = true, Copies = 2, Even = true };
        Directory.CreateDirectory(t.File("p"));
        var kept = GroundMaterials.Keep(made, t.File(@"p\x materials\a_mud"));
        Assert.Equal(3, Directory.GetFiles(kept.Folder).Length);
        Assert.Equal(kept, GroundMaterials.Keep(kept, kept.Folder)); // there already
        // Another picture of the same name does not take the place of the first.
        var other = Path.Combine(t.File("else"), made.Colour);
        Directory.CreateDirectory(t.File("else"));
        File.WriteAllText(other, "another");
        Assert.Equal("2_" + made.Colour, GroundMaterials.Keep(kept with { Colour = other }, kept.Folder).Colour);
        Assert.Equal(4, Directory.GetFiles(kept.Folder).Length);

        var w = CropTests.World();
        w.Materials = [kept, made with { Picture = "else" }];
        ProjectFile.Save(t.File(@"p\x.dtsproj"), w, null);
        Directory.Move(t.File("p"), t.File("moved"));
        var read = ProjectFile.Load(t.File(@"moved\x.dtsproj")).World;
        Assert.Equal(kept with { Folder = t.File(@"moved\x materials\a_mud") }, read.Materials[0]);
        Assert.Equal(from, read.Materials[1].Folder);
        Assert.Same(read.Materials[0], read.MaterialOf(@"\Z\a\data\gdt\a_mud_co.paa"));
    }

    // ---- The window ----

    private static async Task<PlantsPanelTests.Desk> Open(TempFolder t, ProjectDrive? drive = null)
    {
        var d = await PlantsPanelTests.Desk.Open(t, drive);
        return d;
    }

    private static async Task<MaterialWindow> Show(MaterialFormViewModel f)
    {
        var w = new MaterialWindow { DataContext = f };
        w.Show();
        HeadlessUi.Pump(5);
        await Settled(f);
        return w;
    }

    private static async Task Settled(MaterialFormViewModel f)
    {
        await HeadlessUi.Until(() => !f.IsReading && f.Loading.IsCompleted && f.Drawing.IsCompleted);
        HeadlessUi.Pump(5);
    }

    private static byte[] Pixels(MaterialFormViewModel f)
    {
        using var s = new MemoryStream();
        ((WriteableBitmap)f.View!).Save(s, new PngBitmapEncoderOptions());
        return s.ToArray();
    }

    [Fact]
    public Task A_folder_becomes_a_surface_and_can_be_changed_and_undone() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = await Open(t);
        var folder = Texture(t);
        var s = d.Session;
        await s.SaveAsync(t.File("isle.dtsproj"));
        int before = s.Mask!.Surfaces.Count;
        var history = s.UndoText;

        d.Dialogs.OnMaterial = async f =>
        {
            var w = await Show(f);
            Assert.True(f.IsEmpty && !f.ApplyCommand.CanExecute(null));
            Assert.Equal([Tr("needed"), Tr("optional"), Tr("optional"), Tr("not used")], f.Tiles.Select(x => x.Need));
            EditorWindowTests.Shot(w, "material-empty.png");
            d.Dialogs.Answers.Enqueue(folder);
            await f.ChooseFolderCommand.ExecuteAsync(null);
            await Settled(f);
            Assert.True(f.HasPictures && !f.HasTrouble, f.Footer);
            Assert.Equal("brown_mud", f.Name);
            Assert.True(f.IsOpenGl && f.HasDirection);
            Assert.All(f.Tiles, x => Assert.True(x.HasFile));
            var plain = Pixels(f);
            f.Brightness = "60";
            await Settled(f);
            Assert.NotEqual(plain, Pixels(f));
            f.DustSlider = 40;
            f.Mix = f.Mixes.First(m => m.Plants.Count > 0);
            EditorWindowTests.Shot(w, "material-full.png");
            await f.ApplyCommand.ExecuteAsync(null);
            Assert.True(f.IsDone, f.Footer);
        };
        await s.AskMaterialAsync(edit: false);
        Assert.Equal(before + 1, s.Mask.Surfaces.Count);
        var surface = s.Mask.Surfaces[^1];
        Assert.Equal((s.ActiveSurface, "brown_mud", @"z\arm\addons\Skaros\data\gdt\yard_brownmud_co.paa"), (before, surface.Name, surface.Texture));
        var drive = s.Terrain!.Drive!;
        var (co, nopx) = (drive.Resolve(surface.Texture!), drive.Resolve(GroundPictures.ReliefBeside(surface.Texture!)));
        var first = (File.ReadAllBytes(co), File.ReadAllBytes(nopx));
        var plants = s.PlantSettings.Of(surface.Texture)!;
        Assert.True(plants.Plants.Count > 0 && Math.Abs(plants.Dust - 0.4f) < 1e-4);
        // The pictures are kept beside the project, not in the folder that is packed.
        var material = s.Terrain.World.MaterialOf(surface.Texture)!;
        Assert.Equal((t.File(@"isle materials\yard_brownmud"), 0.6f), (material.Folder, material.Brightness));
        Assert.Equal(3, Directory.GetFiles(material.Folder).Length);

        // "Edit…" leads to the same window, with everything as it was.
        await HeadlessUi.Until(() => s.SurfaceTextures?.Data.ElementAtOrDefault(before) is not null);
        var shown = s.SurfaceTextures;
        Directory.Delete(folder, true);
        d.Dialogs.OnMaterial = async f =>
        {
            var w = await Show(f);
            Assert.True(f.HasPictures && !f.CanName, f.Footer);
            Assert.Equal(("60", "40", Tr("What grows there now")), (f.Brightness, f.Dust, f.Mix!.Name));
            await f.SetAsync(MaterialPart.Relief, null);
            Assert.Equal(Tr("Made from the height"), f.Tiles[1].Line);
            Assert.False(f.HasDirection);
            f.Brightness = "120";
            f.CoverCommand.Execute("2");
            await Settled(f);
            await f.ApplyCommand.ExecuteAsync(null);
            Assert.True(f.IsDone, f.Footer);
        };
        await s.AskSurfaceAsync(edit: true);
        Assert.Equal(before + 1, s.Mask.Surfaces.Count);
        Assert.NotEqual(first.Item1, File.ReadAllBytes(co));
        Assert.Equal((1.2f, 2, null), (s.Terrain.World.MaterialOf(surface.Texture)!.Brightness, s.Terrain.World.MaterialOf(surface.Texture)!.Copies, s.Terrain.World.MaterialOf(surface.Texture)!.Relief));
        await HeadlessUi.Until(() => s.SurfaceTextures != shown); // the scene shows it, though the list is the same

        s.Undo();
        Assert.Equal(first.Item1, File.ReadAllBytes(co));
        Assert.Equal(first.Item2, File.ReadAllBytes(nopx));
        Assert.Equal(material, s.Terrain.World.MaterialOf(surface.Texture));
        s.Redo();
        Assert.NotEqual(first.Item1, File.ReadAllBytes(co));
        s.Undo();
        s.Undo();
        Assert.Equal((before, 0), (s.Mask.Surfaces.Count, s.Terrain.World.Materials.Count));
        Assert.Equal(history, s.UndoText);
        d.Window.Close();
    });

    [Fact]
    public Task The_window_says_what_is_wrong_and_what_it_makes_itself() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = await Open(t);
        var two = t.File("two");
        Directory.CreateDirectory(two);
        foreach (var name in new[] { "mud_01", "sand_02" }) Directory.Move(Texture(t, name, relief: "", height: false, rough: false, red: (byte)(name[0] == 'm' ? 90 : 220)), Path.Combine(two, name));
        d.Pick(1); // one of the game's, with its plants
        d.Dialogs.OnSurface = f => { Assert.False(f.WantsMaterial); f.OwnMaterialCommand.Execute(null); };
        d.Dialogs.OnMaterial = async f =>
        {
            var w = await Show(f);
            Assert.False(f.CanName);
            Assert.True(f.Mix!.Plants.Count > 0);
            Directory.CreateDirectory(t.File("none"));
            await f.OpenAsync([t.File("none")]);
            Assert.True(f.HasTrouble && f.IsEmpty);
            await f.OpenAsync([two]);
            await Settled(f);
            Assert.False(f.HasTrouble, f.Footer);
            Assert.Equal(["mud_01", "sand_02"], f.Textures.Select(x => x.Name));
            Assert.Equal([Tr("Guessed from the colour"), Tr("Guessed from the colour")], f.Tiles.Skip(1).Take(2).Select(x => x.Line));
            var mud = Pixels(f);
            f.Texture = f.Textures[1];
            await Settled(f);
            Assert.NotEqual(mud, Pixels(f));
            Assert.StartsWith("sand_02", f.Tiles[0].Line);
            // A height alone goes to what is there; one that cannot be read leaves all as it was.
            var height = Path.Combine(Texture(t, "x"), "x_disp_4k.png");
            await f.OpenAsync([height]);
            Assert.Equal(("x_disp_4k.png", Tr("Made from the height")), (f.Tiles[2].Line, f.Tiles[1].Line));
            File.WriteAllText(t.File("x_nor.png"), "no");
            await f.SetAsync(MaterialPart.Relief, t.File("x_nor.png"));
            Assert.True(f.HasTrouble && f.HasPictures && !f.Tiles[1].HasFile);
            await f.OpenAsync([t.File("x_nor.exr.txt")]);
            Assert.True(f.HasTrouble);
            f.FromAboveCommand.Execute(null);
            await Settled(f);
            EditorWindowTests.Shot(w, "material-trouble.png");
            await f.ApplyCommand.ExecuteAsync(null);
            Assert.True(f.IsDone, f.Footer);
        };
        int count = d.Session.Mask!.Surfaces.Count;
        await d.Session.AskSurfaceAsync(edit: true);
        Assert.Equal(count, d.Session.Mask.Surfaces.Count);
        Assert.EndsWith("yard_drygrass_co.paa", d.Session.Mask.Surfaces[1].Texture);
        Assert.Equal(2, d.Session.PlantSettings.Of(d.Session.Mask.Surfaces[1].Texture)!.Plants.Count);
        // Not saved as a project yet: the pictures stay where they are.
        Assert.StartsWith(two, d.Session.Terrain!.World.Materials[0].Folder);
        // Nor are they copied when the project lies in the folder that is packed.
        var packed = d.Session.Terrain.Drive!.Resolve(@"z\arm\addons\Skaros");
        await d.Session.SaveAsync(Path.Combine(packed, "x.dtsproj"));
        d.Dialogs.OnMaterial = async f => { var w = await Show(f); await f.ApplyCommand.ExecuteAsync(null); Assert.True(f.IsDone, f.Footer); };
        await d.Session.AskMaterialAsync(edit: true);
        Assert.StartsWith(two, d.Session.Terrain!.World.Materials[0].Folder);
        Assert.Empty(Directory.GetDirectories(packed, "* materials"));
        d.Window.Close();
    });
}
