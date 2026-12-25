using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

/// <summary>
/// The open document: what New, Open, Save, Save As and Export do to the project settings and the unsaved-changes
/// flag, and when the recovery copy is deleted.
/// </summary>
public sealed class ProjectDocumentTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mapeditor-document-").FullName;
    private readonly UndoStack _undo = new();
    private readonly EditRunner _edits;
    private readonly AutosaveStore _autosaves;
    private readonly ProjectDocument _document;

    public ProjectDocumentTests()
    {
        _edits = new EditRunner(_undo);
        _autosaves = new AutosaveStore(RecoveryFolder);
        _document = new ProjectDocument(_undo, _autosaves);
    }

    public void Dispose()
    {
        _autosaves.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private string RecoveryFolder => Path.Combine(_dir, "autosave");

    private string In(string name) => Path.Combine(_dir, name);

    [Fact]
    public void ReplacingTheExportOnDiskMarksItOutOfDateWithoutChangingTheOpenDocument()
    {
        var world = OpenFolder();
        string? source = _document.SourcePath, save = _document.SavePath;

        _document.WorldFolderReplaced(In("Other"));
        _document.WorldFolderReplaced("invalid\0folder");
        Assert.False(_document.ExportHasChanges);
        _document.WorldFolderReplaced(In("VALLEY") + Path.DirectorySeparatorChar);

        Assert.True(_document.ExportHasChanges);
        Assert.False(_document.IsDirty);
        Assert.Same(world, _document.World);
        Assert.Equal(source, _document.SourcePath);
        Assert.Equal(save, _document.SavePath);
    }

    /// <summary>New World: no file yet, and unsaved.</summary>
    private World NewWorld(string name = "Fresh")
    {
        var world = TestWorlds.Blank(512, name);
        _document.Replace(world, sourcePath: null);
        _document.SetDirty(true);
        return world;
    }

    /// <summary>Open World Folder.</summary>
    private World OpenFolder(string name = "Valley")
    {
        var world = TestWorlds.Blank(512, name);
        _document.Replace(world, In(name));
        _document.SetDirty(false);
        return world;
    }

    /// <summary>Open a project, last exported to <paramref name="exportFolder"/> with no changes since.</summary>
    private World OpenProject(string file = "Valley.7dmap", string? exportFolder = null)
    {
        var world = TestWorlds.Blank(512, Path.GetFileNameWithoutExtension(file));
        _document.Replace(world, sourcePath: null);
        _document.SetDirty(false);
        var settings = new ProjectStore.ProjectSettings { ExportFolder = exportFolder, ExportHasChanges = exportFolder is null ? null : false };
        _document.UseProject(In(file), settings, recovered: false);
        return world;
    }

    private void Edit(World world) => Assert.True(_edits.Run(world, "Raise", session =>
    {
        session.Touch(world.Height, new GridRect(0, 0, 16, 16));
        world.Height[0, 0]++;
    }));

    private void SaveProject(string path, bool saveAs = false) =>
        _document.EndProjectSave(_document.BeginProjectSave(path, saveAs, HistoryEntry.Event("Save")));

    /// <returns>True if the folder is for another game world than the last export.</returns>
    private bool WriteFolder(string folder) => _document.EndWorldWrite(_document.BeginWorldWrite(folder));

    private bool Export(string folder, bool savedChanged = false)
    {
        var start = _document.BeginExport();
        _document.EndWorldWrite(_document.BeginWorldWrite(folder, isExport: true));
        return _document.EndExport(start, folder, savedChanged);
    }

    [Fact]
    public void Folder_save_lists_project_work_and_ignores_metadata()
    {
        OpenFolder();
        var settings = _document.Settings;
        settings.Generator = new GeneratorSettings();
        _document.SetFolderSaveBaseline();

        settings.GameFolder = In("Game");
        settings.GameVersion = "3.0";
        settings.ExportFolder = In("Export");
        settings.ExportHasChanges = true;
        settings.PrefabFacts.Add(new("House", new(10, 10, 10), 0, 0, [], 1, true, false, false));
        settings.History.Add(HistoryEntry.Event("Open world"));
        settings.PendingPinAcks["Valley"] = Guid.NewGuid();
        Assert.Empty(_document.FolderSaveChanges());

        settings.CameraPaths.Current.Points.Add(new(20, 30));
        settings.Generator.WorldSeed++;
        settings.Pins.Add(new(Guid.NewGuid(), 1, 2, 3, 0, "Valley", "Test", DateTimeOffset.UnixEpoch, "Look here"));
        settings.Bridges.Add(new() { Line = 10 });
        settings.LandGuide = new() { Image = [1, 2, 3] };
        settings.LandDraft = new() { Boxes = [new(8, 16, 192, 256)] };
        Assert.Equal(["camera path", "Generate settings and plans", "pins", "bridges", "land guide", "land draft"],
            _document.FolderSaveChanges());

        WriteFolder(In("Valley"));
        settings.LandGuide = settings.LandGuide.Clone();
        settings.LandGuide.Image = [1, 2, 3];
        Assert.Empty(_document.FolderSaveChanges());
        settings.LandGuide.Image = [1, 2, 4];
        Assert.Equal(["land guide"], _document.FolderSaveChanges());
    }

    [Fact]
    public void Folder_save_counts_camera_path_edits_but_not_the_selection()
    {
        OpenFolder();
        var paths = _document.Settings.CameraPaths;
        var first = paths.Current;
        var second = paths.Add();
        Assert.Equal(["camera path"], _document.FolderSaveChanges());
        _document.SetFolderSaveBaseline();

        Assert.True(paths.Select(first));
        Assert.Empty(_document.FolderSaveChanges());
        Assert.True(paths.Rename(second, "Harbour"));
        Assert.Equal(["camera path"], _document.FolderSaveChanges());
    }

    [Fact]
    public void Folder_save_uses_content_restored_by_undo()
    {
        var world = OpenFolder();
        var generator = new GeneratorSettings();
        _document.Settings.Generator = generator;
        _document.SetFolderSaveBaseline();

        Assert.True(_edits.Run(world, "Complete stage", session =>
        {
            GeneratorEditState.Touch(session, generator, trackCompletion: true);
            generator.Done.Add(GeneratorStage.Spawns);
        }));
        Assert.Equal(["Generate settings and plans"], _document.FolderSaveChanges());
        Assert.NotNull(_undo.Undo());
        Assert.Empty(_document.FolderSaveChanges());
        Assert.NotNull(_undo.Redo());
        Assert.Equal(["Generate settings and plans"], _document.FolderSaveChanges());
    }

    [Fact]
    public async Task Folder_save_advances_baseline_only_on_success_and_keeps_later_changes()
    {
        OpenFolder();
        _document.Settings.CameraPaths.Current.Height++;
        _document.MarkSettingsChanged();
        Assert.True(await _document.AutosaveAsync());

        var failed = _document.BeginWorldWrite(In("Valley"));
        _document.FailWorldWrite(failed);
        Assert.Equal(["camera path"], _document.FolderSaveChanges());
        Assert.True(_document.IsDirty);
        Assert.True(File.Exists(_autosaves.CopyPath));

        var written = _document.BeginWorldWrite(In("Valley"));
        _document.Settings.Bridges.Add(new() { Line = 10 });
        _document.MarkSettingsChanged();
        _document.EndWorldWrite(written);
        Assert.Equal(["bridges"], _document.FolderSaveChanges());
        Assert.True(_document.IsDirty);
        Assert.True(File.Exists(_autosaves.CopyPath));

        WriteFolder(In("Valley"));
        Assert.Empty(_document.FolderSaveChanges());
        Assert.False(_document.IsDirty);
        Assert.False(File.Exists(_autosaves.CopyPath));
    }

    [Fact]
    public void First_export_uses_the_empty_folder_baseline_and_opening_a_world_resets_it()
    {
        NewWorld();
        _document.Settings.CameraPaths.Current.Height++;
        _document.SetFolderSaveBaseline();
        Assert.Empty(_document.FolderSaveChanges());
        Export(In("Fresh"));
        Assert.Equal(["camera path"], _document.FolderSaveChanges());
        OpenFolder("Other");
        Assert.Empty(_document.FolderSaveChanges());
    }

    [Fact]
    public async Task Export_of_an_open_folder_keeps_camera_changes_and_asks_on_close()
    {
        var world = OpenFolder();
        _document.Settings.CameraPaths.Current.Points.Add(new(20, 30));
        _document.MarkSettingsChanged();
        Edit(world);
        Assert.True(await _document.AutosaveAsync());

        Export(In("Valley"));

        Assert.True(_undo.AtSavePoint);
        Assert.True(_document.IsDirty);
        Assert.True(File.Exists(_autosaves.CopyPath));
        Assert.False(await _document.ConfirmDiscardAsync(name =>
        {
            Assert.Equal("Valley", name);
            return SaveAnswer.Save;
        }, () =>
        {
            Assert.Equal(In("Valley"), _document.SaveFolder(saveAs: false));
            Assert.Equal(["camera path"], _document.FolderSaveChanges());
            return Task.FromResult(false); // Cancel the folder save.
        }));
        Assert.True(_document.IsDirty);
        Assert.True(File.Exists(_autosaves.CopyPath));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task First_export_keeps_new_or_recovered_generate_plans_unsaved(bool recover)
    {
        var world = NewWorld();
        var generator = _document.Settings.Generator = new GeneratorSettings();
        Assert.True(_edits.Run(world, "Complete stage", session =>
        {
            GeneratorEditState.Touch(session, generator, trackCompletion: true);
            generator.Done.Add(GeneratorStage.Spawns);
        }));
        Assert.True(await _document.AutosaveAsync());
        if (recover)
        {
            string path = _autosaves.CopyPath;
            var recoveredWorld = ProjectStore.Load(path, out var recoveredSettings);
            _document.Replace(recoveredWorld, sourcePath: null, recoveryPath: path);
            _document.UseProject(path, recoveredSettings, recovered: true);
            _document.SetDirty(true);
        }

        Export(In("Fresh"));

        Assert.Equal(In("Fresh"), _document.SaveFolder(saveAs: false));
        Assert.Equal(["Generate settings and plans"], _document.FolderSaveChanges());
        Assert.True(_document.IsDirty);
        Assert.True(File.Exists(_autosaves.CopyPath));
        Assert.True(await _document.ConfirmDiscardAsync(_ => SaveAnswer.Save, () =>
        {
            Assert.Equal(["Generate settings and plans"], _document.FolderSaveChanges());
            WriteFolder(In("Fresh")); // Save World Only.
            return Task.FromResult(true);
        }));
        Assert.Empty(_document.FolderSaveChanges());
        Assert.False(_document.IsDirty);
        Assert.False(File.Exists(_autosaves.CopyPath));
    }

    [Fact]
    public void Folder_save_ignores_queued_originals_but_detects_edits_and_deletions()
    {
        OpenFolder();
        var pin = new GameLinkPin(Guid.NewGuid(), 1, 2, 3, 0, "Valley", "Test", DateTimeOffset.UnixEpoch, "Look here");
        Assert.Equal(1, _document.MergeQueuedPins([pin], In("Valley")));
        _document.Settings.PendingPinAcks[GameLinkPins.WorldKey(pin.World)] = pin.Id;
        Assert.Empty(_document.FolderSaveChanges());
        WriteFolder(In("Valley"));

        _document.Settings.Pins[0] = new(pin.Id, pin.X, pin.Y, pin.Z, pin.Yaw, pin.World, pin.Save, pin.Time, "Edited");
        Assert.Equal(["pins"], _document.FolderSaveChanges());
        _document.Settings.Pins[0] = new(pin.Id, pin.X, pin.Y, pin.Z, pin.Yaw, pin.World, pin.Save, pin.Time, pin.Note);
        Assert.Empty(_document.FolderSaveChanges());
        _document.Settings.Pins.Clear();
        Assert.Equal(["pins"], _document.FolderSaveChanges());
        WriteFolder(In("Valley"));
        Assert.Empty(_document.FolderSaveChanges());

        OpenFolder();
        Assert.Equal(1, _document.MergeQueuedPins([pin], In("Valley")));
        Assert.Empty(_document.FolderSaveChanges());
    }

    [Fact]
    public async Task Autosave_keeps_the_land_draft_and_project_save_tracks_its_presence()
    {
        NewWorld();
        var settings = _document.Settings;
        settings.Generator = new GeneratorSettings();
        settings.Generator.Terrain.Shape.Kind = LandShapeKind.Drawn;
        var draft = new LandDrawing { Boxes = [new(8, 16, 192, 256)] };
        settings.LandDraft = draft;
        _document.MarkSettingsChanged();

        Assert.True(await _document.AutosaveAsync());
        Assert.False(_document.HasSavedLandDraft);
        ProjectStore.Load(_autosaves.CopyPath, out var recovered);
        Assert.True(draft.SameLand(Assert.IsType<LandDrawing>(recovered.LandDraft)));

        _document.UseProject(_autosaves.CopyPath, recovered, recovered: true);
        Assert.True(_document.HasSavedLandDraft);
        recovered.LandDraft = null;
        _document.MarkSettingsChanged();
        Assert.True(_document.HasSavedLandDraft);
        SaveProject(In("Fresh.7dmap"));
        Assert.False(_document.HasSavedLandDraft);

        recovered.LandDraft = draft;
        _document.MarkSettingsChanged();
        SaveProject(In("Fresh.7dmap"));
        Assert.True(_document.HasSavedLandDraft);
        Assert.False(_document.IsDirty);
    }

    [Fact]
    public void Land_mode_cancel_on_a_saved_project_leaves_it_unchanged()
    {
        NewWorld();
        SaveProject(In("Clean.7dmap"));
        var session = _document.BeginLandSession();
        _document.Settings.LandDraft = new LandDrawing { Boxes = [new(8, 16, 192, 256)] };
        _document.MarkLandChanged(session);
        _document.MarkLandChanged(session);
        Assert.True(_document.IsDirty);

        _document.Settings.LandDraft = null;
        _document.EndLandSession(session);
        Assert.False(_document.IsDirty);
    }

    [Fact]
    public void Land_mode_cancel_keeps_other_changes_and_a_saved_draft_unsaved()
    {
        NewWorld();
        SaveProject(In("Clean.7dmap"));
        var session = _document.BeginLandSession();
        _document.MarkLandChanged(session);
        _document.MarkSettingsChanged();
        _document.EndLandSession(session);
        Assert.True(_document.IsDirty);

        _document.Settings.LandDraft = new LandDrawing { Boxes = [new(8, 16, 192, 256)] };
        SaveProject(In("Clean.7dmap"));
        session = _document.BeginLandSession();
        _document.Settings.LandDraft = null;
        _document.EndLandSession(session);
        Assert.True(_document.IsDirty);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Undo_build_world_keeps_a_changed_drawing_unsaved(bool changed)
    {
        var world = NewWorld();
        var settings = _document.Settings;
        settings.Generator = new GeneratorSettings();
        var shape = settings.Generator.Terrain.Shape;
        shape.Kind = LandShapeKind.Drawn;
        var savedDrawing = new LandDrawing { Boxes = [new(8, 16, 192, 256)] };
        shape.Drawing = savedDrawing;
        string path = In("Island.7dmap");
        SaveProject(path);

        var landSession = _document.BeginLandSession();
        var drawing = new LandDrawing { Boxes = [new(8, 16, changed ? 224 : 192, 256)] };
        settings.LandDraft = drawing;
        _document.MarkLandChanged(landSession);

        Assert.True(_edits.Run(world, "Build World", session =>
        {
            session.BuildsWorld = true;
            session.Touch(world.Height, new GridRect(0, 0, 1, 1));
            world.Height[0, 0]++;
            shape.Drawing = drawing;
        }));
        _document.MarkLandBuilt(savedDrawing, drawing);
        settings.LandDraft = null;
        _document.EndLandSession(landSession);

        Assert.True(_document.IsDirty);
        Assert.True(_undo.Undo()!.BuildsWorld);
        Assert.True(_undo.AtSavePoint);
        Assert.Same(drawing, shape.Drawing);
        Assert.Equal(changed, _document.IsDirty);

        Assert.True(_undo.Redo()!.BuildsWorld);
        Assert.True(_document.IsDirty);
        SaveProject(path);
        Assert.False(_document.IsDirty);
        _undo.Undo();
        Assert.True(_document.IsDirty);
        _undo.Redo();
        Assert.False(_document.IsDirty);
    }

    // ---- opening ---------------------------------------------------------------

    [Fact]
    public void A_world_folder_opens_saved_and_Save_writes_back_to_it()
    {
        OpenFolder();
        Assert.False(_document.IsDirty);
        Assert.Equal(In("Valley"), _document.SaveFolder(saveAs: false));
        Assert.Null(_document.SaveFolder(saveAs: true));
        Assert.Equal(In("Valley"), _document.ExportFolder);
        Assert.False(_document.ExportHasChanges);
        Assert.Equal(In("Valley"), _document.ReopenPath);
    }

    [Fact]
    public void A_new_world_is_unsaved_with_no_export_and_Save_asks_for_a_project()
    {
        NewWorld();
        Assert.True(_document.IsDirty);
        Assert.Null(_document.ExportFolder);
        Assert.Null(_document.ExportHasChanges);
        Assert.Null(_document.SaveFolder(saveAs: false));
        Assert.Null(_document.ReopenPath);
    }

    [Fact]
    public void A_project_saves_to_its_file_and_knows_its_last_export()
    {
        OpenProject(exportFolder: In("Valley"));
        Assert.False(_document.IsDirty);
        Assert.Null(_document.SaveFolder(saveAs: false));
        Assert.Equal(In("Valley.7dmap"), _document.ProjectPath);
        Assert.Equal(In("Valley"), _document.ExportFolder);
        Assert.False(_document.ExportHasChanges);
        Assert.Equal(In("Valley.7dmap"), _document.ReopenPath);
    }

    [Fact]
    public void An_edit_is_unsaved_and_undoing_it_back_to_the_save_point_is_not()
    {
        var world = OpenFolder();
        Edit(world);
        Assert.True(_document.IsDirty);
        Assert.True(_document.ExportHasChanges);

        _undo.Undo();
        Assert.False(_document.IsDirty);
        Assert.False(_document.ExportHasChanges);
    }

    [Fact]
    public void A_changed_setting_is_unsaved_and_needs_a_world()
    {
        Assert.False(_document.MarkSettingsChanged());
        Assert.False(_document.IsDirty);

        OpenFolder();
        Assert.True(_document.MarkSettingsChanged());
        Assert.True(_document.IsDirty);
    }

    [Fact]
    public void Another_world_starts_with_new_settings_and_an_empty_history()
    {
        var first = OpenProject(exportFolder: In("Valley"));
        Edit(first);
        var firstSettings = _document.Settings;

        OpenFolder("Hills");
        Assert.NotSame(firstSettings, _document.Settings);
        Assert.False(_undo.CanUndo);
        Assert.False(_document.IsDirty);
        Assert.Null(_document.ProjectPath);
        Assert.Equal(In("Hills"), _document.ExportFolder);
    }

    // ---- save ------------------------------------------------------------------

    [Fact]
    public async Task Saving_a_project_saves_the_work_and_deletes_the_recovery_copy()
    {
        var world = NewWorld();
        Edit(world);
        Assert.True(await _document.AutosaveAsync());
        Assert.True(File.Exists(_autosaves.CopyPath));

        var entry = HistoryEntry.Event("Save: Mine.7dmap");
        var save = _document.BeginProjectSave(In("Mine.7dmap"), saveAs: false, entry);
        Assert.Equal("Mine", world.Name);
        // The entry goes into the copy that is written; the History panel adds it to the live list itself.
        Assert.Contains(entry, save.Settings.History);
        Assert.DoesNotContain(entry, _document.Settings.History);
        _document.EndProjectSave(save);

        Assert.False(_document.IsDirty);
        Assert.Equal(In("Mine.7dmap"), _document.ProjectPath);
        Assert.Null(_document.SaveFolder(saveAs: false));
        Assert.False(File.Exists(_autosaves.CopyPath));
    }

    [Fact]
    public void A_change_made_while_a_save_runs_stays_unsaved()
    {
        var world = NewWorld();
        var save = _document.BeginProjectSave(In("Mine.7dmap"), saveAs: false, HistoryEntry.Event("Save"));
        _document.MarkSettingsChanged();
        _document.EndProjectSave(save);
        Assert.True(_document.IsDirty);

        save = _document.BeginProjectSave(In("Mine.7dmap"), saveAs: false, HistoryEntry.Event("Save"));
        Edit(world);
        _document.EndProjectSave(save);
        Assert.True(_document.IsDirty);

        // The save point is where the save started, so undoing the edit made during it is not a change.
        _undo.Undo();
        Assert.False(_document.IsDirty);
    }

    [Fact]
    public void Save_as_another_name_forgets_the_export_folder_and_the_same_name_keeps_it()
    {
        var world = OpenProject(exportFolder: In("Valley"));

        var sameName = _document.BeginProjectSave(In(Path.Combine("copies", "Valley.7dmap")), saveAs: true, HistoryEntry.Event("Save As"));
        Assert.False(sameName.ForgotExport);
        Assert.Equal(In("Valley"), sameName.Settings.ExportFolder);
        _document.EndProjectSave(sameName);
        Assert.Equal(In("Valley"), _document.ExportFolder);

        var otherName = _document.BeginProjectSave(In("Hills.7dmap"), saveAs: true, HistoryEntry.Event("Save As"));
        Assert.True(otherName.ForgotExport);
        Assert.Null(otherName.Settings.ExportFolder);
        Assert.Null(otherName.Settings.ExportHasChanges);
        _document.EndProjectSave(otherName);
        Assert.Equal("Hills", world.Name);
        Assert.Equal(In("Hills.7dmap"), _document.ProjectPath);
        Assert.Null(_document.ExportFolder);
    }

    [Fact]
    public void A_failed_save_as_puts_back_the_name_and_the_export_folder()
    {
        var world = OpenProject(exportFolder: In("Valley"));
        _document.MarkSettingsChanged();

        var save = _document.BeginProjectSave(In("Hills.7dmap"), saveAs: true, HistoryEntry.Event("Save As"));
        Assert.Null(_document.ExportFolder);
        _document.FailProjectSave(save);

        Assert.Equal("Valley", world.Name);
        Assert.Equal(In("Valley"), _document.SavePath);
        Assert.Equal(In("Valley"), _document.Settings.ExportFolder);
        Assert.False(_document.Settings.ExportHasChanges);
        Assert.Equal(In("Valley.7dmap"), _document.ProjectPath);
        Assert.True(_document.IsDirty);
    }

    [Fact]
    public void A_save_as_whose_settings_cannot_be_copied_puts_back_the_name_and_the_export_folder()
    {
        var world = OpenProject(exportFolder: In("Valley"));
        // A damaged project can load a bridge with no prefab list, and copying it for the save then fails.
        _document.Settings.Bridges.Add(new Ops.PlacedBridge { Prefabs = null! });

        Assert.ThrowsAny<ArgumentException>(() => _document.BeginProjectSave(In("Hills.7dmap"), saveAs: true, HistoryEntry.Event("Save As")));

        Assert.Equal("Valley", world.Name);
        Assert.Equal(In("Valley"), _document.SavePath);
        Assert.Equal(In("Valley"), _document.ExportFolder);
        Assert.False(_document.Settings.ExportHasChanges);
    }

    // ---- world folders and export ------------------------------------------------

    [Fact]
    public async Task Writing_a_world_edited_as_a_folder_saves_it_and_deletes_the_recovery_copy()
    {
        var world = OpenFolder();
        Edit(world);
        Assert.True(await _document.AutosaveAsync());

        Assert.False(Export(In("Valley")));
        Assert.False(_document.IsDirty);
        Assert.False(_document.ExportHasChanges);
        Assert.False(File.Exists(_autosaves.CopyPath));
    }

    [Fact]
    public void A_new_world_written_to_a_folder_then_saves_to_that_folder()
    {
        var world = NewWorld();
        Export(In("Fresh 2"));
        Assert.Equal("Fresh 2", world.Name);
        Assert.Equal(In("Fresh 2"), _document.SourcePath);
        Assert.Equal(In("Fresh 2"), _document.SaveFolder(saveAs: false));
        Assert.False(_document.IsDirty);
    }

    [Fact]
    public async Task Exporting_a_project_keeps_its_name_its_unsaved_changes_and_its_recovery_copy()
    {
        var world = OpenProject();
        Edit(world);
        Assert.True(await _document.AutosaveAsync());

        var start = _document.BeginExport();
        var write = _document.BeginWorldWrite(In("Valley export"));
        Assert.Equal("Valley export", world.Name);
        _document.EndWorldWrite(write);
        Assert.True(_document.EndExport(start, In("Valley export"), savedChanged: false));

        Assert.Equal("Valley", world.Name);
        Assert.True(_document.IsDirty);
        Assert.True(File.Exists(_autosaves.CopyPath));
        Assert.Equal(In("Valley export"), _document.ExportFolder);
        Assert.False(_document.ExportHasChanges);
        Assert.Null(_document.SaveFolder(saveAs: false));
    }

    [Theory]
    [InlineData("Valley", false, false, false)] // the same folder again, nothing new
    [InlineData("Valley 2", false, false, true)] // a new folder
    [InlineData("Valley", true, false, true)] // a new level GUID or an added spawn point
    [InlineData("Valley", false, true, false)] // edits since the last export, saved in the project (#407)
    public void An_export_makes_a_saved_project_changed_only_for_a_new_folder_or_new_saved_data(
        string folder, bool savedChanged, bool editFirst, bool changed)
    {
        var world = OpenProject(exportFolder: In("Valley"));
        if (editFirst)
        {
            // Saved in the project, but not exported.
            Edit(world);
            SaveProject(In("Valley.7dmap"));
        }
        Assert.False(_document.IsDirty);

        Assert.True(Export(In(folder), savedChanged));
        Assert.Equal(changed, _document.IsDirty);
    }

    [Theory]
    [InlineData(true)] // edits since the last export, saved in the project
    [InlineData(null)] // not known: an older project
    public void An_export_to_the_same_folder_leaves_a_saved_project_saved_and_the_next_save_stores_the_export_status(bool? hasChanges)
    {
        var world = OpenProject(exportFolder: In("Valley"));
        if (hasChanges is null) _document.Settings.ExportHasChanges = null;
        else
        {
            Edit(world);
            SaveProject(In("Valley.7dmap"));
        }
        Assert.Equal(hasChanges, _document.ExportHasChanges);

        Assert.True(Export(In("Valley")));
        Assert.False(_document.IsDirty);
        Assert.False(_document.ExportHasChanges);

        var save = _document.BeginProjectSave(In("Valley.7dmap"), saveAs: false, HistoryEntry.Event("Save"));
        Assert.False(save.Settings.ExportHasChanges);
        _document.EndProjectSave(save);
        Assert.False(_document.IsDirty);
        Assert.False(_document.ExportHasChanges);
    }

    [Fact]
    public void An_export_of_unsaved_edits_keeps_the_project_unsaved_after_they_are_undone_until_a_save_stores_the_export_status()
    {
        var world = OpenProject(exportFolder: In("Valley"));
        Edit(world);
        Assert.True(Export(In("Valley")));
        Assert.True(_document.IsDirty);

        // The world is as it was saved, but the export is not.
        _undo.Undo();
        Assert.True(_document.IsDirty);
        Assert.True(_document.ExportHasChanges);

        var save = _document.BeginProjectSave(In("Valley.7dmap"), saveAs: false, HistoryEntry.Event("Save"));
        Assert.True(save.Settings.ExportHasChanges);
        _document.EndProjectSave(save);
        Assert.False(_document.IsDirty);
        Assert.True(_document.ExportHasChanges);
    }

    [Fact]
    public void An_export_to_the_same_folder_keeps_a_changed_setting_unsaved()
    {
        OpenProject(exportFolder: In("Valley"));
        _document.MarkSettingsChanged();
        Assert.True(Export(In("Valley")));
        Assert.True(_document.IsDirty);
    }

    [Fact]
    public void A_new_level_GUID_is_needed_only_for_a_folder_the_world_was_not_read_from_or_written_to()
    {
        OpenFolder();
        Assert.False(_document.NeedsNewLevelGuid(In("Valley")));
        Assert.False(_document.NeedsNewLevelGuid(In("valley") + Path.DirectorySeparatorChar));
        Assert.True(_document.NeedsNewLevelGuid(In("Copy")));

        WriteFolder(In("Copy"));
        Assert.False(_document.NeedsNewLevelGuid(In("Copy")));
        Assert.False(_document.NeedsNewLevelGuid(In("Valley")));
        Assert.True(_document.NeedsNewLevelGuid(In("Other")));
    }

    [Fact]
    public void Writing_a_folder_for_another_game_world_says_the_player_marker_no_longer_applies()
    {
        OpenProject(exportFolder: In("Valley"));
        Assert.False(WriteFolder(Path.Combine(_dir, "elsewhere", "valley")));
        Assert.True(WriteFolder(In("Hills")));
    }

    [Fact]
    public void A_failed_write_puts_the_project_name_back_and_changes_nothing_else()
    {
        var world = OpenProject();
        var write = _document.BeginWorldWrite(In("Valley export"));
        Assert.Equal("Valley export", world.Name);
        _document.FailWorldWrite(write);

        Assert.Equal("Valley", world.Name);
        Assert.Null(_document.ExportFolder);
        Assert.False(_document.IsDirty);
    }

    [Fact]
    public void Export_suggests_the_folder_last_written_and_its_name()
    {
        OpenProject(exportFolder: In(Path.Combine("worlds", "Valley 2")));
        Assert.Equal((In("worlds"), "Valley 2"), _document.ExportSuggestion());

        OpenFolder("Hills");
        Assert.Equal((_dir, "Hills"), _document.ExportSuggestion());

        NewWorld("Fresh");
        Assert.Equal("Fresh", _document.ExportSuggestion().Name);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Export_suggests_the_selected_game_location_for_a_world_from_another_game(bool exported, bool nested)
    {
        var install = ExportTestInstall();
        string other = In(Path.Combine("other-profile", "UndeadLegacy", "GeneratedWorlds"));
        string location = nested ? Path.Combine(other, "Maps") : other;
        string worldFolder = Path.Combine(location, "Valley 2");
        if (exported) OpenProject(exportFolder: worldFolder);
        else OpenFolder(worldFolder);

        string[] otherFolders = ["bad\0path", other.ToUpperInvariant() + Path.DirectorySeparatorChar];
        Assert.Equal((install.UserData.GeneratedWorldsDir, "Valley 2"), _document.ExportSuggestion(install, otherFolders));
        Assert.Equal((location, "Valley 2"), _document.ExportSuggestion(null, otherFolders));
    }

    [Theory]
    [InlineData("GeneratedWorlds")]
    [InlineData("GeneratedWorlds/Maps")]
    [InlineData("GeneratedWorlds-backup")]
    public void Export_keeps_a_shared_game_location_or_a_custom_location(string relativeLocation)
    {
        var install = ExportTestInstall();
        string location = Path.GetFullPath(Path.Combine(install.UserData.Root, relativeLocation));
        OpenProject(exportFolder: Path.Combine(location, "Valley 2"));

        string[] otherFolders = [install.UserData.GeneratedWorldsDir.ToUpperInvariant()];
        Assert.Equal((location, "Valley 2"), _document.ExportSuggestion(install, otherFolders));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("bad\0path")]
    public void Export_falls_back_to_generated_worlds_without_a_usable_parent(string? location)
    {
        var install = ExportTestInstall();
        if (location is null) NewWorld("Valley 2");
        else OpenProject(exportFolder: Path.Combine(_dir, location, "Valley 2"));

        Assert.Equal((install.UserData.GeneratedWorldsDir, "Valley 2"), _document.ExportSuggestion(install));
        Assert.Equal((GameUserData.Default.GeneratedWorldsDir, "Valley 2"), _document.ExportSuggestion());
    }

    private GameInstall ExportTestInstall()
    {
        string root = In("Game");
        string config = Path.Combine(root, "Data", "Config");
        Directory.CreateDirectory(config);
        File.WriteAllText(Path.Combine(config, "biomes.xml"), "<biomes />");
        File.WriteAllText(Path.Combine(config, "rwgmixer.xml"), "<rwgmixer />");
        return GameInstall.Open(root, In("selected-profile"));
    }

    // ---- recovery copy and close -------------------------------------------------

    [Fact]
    public async Task Opening_another_world_or_closing_deletes_the_recovery_copy()
    {
        NewWorld();
        Assert.True(await _document.AutosaveAsync());
        var other = OpenFolder("Other");
        Assert.False(File.Exists(_autosaves.CopyPath));

        Edit(other);
        Assert.True(await _document.AutosaveAsync());
        _document.Clear();
        Assert.False(File.Exists(_autosaves.CopyPath));
        Assert.Null(_document.World);
        Assert.False(_document.IsDirty);
        Assert.Null(_document.ExportFolder);
        Assert.Null(_document.ReopenPath);
    }

    [Fact]
    public async Task A_recovered_autosave_keeps_its_copy_until_its_work_is_saved()
    {
        NewWorld();
        _document.Settings.ExportFolder = In("Fresh");
        Assert.True(await _document.AutosaveAsync());
        _autosaves.Dispose();

        // The editor starts again and recovers the work.
        var undo = new UndoStack();
        using var autosaves = new AutosaveStore(RecoveryFolder);
        var document = new ProjectDocument(undo, autosaves);
        using var claim = autosaves.ClaimRecovery();
        Assert.NotNull(claim);
        var world = ProjectStore.Load(claim.File.FullName, out var settings, out _);
        string recovery = claim.MoveTo(autosaves);
        document.Replace(world, sourcePath: null, recoveryPath: recovery);
        document.SetDirty(true);
        document.UseProject(recovery, settings, recovered: true);
        Assert.True(File.Exists(recovery));
        Assert.True(document.IsDirty);
        Assert.Null(document.ProjectPath);
        Assert.Null(document.SavePath);
        Assert.Null(document.ReopenPath);

        // Its next autosave writes the same copy; saving the work deletes it.
        Assert.True(await document.AutosaveAsync());
        Assert.True(File.Exists(recovery));
        document.EndProjectSave(document.BeginProjectSave(In("Recovered.7dmap"), saveAs: false, HistoryEntry.Event("Save")));
        Assert.False(File.Exists(recovery));
    }

    [Fact]
    public async Task Nothing_unsaved_asks_nothing()
    {
        static SaveAnswer Unexpected(string name) => throw new InvalidOperationException("Asked about " + name);
        static Task<bool> NoSave() => throw new InvalidOperationException("Saved");

        Assert.True(await _document.ConfirmDiscardAsync(Unexpected, NoSave));
        OpenFolder();
        Assert.True(await _document.ConfirmDiscardAsync(Unexpected, NoSave));
    }

    [Theory]
    [InlineData(SaveAnswer.Save, true, true)]
    [InlineData(SaveAnswer.Save, false, false)]
    [InlineData(SaveAnswer.DontSave, false, true)]
    [InlineData(SaveAnswer.Cancel, false, false)]
    public async Task The_answer_to_save_changes_decides_whether_the_world_can_go(SaveAnswer answer, bool saveWorks, bool goesOn)
    {
        var world = OpenFolder();
        Edit(world);
        string? asked = null;
        int saves = 0;

        bool result = await _document.ConfirmDiscardAsync(name =>
        {
            asked = name;
            return answer;
        }, () =>
        {
            saves++;
            return Task.FromResult(saveWorks);
        });

        Assert.Equal("Valley", asked);
        Assert.Equal(answer == SaveAnswer.Save ? 1 : 0, saves);
        Assert.Equal(goesOn, result);
    }

    [Fact]
    public async Task A_stroke_under_way_is_finished_before_the_question_so_its_change_is_asked_about()
    {
        // Ctrl+O while the mouse button is held in a terrain stroke (#322).
        var world = OpenFolder();
        var stroke = _edits.Begin(world, "Raise");
        Assert.True(_edits.Step(stroke, session =>
        {
            session.Touch(world.Height, new GridRect(0, 0, 16, 16));
            world.Height[0, 0]++;
        }));
        Assert.False(_document.IsDirty);

        string? asked = null;
        bool goesOn = await _document.ConfirmDiscardAsync(name =>
        {
            asked = name;
            return SaveAnswer.Cancel;
        }, () => Task.FromResult(true), finishGesture: () => _edits.Commit(stroke));

        Assert.Equal("Valley", asked);
        Assert.False(goesOn);
        Assert.True(_undo.CanUndo);
    }

    [Fact]
    public void A_damaged_or_unwritable_file_is_a_message_and_a_bug_is_not()
    {
        Assert.True(FileErrors.IsBadInput(new System.Text.Json.JsonException()));
        Assert.True(FileErrors.IsBadInput(new InvalidDataException()));
        Assert.False(FileErrors.IsBadInput(new NullReferenceException()));
        Assert.True(FileErrors.IsWriteError(new UnauthorizedAccessException()));
        Assert.True(FileErrors.IsWriteError(new IOException()));
        Assert.False(FileErrors.IsWriteError(new NullReferenceException()));
    }
}
