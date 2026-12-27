using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats.TerrainBuilder;
using DiGii.TerrainStudio.Objects;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>
/// Template libraries: made, loaded, changed and saved. Every change is an undo step and stays in the project; the .tml
/// file is only written when that is asked for, because a Terrain Builder project may use it as well.
/// </summary>
public sealed partial class EditorSession
{
    /// <summary>The libraries, or what is known about them (saved, not saved), changed.</summary>
    public event Action? LibrariesChanged;

    // ---- What the Inspector shows ----

    public TemplateLibrary? SelectedLibrary { get; private set; }

    /// <summary>The templates picked in the Assets panel, shown in the Inspector until objects are selected.</summary>
    public IReadOnlyList<ObjectTemplate> SelectedTemplates { get; private set; } = [];

    /// <summary>Other templates are selected, or the selected ones changed.</summary>
    public event Action? TemplatesSelected;

    /// <summary>The Assets panel should go to this library, and to the template when there is one.</summary>
    public event Action<TemplateLibrary, ObjectTemplate?>? LibraryShown;

    public void SelectTemplates(TemplateLibrary? library, IReadOnlyList<ObjectTemplate> templates)
    {
        if (library is null || templates.Count == 0) (library, templates) = (null, []);
        if (library == SelectedLibrary && templates.SequenceEqual(SelectedTemplates, ReferenceEqualityComparer.Instance)) return;
        SelectedLibrary = library;
        SelectedTemplates = templates.ToArray();
        TemplatesSelected?.Invoke();
    }

    public void ShowTemplate(TemplateLibrary library, ObjectTemplate? template = null) => LibraryShown?.Invoke(library, template);

    /// <summary>Another state of the libraries: what was selected is found again in it.</summary>
    private void LibrariesChangedBy(ObjectChange change)
    {
        if (!change.Libraries || Terrain is not { } t) return;
        if (SelectedLibrary is { } old)
        {
            var now = t.World.Libraries.Find(l => l.Key == old.Key);
            var found = now is null ? [] : SelectedTemplates.Select(s => now.Templates.Find(x => ReferenceEquals(x, s)) ?? now.Find(s.Name)).OfType<ObjectTemplate>().ToArray();
            SelectedLibrary = found.Length > 0 ? now : null;
            SelectedTemplates = found;
        }
        LibrariesChanged?.Invoke();
        TemplatesSelected?.Invoke();
    }

    private void ForgetLibraries()
    {
        SelectedLibrary = null;
        SelectedTemplates = [];
        modelFiles.Clear();
    }

    /// <summary>The library as the terrain has it now; one handed over before the last change is an older copy.</summary>
    private TemplateLibrary? Current(TemplateLibrary? library) => library is null ? null : Terrain?.World.Libraries.Find(l => l.Key == library.Key);

    private void ChangeLibrary(string what, TemplateLibrary changed) => History!.Do(ChangeLibraries.Set(what, Terrain!.World, changed));

    private static string TemplateCount(int n) => n == 1 ? Tr("1 template") : Tr($"{n:N0} templates");

    // ---- Whole libraries ----

    private string FreeLibraryName(string name)
    {
        bool Taken(string n) => Terrain!.World.Libraries.Any(l => string.Equals(l.Name, n, StringComparison.OrdinalIgnoreCase));
        if (!Taken(name)) return name;
        for (int i = 2; ; i++) if (!Taken($"{name} {i}")) return $"{name} {i}";
    }

    public async Task<TemplateLibrary?> NewLibraryAsync()
    {
        if (Terrain is not { } t || Dialogs is not { } d || History is null) return null;
        var name = (await d.AskTextAsync(Tr("New template library"), Tr("Name of the library"), FreeLibraryName(Tr("library"))))?.Trim();
        if (string.IsNullOrEmpty(name) || Terrain != t) return null;
        if (FreeLibraryName(name) != name) { Warn(Tr($"There is a library {name} already.")); return null; }
        var library = new TemplateLibrary { Name = name };
        ChangeLibrary(Tr($"New library {name}"), library);
        Info(Tr($"New template library {name}. Add models from the Assets panel by dragging them onto it, or a whole folder with a right click."));
        ShowTemplate(library);
        return library;
    }

