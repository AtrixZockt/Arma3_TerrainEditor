using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Formats.TerrainBuilder;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Template libraries that are changed in the editor: undo, their .tml files, and the project that keeps them.</summary>
public class LibraryTests
{
    internal static ObjectTemplate Template(string name, string? file = null) =>
        new ObjectTemplate { Name = name, File = file ?? $@"a3\test\{name}.p3d", Date = "Tue Jul 22 17:04:19 2025" }.Renamed(name);

    internal static TemplateLibrary Library(string name, params string[] templates)
    {
        var lib = new TemplateLibrary { Name = name };
        lib.Templates.AddRange(templates.Select(t => Template(t)));
        return lib;
    }

    internal static TerrainWorld World(params string[] placed)
    {
        var w = new TerrainWorld("Libs", new HeightField(8, 8, 10, new float[64]));
        foreach (var name in placed)
            w.Objects.Add(new WorldObject(w.Objects.Count + 1, w.Models.GetOrAdd($@"a3\test\{name}.p3d"), Matrix4x4.CreateTranslation(20, 0, 20)));
        return w;
    }

    [Fact]
    public void Changes_to_libraries_can_be_undone()
    {
        var w = World("wall");
        var history = new EditHistory(w);
        ObjectChange? last = null;
        history.Changed += c => last = c;
        var walls = Library("walls", "wall", "gate");
        history.Do(ChangeLibraries.Set("Add library", w, walls));
        history.Do(ChangeLibraries.Set("Add library", w, Library("trees", "pine")));
        Assert.True(last!.Libraries);
        Assert.False(last.Structure);

        var changed = walls.Copy(walls.Templates.Where(t => t.Name != "gate"));
        changed.Name = "walls 2";
        history.Do(ChangeLibraries.Set("Delete template", w, changed));
        Assert.Equal(["walls 2", "trees"], w.Libraries.Select(l => l.Name)); // at its place
        Assert.Equal(["wall"], w.Libraries[0].Templates.Select(t => t.Name));
        history.Undo();
        Assert.Same(walls, w.Libraries[0]);
        Assert.Equal(2, walls.Templates.Count);

        Assert.Null(ChangeLibraries.Move(w, walls, -1));
        history.Do(ChangeLibraries.Move(w, walls, 1)!);
        Assert.Equal(["trees", "walls"], w.Libraries.Select(l => l.Name));
        history.Do(ChangeLibraries.Remove(w, walls));
        Assert.Equal(["trees"], w.Libraries.Select(l => l.Name));
        history.Undo();
        history.Undo();
        Assert.Equal(["walls", "trees"], w.Libraries.Select(l => l.Name));
        history.Redo();
        Assert.Equal(["trees", "walls"], w.Libraries.Select(l => l.Name));
    }

    [Fact]
    public void Knows_free_names_unused_templates_and_names_used_twice()
    {
        var w = World("wall", "pine");
        w.Libraries.Add(Library("a", "wall", "gate", "wall_2"));
        w.Libraries.Add(Library("b", "Gate", "pine"));
        Assert.Equal("wall_3", w.Libraries[0].FreeName("WALL").ToLowerInvariant());
        Assert.Equal("door", w.Libraries[0].FreeName("door"));
        Assert.Equal(["gate", "wall_2"], TemplateUse.NotPlaced(w, w.Libraries[0]).Select(t => t.Name));
        var twice = TemplateUse.SameNameElsewhere(w, w.Libraries[0]);
        Assert.Equal("b", Assert.Single(twice["gate"]).Name);
        Assert.Single(twice);
    }

