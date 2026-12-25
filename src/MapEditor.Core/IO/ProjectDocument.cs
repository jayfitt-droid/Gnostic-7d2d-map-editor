using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.IO;

/// <summary>The answer to "Save changes?" before the open world is closed or replaced.</summary>
public enum SaveAnswer
{
    Save,
    DontSave,
    Cancel,
}

/// <summary>
/// The world open in the editor and what is known about its files: where it was opened from, where Save writes, the
/// project's saved settings, the last export, and whether anything is unsaved. New, Open, Save, Save As, Export,
/// autosave and Close change it only through these methods, so the rules for the unsaved-changes flag, the export
/// folder and the recovery copy are in one place. Use it on the UI thread only.
/// </summary>
/// <param name="undo">The editor's undo history. Its save point says whether the edits are saved.</param>
/// <param name="autosaves">The recovery copies of unsaved work.</param>
public sealed class ProjectDocument(UndoStack undo, AutosaveStore autosaves)
{
    private static readonly Dictionary<string, string> EmptyFolderSaveBaseline = ProjectStore.FolderSaveContent(new());
    private Dictionary<string, string> _folderSaveBaseline = EmptyFolderSaveBaseline;
    private readonly Dictionary<Guid, GameLinkPin> _queuedPins = [];

    /// <summary>The undo position at the last export, so an edit or undo since then shows the export is out of date.</summary>
    private object? _exportPosition;

    /// <summary>
    /// Unsaved changes that are not undo steps: Generate panel settings, plans, a changed export folder, a recovered autosave.
    /// Edits are tracked by the undo history's save point instead, so undoing back to it is not a change (see <see cref="IsDirty"/>).
    /// </summary>
    private bool _dirty;

    /// <summary>
    /// Counts the changes behind <see cref="_dirty"/>. A save notes it before writing and clears <see cref="_dirty"/>
    /// only if nothing changed while it ran, so a later change is never marked as saved.
    /// </summary>
    private long _revision;

    /// <summary>The open world, or null when none is open.</summary>
    public World? World { get; private set; }

    /// <summary>The world folder the world was opened from, or the first folder a new world edited as a folder was written to.</summary>
    public string? SourcePath { get; private set; }

    /// <summary>The world folder Save writes to: an opened world folder, or the last export.</summary>
    public string? SavePath { get; private set; }

    /// <summary>The .7dmap the world was opened from or saved to. Save prefers it.</summary>
    public string? ProjectPath { get; private set; }

    /// <summary>The project's saved settings. A new object for each world, so a task can check that the world is the same.</summary>
    public ProjectStore.ProjectSettings Settings { get; private set; } = new();

    /// <summary>The recovery copies of unsaved work.</summary>
    public AutosaveStore Autosaves => autosaves;

    /// <summary>The game world folder this world was last written to, which Game Link compares with the world the game has open.</summary>
    public string? ExportFolder => SavePath ?? Settings.ExportFolder;

    /// <summary>
    /// Whether the world has edits since <see cref="ExportFolder"/> was written: true if the undo history moved since
    /// then, otherwise what the project saved (null if that is not known).
    /// </summary>
    public bool? ExportHasChanges => !ReferenceEquals(_exportPosition, undo.Position) ? true : Settings.ExportHasChanges;

    /// <summary>The folder on disk no longer holds this document's export.</summary>
    public void WorldFolderReplaced(string folder)
    {
        if (WorldFiles.SameFolder(folder, ExportFolder)) Settings.ExportHasChanges = true;
    }

    /// <summary>The world differs from what was last saved: a setting changed, or the history is not at the save point.</summary>
    public bool IsDirty => World is not null && (_dirty || !undo.AtSavePoint);

    /// <summary>The last project loaded or saved for this world had a Land mode draft.</summary>
    public bool HasSavedLandDraft { get; private set; }

    /// <summary>The file to open again when the editor restarts: the project, or else the world folder.</summary>
    public string? ReopenPath => ProjectPath ?? SourcePath;

