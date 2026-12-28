using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Messages;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Tours;
using MapEditor.Core.Validate;
using Microsoft.Win32;

namespace MapEditor.App;

/// <summary>
/// The File commands: New, Open, Open World Folder, Open Recent, Save, Save As, Export and Close, the autosave and
/// recovery, and the question about unsaved changes before the world is replaced or the editor closes. It owns the
/// <see cref="ProjectDocument"/> (which world is open and what is saved) and shows the file dialogs and questions;
/// the main window connects the commands to it and shows the world it opens.
/// </summary>
internal sealed class DocumentController
{
    /// <summary>Where the recovery copies of unsaved work are kept.</summary>
    private static readonly string AutosaveFolder = Path.Combine(
        CacheFolders.SettingsFolder, "autosave");

    internal static readonly string RecentThumbnailsFolder = CacheFolders.RecentThumbnails(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    private readonly Window _window;
    private readonly IDocumentHost _host;
    private readonly MainViewModel _vm;
    private readonly AppSettings _settings;
    private readonly UndoStack _undo;
    private readonly EditRunner _edits;
    private readonly DispatcherTimer _autosaveTimer = new() { Interval = TimeSpan.FromMinutes(5) };
    private readonly HashSet<string> _toldAboutTunnels = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _warnedAboutGames = new(StringComparer.OrdinalIgnoreCase);
    private Task _recentThumbnailWork = Task.CompletedTask;
    private bool _opening; // New, Open or Open World Folder is under way
    private bool _autosaving;
    private bool _closeWhenIdle;
    private bool _confirmingClose;

    /// <param name="window">The main window: the owner of the dialogs, and the window that closes.</param>
    /// <param name="host">The main window's tools and panels.</param>
    /// <param name="undo">The editor's undo history.</param>
    /// <param name="edits">The editor's world edit runner.</param>
    public DocumentController(Window window, IDocumentHost host, MainViewModel vm, AppSettings settings, UndoStack undo, EditRunner edits)
    {
        _window = window;
        _host = host;
        _vm = vm;
        _settings = settings;
        _undo = undo;
        _edits = edits;
        Document = new ProjectDocument(undo, new AutosaveStore(AutosaveFolder));
        _autosaveTimer.Tick += async (_, _) => await AutosaveAsync();
        _autosaveTimer.Start();
    }

    /// <summary>The open world and what is saved of it.</summary>
    public ProjectDocument Document { get; }

    public event EventHandler? RecentThumbnailChanged;

    /// <summary>The window was asked to close while work was running; it closes once that work is done.</summary>
    public bool ClosePending => _closeWhenIdle;

    /// <summary>The user agreed to close or restart, so the close asks nothing more. A failed update restart clears it.</summary>
    public bool CloseConfirmed { get; set; }

    /// <summary>What the editor is doing now, for the rules on which document commands may run.</summary>
    public DocumentActivity Activity => new()
    {
        HasWorld = Document.World is not null,
        Dirty = Document.IsDirty,
        Busy = _vm.IsBusy,
        LandMode = _vm.IsLandMode,
        Gesture = _host.GestureUnderWay,
        Opening = _opening,
        Autosaving = _autosaving,
        PlaytestSaveStep = _host.PlaytestSaveStepRunning,
        AutosaveOn = _vm.Autosave,
        NewLandWorld = _host.IsNewLandWorld,
        ClosePending = _closeWhenIdle,
        ConfirmingClose = _confirmingClose,
        CloseConfirmed = CloseConfirmed,
        DialogOpen = _host.DialogOpen,
        GameLinkRunning = _host.GameLinkRunning,
    };

    // ---- new / open --------------------------------------------------------

    /// <summary>File > New World: asks about unsaved changes, then makes a world from the New World dialog.</summary>
    public async Task NewWorldAsync()
    {
        bool generate = false;
        await OnceAtATime(async () =>
        {
            generate = await CreateNewWorldAsync(ChooseNewWorldOptions);
        });
        if (generate) await _host.GenerateAllAsync();
    }

    public Task DrawNewWorldAsync() => OnceAtATime(() => CreateNewWorldAsync(ChooseDrawLandOptions));

    /// <summary>
    /// The start screen's Quick world: makes a world with the default New World choices at the given size, then runs
    /// Generate all. Cancel during Generate all closes the world again and goes back to the start screen.
    /// </summary>
    public async Task QuickWorldAsync(int size, GeneratorPreset preset)
    {
        if (!Activity.CanOpen || Document.World is not null) return;
        bool generate = false;
        await OnceAtATime(async () =>
        {
            generate = await CreateNewWorldAsync(() => _host.GenerationGameDataReady("Quick World")
                ? new NewWorldRequest(NewWorldGenerator.PresetOptions(_vm.Biomes, LandShapeKind.Edges, size, preset),
                    preset, Generate: true, OfferTour: false)
                : null);
        });
        if (!generate || Document.World is not { } world) return;
        // Like New World's Create & Generate, this runs after OnceAtATime so a close request during it isn't held up.
        // A close asked for before Generate all started stops it without a Cancel: the untouched world goes then too.
        var result = await _host.GenerateAllAsync();
        if ((result == GenerateAllResult.Cancelled || result == GenerateAllResult.Stopped && _closeWhenIdle) && Document.World == world)
            _host.ClearWorld();
    }

    /// <summary>File > Open: asks about unsaved changes, then opens a project or a world chosen in the file dialog.</summary>
    public Task OpenAsync() => OnceAtATime(ChooseAndOpenAsync);

    /// <summary>Asks about unsaved changes, then opens a world folder chosen in the dialog.</summary>
    public Task OpenWorldFolderAsync() => OnceAtATime(ChooseAndOpenWorldFolderAsync);

    /// <summary>
    /// Runs New, Open or Open World Folder once at a time: each waits (for the game data, or the unsaved-changes prompt)
    /// before its dialog shows, and a second click in that time would open a second dialog.
    /// </summary>
    private async Task OnceAtATime(Func<Task> open)
    {
        if (!Activity.CanOpen) return;
        _opening = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            await open();
        }
        finally
        {
            _opening = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private sealed record NewWorldRequest(NewWorldOptions Options, GeneratorPreset? Preset = null, bool Generate = false,
        bool OfferTour = true);

    private NewWorldRequest? ChooseNewWorldOptions()
    {
        var presets = BuiltInPresets.All.Concat(_settings.GeneratorPresets).ToList();
        var preferences = _settings.NewWorld ?? new NewWorldPreferences();
        var dialog = new NewWorldDialog(_vm.Biomes, preferences, presets, DialogAppearance.GetIsModernTheme(_window)) { Owner = _window };
        if (dialog.ShowDialog() != true) return null;
        _settings.NewWorld = dialog.Preferences;
        _settings.Save();
        return new NewWorldRequest(dialog.Options, dialog.Preset, dialog.Generate,
            OfferTour: TourOffer.ForNewWorld(dialog.Generate));
    }

    private NewWorldRequest? ChooseDrawLandOptions()
    {
        if (!_host.GenerationGameDataReady("Draw Your Own Land")) return null;
        var dialog = new DrawLandDialog(_settings.NewWorld?.Size, _vm.IsModernTheme) { Owner = _window };
        if (dialog.ShowDialog() != true) return null;

        int size = dialog.Size;
        _settings.NewWorld = (_settings.NewWorld ?? new NewWorldPreferences()) with { Size = size };
        _settings.Save();

        var preset = BuiltInPresets.All[0];
        var options = NewWorldGenerator.PresetOptions(_vm.Biomes, LandShapeKind.Drawn, size, preset);
        return new NewWorldRequest(options, preset, Generate: false, OfferTour: TourOffer.ForNewWorld(false));
    }

    private async Task<bool> CreateNewWorldAsync(Func<NewWorldRequest?> chooseOptions)
    {
        var previousWorld = Document.World;
        if (!await ConfirmDiscardAsync(finishGesture: true) || !_host.CanResumeWorldWork(previousWorld)) return false;
        await _host.GameDataLoad;
        if (!_host.CanResumeWorldWork(previousWorld) || chooseOptions() is not { } request) return false;
        var options = request.Options;

        _vm.IsBusy = true;
        _vm.Report("Creating " + options.Name + "...", MessageKind.Normal, icon: MessageIcon.Open, names: [options.Name]);
        try
        {
            var install = _host.Install;
            var stamps = _vm.Stamps;
            var world = await Task.Run(() => NewWorldGenerator.Create(options, stamps, LevelFile.LoadTemplate(install)));
            _host.SetWorld(world, sourcePath: null, dirty: true, creating: true);
            _host.BeginHistory($"New world: {world.Name}");
            // The Generate panel takes over from here, starting with the terrain.
            Document.Settings.Generator = GeneratorSettings.ForNewWorld(options.Seed,
                options.Edges ?? [EdgeStyle.Land, EdgeStyle.Land, EdgeStyle.Land, EdgeStyle.Land], options.BaseHeight, options.Shape,
                options.BiomePlan is { } biomePlan ? BiomeLayoutSettings.From(biomePlan, options.Seed, options.Shape) : null,
                options.BiomesByHeight, options.Biome, options.SeaLevel, options.KeepGroundHeight, options.BiomeBlendWidth);
            _host.LoadGeneratorSettings(request.Preset);
            _vm.SidePanelTab = MainViewModel.GenerateTab;
            _vm.ShowSidePanel = true;
            _vm.Status = $"Created {options.Name} ({options.Size} m). Save it with Ctrl+S.";
            if (options.Shape?.Kind == LandShapeKind.Drawn) _host.EnterLandModeForNewWorld();
        }
        finally
        {
            _vm.IsBusy = false;
        }
        _host.TourWorldReady(request.OfferTour);
        return request.Generate;
    }

    private async Task ChooseAndOpenAsync()
    {
        var previousWorld = Document.World;
        if (!await ConfirmDiscardAsync(finishGesture: true) || !_host.CanResumeWorldWork(previousWorld)) return;
        await _host.GameDataLoad;
        if (!_host.CanResumeWorldWork(previousWorld)) return;
        var dialog = new OpenFileDialog
        {
            Title = "Open a project or world",
            Filter = "Projects and worlds (*.7dmap, dtm.raw, map_info.xml)|*.7dmap;dtm.raw;map_info.xml|Projects (*.7dmap)|*.7dmap|All files (*.*)|*.*",
            InitialDirectory = _settings.LastWorldFolder is { } last && Directory.Exists(Path.GetDirectoryName(last))
                ? Path.GetDirectoryName(last)!
                : UserData.GeneratedWorldsDir,
        };
        if (dialog.ShowDialog(_window) != true) return;
        if (dialog.FileName.EndsWith(ProjectStore.Extension, StringComparison.OrdinalIgnoreCase)) await OpenProjectAsync(dialog.FileName);
        else await OpenWorldAsync(Path.GetDirectoryName(dialog.FileName)!);
    }

    /// <summary>Opens a .7dmap project, or a recovery copy of unsaved work, which is then not linked to its file.</summary>
    public async Task OpenProjectAsync(string path, AutosaveStore.RecoveryCopy? recovery = null, string? startupPath = null)
    {
        bool recovered = recovery is not null;
        _vm.IsBusy = true;
        string fileName = Path.GetFileName(path);
        _vm.Report("Loading " + fileName + "...", MessageKind.Normal, icon: MessageIcon.Open, names: [fileName]);
        try
        {
            var sw = Stopwatch.StartNew();
            ProjectStore.ProjectSettings settings = new();
            string? missingWorldFilesWarning = null;
            var world = await Task.Run(() => ProjectStore.Load(path, out settings, out missingWorldFilesWarning));
            await _host.GameDataLoad;
            string? gameFolderWarning = await SelectProjectGameFolderAsync(settings);
            if (_closeWhenIdle || !_window.IsLoaded) return;
            string? recoveryPath = recovery?.MoveTo(Document.Autosaves);
            _host.SetWorld(world, sourcePath: null, dirty: recovered, recoveryPath: recoveryPath);
            Document.UseProject(path, settings, recovered);
            CapturePrefabFacts();
            _host.ShowProject(settings, recovered,
                recovered ? $"Recover autosave: {world.Name}" : $"Open project: {Path.GetFileName(path)}");
            if (gameFolderWarning is not null) _vm.Report(gameFolderWarning, MessageKind.Warning);
            _host.UpdateTitle();
            _vm.Report(recovered
                ? $"Recovered {world.Name} from the autosave. Save it with Ctrl+S."
                : $"Opened {fileName} in {sw.Elapsed.TotalSeconds:0.0} s",
                MessageKind.Normal, icon: MessageIcon.Done, names: [recovered ? world.Name : fileName]);
            if (recovered && startupPath is not null)
            {
                string skippedName = Path.GetFileName(Path.TrimEndingDirectorySeparator(startupPath));
                _vm.Report(_vm.Status + $" Did not open {skippedName}.", MessageKind.Normal,
                    icon: MessageIcon.Done, names: [world.Name, skippedName]);
            }
            if (!recovered)
            {
                _settings.LastWorldFolder = path;
                _settings.AddRecent(path);
                _settings.Save();
            }
            if (missingWorldFilesWarning is not null)
                ThemedMessageBox.Show(_window, new("Some world files are missing", "The editor opened ", recovered ? world.Name : fileName, " without them.")
                {
                    Box = missingWorldFilesWarning,
                }, "Missing World Files", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex) when (FileErrors.IsBadInput(ex))
        {
            _vm.Report("Failed to open the project", MessageKind.Error);
            ThemedMessageBox.Show(_window, new("Couldn't open the project", "There was a problem with ", recovered ? "the recovered work" : fileName, ".") { Box = ex.Message },
                "Open", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        finally
        {
            _vm.IsBusy = false;
            CloseIfWaiting();
        }
        if (!recovered && !Document.IsDirty) QueueRecentThumbnail(path);
        _host.TourWorldReady(offerTour: false);
        if (Document.Settings.Generator is { } gen && TownOutput.HasPlanned(gen)) await _host.ReplanTownsAsync();
    }

    private async Task<string?> SelectProjectGameFolderAsync(ProjectStore.ProjectSettings settings)
    {
        if (_closeWhenIdle || !_window.IsLoaded || string.IsNullOrWhiteSpace(settings.GameFolder)) return null;
        string folder = settings.GameFolder;
        string game = settings.GameVersion is { Length: > 0 } version ? $"game {version}" : "an unknown game version";
        if (!Path.IsPathFullyQualified(folder) || !GameInstall.IsValid(folder))
            return $"The game folder for this project ({game}) is unavailable: {folder}. The current game folder is still selected.";

        if (WorldFiles.SameFolder(folder, _host.Install?.Root)) return null;
        if (ThemedMessageBox.Show(_window, new("Switch to the project's game folder?", $"This project was saved with {game}.")
            {
                Body = $"The project's game folder is:\n{folder}",
            }, "Project Game Folder", MessageBoxButton.YesNo, MessageBoxImage.Question, ["Switch folder", "Don't switch"],
            defaultResult: MessageBoxResult.No) != MessageBoxResult.Yes)
            return null;

        _host.CancelOpenInGameWait("The project uses a different game folder.");
        await _host.OpenInGameTask;
        if (_closeWhenIdle || !_window.IsLoaded) return null;
        if (!await _host.ChangeGameFolderForProjectAsync(folder))
            return $"The game folder for this project ({game}) could not be selected while a game operation is running: {folder}. The current game folder is still selected.";
        return null;
    }

    private async Task ChooseAndOpenWorldFolderAsync()
    {
        var previousWorld = Document.World;
        if (!await ConfirmDiscardAsync(finishGesture: true) || !_host.CanResumeWorldWork(previousWorld)) return;
        await _host.GameDataLoad;
        if (!_host.CanResumeWorldWork(previousWorld)) return;
        var install = _host.Install;
        var dialog = new OpenFolderDialog
        {
            Title = "Select a 7 Days to Die world folder",
            InitialDirectory = Directory.Exists(UserData.GeneratedWorldsDir) || install is null
                ? UserData.GeneratedWorldsDir
                : install.WorldsDir,
        };
        if (dialog.ShowDialog(_window) != true) return;
        await OpenWorldAsync(dialog.FolderName);
    }

    /// <summary>Opens a game world folder, which Save then writes back to.</summary>
    public async Task OpenWorldAsync(string folder)
    {
        _vm.IsBusy = true;
        string folderName = Path.GetFileName(folder);
        _vm.Report("Loading " + folderName + "...", MessageKind.Normal, icon: MessageIcon.Open, names: [folderName]);
        try
        {
            var sw = Stopwatch.StartNew();
            var world = await Task.Run(() => WorldReader.Read(folder));
            await _host.GameDataLoad;
            _host.SetWorld(world, folder, dirty: false);
            CapturePrefabFacts();
            _host.BeginHistory($"Open world: {world.Name}");
            _vm.Report($"Loaded {world.Name} in {sw.Elapsed.TotalSeconds:0.0} s", MessageKind.Normal,
                icon: MessageIcon.Done, names: [world.Name]);
            _settings.LastWorldFolder = folder;
            _settings.AddRecent(folder);
            _settings.Save();
        }
        catch (Exception ex) when (FileErrors.IsBadInput(ex))
        {
            _vm.Report("Failed to load world", MessageKind.Error);
            ThemedMessageBox.Show(_window, new("Couldn't open the world", "There was a problem with ", folderName, ".") { Box = ex.Message },
                "Open World", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        finally
        {
            _vm.IsBusy = false;
        }
        if (!Document.IsDirty) QueueRecentThumbnail(folder);
        _host.TourWorldReady(offerTour: false);
    }

    /// <summary>File > Open Recent: offers to drop an entry that can't be found, else asks about unsaved changes and opens it.</summary>
    public Task OpenRecentAsync(string path) => OnceAtATime(() => OpenRecentPathAsync(path));

    private async Task OpenRecentPathAsync(string path)
    {
        var previousWorld = Document.World;
        bool isProject = RecentWorld.IsProject(path);
        bool exists = await Task.Run(() => isProject ? File.Exists(path) : Directory.Exists(path));
        if (!_host.CanResumeWorldWork(previousWorld)) return;
        if (!exists)
        {
            if (ThemedMessageBox.Show(_window, new("Remove this from the recent list?", "The editor can't find ",
                        Path.GetFileName(Path.TrimEndingDirectorySeparator(path)), ".")
                    {
                        Box = $"It may have been moved, renamed or deleted:\n{path}",
                    }, "Open Recent", MessageBoxButton.YesNo, MessageBoxImage.Warning, ["Remove from list", "Keep in list"]) == MessageBoxResult.Yes)
            {
                _settings.RemoveRecent(path);
                _settings.Save();
            }
            return;
        }
        if (!await ConfirmDiscardAsync() || !_host.CanResumeWorldWork(previousWorld)) return;
        if (isProject) await OpenProjectAsync(path);
        else await OpenWorldAsync(path);
    }

    // ---- save --------------------------------------------------------------

    /// <summary>
    /// Ctrl+S saves a project to its .7dmap. Outside Land mode, a world edited as a folder saves back to that folder.
    /// Otherwise, asks where to save the project. Returns false if the user cancelled or the save failed.
    /// </summary>
    public async Task<bool> SaveAsync(bool saveAs)
    {
        _host.CommitFocusedField();
        if (Document.World is not { } world || !Activity.CanSave) return false;
        if (!_vm.IsLandMode && Document.SaveFolder(saveAs) is { } folder)
        {
            var answer = AskToSaveFolder();
            if (answer == MessageBoxResult.Yes) return await SaveAsync(saveAs: true);
            if (answer != MessageBoxResult.No) return false;

            CapturePrefabFacts();
            var (ok, _) = await WriteWorldAsync(folder, queueThumbnail: true, isExport: false);
            if (ok) _host.RecordHistoryEvent(HistoryEntry.Event($"Save: {Path.GetFileName(folder)}"));
            return ok;
        }

        string? path = saveAs ? null : Document.ProjectPath;
        while (path is null)
        {
            var dialog = new SaveFileDialog
            {
                Title = "Save Project",
                Filter = "Map editor project (*.7dmap)|*.7dmap",
                FileName = world.Name + ProjectStore.Extension,
                InitialDirectory = Path.GetDirectoryName(Document.ProjectPath ?? "") is { Length: > 0 } dir
                    && Directory.Exists(dir) && !IsGameWorldsPath(dir) && !Document.Autosaves.IsRecoveryPath(dir)
                    ? dir
                    : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            };
            if (dialog.ShowDialog(_window) != true) return false;
            if (IsGameWorldsPath(dialog.FileName))
            {
                ThemedMessageBox.Show(_window, new("Can't save the project there",
                    "Projects can't be saved in the game's world folders. Choose another folder, such as Documents."),
                    "Save Project", MessageBoxButton.OK, MessageBoxImage.Warning);
                continue;
            }
            if (Document.Autosaves.IsRecoveryPath(dialog.FileName))
            {
                ThemedMessageBox.Show(_window, new("Can't save the project there",
                    "Choose a folder outside the editor's recovery folder, such as Documents."),
                    "Save Project", MessageBoxButton.OK, MessageBoxImage.Warning);
                continue;
            }
            path = dialog.FileName;
        }
        return await SaveProjectAsync(path, saveAs);
    }

    private MessageBoxResult AskToSaveFolder()
    {
        var changes = Document.FolderSaveChanges();
        if (changes.Count == 0) return MessageBoxResult.No;
        return ThemedMessageBox.Show(_window,
            new("Save your changes in a project?", "A world folder can't keep some of your changes.")
            {
                BoxTitle = "Only a project (.7dmap) can keep:",
                Box = string.Join(", ", changes),
                Body = "Saving a project leaves the world folder unchanged. Use Export World to update it.",
            },
            "Save World", MessageBoxButton.YesNoCancel, MessageBoxImage.Question,
            ["Save Project As...", "Save World Only", "Cancel"],
            defaultResult: MessageBoxResult.Yes, dismissResult: MessageBoxResult.Cancel);
    }

    /// <summary>True if the path is inside GeneratedWorlds or the game's own Worlds folder, where projects must not go.</summary>
    private bool IsGameWorldsPath(string path) =>
        WorldFiles.IsInside(path, UserData.GeneratedWorldsDir) ||
        WorldFiles.IsInside(path, GameUserData.Default.GeneratedWorldsDir) ||
        (UserData.HasUndeadLegacy && WorldFiles.IsInside(path, Path.Combine(UserData.Root, "GeneratedWorlds"))) ||
        WorldFiles.IsInside(path, _host.Install?.WorldsDir);

    private GameUserData UserData => _host.Install?.UserData ?? GameUserData.Default;

    private async Task<bool> SaveProjectAsync(string path, bool saveAs)
    {
        if (Document.World is not { } world) return false;
        _vm.IsBusy = true;
        string fileName = Path.GetFileName(path);
        _vm.Report("Saving " + fileName + "...", MessageKind.Normal, icon: MessageIcon.Save, names: [fileName]);
        var oldPlayerMarker = _host.PlayerMarker;
        ProjectDocument.ProjectSave? save = null;
        try
        {
            var sw = Stopwatch.StartNew();
            var entry = HistoryEntry.Event($"{(saveAs ? "Save As" : "Save")}: {Path.GetFileName(path)}");
            save = Document.BeginProjectSave(path, saveAs, entry);
            if (save.ForgotExport) _host.ClearPlayerMarker();
            // A copy of the settings: the Generate panel can change them while the save runs.
            var settings = save.Settings;
            PrepareProjectGameData(settings);
            await Task.Run(() => ProjectStore.Save(world, path, settings));
            Document.Settings.GameFolder = settings.GameFolder;
            Document.Settings.GameVersion = settings.GameVersion;
            _host.SetSavedPinAcks(settings.PendingPinAcks);
            _host.RecordHistoryEvent(entry);
            Document.EndProjectSave(save);
            _host.ProjectSaved();
            _settings.LastWorldFolder = path;
            _settings.AddRecent(path);
            _settings.Save();
            _host.UpdateTitle();
            _host.QueueWorldStats();
            _vm.Report($"Saved {fileName} in {sw.Elapsed.TotalSeconds:0.0} s."
                + (_vm.IsLandMode ? "" : " Use Export (Ctrl+E) to make a world the game can load."),
                MessageKind.Normal, icon: MessageIcon.Done, names: [fileName]);
            QueueRecentThumbnail(path);
            return true;
        }
        catch (Exception ex) when (FileErrors.IsWriteError(ex))
        {
            if (save is not null)
            {
                Document.FailProjectSave(save);
                if (save.ForgotExport) _host.RestorePlayerMarker(oldPlayerMarker);
            }
            _vm.Report("Save failed", MessageKind.Error);
            ThemedMessageBox.Show(_window, new("Couldn't save the project", "There was a problem with ", fileName, ".") { Box = ex.Message },
                "Save", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
        finally
        {
            _vm.IsBusy = false;
            CloseIfWaiting();
        }
    }

    public void CapturePrefabFacts()
    {
        if (Document.World is { } world && !ReferenceEquals(_vm.Prefabs, PrefabLibrary.Empty))
            Document.Settings.PrefabFacts = PoiCompatibility.Capture(world, _vm.Prefabs, Document.Settings.PrefabFacts);
    }

    private void PrepareProjectGameData(ProjectStore.ProjectSettings settings)
    {
        if (_host.Install is not { } install || ReferenceEquals(_vm.Prefabs, PrefabLibrary.Empty)) return;
        settings.GameFolder = install.Root;
        settings.GameVersion = install.VersionLabel;
        CapturePrefabFacts();
        settings.PrefabFacts = [.. Document.Settings.PrefabFacts];
    }

    internal Task InvalidateRecentThumbnailAsync(string path)
    {
        QueueRecentThumbnail(path, invalidate: true);
        return _recentThumbnailWork;
    }

    private void QueueRecentThumbnail(string path, bool invalidate = false)
    {
        WorldSnapshot? snapshot = null;
        try
        {
            // Take the snapshot on the editing thread so later edits cannot change what the cache shows.
            if (!invalidate && _host.CanRenderRecentThumbnail && Document.World is { } world)
                snapshot = WorldSnapshot.TakeForRendering(world);
        }
        catch (Exception)
        {
            // Treat a failed snapshot like a missing renderer.
        }
        var biomes = _vm.Biomes;
        var keep = _settings.RecentFiles.Concat(_settings.PinnedFiles).ToArray();
        // Chained on the thread pool, never the UI thread, so the exit can wait for it (WaitForRecentThumbnails).
        // Publishes in save/open order, even if a path is saved again before the first write finishes.
        _recentThumbnailWork = _recentThumbnailWork.ContinueWith(_ =>
        {
            try
            {
                if (!UpdateRecentThumbnail(path, snapshot, biomes, keep)) return;
                _window.Dispatcher.BeginInvoke(() => RecentThumbnailChanged?.Invoke(this, EventArgs.Empty));
            }
            catch (Exception)
            {
                // Thumbnails are a best-effort cache.
            }
        }, TaskScheduler.Default);
    }

    /// <summary>Renders and writes (or deletes) the thumbnail; true when the cache folder changed.</summary>
    private static bool UpdateRecentThumbnail(string path, WorldSnapshot? snapshot, BiomeTable biomes, string[] keep)
    {
        byte[]? rgba = null;
        using (snapshot)
        {
            try
            {
                if (snapshot is not null) rgba = RecentThumbnail.Render(snapshot, biomes);
            }
            catch (Exception)
            {
                // An unavailable overview has the same fallback as a missing renderer.
            }
        }
        string file = Path.Combine(RecentThumbnailsFolder, RecentThumbnail.FileName(path));
        if (rgba is null)
        {
            if (!File.Exists(file)) return false;
            File.Delete(file);
            return true;
        }
        RecentThumbnail.Write(RecentThumbnailsFolder, path, rgba);
        RecentThumbnail.Prune(RecentThumbnailsFolder, keep, [], path);
        return true;
    }

    /// <summary>
    /// Lets a thumbnail queued by the last save finish before the editor exits (Save in the close prompt is
    /// followed at once by the exit). Gives up after a short time: the thumbnail is only a cache.
    /// </summary>
    private void WaitForRecentThumbnails()
    {
        try { _recentThumbnailWork.Wait(TimeSpan.FromSeconds(3)); }
        catch (AggregateException) { }
    }

    // ---- export ------------------------------------------------------------

    /// <summary>
    /// Validates, then asks where to export the world folder, and does what the Export dialog's "After export" choice
    /// asks: open the world in the game or rebuild the changed chunks in the open save.
    /// </summary>
    public async Task<bool> ExportAsync()
    {
        _host.CommitFocusedField();
        if (Document.World is not { } world) return false;
        _host.CancelOpenInGameWait("Another export started.");
        await _host.OpenInGameTask;
        if (!_host.CanResumeWorldWork(world)) return false;
        var issues = await _host.ValidateAsync();
        if (issues is null || !_host.CanResumeWorldWork(world)) return false;
        if (_host.Install is not null && !ReferenceEquals(_vm.Prefabs, PrefabLibrary.Empty))
        {
            var missing = PoiCompatibility.FindMissing(world, _vm.Prefabs, Document.Settings.PrefabFacts);
            if (missing.Count > 0)
            {
                var compatibility = new PoiCompatibilityDialog(missing, _vm.IsModernTheme) { Owner = _window };
                if (compatibility.ShowDialog() != true || !_host.CanResumeWorldWork(world)) return false;
                if (compatibility.Replace)
                {
                    if (!_host.ReplaceMissingPois(world, missing)) return false;
                    var remaining = missing.Where(poi => poi.Replacement is null).ToList();
                    int replaced = missing.Sum(poi => poi.Count) - remaining.Sum(poi => poi.Count);
                    _vm.Report($"Replaced {replaced:N0} missing {(replaced == 1 ? "POI" : "POIs")}.",
                        MessageKind.Routine, icon: MessageIcon.Done);
                    if (remaining.Count > 0)
                        _vm.Report("Missing POIs kept: " + string.Join(", ", remaining.Select(poi => $"{poi.Name} ({poi.Count:N0})")),
                            MessageKind.Warning, names: remaining.Select(poi => poi.Name));
                    issues = await _host.ValidateAsync();
                    if (issues is null || !_host.CanResumeWorldWork(world)) return false;
                }
            }
        }
        var install = _host.Install;
        var otherGeneratedWorlds = install is not null && (Document.SavePath ?? Document.SourcePath) is not null
            ? await ReadOtherGeneratedWorldsAsync(install) : [];
        if (!_host.CanResumeWorldWork(world) || !ReferenceEquals(_host.Install, install)) return false;
        var (location, name) = Document.ExportSuggestion(install, otherGeneratedWorlds);
        var (gameStatus, gameError) = install is not null
            ? await _host.ReadExportGameStatusAsync() : (null, GameLinkError.None);
        if (!_host.CanResumeWorldWork(world) || !ReferenceEquals(_host.Install, install)) return false;
        (int X, int Z)? destination = null;
        bool movePlayer = true;
        var dialog = new ExportDialog(name, location, issues, BoxFormNote(world), install,
            _settings.AfterExport ?? AfterExportAction.None, gameStatus, _vm.IsModernTheme,
            Document.ExportFolder, Document.ExportHasChanges, _host.RebuildPending.CanNeedRebuild, gameError)
        {
            Owner = _window,
            ExportClicked = () =>
            {
                movePlayer = _settings.TeleportAfterExport;
                destination = movePlayer ? _host.PlaytestDestination(world) : null;
            },
        };
        if (dialog.ShowDialog() != true || dialog.Folder is null)
        {
            // An issue double-clicked in the dialog: show it in the Issues panel (the export filled it) and on the map (#27).
            if (dialog.GoTo is { } issue) _host.ShowIssue(issue);
            return false;
        }
        _settings.AfterExport = dialog.ActionPreference;
        _settings.Save();
        string exportName = Path.GetFileName(dialog.Folder);
        bool newPlaytest = dialog.Action == AfterExportAction.NewPlaytest;
        string? playtestSave = dialog.Action == AfterExportAction.Playtest || newPlaytest
            ? GameLinkPlaytest.SaveName(exportName) : null;
        bool rebuild = dialog.Action == AfterExportAction.Rebuild;
        // A rebuild needs the tunnels' new pieces before it finds the changed chunks. Any other export gets them with the
        // added spawn point, after the last question, so that a cancelled one leaves Redo alone.
        int renewed = 0;
        if (rebuild)
        {
            if (TunnelExport.Renew(world, Document.Settings.Tunnels, _edits) is not { } count) return false;
            renewed = count;
        }
        object? renewedPosition = renewed > 0 ? _undo.Position : null;
        var rebuildTarget = rebuild
            ? await _host.PrepareRebuildExportAsync(dialog.Folder, world, install!, gameStatus!) : null;
        if (rebuild && rebuildTarget is null)
        {
            UndoRenewedTunnels();
            _host.KeepRebuildResultStatus();
            return false;
        }
        bool? leftGame = playtestSave is not null ? await _host.PreparePlaytestExportAsync(playtestSave, newPlaytest) : rebuildTarget is not null;
        if (leftGame is null || _closeWhenIdle || !_window.IsLoaded || !ReferenceEquals(Document.World, world))
        {
            UndoRenewedTunnels();
            return false;
        }
        var exportStart = Document.BeginExport();
        // The game keeps the layout this export replaces until it loads the folder again (#245). It is kept before the
        // write, so a failed or partial write never leaves the game's layout uncounted; an extra kept layout only
        // makes the warning count a few more chunks, until the game loads the folder or leaves the world.
        if (dialog.Action == AfterExportAction.None && GameLinkLoadedLayouts.HasWorldOpen(gameStatus, dialog.Folder))
        {
            try { _host.LoadedLayouts.KeepCurrent(dialog.Folder); }
            catch (Exception ex) when (FileErrors.IsBadInput(ex)) { }
        }
        var (ok, savedChanged) = await WriteWorldAsync(dialog.Folder, rebuild || playtestSave is not null, rebuildTarget?.Changes,
            renewedTunnels: renewed);
        if (!ok) UndoRenewedTunnels();
        if (!ok && leftGame == true)
        {
            _vm.Status += ". The game is at the main menu.";
            if (rebuild) _host.KeepRebuildResultStatus();
        }
        if (ok)
        {
            _host.RecordHistoryEvent(HistoryEntry.Event($"Export: {exportName}"));
            if (ReferenceEquals(Document.World, world)) _host.RecordTourAction(TourCondition.Exported);
        }
        // Only a new folder, changed saved data, or unsaved edits in the export make the project changed.
        if (ok && Document.EndExport(exportStart, dialog.Folder, savedChanged)) _host.UpdateTitle();
        if (ok && _window.IsLoaded && !_closeWhenIdle && ReferenceEquals(Document.World, world))
        {
            if (rebuildTarget is not null) _host.StartRebuild(rebuildTarget, dialog.Folder);
            else if (install is not null && playtestSave is not null)
                _host.StartOpenInGame(install, exportName, playtestSave, newPlaytest, movePlayer, destination, dialog.Folder);
        }
        return ok;

        // Keeps the line in the status bar that says why the export stopped.
        void UndoRenewedTunnels()
        {
            if (renewedPosition is null || !ReferenceEquals(Document.World, world)) return;
            string status = _vm.Status;
            _host.UndoIfCurrent(renewedPosition);
            _vm.Status = status;
        }
    }

    private async Task<IReadOnlyList<string>> ReadOtherGeneratedWorldsAsync(GameInstall selected)
    {
        // Snapshot settings on the UI thread. GameInstall.Open can read a game log for each folder.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { selected.Root };
        var candidates = new List<(string Root, string? UserDataOverride)>();
        foreach (string? folder in _settings.RecentGameFolders.Append(_settings.GameFolder))
        {
            if (string.IsNullOrWhiteSpace(folder)) continue;
            try
            {
                string root = WorldFiles.NormalizeFolder(folder);
                if (seen.Add(root)) candidates.Add((root, _settings.UserDataFolderFor(root)));
            }
            catch (Exception ex) when (FileErrors.IsBadInput(ex)) { }
        }
        if (candidates.Count == 0) return [];

        _vm.IsBusy = true;
        try
        {
            return await Task.Run(() =>
            {
                var folders = new List<string>();
                foreach (var (root, userDataOverride) in candidates)
                {
                    try { folders.Add(GameInstall.Open(root, userDataOverride).UserData.GeneratedWorldsDir); }
                    catch (Exception ex) when (FileErrors.IsBadInput(ex)) { }
                }
                return folders;
            });
        }
        finally
        {
            _vm.IsBusy = false;
            CloseIfWaiting();
        }
    }

    /// <summary>
    /// Why some prefabs will keep RWG's heights in an export instead of being written at ground level, or null if
    /// none will.
    /// </summary>
    private string? BoxFormNote(World world)
    {
        var kept = GroundLevel.KeptInBoxForm(world.Prefabs, _vm.Prefabs);
        if (kept.Count == 0) return null;
        var names = kept.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        string list = string.Join(", ", names.Take(3)) + (names.Count > 3 ? $" and {names.Count - 3} more" : "");
        string why = _vm.Prefabs.Count == 0 ? "no game folder is set" : "the game folder's prefabs don't include them";
        return $"{(kept.Count == 1 ? "1 prefab is" : $"{kept.Count:N0} prefabs are")} written with RWG's heights instead of at "
               + $"ground level, because {why} ({list}). They still load at the right height.";
    }

    /// <summary>
    /// Writes the world as a game world folder. <c>SavedChanged</c> is true when the write also changed data the
    /// project saves: a changed main.ttw or an added spawn point.
    /// In a folder the game uses, the chunks the write changes are added to the folder's pending rebuild list (#311);
    /// <paramref name="changes"/> gives them when they are already known. <paramref name="renewedTunnels"/> tunnels got new
    /// pieces for this export before the call.
    /// </summary>
    private async Task<(bool Ok, bool SavedChanged)> WriteWorldAsync(string folder, bool openAfterExport = false,
        IReadOnlyCollection<(int X, int Z)>? changes = null, bool queueThumbnail = false, bool isExport = true, int renewedTunnels = 0)
    {
        if (Document.World is not { } world) return (false, false);
        ProjectDocument.WorldWrite? write = null;
        object? preparedPosition = null;
        int preparedEdits = 0;
        _vm.IsBusy = true;
        string folderName = Path.GetFileName(folder);
        _vm.Report("Writing " + folder + "...", MessageKind.Normal, icon: MessageIcon.Save, names: [folder]);
        try
        {
            bool newGuid = Document.NeedsNewLevelGuid(folder);
            var install = _host.Install;
            byte[]? levelBefore = world.ExtraFiles.GetValueOrDefault(WorldFiles.Level);
            bool preserveLevel = !isExport || WorldFiles.SameFolder(folder, Document.SourcePath);
            var preparation = ExportPreparation.Prepare(world, _edits, install, preserveLevel, Document.Settings.Tunnels);
            if (preparation.Outcome == ExportPreparation.Status.NoDryGround)
            {
                _vm.Status = "Export cancelled";
                ThemedMessageBox.Show(_window, new("There's no place for a spawn point", WorldValidator.NoDrySpawnMessage), "Export World", MessageBoxButton.OK, MessageBoxImage.Warning);
                return (false, false);
            }
            if (preparation.Outcome != ExportPreparation.Status.Ready) return (false, false);
            preparedEdits = (preparation.AddedSpawn is null ? 0 : 1) + (preparation.RenewedTunnels > 0 ? 1 : 0);
            preparedPosition = _undo.Position;

            var sw = Stopwatch.StartNew();
            write = Document.BeginWorldWrite(folder, isExport);
            var options = new WorldWriteOptions
            {
                Overwrite = true, LevelTemplate = preparation.Template, NewLevelGuid = newGuid, Prefabs = _vm.Prefabs, Install = install,
                PreserveExistingLevel = preserveLevel,
            };
            int keptBoxForm = GroundLevel.KeptInBoxForm(world.Prefabs, _vm.Prefabs).Count;
            string? folderGuid = preparation.ReadFolderGuid(folder);
            var pendingError = await GameLinkWorldExport.WriteAsync(folder, world, options,
                install, _host.RebuildPending, changes, App.LogError, Document.Settings.Tunnels);
            string pendingNote = "";
            if (pendingError is not null)
            {
                App.LogError(pendingError);
                pendingNote = " Could not keep the list of changed chunks, so a later rebuild can miss them.";
            }
            byte[]? levelAfter = world.ExtraFiles.GetValueOrDefault(WorldFiles.Level);
            bool savedChanged = preparedEdits > 0
                || (levelAfter is not null && (levelBefore is null || !levelAfter.AsSpan().SequenceEqual(levelBefore)));
            string? levelNote = preparation.LevelMessage(levelAfter, folderGuid);
            string? tunnelNote = TunnelExport.ShareNote(Document.Settings.Tunnels, UserData.LocalPrefabsDir);
            bool showTunnelNote = tunnelNote is not null && !openAfterExport && _toldAboutTunnels.Add(folder);
            if (Document.EndWorldWrite(write)) _host.ClearPlayerMarker();
            _settings.LastWorldFolder = folder;
            _settings.Save();
            _host.QueueWorldStats();
            _host.UpdateTitle();
            _vm.Report($"Wrote {folderName} in {sw.Elapsed.TotalSeconds:0.0} s. The game rebuilds its caches on first load."
                + (preparation.SpawnMessage is { } spawnMessage ? " " + spawnMessage : "")
                + (keptBoxForm == 0 ? "" : $" {keptBoxForm:N0} prefab{(keptBoxForm == 1 ? "" : "s")} not in the game folder kept RWG's heights.")
                + (levelNote is null ? "" : " " + levelNote)
                + (TunnelExport.RenewedNote(renewedTunnels + preparation.RenewedTunnels) is { } tunnelMessage ? " " + tunnelMessage : "")
                + (tunnelNote is null || showTunnelNote ? "" : " " + tunnelNote)
                + pendingNote, MessageKind.Normal, icon: MessageIcon.Done, names: [folderName]);
            if (queueThumbnail) QueueRecentThumbnail(folder);
            if (showTunnelNote) ShowTunnelNote();
            if (!openAfterExport) WarnAboutExistingGames(Path.GetFileName(folder));
            return (true, savedChanged);
        }
        catch (Exception ex) when (FileErrors.IsWriteError(ex))
        {
            // Leave the world as it was before the export was tried.
            if (write is not null) Document.FailWorldWrite(write);
            if (ReferenceEquals(_undo.Position, preparedPosition))
                for (int i = 0; i < preparedEdits; i++) _host.UndoIfCurrent(_undo.Position);
            _vm.Report("Export failed", MessageKind.Error);
            ThemedMessageBox.Show(_window, new(isExport ? "Couldn't export the world" : "Couldn't save the world",
                "There was a problem with ", folderName, ".") { Box = ex.Message }, "Export World", MessageBoxButton.OK, MessageBoxImage.Error);
            return (false, false);
        }
        finally
        {
            _vm.IsBusy = false;
            CloseIfWaiting();
        }
    }

    /// <summary>
    /// The tunnels' prefab files are outside the world folder. Said in a box once per world folder per session, and in the
    /// status line after that.
    /// </summary>
    private void ShowTunnelNote() =>
        ThemedMessageBox.Show(_window, new("Your tunnels are ready to play",
            "The editor also saved the tunnel files this world needs, so you don't have to install anything.")
            { Body = "To share the world, use World > Package Maps... The world folder alone doesn't include the tunnels." },
            "Tunnel Files", MessageBoxButton.OK, MessageBoxImage.Information);

    /// <summary>
    /// Saved games keep the chunks they have already generated, so edits only show up in places a game has
    /// not visited yet. Says so once per world per session. Saves that cannot be listed only skip the warning:
    /// the world is already written (#377).
    /// </summary>
    private void WarnAboutExistingGames(string worldName)
    {
        string savesDir = UserData.SavesDir;
        IReadOnlyList<string> games;
        try
        {
            games = GameInstall.SavedGamesOn(worldName, savesDir);
        }
        catch (Exception ex) when (FileErrors.IsWriteError(ex))
        {
            App.LogError(ex);
            _vm.Status += " Could not list the game's saves on this world.";
            return;
        }
        if (games.Count == 0 || !_warnedAboutGames.Add(Path.Combine(savesDir, worldName))) return;
        string list = string.Join("\n", games.Take(8).Select(g => "  • " + g)) + (games.Count > 8 ? $"\n  … and {games.Count - 8} more" : "");
        ThemedMessageBox.Show(_window,
            new("Saved games won't show all your changes", "The game already has saved games on ", worldName, ".")
            {
                Body = $"{list}\n\n" +
                    "Those games keep the terrain, plants and water they've already generated, so your changes only appear " +
                    "where they haven't been yet. Start a new game on this world to see the changes everywhere.\n\n" +
                    $"Saved games are in {Path.Combine(savesDir, worldName)}.",
            },
            "Existing Games on This World", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    // ---- autosave and recovery -----------------------------------------------

    /// <summary>
    /// Every few minutes, writes unsaved work to an autosave project. A copy-on-write snapshot is taken on the UI
    /// thread, so editing carries on while it is written without copying the whole world first. The autosave is
    /// discarded after a save, a world change or a normal exit.
    /// </summary>
    private async Task AutosaveAsync()
    {
        if (!Activity.CanAutosave || Document.World is null) return;
        _autosaving = true;
        try
        {
            if (await Document.AutosaveAsync(PrepareProjectGameData))
                _vm.Report($"Autosaved at {DateTime.Now:t}.", MessageKind.Routine, icon: MessageIcon.Save);
        }
        catch (Exception ex)
        {
            // Autosave runs on a timer; whatever goes wrong, it must not take the editor and the work with it.
            App.LogError(ex);
            _vm.Report("Autosave failed: " + ex.Message, MessageKind.Error);
        }
        finally
        {
            _autosaving = false;
            CloseIfWaiting();
        }
    }

    /// <summary>Stops the autosave timer, so no autosave starts after the window has closed.</summary>
    public void StopAutosave() => _autosaveTimer.Stop();

    /// <summary>Offers the newest available recovery copy. Returns true if the user chose Recover.</summary>
    public async Task<bool> OfferRecoveryAsync(string? startupPath)
    {
        using var recovery = Document.Autosaves.ClaimRecovery();
        if (recovery is null) return false;

        // Let the window draw first, so the question doesn't sit on a blank window.
        await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        // The window may have closed meanwhile; the claim is released and the copy stays for the next start.
        if (!_window.IsLoaded) return false;
        var when = recovery.File.LastWriteTime;
        var answer = ThemedMessageBox.Show(_window,
            new("Recover your unsaved work?", $"The editor autosaved it at {when:g}."),
            "Recover Unsaved Work", MessageBoxButton.YesNoCancel, MessageBoxImage.Question,
            ["Recover", "Discard", "Not now"]);
        if (answer == MessageBoxResult.No) recovery.Discard();
        if (answer != MessageBoxResult.Yes) return false;
        await OpenProjectAsync(recovery.File.FullName, recovery, startupPath);
        return true;
    }

    // ---- close -------------------------------------------------------------

    /// <summary>Asks about unsaved changes. Returns false if the user wants to stay.</summary>
    /// <param name="finishGesture">
    /// First end a stroke or drag under way, for New, Open and Open World Folder: their shortcuts work while the mouse
    /// button is held (#322).
    /// </param>
    public Task<bool> ConfirmDiscardAsync(bool finishGesture = false)
    {
        if (finishGesture) _host.FinishGesture();
        _host.CommitFocusedField();
        // A new Land mode world with nothing drawn has nothing to save.
        if (_host.IsNewLandWorld) return Task.FromResult(true);
        return Document.ConfirmDiscardAsync(AskToSave, () => SaveAsync(saveAs: false));
    }

    private SaveAnswer AskToSave(string worldName) =>
        ThemedMessageBox.Show(_window, new("Save changes?", "", worldName, " has unsaved changes."), App.ProductName,
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question, ["Save", "Don't save", "Cancel"], artwork: MessageArtwork.Disk) switch
        {
            MessageBoxResult.Yes => SaveAnswer.Save,
            MessageBoxResult.No => SaveAnswer.DontSave,
            _ => SaveAnswer.Cancel,
        };

    /// <summary>File > Close: asks about unsaved changes, then goes back to the start screen with no world open.</summary>
    public async Task CloseWorldAsync()
    {
        if (Document.World is null || _vm.IsBusy || !await ConfirmDiscardAsync()) return;
        _host.ClearWorld();
    }

    /// <summary>Closes the window when the current operation and the close prompt have finished.</summary>
    public void CloseIfWaiting()
    {
        if (!Activity.ReadyToClose) return;
        // Let the current command finish its UI updates before the Closing event checks for unsaved changes.
        _ = _window.Dispatcher.BeginInvoke(() =>
        {
            if (!Activity.ReadyToClose) return;
            _closeWhenIdle = false;
            _window.Close();
        }, DispatcherPriority.Background);
    }

    /// <summary>
    /// The window's Closing event: waits for ongoing work, asks about unsaved changes, and saves the editor's state.
    /// </summary>
    public async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_confirmingClose)
        {
            e.Cancel = true;
            return;
        }
        // A stroke is not in the undo history until it ends: finish it first, so the question below asks about it.
        _host.FinishGesture();
        // Closing would cut a running save off half-written; wait for it, then close.
        if (Activity.MustWaitToClose)
        {
            e.Cancel = true;
            _closeWhenIdle = true;
            _vm.Status = _host.CancelGenerator()
                ? "Closing once the generator stops..."
                : "Closing when the current operation finishes...";
            return;
        }
        _closeWhenIdle = false;
        _host.CommitFocusedField();
        if (Activity.CanCloseWithoutAsking)
        {
            WaitForRecentThumbnails();
            _host.SaveStateForExit("The editor is closing.");
            return;
        }
        e.Cancel = true;
        _confirmingClose = true;
        try
        {
            if (!await ConfirmDiscardAsync()) return;
            CloseConfirmed = true;
            _closeWhenIdle = true;
        }
        finally
        {
            _confirmingClose = false;
            CloseIfWaiting();
        }
    }
}