    [Fact]
    public void Saving_a_library_is_seen_as_saved_backs_up_and_notices_other_programs()
    {
        using var temp = new TempFolder();
        var path = temp.File("walls.tml");
        TmlFile.Save(Library("walls", "wall", "gate"), path);
        var untouched = File.ReadAllBytes(path);

        var w = World("wall");
        var lib = LibraryStore.Load(w, path);
        w.Libraries.Add(lib);
        Assert.False(LibraryStore.IsChanged(w, lib));
        Assert.True(LibraryStore.IsChanged(w, Library("new")));

        // Unchanged it is written byte for byte as it was.
        Assert.NotNull(LibraryStore.Save(w, lib, path, temp.File("backups")));
        Assert.Equal(untouched, File.ReadAllBytes(path));

        var changed = lib.Copy(lib.Templates.Select(t => t.Name == "wall" ? t.Renamed("mauer") : t));
        Assert.True(LibraryStore.IsChanged(w, changed));
        Assert.Equal(["wall"], LibraryStore.NamesLost(w, changed, LibraryStore.OnDisk(path))); // placed, and Terrain Builder would look for "wall"
        Assert.Empty(LibraryStore.NamesLost(w, lib.Copy(lib.Templates.Where(t => t.Name == "wall")), LibraryStore.OnDisk(path))); // "gate" is not placed
        var backup = LibraryStore.Save(w, changed, path, temp.File("backups"));
        Assert.Equal(untouched, File.ReadAllBytes(backup!));
        Assert.False(LibraryStore.IsChanged(w, changed));
        Assert.True(LibraryStore.IsChanged(w, lib)); // undone to before: the file has more than that
        Assert.Equal(TemplateHash.Of("mauer"), TmlFile.Load(path).Templates[0].Hash);
        Assert.False(LibraryStore.ChangedOutside(w, LibraryStore.OnDisk(path)));

        TmlFile.Save(Library("walls", "wall", "gate", "tower"), path); // Terrain Builder
        Assert.True(LibraryStore.ChangedOutside(w, LibraryStore.OnDisk(path)));
        for (int i = 0; i < 8; i++) { Thread.Sleep(2); LibraryStore.Save(w, changed, path, temp.File("backups")); }
        Assert.Equal(5, Directory.GetFiles(temp.File("backups")).Length);
        Assert.False(File.Exists(path + ".saving"));
    }

    [Fact]
    public void The_project_keeps_changes_and_takes_over_those_made_in_the_file()
    {
        using var temp = new TempFolder();
        string tml = temp.File("walls.tml"), file = temp.File("p.dtsproj");
        TmlFile.Save(Library("walls", "wall", "gate"), tml);
        var w = World("wall");
        w.Libraries.Add(LibraryStore.Load(w, tml));
        w.Libraries.Add(Library("never saved", "pine"));

        (TerrainWorld World, ProjectHeader Header) Reopen(TerrainWorld from)
        {
            ProjectFile.Save(file, from, null);
            return ProjectFile.Load(file);
        }

        // Not changed here, changed in the file: the file's version.
        ProjectFile.Save(file, w, null);
        TmlFile.Save(Library("walls", "wall", "gate", "tower"), tml);
        var (back, header) = ProjectFile.Load(file);
        Assert.Equal(["wall", "gate", "tower"], back.Libraries[0].Templates.Select(t => t.Name));
        Assert.False(LibraryStore.IsChanged(back, back.Libraries[0]));
        Assert.Equal((null, "pine"), (back.Libraries[1].Path, back.Libraries[1].Templates.Single().Name));
        Assert.True(LibraryStore.IsChanged(back, back.Libraries[1]));
        Assert.Empty(header.Notes);

        // Changed here: the project's version, and it still knows that the file has another one.
        back.Libraries[0] = back.Libraries[0].Copy(back.Libraries[0].Templates.Skip(1));
        (back, header) = Reopen(back.Snapshot());
        Assert.Equal(["gate", "tower"], back.Libraries[0].Templates.Select(t => t.Name));
        Assert.True(LibraryStore.IsChanged(back, back.Libraries[0]));
        Assert.False(LibraryStore.ChangedOutside(back, LibraryStore.OnDisk(tml)));
        Assert.Empty(header.Notes);

        // Both changed: the project's version, with a word about it, and saving would notice.
        ProjectFile.Save(file, back, null);
        TmlFile.Save(Library("walls", "roof"), tml);
        (back, header) = ProjectFile.Load(file);
        Assert.Equal(["gate", "tower"], back.Libraries[0].Templates.Select(t => t.Name));
        Assert.Contains("walls.tml", Assert.Single(header.Notes));
        Assert.True(LibraryStore.ChangedOutside(back, LibraryStore.OnDisk(tml)));

        // The file is gone: nothing is lost.
        File.Delete(tml);
        (back, _) = Reopen(back);
        Assert.Equal(["gate", "tower"], back.Libraries[0].Templates.Select(t => t.Name));
    }