    /// <summary>Reads .tml files, as one undo step. One that is loaded already is read again.</summary>
    public async Task LoadLibrariesAsync()
    {
        if (Terrain is not { } t || Dialogs is not { } d || History is null) return;
        var files = await d.OpenFilesAsync(Tr("Load template libraries"), Tr("Terrain Builder template library"), ["*.tml"]);
        if (files.Count == 0 || Terrain != t) return;
        var world = t.World;
        var before = world.Libraries.ToArray();
        var after = before.ToList();
        TemplateLibrary? show = null;
        int read = 0;
        foreach (var file in files)
        {
            int k = after.FindIndex(l => string.Equals(l.Path, Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase));
            if (k >= 0 && LibraryStore.IsChanged(world, after[k]) &&
                !await d.ConfirmAsync(Tr("Load template libraries"), Tr($"{after[k].Name} is loaded already and was changed here. Read {Path.GetFileName(file)} again and drop those changes?"), Tr("Read again"))) continue;
            try
            {
                var library = LibraryStore.Load(world, file);
                if (k < 0) after.Add(library);
                else if (LibraryStore.Fingerprint(after[k]) == LibraryStore.Fingerprint(library)) { Info(Tr($"{library.Name} is loaded already.")); show ??= after[k]; continue; }
                else after[k] = library = after[k].WithContentOf(library);
                show ??= library;
                read++;
                Info(Tr($"Loaded the library {library.Name} with {TemplateCount(library.Templates.Count)} from {file}"));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException or FormatException)
            {
                Error(Tr($"Could not read {Path.GetFileName(file)}: {e.Message}"));
            }
        }
        if (read > 0) History.Do(new ChangeLibraries(read == 1 ? Tr($"Load library {show!.Name}") : Tr($"Load {read} libraries"), before, after));
        if (show is not null) ShowTemplate(show);
    }

    public async Task RenameLibraryAsync(TemplateLibrary library)
    {
        if (Current(library) is not { } old || Dialogs is not { } d) return;
        var name = (await d.AskTextAsync(Tr("Rename library"), Tr("Name of the library. Its file keeps its name."), old.Name))?.Trim();
        if (string.IsNullOrEmpty(name) || name == old.Name || Current(library) is not { } now) return;
        if (!string.Equals(name, now.Name, StringComparison.OrdinalIgnoreCase) && FreeLibraryName(name) != name) { Warn(Tr($"There is a library {name} already.")); return; }
        var changed = now.Copy();
        changed.Name = name;
        ChangeLibrary(Tr($"Rename library {now.Name}"), changed);
    }

    /// <summary>Takes a library out of the terrain. Its file and the objects stay.</summary>
    public void RemoveLibrary(TemplateLibrary library)
    {
        if (Current(library) is not { } now || History is null) return;
        bool unsaved = LibraryStore.IsChanged(Terrain!.World, now) && now.Templates.Count > 0;
        History.Do(ChangeLibraries.Remove(Terrain.World, now));
        Info(Tr($"Took the library {now.Name} out of the terrain. Objects placed with it stay{(now.Path is { } file ? Tr($", and so does {file}") : "")}.{(unsaved ? Tr(" It had changes that are in no file: Ctrl+Z brings it back.") : "")}"));
    }

    public void MoveLibrary(TemplateLibrary library, int by)
    {
        if (Current(library) is { } now && History is not null && ChangeLibraries.Move(Terrain!.World, now, by) is { } move) History.Do(move);
    }