    /// <summary>
    /// Starts on another world: no project, new settings, an empty undo history, and no unsaved changes until
    /// <see cref="SetDirty"/> says so. The recovery copy of the world before is deleted; a recovery copy that is
    /// being opened is kept until its work is saved or discarded.
    /// </summary>
    /// <param name="sourcePath">The world folder it was read from, or null for a new world or a project.</param>
    /// <param name="recoveryPath">The recovery copy it was read from, or null.</param>
    public void Replace(World world, string? sourcePath, string? recoveryPath = null)
    {
        if (World is not null || recoveryPath is not null) autosaves.Discard(recoveryPath);
        World = world;
        SourcePath = sourcePath;
        SavePath = sourcePath;
        ProjectPath = null;
        HasSavedLandDraft = false;
        Settings = new ProjectStore.ProjectSettings();
        _dirty = false;
        undo.Clear();
        _exportPosition = undo.Position;
        Settings.ExportHasChanges = sourcePath is null ? null : false;
        _folderSaveBaseline = EmptyFolderSaveBaseline;
        _queuedPins.Clear();
    }

    /// <summary>Sets the unsaved changes that are not undo steps: true for a new or recovered world.</summary>
    public void SetDirty(bool dirty) => _dirty = dirty;

    /// <summary>
    /// Takes the settings of the project the world was read from. A recovered autosave is not linked to a file and Save
    /// does not write to its export folder, so Save asks where to save it; Game Link still compares the game's world
    /// with the export folder its settings name (<see cref="ExportFolder"/>).
    /// </summary>
    public void UseProject(string path, ProjectStore.ProjectSettings settings, bool recovered)
    {
        ProjectPath = recovered ? null : path;
        Settings = settings;
        HasSavedLandDraft = settings.LandDraft is not null;
        SavePath = recovered ? null : settings.ExportFolder;
    }

    /// <summary>Closes the world: no world, no files, no unsaved changes, and no recovery copy.</summary>
    public void Clear()
    {
        autosaves.Discard();
        World = null;
        SourcePath = SavePath = ProjectPath = null;
        HasSavedLandDraft = false;
        Settings = new ProjectStore.ProjectSettings();
        _folderSaveBaseline = EmptyFolderSaveBaseline;
        _queuedPins.Clear();
        _exportPosition = null;
        _dirty = false;
        undo.Clear();
    }

    /// <summary>
    /// A setting the project saves changed (a generator setting, a pin): the project has something new to save.
    /// Returns false, and changes nothing, when no world is open.
    /// </summary>
    public bool MarkSettingsChanged()
    {
        if (World is null) return false;
        _dirty = true;
        _revision++;
        return true;
    }

    /// <summary>Land mode opened: remembers whether the project had unsaved changes, for <see cref="EndLandSession"/>.</summary>
    public LandSession BeginLandSession() => new(_dirty, _revision);

    /// <summary>The drawing in Land mode changed: the project has something new to save.</summary>
    public void MarkLandChanged(LandSession session)
    {
        if (MarkSettingsChanged()) session.Changes++;
    }

    /// <summary>Build World keeps the built drawing in the settings even when the terrain edit is undone.</summary>
    public void MarkLandBuilt(LandDrawing? previous, LandDrawing drawing)
    {
        if (!drawing.SameLand(previous)) MarkSettingsChanged();
    }

    /// <summary>
    /// Land mode closed and its draft is gone. That is a change if the saved project had a draft. Otherwise, when the
    /// draft was the only change since Land mode opened, the project is as unsaved as it was then (#506).
    /// </summary>
    public void EndLandSession(LandSession session)
    {
        if (HasSavedLandDraft) MarkSettingsChanged();
        else if (World is not null && session.Changes > 0 && _revision - session.Revision == session.Changes)
            _dirty = session.Dirty;
    }

    /// <summary>The unsaved-changes state when Land mode opened, and the draft changes since.</summary>
    public sealed class LandSession(bool dirty, long revision)
    {
        internal bool Dirty { get; } = dirty;
        internal long Revision { get; } = revision;
        internal int Changes { get; set; }
    }

    /// <summary>
    /// A deep copy of the settings to save, with the export folder and whether it has changes as they are now. A save or
    /// autosave writes the copy, because editing carries on while it runs.
    /// </summary>
    public ProjectStore.ProjectSettings CopySettings()
    {
        var settings = Settings.Clone();
        settings.ExportFolder = ExportFolder;
        settings.ExportHasChanges = settings.ExportFolder is null ? null : ExportHasChanges;
        return settings;
    }