    [Fact]
    public void Dates_and_unread_models_are_written_as_Terrain_Builder_does()
    {
        Assert.Equal("Tue Jul 22 17:04:19 2025", TemplateMaker.Date(new DateTime(2025, 7, 22, 17, 4, 19)));
        Assert.Equal("Thu Oct  1 03:04:05 2026", TemplateMaker.Date(new DateTime(2026, 10, 1, 3, 4, 5)));
        var lib = new TemplateLibrary { Name = "x", DefaultFill = 5, DefaultOutline = 6 };
        var t = TemplateMaker.Make(@"\a3\Test\Gone_F.p3d", lib, null);
        Assert.Equal(("Gone_F", @"a3\Test\Gone_F.p3d", TemplateHash.Of("Gone_F"), 5, 6), (t.Name, t.File, t.Hash, t.Fill, t.Outline));
        Assert.Equal((-1f, 1f, 0, null), (t.BBRadius, t.BBHScale, t.AutoCenter, t.KnownCenter));
        Assert.Equal((new Vector3(999), new Vector3(-999)), (t.BoundingMin, t.BoundingMax));
    }

    /// <summary>What is picked in the folder behind the drive letter counts as picked on the drive.</summary>
    [Fact]
    public void Finds_the_path_on_the_drive_of_what_was_picked()
    {
        using var temp = new TempFolder();
        Directory.CreateDirectory(temp.File(@"drive\a3\plants"));
        File.WriteAllText(temp.File(@"drive\a3\plants\t_Pine.p3d"), "x");
        var drive = new ProjectDrive(temp.File("drive"));
        Assert.Equal(@"a3\plants\t_Pine.p3d", TemplateMaker.OnDrive(drive, temp.File(@"drive\a3\plants\t_Pine.p3d")));
        Assert.Equal(@"a3\plants", TemplateMaker.OnDrive(drive, temp.File(@"drive\a3\plants\")));
        Directory.CreateDirectory(temp.File(@"elsewhere\plants"));
        Assert.Null(TemplateMaker.OnDrive(drive, temp.File(@"elsewhere\plants")));
        // Not the drive's folder but another way to it, as E:\PDrive is to P:\.
        var other = new ProjectDrive(@"\\?\" + temp.File("drive"));
        Assert.Equal(@"a3\plants\t_Pine.p3d", TemplateMaker.OnDrive(other, temp.File(@"drive\a3\plants\t_Pine.p3d")));
        Assert.Equal(@"a3\plants", TemplateMaker.OnDrive(other, temp.File(@"drive\a3\plants")));
    }

    /// <summary>Every template Terrain Builder made of a model it could read comes out the same, to the last digit (one is an hour off: the clocks had changed).</summary>
    [Fact]
    public void Makes_the_templates_Terrain_Builder_makes()
    {
        const string folder = @"E:\PDrive\Arma 3 Projects\TerrainBuilder\Meravos\TemplateLibs";
        Assert.SkipUnless(Directory.Exists(folder), "Needs the owner's template libraries.");
        var drive = new ProjectDrive(@"E:\PDrive");
        int same = 0;
        var other = new List<string>();
        foreach (var path in Directory.GetFiles(folder, "*.tml"))
        {
            var lib = TmlFile.Load(path);
            foreach (var t in lib.Templates.Where(t => t.KnownCenter is not null && drive.Exists(t.File)))
            {
                var mine = TemplateMaker.Make(t.File, lib, drive) with { Name = t.Name, Hash = t.Hash, Fill = t.Fill, Outline = t.Outline, Height = t.Height };
                string Text(ObjectTemplate x) => TmlFile.Write(new TemplateLibrary { Name = "", Templates = { x } });
                if (Text(mine) == Text(t)) same++;
                else other.Add(t.Name + ": " + string.Join(" | ", Text(mine).Split("\r\n").Zip(Text(t).Split("\r\n")).Where(p => p.First != p.Second).Select(p => p.First.Trim() + " <> " + p.Second.Trim())));
            }
        }
        Assert.True(same > 300 && other.Count <= 1, $"{same} the same, {other.Count} not\n" + string.Join("\n", other.Take(20)));
    }
}