    /// <summary>
    /// Writes a library to its .tml, or to another file. Asks first when the file was changed by another program, or when
    /// a Terrain Builder project using it would no longer find the templates of objects that are placed.
    /// </summary>
    public async Task<bool> SaveLibraryAsync(TemplateLibrary library, bool elsewhere = false)
    {
        if (Terrain is not { } t || Current(library) is not { } now || Dialogs is not { } d) return false;
        var world = t.World;
        var path = now.Path;
        if (elsewhere || path is null)
        {
            var folder = Path.GetDirectoryName(path ?? world.Libraries.Select(l => l.Path).FirstOrDefault(p => p is not null) ?? ProjectPath ?? DefaultProjectFile(world.Name));
            var file = string.Join("_", now.Name.Split(Path.GetInvalidFileNameChars())) + ".tml";
            path = await d.SaveFileAsync(Tr("Save template library"), path ?? Path.Combine(folder ?? "", file), Tr("Terrain Builder template library"), "*.tml");
            if (path is null || Terrain != t) return false;
            path = Path.GetFullPath(path);
            if (world.Libraries.Find(l => l.Key != now.Key && string.Equals(l.Path, path, StringComparison.OrdinalIgnoreCase)) is { } other)
            {
                Warn(Tr($"{Path.GetFileName(path)} is the file of the library {other.Name}. Save {now.Name} under another name."));
                return false;
            }
        }
        var name = Path.GetFileName(path);
        var onDisk = LibraryStore.OnDisk(path);
        bool own = string.Equals(path, now.Path, StringComparison.OrdinalIgnoreCase);
        if (own && LibraryStore.ChangedOutside(world, onDisk) &&
            !await d.ConfirmAsync(Tr("Save library"), Tr($"Another program changed {name} since it was read here. Write over that version? A copy of it is kept with the backups."), Tr("Save"))) return false;
        var lost = own ? LibraryStore.NamesLost(world, now, onDisk) : [];
        if (lost.Count > 0 && !await d.ConfirmAsync(Tr("Save library"),
                Tr($"{(lost.Count == 1 ? Tr("A template in use") : Tr($"{lost.Count} templates in use"))} will be gone from {name}: {string.Join(", ", lost.Take(6))}{(lost.Count > 6 ? ", …" : "")}.\n\nHere the objects stay. But Terrain Builder finds its objects by the template's name: a project of it that uses this file loses them."), Tr("Save"))) return false;
        try
        {
            var backup = LibraryStore.Save(world, now, path, Path.Combine(Path.GetDirectoryName(Settings.FilePath) ?? AppSettings.Folder, "backups"), Settings.BackupsKept);
            if (!own)
            {
                now.Path = path;
                History?.MarkChanged(); // the project names the file
                RaiseHistoryState();
            }
            Info(Tr($"Saved the library {now.Name} with {TemplateCount(now.Templates.Count)} to {path}{(backup is null ? "" : Tr($". What was there before is kept as {backup}"))}"));
            LibrariesChanged?.Invoke();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Error(Tr($"Could not save {name}: {e.Message}"));
            return false;
        }
    }

    // ---- Templates ----

    /// <summary>
    /// Adds models or templates of other libraries to a library, as one undo step. A model gets a template with the values
    /// Terrain Builder would give it; a template is copied with its settings. What is in the library already is left out.
    /// </summary>
    public async Task<int> AddToLibraryAsync(TemplateLibrary library, IReadOnlyList<(string Path, ObjectTemplate? Template)> items)
    {
        if (Terrain is not { } t || Current(library) is null) return 0;
        var drive = t.Drive;
        if (items.Count > 50) Info(Tr($"Reading {items.Count:N0} models…"));
        var made = await Task.Run(() => items.Select(i => i.Template ?? TemplateMaker.Make(i.Path, library, drive)).ToList());
        if (Terrain != t || Current(library) is not { } now) return 0;

        var changed = now.Copy();
        var added = new List<ObjectTemplate>();
        foreach (var (template, item) in made.Zip(items))
        {
            bool there = changed.Templates.Any(x => string.Equals(x.ModelPath, template.ModelPath, StringComparison.OrdinalIgnoreCase) &&
                (item.Template is null || string.Equals(x.Name, template.Name, StringComparison.OrdinalIgnoreCase)));
            if (there) continue;
            var name = changed.FreeName(template.Name);
            added.Add(name == template.Name ? template : template.Renamed(name));
            changed.Templates.Add(added[^1]);
        }
        int left = items.Count - added.Count;
        if (added.Count == 0) { Info(Tr($"{(items.Count == 1 ? Tr("It is") : Tr("They are"))} in {now.Name} already.")); return 0; }
        ChangeLibrary(Tr($"Add {TemplateCount(added.Count)} to {now.Name}"), changed);
        Info(Tr($"Added {TemplateCount(added.Count)} to {now.Name}{(left > 0 ? Tr($"; {left:N0} were in it already") : "")}."));
        int unread = added.Count(a => a.KnownCenter is null);
        if (unread > 0) Warn(Tr($"{(unread == 1 ? Tr("One model") : Tr($"{unread:N0} models"))} could not be read, so the size is missing in {(unread == 1 ? Tr("its template") : Tr("their templates"))}."));
        return added.Count;
    }