    /// <summary>
    /// Writes unsaved work to the recovery copy from a copy-on-write snapshot, so editing carries on while it is written.
    /// Returns true if the copy is still current when written. Call it on the UI thread; the write runs on a worker.
    /// </summary>
    public async Task<bool> AutosaveAsync(Action<ProjectStore.ProjectSettings>? prepareSettings = null)
    {
        var world = World ?? throw new InvalidOperationException("No world is open.");
        using var snapshot = WorldSnapshot.Take(world);
        var settings = CopySettings();
        prepareSettings?.Invoke(settings);
        return await autosaves.SaveAsync(snapshot, settings);
    }

    /// <summary>
    /// Asks about unsaved changes before the world is closed or replaced, and saves if asked to. Returns false if the
    /// user wants to stay, or the save failed.
    /// </summary>
    /// <param name="ask">Asks "Save changes?" about the world with this name.</param>
    /// <param name="save">Saves the world; returns false if it was cancelled or failed.</param>
    /// <param name="finishGesture">
    /// Ends the stroke or drag under way before the check, so a change it made is in the undo history and is asked
    /// about (#322). Null if there can't be one.
    /// </param>
    public async Task<bool> ConfirmDiscardAsync(Func<string, SaveAnswer> ask, Func<Task<bool>> save, Action? finishGesture = null)
    {
        finishGesture?.Invoke();
        if (World is not { } world || !IsDirty) return true;
        return ask(world.Name) switch
        {
            SaveAnswer.Save => await save(),
            SaveAnswer.DontSave => true,
            _ => false,
        };
    }

    // ---- save ----------------------------------------------------------------

    /// <summary>
    /// The world folder Save writes to, for a world edited as a world folder (opened from one and not saved as a
    /// project), or null when Save writes a project. Save As always writes a project.
    /// </summary>
    public string? SaveFolder(bool saveAs) => !saveAs && ProjectPath is null && SourcePath is not null ? SavePath : null;

    /// <summary>Records the folder's starting settings after the editor has filled in its defaults.</summary>
    public void SetFolderSaveBaseline()
    {
        if (SaveFolder(saveAs: false) is not null)
            _folderSaveBaseline = FolderSaveContent();
    }

    /// <summary>Collects pins the game will keep until the editor saves a project and acknowledges them.</summary>
    public int MergeQueuedPins(IReadOnlyList<GameLinkPin> received, string folder)
    {
        int first = Settings.Pins.Count;
        int added = GameLinkPins.Merge(Settings.Pins, received, folder);
        if (ProjectPath is null)
            for (int i = first; i < Settings.Pins.Count; i++)
            {
                var pin = Settings.Pins[i];
                _queuedPins.TryAdd(pin.Id, pin);
            }
        return added;
    }

    private Dictionary<string, string> FolderSaveContent() => ProjectStore.FolderSaveContent(Settings, _queuedPins, World);

    /// <summary>Lists project-only work that changed since the folder was opened or saved.</summary>
    public IReadOnlyList<string> FolderSaveChanges()
    {
        if (SaveFolder(saveAs: false) is null) return [];
        return FolderSaveContent().Where(part => part.Value != _folderSaveBaseline[part.Key])
            .Select(part => part.Key).ToArray();
    }

    /// <summary>
    /// Gets a project save ready: Save As to another name forgets the export folder, the world takes the file's name,
    /// and the settings to write are copied with <paramref name="entry"/> added. Then write
    /// <see cref="ProjectSave.Settings"/> and call <see cref="EndProjectSave"/>, or <see cref="FailProjectSave"/> if the write failed.
    /// If the copy fails (for example a damaged bridge record), the name and the export folder are put back before the
    /// exception goes on, as after a failed write.
    /// </summary>
    public ProjectSave BeginProjectSave(string path, bool saveAs, HistoryEntry entry)
    {
        var world = World ?? throw new InvalidOperationException("No world is open.");
        var before = new ProjectSave.Before(world, world.Name, Settings, SavePath, Settings.ExportFolder, Settings.ExportHasChanges);
        bool forgotExport = saveAs && Settings.ForgetExportForSaveAs(world.Name, path);
        if (forgotExport) SavePath = null;
        world.Name = Path.GetFileNameWithoutExtension(path);
        ProjectStore.ProjectSettings settings;
        try
        {
            settings = CopySettings();
        }
        catch
        {
            Restore(before, forgotExport);
            throw;
        }
        settings.History.Add(entry);
        return new ProjectSave(path, settings, forgotExport, before, _revision, undo.Position);
    }

