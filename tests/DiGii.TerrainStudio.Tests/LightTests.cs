using System.Numerics;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.Views;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The time of day in the scene.</summary>
public class LightTests
{
    private const int MidJune = 172, MidDecember = 355;

    [Fact]
    public void The_sun_goes_from_east_over_south_to_west()
    {
        var (morning, noon, evening) = (DayLight.SunAt(8, 39, MidJune), DayLight.SunAt(12, 39, MidJune), DayLight.SunAt(16, 39, MidJune));
        Assert.True(morning.X > 0.5f && evening.X < -0.5f);
        Assert.True(noon.Z < 0 && MathF.Abs(noon.X) < 0.001f);
        Assert.Equal(90 - 39 + 23.4, Math.Asin(noon.Y) * 180 / Math.PI, 0.2);
        Assert.Equal(1, noon.Length(), 0.001);
        Assert.True(DayLight.SunAt(12, -39, MidJune).Z > 0); // in the north, south of the equator
        Assert.True(DayLight.SunAt(12, 39, MidDecember).Y < noon.Y);
        Assert.True(DayLight.SunAt(0, 39, MidJune).Y < 0);
    }

    [Fact]
    public void It_is_known_when_it_rises_and_sets()
    {
        var (up, down) = DayLight.SunTimes(39, MidJune);
        Assert.Equal(4.6, up!.Value, 0.1);
        Assert.Equal(24, up.Value + down!.Value, 0.001);
        Assert.Equal(0, DayLight.SunAt(up.Value, 39, MidJune).Y, 0.001);
        Assert.Equal((null, null), DayLight.SunTimes(75, MidJune));
        Assert.True(DayLight.SunAt(0, 75, MidJune).Y > 0);
    }

    [Fact]
    public void The_light_changes_without_jumps_and_always_comes_from_above()
    {
        var before = DayLight.At(0, 39, MidJune);
        for (int i = 1; i <= 24 * 60; i++)
        {
            var now = DayLight.At(i / 60.0, 39, MidJune);
            Assert.True(now.ToSun.Y > 0);
            Assert.InRange((now.Sky - before.Sky).Length() + (now.Air - before.Air).Length() + (now.Sun * now.ToSun.Y - before.Sun * before.ToSun.Y).Length(), 0, 0.06);
            if ((now.ToSun - before.ToSun).Length() > 0.1f) Assert.True(now.Sun.Length() < 0.1f); // sun and moon change places unseen
            before = now;
        }
    }

    [Fact]
    public void Evening_and_night_are_darker_than_noon_but_not_black()
    {
        GpuDevice gpu;
        try { gpu = GpuDevice.Create(); }
        catch (Exception e) { Assert.Skip("No Direct3D 11 device: " + e.Message); return; }
        using (gpu)
        {
            const int W = 240, H = 136;
            using var scene = new TerrainScene(gpu, new TerrainWorld("flat", new HeightField(128, 128, 20, Enumerable.Repeat(5f, 128 * 128).ToArray())), null);
            using var renderer = new SceneRenderer(gpu);
            using var target = RenderTarget.Create(gpu, W, H);
            var camera = new Camera();
            camera.LookAt(new(1280, 5, 1280), 0.5f, -1.2f, 60);
            (int Red, int Blue, int All) Ground(DayLight light)
            {
                var view = new ViewSettings();
                light.Apply(view);
                renderer.Render(target, camera, scene, view);
                var px = target.ReadPixels(gpu);
                int k = (H / 2 * W + W / 2) * 4;
                return (px[k + 2], px[k], px[k] + px[k + 1] + px[k + 2]);
            }
            var (usual, noon, evening, night) = (Ground(DayLight.Usual), Ground(DayLight.At(12, 39, MidJune)), Ground(DayLight.At(18, 39, MidJune)), Ground(DayLight.At(23, 39, MidJune)));
            Assert.InRange(noon.All, usual.All * 0.9, usual.All * 1.4);
            Assert.InRange(evening.All, night.All, noon.All * 0.9);
            Assert.InRange(night.All, usual.All * 0.25, usual.All * 0.7);
            Assert.True(evening.Red * (float)night.Blue > evening.Blue * (float)night.Red * 1.2f, "the evening is warmer than the night");
        }
    }

    [Fact]
    public Task The_sun_button_opens_the_panel_and_the_time_is_dragged() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = await PlantsPanelTests.Desk.Open(t);
        var (light, view) = (d.Session.Light, d.Session.View);
        var usual = view.SunDirection;
        Assert.True(light.IsUsual);
        var panel = d.Find<SceneDocumentView>().GetVisualDescendants().OfType<LightView>().Single();
        Click(d, d.Find<SceneDocumentView>().GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().Single(b => b.Name == "LightButton"));
        Assert.True(light.IsOpen && panel.Panel.IsEffectivelyVisible);
        Assert.False(panel.Bar.IsEffectivelyVisible);
        EditorWindowTests.Shot(d.Window, "light-usual.png");