    /// <summary>Asks for a folder of models on the project drive and adds them to a library, or to a new one named after the folder.</summary>
    public async Task AddModelFolderAsync(TemplateLibrary? into)
    {
        if (Terrain is not { } t || Dialogs is not { } d || History is null) return;
        if (t.Drive is not { } drive) { Warn(Tr("There is no project drive to take models from.")); return; }
        var folder = await d.OpenFolderAsync(Tr($"Folder with models on the project drive {drive.Root}"));
        if (folder is null || Terrain != t) return;
        if (TemplateMaker.OnDrive(drive, folder) is not { Length: > 0 } onDrive) { Warn(Tr($"{folder} is not a folder of the project drive {drive.Root}. The game finds models only by their place there.")); return; }
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        var root = drive.Resolve(onDrive);
        var models = await Task.Run(() => Directory.EnumerateFiles(root, "*.p3d", options).Select(f => Path.Combine(onDrive, Path.GetRelativePath(root, f))).Order(StringComparer.OrdinalIgnoreCase).ToList());
        if (models.Count == 0) { Warn(Tr($"There are no models in {onDrive}.")); return; }
        if (models.Count > 1000 && !await d.ConfirmAsync(Tr("Add a folder of models"), Tr($"{onDrive} has {models.Count:N0} models with its subfolders. Add them all? Reading them takes a while."), Tr("Add all"))) return;
        if (Terrain != t) return;
        var library = Current(into);
        if (library is null)
        {
            library = new TemplateLibrary { Name = FreeLibraryName(Path.GetFileName(onDrive)) };
            ChangeLibrary(Tr($"New library {library.Name}"), library);
        }
        await AddToLibraryAsync(library, models.Select(m => (m, (ObjectTemplate?)null)).ToList());
        if (Current(library) is { } now) ShowTemplate(now);
    }

    /// <summary>Deletes templates; objects placed with them stay.</summary>
    public void DeleteTemplates(TemplateLibrary library, IReadOnlyCollection<ObjectTemplate> templates)
    {
        if (Current(library) is not { } now) return;
        var gone = templates.ToHashSet<ObjectTemplate>(ReferenceEqualityComparer.Instance);
        var changed = now.Copy(now.Templates.Where(x => !gone.Contains(x)));
        int n = now.Templates.Count - changed.Templates.Count;
        if (n == 0) return;
        string what = n == 1 ? templates.First().Name : TemplateCount(n);
        ChangeLibrary(Tr($"Delete {what}"), changed);
        Info(Tr($"Deleted {what} from {now.Name}. Objects placed with {(n == 1 ? Tr("it") : Tr("them"))} stay."));
    }

    public void DeleteNotPlaced(TemplateLibrary library)
    {
        if (Current(library) is { } now) DeleteTemplates(now, TemplateUse.NotPlaced(Terrain!.World, now));
    }

    /// <summary>Copies beside the originals, with free names.</summary>
    public IReadOnlyList<ObjectTemplate> DuplicateTemplates(TemplateLibrary library, IReadOnlyCollection<ObjectTemplate> templates)
    {
        if (Current(library) is not { } now || templates.Count == 0) return [];
        var changed = now.Copy();
        var made = new List<ObjectTemplate>();
        foreach (var x in templates)
        {
            int k = changed.Templates.FindIndex(y => ReferenceEquals(x, y));
            if (k < 0) continue;
            var copy = x.Renamed(changed.FreeName(x.Name));
            changed.Templates.Insert(k + 1, copy);
            made.Add(copy);
        }
        if (made.Count == 0) return [];
        ChangeLibrary(made.Count == 1 ? Tr($"Duplicate {templates.First().Name}") : Tr($"Duplicate {TemplateCount(made.Count)}"), changed);
        return made;
    }