    /// <summary>
    /// The project was written: it is the file Save writes to, what was saved is no longer unsaved, and the recovery
    /// copy is deleted. A change made while the save ran stays unsaved.
    /// </summary>
    public void EndProjectSave(ProjectSave save)
    {
        ProjectPath = save.Path;
        HasSavedLandDraft = save.Settings.LandDraft is not null;
        _dirty = _revision != save.Revision;
        undo.MarkSaved(save.Position);
        autosaves.Discard();
    }

    /// <summary>The project could not be written: the world's name and the export folder are as they were.</summary>
    public void FailProjectSave(ProjectSave save) => Restore(save.State, save.ForgotExport);

    private void Restore(ProjectSave.Before before, bool forgotExport)
    {
        before.World.Name = before.Name;
        if (!forgotExport) return;
        SavePath = before.SavePath;
        before.Settings.ExportFolder = before.ExportFolder;
        before.Settings.ExportHasChanges = before.ExportHasChanges;
    }

    /// <summary>A project save under way. See <see cref="BeginProjectSave"/>.</summary>
    public sealed class ProjectSave
    {
        /// <summary>What a failed save puts back.</summary>
        internal sealed record Before(World World, string Name, ProjectStore.ProjectSettings Settings, string? SavePath,
            string? ExportFolder, bool? ExportHasChanges);

        internal ProjectSave(string path, ProjectStore.ProjectSettings settings, bool forgotExport, Before state,
            long revision, object position)
        {
            Path = path;
            Settings = settings;
            ForgotExport = forgotExport;
            State = state;
            Revision = revision;
            Position = position;
        }

        /// <summary>The .7dmap to write.</summary>
        public string Path { get; }

        /// <summary>The settings to write with the world.</summary>
        public ProjectStore.ProjectSettings Settings { get; }

        /// <summary>Save As to another name forgot the export folder, so a player marker from the game no longer applies.</summary>
        public bool ForgotExport { get; }

        internal Before State { get; }
        internal long Revision { get; }
        internal object Position { get; }
    }

    // ---- world folders and export ------------------------------------------------

    /// <summary>
    /// Whether writing to <paramref name="folder"/> needs a new level GUID in main.ttw: true for a folder the world was
    /// neither read from nor last written to, so the game does not take it for the same world. The writer still keeps
    /// the world GUID of a main.ttw already in the folder for the same game version, or of a wrong one (#593).
    /// </summary>
    public bool NeedsNewLevelGuid(string folder) =>
        !WorldFiles.SameFolder(folder, SourcePath) && !WorldFiles.SameFolder(folder, ExportFolder);

    /// <summary>
    /// Gets a write of the world as a game world folder ready: the world takes the folder's name while it is written.
    /// Then write it and call <see cref="EndWorldWrite"/>, or <see cref="FailWorldWrite"/> if the write failed.
    /// </summary>
    public WorldWrite BeginWorldWrite(string folder, bool isExport = false)
    {
        var world = World ?? throw new InvalidOperationException("No world is open.");
        var baseline = ProjectPath is null && !isExport ? FolderSaveContent() : null;
        var write = new WorldWrite(world, folder, world.Name, _revision, undo.Position, isExport, baseline);
        world.Name = Path.GetFileName(folder);
        return write;
    }

    /// <summary>
    /// The world folder was written: it is the folder Save writes to and the last export, with no changes since. A
    /// project keeps its own name and its unsaved changes. For a folder world, only Save advances the baseline for
    /// project-only changes. Keep the recovery copy while any changes are unsaved.
    /// </summary>
    /// <returns>True if the folder is for another game world than the last export, so a player marker from the game no longer applies.</returns>
    public bool EndWorldWrite(WorldWrite write)
    {
        if (ProjectPath is not null) write.World.Name = write.OldName;
        bool otherGameWorld = !string.Equals(GameLinkWorld.ExportName(ExportFolder), GameLinkWorld.ExportName(write.Folder),
            StringComparison.OrdinalIgnoreCase);
        SavePath = write.Folder;
        _exportPosition = write.Position;
        Settings.ExportHasChanges = false;
        if (ProjectPath is null)
        {
            SourcePath ??= write.Folder;
            if (!write.IsExport && write.FolderSaveBaseline is { } baseline) _folderSaveBaseline = baseline;
            _dirty = _revision != write.Revision || FolderSaveChanges().Count > 0;
            undo.MarkSaved(write.Position);
            if (!IsDirty) autosaves.Discard();
        }
        return otherGameWorld;
    }