        Click(d, panel.OwnButton);
        Assert.Equal(("12:00", "at 35.2° N", "24 June", "Missions start at 12:00", false), (light.TimeText, light.PlaceText, light.DayText, light.StartText, light.CanStart));
        Assert.StartsWith("Sun up 04:", light.SunText);
        Assert.NotEqual(usual, view.SunDirection);
        var bar = panel.Bar;
        Point At(double hour) => bar.TranslatePoint(new(5 + hour / 24 * (bar.Bounds.Width - 10), 10), d.Window)!.Value;
        d.Window.MouseDown(At(12), MouseButton.Left);
        d.Window.MouseMove(At(18.1), RawInputModifiers.LeftMouseButton);
        HeadlessUi.Pump(3);
        Assert.Equal("18:00", light.TimeText);
        Assert.True(light.IsEvening && view.SunDirection.X < -0.8f);
        d.Window.MouseMove(At(40), RawInputModifiers.LeftMouseButton);
        Assert.Equal("23:45", light.TimeText);
        d.Window.MouseUp(At(40), MouseButton.Left);
        d.Window.MouseMove(At(6));
        Assert.Equal("23:45", light.TimeText);
        d.Window.KeyPressQwerty(PhysicalKey.Home, RawInputModifiers.None);
        d.Window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        Assert.Equal("00:15", light.TimeText);
        light.GoCommand.Execute("evening");
        HeadlessUi.Pump(10);
        EditorWindowTests.Shot(d.Window, "light-evening.png");
        Click(d, panel.NightButton);
        EditorWindowTests.Shot(d.Window, "light-night.png");

        // Another day, typed in; nonsense leaves the one before.
        light.DayText = "21 December";
        Assert.StartsWith("Sun up 07:", light.SunText);
        light.DayText = "soon";
        Assert.Equal("21 December", light.DayText);

        // The map and a picture for the menu keep the usual light, and so does the next terrain.
        Assert.Equal(ViewSettings.MapSun, d.Session.Shared.MapView.SunDirection);
        Click(d, panel.UsualButton);
        Assert.Equal((usual, Vector3.One, Vector3.One), (view.SunDirection, view.SunLight, view.SkyLight));
        light.OwnCommand.Execute(null);
        d.Session.Terrain = d.Session.Terrain! with { Log = ["opened again"] };
        Assert.True(light.IsUsual && view.SunDirection == usual);
        Assert.Equal("24 June", light.DayText);
        d.Window.Close();
    });

    [Fact]
    public Task Missions_can_start_at_the_time_shown() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = await PlantsPanelTests.Desk.Open(t);
        var light = d.Session.Light;
        (light.IsOpen, light.IsOwn) = (true, true);
        light.GoCommand.Execute("evening");
        Assert.True(light.CanStart);
        Assert.Equal("Start at 18:00", light.StartButton);
        await light.StartHereCommand.ExecuteAsync(null);
        Assert.Equal(("18:00", "24/6/2035"), (d.Session.GameSettings.StartTime, d.Session.GameSettings.StartDate));
        Assert.Equal(("Missions start at 18:00", false), (light.StartText, light.CanStart));

        // The terrain's settings are followed at once.
        d.Session.SetGameSettings(d.Session.GameSettings with { Latitude = -40, StartDate = "1/2/2035" });
        Assert.Equal(("at 40.0° S", "1 February"), (light.PlaceText, light.DayText));
        d.Window.Close();
    });

    [Fact]
    public Task With_a_config_of_ones_own_the_start_is_there_to_copy() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = await PlantsPanelTests.Desk.Open(t, config: """
            class CfgWorlds { class CAWorld; class Stratis: CAWorld {}; class Skaros: Stratis { worldName = "\z\arm\addons\Skaros\Skaros.wrp"; latitude = -50.5; startTime = "9:30"; }; };
            """);
        var light = d.Session.Light;
        (light.IsOpen, light.IsOwn) = (true, true);
        Assert.Equal(("at 50.5° N", "6 July", "Missions start at 09:30", "Copy the lines"), (light.PlaceText, light.DayText, light.StartText, light.StartButton)); // the day is that of Stratis
        light.GoCommand.Execute("morning");
        await light.StartHereCommand.ExecuteAsync(null);
        Assert.Contains("startDate = \"6/7/2035\";\r\nstartTime = \"06:00\";", d.Dialogs.Copied);
        Assert.Equal("12:00", d.Session.GameSettings.StartTime);
        d.Window.Close();
    });

    private static void Click(PlantsPanelTests.Desk d, Visual v)
    {
        var at = v.TranslatePoint(new(v.Bounds.Width / 2, v.Bounds.Height / 2), d.Window)!.Value;
        d.Window.MouseMove(at);
        d.Window.MouseDown(at, MouseButton.Left);
        d.Window.MouseUp(at, MouseButton.Left);
        HeadlessUi.Pump(5);
    }
}