    /// <summary>Gives a template another name; the hash Terrain Builder finds it by follows.</summary>
    public bool RenameTemplate(TemplateLibrary library, ObjectTemplate template, string name)
    {
        name = name.Trim();
        if (Current(library) is not { } now || name.Length == 0 || name == template.Name) return false;
        if (name.IndexOfAny(['"', ';', '<', '>', '\t']) >= 0) { Warn(Tr("A template's name cannot have quotes, semicolons or angle brackets: Terrain Builder's object files would not be readable.")); return false; }
        if (now.Find(name) is { } other && !ReferenceEquals(other, template)) { Warn(Tr($"{now.Name} has a template {other.Name} already.")); return false; }
        ChangeTemplates(now, [template], Tr($"Rename {template.Name}"), x => x.Renamed(name));
        return true;
    }

    public async Task RenameTemplateAsync(TemplateLibrary library, ObjectTemplate template)
    {
        if (Dialogs is { } d && await d.AskTextAsync(Tr("Rename template"), Tr("Name of the template"), template.Name) is { } name) RenameTemplate(library, template, name);
    }

    /// <summary>Changes settings of templates, as one undo step. Objects placed with them stay as they are.</summary>
    public void ChangeTemplates(TemplateLibrary library, IReadOnlyCollection<ObjectTemplate> templates, string what, Func<ObjectTemplate, ObjectTemplate> change)
    {
        if (Current(library) is not { } now) return;
        var chosen = templates.ToHashSet<ObjectTemplate>(ReferenceEqualityComparer.Instance);
        var next = new Dictionary<ObjectTemplate, ObjectTemplate>(ReferenceEqualityComparer.Instance);
        foreach (var x in now.Templates) if (chosen.Contains(x) && change(x) is var y && y != x) next[x] = y;
        if (next.Count == 0) return;
        if (SelectedLibrary?.Key == now.Key) SelectedTemplates = SelectedTemplates.Select(x => next.GetValueOrDefault(x, x)).ToArray(); // a renamed one stays selected
        ChangeLibrary(what, now.Copy(now.Templates.Select(x => next.GetValueOrDefault(x, x))));
    }

    /// <summary>Asks for another model for a template, for one that was moved or is missing; objects with the old model can follow.</summary>
    public async Task PickModelAsync(TemplateLibrary library, ObjectTemplate template)
    {
        if (Terrain is not { } t || Dialogs is not { } d) return;
        if (t.Drive is not { } drive) { Warn(Tr("There is no project drive to take the model from.")); return; }
        var file = await d.OpenFileAsync(Tr($"Another model for {template.Name}"), Tr("Model"), ["*.p3d"]);
        if (file is null || Terrain != t) return;
        if (TemplateMaker.OnDrive(drive, file) is not { Length: > 0 } onDrive) { Warn(Tr($"{file} is not on the project drive {drive.Root}. The game finds models only by their place there.")); return; }
        if (string.Equals(onDrive, template.ModelPath, StringComparison.OrdinalIgnoreCase)) return;
        ChangeTemplates(library, [template], Tr($"Another model for {template.Name}"), x => TemplateMaker.WithModel(x, onDrive, drive));
        Info(Tr($"{template.Name} is now {onDrive}."));
        if (!t.World.Models.TryGetIndex(template.ModelPath, out int old)) return;
        var (objects, left) = ObjectsOf(old);
        if (objects.Length == 0) return;
        string rest = left > 0 ? Tr($" ({left:N0} more are in hidden or locked layers and stay)") : "";
        if (await d.ConfirmAsync(Tr("Another model"), Tr($"{Count(objects.Length)} on the terrain {(objects.Length == 1 ? Tr("has") : Tr("have"))} the old model {Path.GetFileName(template.ModelPath)}{rest}. Give {(objects.Length == 1 ? Tr("it") : Tr("them"))} the new one too?"), Tr("Replace"))
            && Terrain == t) Replace(objects, [new Replacement(onDrive)]);
    }

    // ---- Which models are there ----

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> modelFiles = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The models of a library that are not on the project drive. Asked once each; after mods were added, again.</summary>
    public async Task<HashSet<string>> MissingModelsAsync(TemplateLibrary library)
    {
        var missing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Terrain?.Drive is not { } drive) return missing;
        var paths = library.Templates.Select(x => x.ModelPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (paths.Any(p => !modelFiles.ContainsKey(p)))
            await Task.Run(() => { foreach (var p in paths) modelFiles.GetOrAdd(p, drive.Exists); });
        foreach (var p in paths) if (modelFiles.TryGetValue(p, out bool there) && !there) missing.Add(p);
        return missing;
    }
}