    /// <summary>The world folder could not be written: the world's name is as it was.</summary>
    public void FailWorldWrite(WorldWrite write) => write.World.Name = write.OldName;

    /// <summary>A write of the world folder under way. See <see cref="BeginWorldWrite"/>.</summary>
    public sealed class WorldWrite
    {
        internal WorldWrite(World world, string folder, string oldName, long revision, object position, bool isExport,
            Dictionary<string, string>? folderSaveBaseline)
        {
            World = world;
            Folder = folder;
            OldName = oldName;
            Revision = revision;
            Position = position;
            IsExport = isExport;
            FolderSaveBaseline = folderSaveBaseline;
        }

        /// <summary>The world folder to write.</summary>
        public string Folder { get; }

        internal World World { get; }
        internal string OldName { get; }
        internal long Revision { get; }
        internal object Position { get; }
        internal bool IsExport { get; }
        internal Dictionary<string, string>? FolderSaveBaseline { get; }
    }

    /// <summary>
    /// The export folder, which the write changes, and whether there were unsaved edits, noted before an export writes.
    /// See <see cref="EndExport"/>.
    /// </summary>
    public readonly record struct ExportStart(string? Folder, bool HadUnsavedEdits);

    /// <summary>Notes the export folder and whether there are unsaved edits before an export writes the world.</summary>
    public ExportStart BeginExport() => new(ExportFolder, !undo.AtSavePoint);

    /// <summary>
    /// An export wrote <paramref name="folder"/>. A project has something new to save only if the export went to a new
    /// folder, changed data the project saves (<paramref name="savedChanged"/>: a new level GUID, an added or replaced main.ttw or
    /// an added spawn point), or wrote unsaved edits: undoing them goes back to the save point, but the export then
    /// differs from the project, and the saved export status must say so. For a project with no unsaved edits, the new
    /// export status alone is not something to save: the next save stores it (#407). Returns true if a project is open.
    /// </summary>
    public bool EndExport(ExportStart start, string folder, bool savedChanged)
    {
        if (ProjectPath is null) return false;
        if (!WorldFiles.SameFolder(folder, start.Folder) || savedChanged || start.HadUnsavedEdits) MarkSettingsChanged();
        return true;
    }

    /// <summary>
    /// Suggests the parent of the last world folder, unless it belongs to another game's GeneratedWorlds only.
    /// Uses the selected game's GeneratedWorlds (or the default) when there is no usable parent folder.
    /// </summary>
    public (string Location, string Name) ExportSuggestion(GameInstall? install = null,
        IEnumerable<string>? otherGeneratedWorlds = null)
    {
        var world = World ?? throw new InvalidOperationException("No world is open.");
        string generatedWorlds = (install?.UserData ?? GameUserData.Default).GeneratedWorldsDir;
        string location = ExportParent(SavePath ?? SourcePath) ?? generatedWorlds;
        if (install is not null && otherGeneratedWorlds is not null &&
            !ContainsExportLocation(generatedWorlds, location) &&
            otherGeneratedWorlds.Any(folder => ContainsExportLocation(folder, location)))
            location = generatedWorlds;

        string name = SavePath is { } saved ? Path.GetFileName(saved) : world.Name;
        return (location, name);
    }

    private static string? ExportParent(string? worldFolder)
    {
        try
        {
            if (worldFolder is null || Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(worldFolder))
                is not { Length: > 0 }) return null;
            return Path.GetDirectoryName(WorldFiles.NormalizeFolder(worldFolder));
        }
        catch (Exception ex) when (FileErrors.IsBadInput(ex)) { return null; }
    }

    private static bool ContainsExportLocation(string folder, string location)
    {
        try { return WorldFiles.SameFolder(location, folder) || WorldFiles.IsInside(location, folder); }
        catch (Exception ex) when (FileErrors.IsBadInput(ex)) { return false; }
    }
}
