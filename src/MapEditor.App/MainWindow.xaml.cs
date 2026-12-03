using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MapEditor.App.Editing;
using MapEditor.App.Map;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Layout;
using MapEditor.Core.Messages;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Rendering;
using MapEditor.Core.Tours;
using MapEditor.Core.Validate;
using Microsoft.Win32;

namespace MapEditor.App;

public partial class MainWindow : Window
{
    public static readonly RoutedUICommand NewWorldCommand = new("New World", nameof(NewWorldCommand), typeof(MainWindow));
    public static readonly RoutedUICommand OpenCommand = new("Open", nameof(OpenCommand), typeof(MainWindow));
    public static readonly RoutedUICommand OpenWorldCommand = new("Open World Folder", nameof(OpenWorldCommand), typeof(MainWindow));
    public static readonly RoutedUICommand SaveCommand = new("Save", nameof(SaveCommand), typeof(MainWindow));
    public static readonly RoutedUICommand SaveAsCommand = new("Save Project As", nameof(SaveAsCommand), typeof(MainWindow));
    public static readonly RoutedUICommand ExportCommand = new("Export World", nameof(ExportCommand), typeof(MainWindow));
    public static readonly RoutedUICommand CloseWorldCommand = new("Close", nameof(CloseWorldCommand), typeof(MainWindow));
    public static readonly RoutedUICommand ValidateCommand = new("Validate", nameof(ValidateCommand), typeof(MainWindow));
    public static readonly RoutedUICommand GenerateCommand = new("Generate", nameof(GenerateCommand), typeof(MainWindow));
    public static readonly RoutedUICommand PackageCommand = new("Package Maps", nameof(PackageCommand), typeof(MainWindow));
    public static readonly RoutedUICommand FindCommand = new("Find", nameof(FindCommand), typeof(MainWindow));
    public static readonly RoutedUICommand UndoCommand = new("Undo", nameof(UndoCommand), typeof(MainWindow));
    public static readonly RoutedUICommand RedoCommand = new("Redo", nameof(RedoCommand), typeof(MainWindow));
    public static readonly RoutedUICommand HistoryMoveCommand = new("Move to history entry", nameof(HistoryMoveCommand), typeof(MainWindow));

    private readonly MainViewModel _vm = new();
    private readonly AppSettings _settings = AppSettings.Load();
    private (bool Autosave, RibbonMode RibbonMode, bool ShowMiniMap, double SidePanelWidth,
        bool ShowSidePanel, bool SideBarOnRight, bool ShowMessages, double MessagesHeight) _initialViewSettings;
    private readonly UndoStack _undo = new();
    /// <summary>Every edit goes through this: it commits as one undo step or rolls back if it fails.</summary>
    private readonly EditRunner _edits;
    private readonly TerrainToolController _tools;
    private readonly PrefabToolController _prefabTools;
    private readonly MultiSelectToolController _multiSelect;
    private readonly PrefabClipboardController _clipboard;
    private readonly TownToolController _townTools;
    private readonly GenerateToolController _genTools;
    private readonly BridgeToolController _bridgeTools;
    private readonly RulerToolController _ruler;
    /// <summary>Cancels the generator stage that is running, if one is.</summary>
    private CancellationTokenSource? _generateCancel;
    private Task _gameDataLoad = Task.CompletedTask;
    private GameInstall? _install;

    /// <summary>New, Open, Save, Export, autosave and close. The commands and the Closing event go to it.</summary>
    private readonly DocumentController _documentController;
    /// <summary>The open world and what is saved of it.</summary>
    private readonly ProjectDocument _document;
    /// <summary>The open world, or null.</summary>
    private World? _world => _document.World;
    /// <summary>The open world's project settings.</summary>
    private ProjectStore.ProjectSettings _projectSettings => _document.Settings;
    private string? GameLinkExportFolder => _document.ExportFolder;
    private bool? ExportHasChanges => _document.ExportHasChanges;
    /// <summary>The window was asked to close while work was running; it closes once that work is done.</summary>
    private bool _closeWhenIdle => _documentController.ClosePending;
    private readonly GameLinkLoadedLayouts _loadedLayouts = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "7D2DMapEditor", "loaded-layouts"));
    private readonly GameLinkRebuildPending _rebuildPending = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "7D2DMapEditor", "rebuild-pending"));

    public MainWindow()
    {
        if (_settings.UsesModernTheme) ModernTheme.Start();
        // Before InitializeComponent: the commands' CanExecute handlers run while it builds the window.
        _documentController = new DocumentController(this, this, _vm, _settings, _undo);
        _document = _documentController.Document;
        InitializeComponent();
        DataContext = _vm;
        Overview.Target = Map;
        PlayerOverlay.Target = Map;
        PinOverlay.Target = Map;
        PinsList.ItemsSource = _pinRows;
        _gameLinkPollTimer.Tick += PollGameLink_Tick;
        RefreshGameLinkInstallation();
        _gameLinkPollTimer.Start();
        Map.CursorMoved += Map_CursorMoved;
        Map.MenuRequested += (_, p) => ShowMapMenu(p);
        Map.ViewChanged += (_, _) =>
        {
            if (!_centeringOnPlayer) _vm.FollowPlayer = false;
            UpdateZoomText();
        };
        _worldStatsTimer.Tick += async (_, _) => await RefreshWorldStatsAsync();
        _vm.PropertyChanged += Vm_PropertyChanged;
        RootDock.SizeChanged += (_, e) => _vm.SidePanelLayoutWidth = e.NewSize.Width;
        // The automatic ribbon goes compact below this height (DIPs): 1366×768 at 100%, or 1080p at 150%.
        SizeChanged += (_, _) =>
        {
            _vm.WindowIsShort = ActualHeight < 800;
            _vm.WindowIsNarrow = ActualWidth < MainViewModel.ToolNamesMinWidth;
            _vm.WindowIsTight = ActualWidth < MainViewModel.ActionTextMinWidth;
            _vm.InlineHintMaxWidth = Math.Max(200, ActualWidth - 240);
            // The Messages panel gets lower with the window, so the map keeps its room (#394).
            MessagesPanel.MaxHeight = MessagesPanelHeight.Largest(ActualHeight);
        };

        _edits = new EditRunner(_undo);
        _edits.Committed += (_, edit) =>
        {
            _vm.History?.RecordEdit(edit);
            _vm.RefreshHistory();
            OnWorldEdited();
        };
        _edits.Failed += (_, e) => OnEditFailed(e);
        _landTools = new LandToolController(Map, _vm);
        LandTools.DataContext = LandPanel.DataContext = _landTools;
        Map.LandToolInput += _landTools.OnToolInput;
        _landTools.HistoryChanged += (_, _) => UpdateUndoText();
        _tools = new TerrainToolController(Map, _vm, _edits);
        _prefabTools = new PrefabToolController(Map, _vm, _edits);
        _townTools = new TownToolController(Map, _vm, _edits);
        InitializeTours();
        _genTools = new GenerateToolController(Map, _vm);
        _bridgeTools = new BridgeToolController(Map, _vm, _edits) { Bridges = () => _projectSettings.Bridges };
        _ruler = new RulerToolController(Map, _vm);
        // Roads snap to the ends of the Bridge tool's bridges and the Highways stage's, at deck height.
        _tools.BridgeEnds = () => _bridgeTools.Ends(_projectSettings.Generator?.PlacedRoads);
        // A click on a piece or ramp of one of the tool's bridges picks the whole bridge, in the Bridge tool.
        _prefabTools.BridgeOf = p => BridgeTool.Owner(_projectSettings.Bridges, p);
        _prefabTools.BridgeAt = _bridgeTools.BridgeAt;
        // The Highways stage's bridge pieces stay as it built them: they can be selected, not moved or deleted.
        _prefabTools.IsStageBridge = p => BridgeTool.StageOwner(_projectSettings.Generator?.PlacedRoads, p) is not null;
        _multiSelect = new MultiSelectToolController(Map, _vm, _edits,
            p => _prefabTools.BridgeOf?.Invoke(p) is not null, p => _prefabTools.IsStageBridge?.Invoke(p) == true);
        Map.ToolInput += _multiSelect.OnToolInput;
        _clipboard = new PrefabClipboardController(Map, _vm, _edits, _prefabTools, _multiSelect);
        _prefabTools.BridgePicked += (_, bridge) =>
        {
            _vm.SelectedTool = EditorTool.Bridge;
            _bridgeTools.Select(bridge);
        };
        // Undo and redo can take a selected bridge away.
        _undo.Changed += (_, _) => _bridgeTools.Refresh();
        // The panel's seeds, weights, rows and pins are generator settings, which the project saves (#14).
        _vm.Generate.SettingsChanged += (_, _) => MarkSettingsChanged();
        _vm.Generate.PropertyChanged += (_, _) => _genTools.Refresh();
        // A stage's map tool (Place features, Edit on the map, ...) is put down when another stage card opens, so a
        // click made while working on stage 4 can't still place a stage 3 lake.
        _vm.Generate.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(GenerateViewModel.OpenStage)) return;
            int? owner = _vm.SelectedTool switch
            {
                EditorTool.GenerateArea => 1,
                EditorTool.Features => 3,
                EditorTool.Spawn => 6,
                _ => null,
            };
            if (owner is { } stage && stage != _vm.Generate.OpenStage) _vm.SelectedTool = EditorTool.Select;
        };
        _genTools.FeatureClicked += (_, p) => FeatureClicked(p.X, p.Z);
        _undo.Changed += (_, _) => UpdateUndoText();

        _chosenTheme = _settings.UsesModernTheme ? AppSettings.ModernTheme : AppSettings.FlatTheme;
        TickChosenTheme();
        if (_settings.UsesModernTheme) UseModernLayout();
        CheckUpdatesAtStartItem.IsChecked = _settings.CheckForUpdatesAtStart;

        Loaded += async (_, _) =>
        {
            _gameDataLoad = LoadGameDataAsync();
            _vm.Autosave = _settings.Autosave;
            _vm.RibbonMode = _settings.RibbonMode;
            _vm.ShowMiniMap = _settings.ShowMiniMap;
            _vm.ShowSidePanel = _settings.ShowSidePanel;
            _vm.SideBarOnRight = _settings.SideBarOnRight;
            if (_settings.SidePanelWidth > 0)
                _vm.PreferredSidePanelWidth = Math.Clamp(_settings.SidePanelWidth, SidePanelWidth.Min, SidePanelWidth.Max);
            _vm.ShowMessages = _settings.ShowMessages;
            if (_settings.MessagesHeight > 0)
                _vm.MessagesHeight = Math.Clamp(_settings.MessagesHeight, MessagesPanelHeight.Min, MessagesPanelHeight.Max);
            _vm.Favourites = new HashSet<string>(_settings.FavouritePrefabs, StringComparer.OrdinalIgnoreCase);
            _initialViewSettings = (_vm.Autosave, _vm.RibbonMode, _vm.ShowMiniMap, _vm.PreferredSidePanelWidth,
                _vm.ShowSidePanel, _vm.SideBarOnRight, _vm.ShowMessages, _vm.MessagesHeight);
            _initialPlacement = ReadWindowPlacement();
            if (_settings.WindowWidth == 0) _initialPlacement.Width = 0;
            if (_settings.WindowHeight == 0) _initialPlacement.Height = 0;
            if (_settings.WindowLeft is null) _initialPlacement.Left = null;
            if (_settings.WindowTop is null) _initialPlacement.Top = null;
            LoadPresets();
            LoadTownPresets();
            var args = Environment.GetCommandLineArgs();
            string? path = args.Length > 1 ? args[1] : null;
            bool isWorld = Directory.Exists(path);
            bool isProject = !isWorld && File.Exists(path);
            if (!await _documentController.OfferRecoveryAsync(isWorld || isProject ? path : null) && IsLoaded)
            {
                if (isWorld) await _documentController.OpenWorldAsync(path!);
                else if (isProject) await _documentController.OpenProjectAsync(path!);
            }
            if (_settings.CheckForUpdatesAtStart) await CheckUpdatesAtStartupAsync();
        };
        Closing += _documentController.OnClosing;

        RestoreWindowPlacement();
    }

    // ---- game data ---------------------------------------------------------

    /// <summary>
    /// Reads biomes, prefabs, stamps and names from the game folder. It never fails: <see cref="_gameDataLoad"/> is
    /// awaited before every open and generate, so a failed task would fail all of those too (#17). If the folder
    /// can't be read, the editor carries on without game data and says so.
    /// </summary>
    private async Task LoadGameDataAsync()
    {
        _install = null;
        if (_settings.GameFolder is not { } folder || !GameInstall.IsValid(folder))
        {
            UseNoGameData("Not set. Use Settings > Game Folder so biomes, prefabs and stamps are available.");
            return;
        }

        _vm.GameFolderText = folder + "\n(loading prefabs...)";
        var sw = Stopwatch.StartNew();
        GameInstall install;
        BiomeTable biomes;
        PrefabLibrary prefabs;
        StampLibrary stamps;
        GameNames names;
        try
        {
            (install, biomes, prefabs, stamps, names) = await Task.Run(() =>
            {
                var gi = GameInstall.Open(folder);
                return (gi, BiomeTable.Load(gi), PrefabLibrary.Load(gi), StampLibrary.Load(gi), GameNames.Load(gi));
            });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            App.LogError(ex);
            UseNoGameData($"{folder}\nCouldn't be read, so biomes, prefabs and stamps are unavailable: {ex.Message}");
            _vm.Report("Couldn't read the game folder: " + ex.Message, MessageKind.Error);
            return;
        }
        _install = install;
        _clipboard.Cancel();
        GameNames.Current = names; // before the lists below, which show these names
        _vm.Biomes = biomes;
        _vm.Prefabs = prefabs;
        _vm.Stamps = stamps;
        _vm.StampNames.Clear();
        foreach (var name in stamps.Names) _vm.StampNames.Add(name);
        // Keep the stamp picked before only if this game folder has it too (#19).
        if (_vm.SelectedStamp is not { } kept || !_vm.StampNames.Contains(kept))
            _vm.SelectedStamp = _vm.StampNames.FirstOrDefault(n => n.StartsWith("mountains")) ?? _vm.StampNames.FirstOrDefault();
        Map.Prefabs = prefabs;
        LoadMixer();
        Map.InvalidateVisual();
        _vm.GameFolderText = $"{folder}\n{prefabs.Count:N0} prefabs, {stamps.Names.Count} stamps, {biomes.Biomes.Count} biomes ({sw.Elapsed.TotalSeconds:0.0} s)"
            + (prefabs.Skipped == 0 ? "" : $"\n{prefabs.Skipped:N0} prefab file{(prefabs.Skipped == 1 ? "" : "s")} or folder{(prefabs.Skipped == 1 ? "" : "s")} couldn't be read and were left out.");
    }

    /// <summary>Carries on without game data: the game's vanilla biome colours, no prefabs or stamps.</summary>
    private void UseNoGameData(string folderText)
    {
        _clipboard.Cancel();
        _install = null;
        _vm.GameFolderText = folderText;
        GameNames.Current = GameNames.Empty;
        _vm.Biomes = BiomeTable.Vanilla;
        _vm.Prefabs = PrefabLibrary.Empty;
        _vm.Stamps = StampLibrary.Empty;
        _vm.StampNames.Clear();
        _vm.SelectedStamp = null;
        Map.Prefabs = PrefabLibrary.Empty;
        LoadMixer();
        Map.InvalidateVisual();
    }

    /// <summary>Reads rwgmixer.xml for the open world's size, which sets the township tile ranges.</summary>
    private void LoadMixer()
    {
        try
        {
            _vm.Mixer = _install is null ? RwgMixer.Empty : RwgMixer.Load(_install, _world?.Size ?? 8192);
        }
        catch (Exception ex) when (ex is IOException or System.Xml.XmlException or UnauthorizedAccessException)
        {
            _vm.Mixer = RwgMixer.Empty;
            _vm.Report("Could not read rwgmixer.xml, so the Town tool is unavailable: " + ex.Message, MessageKind.Warning);
        }
        // The wilderness card shows the counts for this world size.
        _vm.Generate.Mixer = _vm.Mixer;
        _vm.Generate.RefreshWilderness();
    }

    private async void GameFolder_Click(object sender, RoutedEventArgs e)
    {
        if (RefuseWhileBusy()) return;
        if (!_gameDataLoad.IsCompleted)
        {
            _vm.Status = "Wait for the game data to finish loading.";
            return;
        }

        var dialog = new OpenFolderDialog
        {
            Title = "Select the 7 Days to Die game folder (the one containing Data)",
            InitialDirectory = _settings.GameFolder ?? "",
        };
        if (dialog.ShowDialog(this) != true || RefuseWhileBusy()) return;

        _vm.IsBusy = true;
        try
        {
            if (!GameInstall.IsValid(dialog.FolderName))
            {
                ThemedMessageBox.Show(this, "That folder has no Data\\Config\\biomes.xml, so it doesn't look like a 7 Days to Die install.",
                    "Game Folder", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _vm.Status = "Loading game data...";
            _settings.GameFolder = dialog.FolderName;
            _settings.Save();
            await (_gameDataLoad = LoadGameDataAsync());
            if (_world is { } world)
            {
                // Prefabs the old folder didn't have can be converted now.
                GroundLevel.Resolve(world, _vm.Prefabs);
                _prefabTools.Refresh();
                _townTools.Refresh();
                ShowWorld(world, keepView: true);
            }
            if (_install is not null && !_documentController.ClosePending)
                _vm.Status = "Game data loaded.";
        }
        finally
        {
            _vm.IsBusy = false;
        }
    }

    // ---- new / open --------------------------------------------------------

    private void CanOpen_CanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = _documentController.Activity.CanOpen;

    private async void NewWorld_Executed(object sender, ExecutedRoutedEventArgs e) => await _documentController.NewWorldAsync();

    private async void Open_Executed(object sender, ExecutedRoutedEventArgs e) => await _documentController.OpenAsync();

    private async void OpenWorld_Executed(object sender, ExecutedRoutedEventArgs e) => await _documentController.OpenWorldFolderAsync();

    /// <summary>Errors a damaged or unexpected file can cause while opening it: shown as a message, not a crash.</summary>
    private static bool IsBadInput(Exception ex) => FileErrors.IsBadInput(ex);

    /// <summary>Errors writing a file can cause (disk, permissions, a bad path): shown as a message, not a crash.</summary>
    private static bool IsWriteError(Exception ex) => FileErrors.IsWriteError(ex);

    /// <summary>Shows another world: the document is replaced, and every tool and panel starts on the world.</summary>
    private void SetWorld(World world, string? sourcePath, bool dirty, string? recoveryPath = null, bool creating = false)
    {
        TourWorldChanging(creating);
        CancelOpenInGameWait("A different world was opened.");
        // Prefabs saved at ground level by the game's editor get box Y, which everything here works in.
        GroundLevel.Resolve(world, _vm.Prefabs);
        _tools.World = world;
        _document.Replace(world, sourcePath, recoveryPath);
        ResetPlayerTracking();
        ResetPins();
        _vm.Issues.Clear();
        ResetIssueSteps();
        _fixedIssues.Clear();
        _vm.HasFixedIssues = false;
        _vm.IssuesText = "Press Validate (F7) to check the world.";
        _tools.CancelRoad();
        _prefabTools.World = world;
        _prefabTools.Refresh();
        _multiSelect.SetWorld(world);
        _vm.PlacedWorld = world;
        _townTools.World = world;
        _genTools.World = world;
        _bridgeTools.World = world;
        _ruler.World = world;
        _vm.SelectedTool = EditorTool.Select;
        _townTools.Refresh();
        LoadMixer();
        LoadGeneratorSettings();
        _document.SetDirty(dirty);
        ShowWorld(world, keepView: false);
    }

    private void ShowWorld(World world, bool keepView)
    {
        var renderer = new MapRenderer(world, _vm.Biomes);
        Map.Prefabs = _vm.Prefabs;
        Map.Renderer = renderer;
        _multiSelect.Refresh();
        Overview.SetRenderer(renderer, _vm.Layers);
        if (!keepView)
        {
            _vm.WorldStats = null;
            _vm.WorldStatsStatus = "Calculating world statistics...";
        }
        QueueWorldStats();
        _vm.WorldSizeText = $"{world.Size} × {world.Size} m";
        StartPanel.Visibility = Visibility.Collapsed;
        UpdateTitle();
        UpdateZoomText();
        UpdateToolState();
        Map.Focus();
    }

    // ---- save --------------------------------------------------------------

    private void HasWorld_CanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = _documentController.Activity.CanUseWorld;

    /// <summary>
    /// True (and says so) while the editor is busy: a save, export or load, a validation, a Generate stage, town
    /// planning, a map image export or an update download. Most of these read or write the live world on another
    /// thread, so nothing may edit it until they finish.
    /// </summary>
    private bool RefuseWhileBusy()
    {
        if (!_vm.IsBusy) return false;
        _vm.Status = "Wait for the current operation to finish.";
        return true;
    }

    /// <summary>Re-checks a command's world after a wait, reporting only a refusal due to busy work.</summary>
    private bool CanResumeWorldWork(World? world)
    {
        if (!IsLoaded) return false;
        var state = _documentController.Activity.WorldWorkAfterWait(world, _world);
        if (state == WorldWorkState.Busy) RefuseWhileBusy();
        return state == WorldWorkState.Ready;
    }

    private async void Save_Executed(object sender, ExecutedRoutedEventArgs e) => await _documentController.SaveAsync(saveAs: false);

    private async void SaveAs_Executed(object sender, ExecutedRoutedEventArgs e) => await _documentController.SaveAsync(saveAs: true);

    private async void Export_Executed(object sender, ExecutedRoutedEventArgs e) => await _documentController.ExportAsync();

    /// <summary>
    /// Ctrl+F: puts the cursor in the search box of the Placed tab when that tab is open, otherwise of the Prefabs tab.
    /// Shows the side panel if it's hidden. The tab's content may not exist until it's shown, so the focus waits for layout.
    /// </summary>
    private void Find_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (_vm.IsLandMode) return;
        bool placed = _vm.ShowSidePanel && _vm.SidePanelTab == MainViewModel.PlacedTab;
        _vm.ShowSidePanel = true;
        _vm.SidePanelTab = placed ? MainViewModel.PlacedTab : MainViewModel.PrefabsTab;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            var box = placed ? PlacedSearchBox : PrefabSearchBox;
            box.Focus();
            Keyboard.Focus(box);
            box.SelectAll();
        });
    }

    /// <summary>Package maps: zip worlds from GeneratedWorlds and their custom prefabs as a mod. Needs no open world.</summary>
    private void Package_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (_install is null)
        {
            ThemedMessageBox.Show(this, "Set the game folder first (Settings > Game Folder), so the game's own prefabs can be told from custom ones.",
                "Package maps", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var dialog = new PackageDialog(_install, _vm.Prefabs) { Owner = this };
        dialog.Packaged += (_, file) => RecordHistoryEvent($"Package: {file}");
        dialog.ShowDialog();
    }

    // ---- validation --------------------------------------------------------

    private async void Validate_Executed(object sender, ExecutedRoutedEventArgs e) => await ValidateAsync(showPanel: true);

    /// <summary>
    /// Issues fixed with a Fix button while this world is open, for the teleport list (#59). A fix that is undone drops out
    /// there, because Validate offers it again.
    /// </summary>
    private readonly List<FixedIssue> _fixedIssues = [];

    /// <summary>An issue's Fix button (#40): applies the fix as one undo step, then validates again so the list is current.</summary>
    private async void IssueFix_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ValidationIssue { Fix: { } fix } issue } || _world is not { } world
            || RefuseWhileBusy()) return;
        await _gameDataLoad;
        if (!CanResumeWorldWork(world)) return;
        string? done = null;
        var reached = GridRect.Empty;
        if (!_edits.Run(world, fix.Label, session =>
            {
                done = IssueFixer.Apply(world, _vm.Prefabs, fix, session);
                reached = session.Bounds;
            }))
            return;
        if (done is not null)
        {
            // Fixed again after an undo: the newest record replaces the old one.
            _fixedIssues.RemoveAll(f => f.SameFixAs(fix));
            _fixedIssues.Add(FixedIssue.Of(world, issue, done));
            _vm.HasFixedIssues = true;
        }
        Map.InvalidateRegion(reached);
        Map.InvalidateVisual();
        if (await ValidateAsync(showPanel: false) is null || !CanResumeWorldWork(world)) return;
        _vm.Status = done ?? "Nothing to fix there any more: it may have changed since Validate ran.";
    }

    /// <summary>
    /// Saves a Markdown teleport list of Validate's issues and the issues fixed since the world was opened (#59). It
    /// validates again first, so the list matches the world as it is.
    /// </summary>
    private async void ExportTeleportList_Click(object sender, RoutedEventArgs e)
    {
        if (_world is not { } world || RefuseWhileBusy()) return;
        var issues = await ValidateAsync(showPanel: false);
        if (issues is null || !CanResumeWorldWork(world)) return;
        var spots = TeleportList.Build(world, issues, _vm.Prefabs, _fixedIssues);
        if (spots.Count == 0)
        {
            _vm.Status = "No issues, so there is no teleport list to save.";
            return;
        }
        var save = new SaveFileDialog
        {
            Title = "Save teleport list",
            Filter = "Markdown (*.md)|*.md|Text (*.txt)|*.txt",
            FileName = world.Name + "_teleports",
            DefaultExt = ".md",
        };
        if (save.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(save.FileName, TeleportList.Markdown(world, spots));
            int count = spots.Count(s => s.Command is not null);
            _vm.Status = $"Saved {count} teleport{(count == 1 ? "" : "s")} to {Path.GetFileName(save.FileName)}";
        }
        catch (Exception ex) when (IsWriteError(ex))
        {
            _vm.Report("Teleport list not saved", MessageKind.Error);
            ThemedMessageBox.Show(this, ex.Message, "Save Teleport List", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task<IReadOnlyList<ValidationIssue>?> ValidateAsync(bool showPanel)
    {
        if (_world is not { } world || !CanResumeWorldWork(world)) return null;
        await _gameDataLoad;
        if (!CanResumeWorldWork(world)) return null;
        var library = _vm.Prefabs;
        bool template = world.ExtraFiles.ContainsKey(WorldFiles.Level) || LevelFile.FindTemplate(_install) is not null;
        _vm.IsBusy = true;
        _vm.Status = "Checking the world...";
        List<ValidationIssue> issues;
        IReadOnlyList<TeleportSpot> issueStops;
        try
        {
            // Edits can carry on while the checks run, so they get their own copy of the lists (the layers are only read).
            var view = new World
            {
                Name = world.Name, Size = world.Size, Height = world.Height, Biomes = world.Biomes, Roads = world.Roads,
                Water = world.Water, Radiation = world.Radiation,
            };
            view.Prefabs.AddRange(world.Prefabs.Select(p => p.Clone()));
            view.Spawns.AddRange(world.Spawns.Select(sp => sp.Clone()));
            foreach (var (k, v) in world.ExtraFiles) view.ExtraFiles[k] = v;
            foreach (var (k, v) in world.PassthroughImages) view.PassthroughImages[k] = v;
            // Each copy, with the prefab or spawn it came from, so a fix (#40) acts on the world, not on the copy.
            var prefabOf = new Dictionary<PrefabInstance, PrefabInstance>(ReferenceEqualityComparer.Instance);
            for (int i = 0; i < view.Prefabs.Count; i++) prefabOf[view.Prefabs[i]] = world.Prefabs[i];
            var spawnOf = new Dictionary<SpawnPoint, SpawnPoint>(ReferenceEqualityComparer.Instance);
            for (int i = 0; i < view.Spawns.Count; i++) spawnOf[view.Spawns[i]] = world.Spawns[i];
            var biomes = _vm.Biomes;
            (issues, issueStops) = await Task.Run(() =>
            {
                var validated = WorldValidator.Validate(view, library, template, biomes).Select(i => i.Fix is not { } fix ? i : i with
                {
                    Fix = fix with
                    {
                        Prefab = fix.Prefab is { } p ? prefabOf.GetValueOrDefault(p) : null,
                        Spawn = fix.Spawn is { } s ? spawnOf.GetValueOrDefault(s) : null,
                    },
                }).ToList();
                return (validated, TeleportList.Build(view, validated, library));
            });
        }
        finally
        {
            _vm.IsBusy = false;
            CloseIfWaiting();
        }
        if (!CanResumeWorldWork(world)) return null;
        var selectedIssue = IssuesList.SelectedItem as ValidationIssue;
        _vm.Issues.Clear();
        foreach (var issue in issues) _vm.Issues.Add(issue);
        RebuildIssueSteps(issueStops);
        if (selectedIssue is not null) SelectIssueRow(selectedIssue);
        int errors = issues.Count(i => i.Severity == IssueSeverity.Error);
        int warnings = issues.Count(i => i.Severity == IssueSeverity.Warning);
        static string Count(int n, string word) => n == 1 ? $"1 {word}" : $"{n} {word}s";
        _vm.IssuesText = issues.Count == 0 ? "No problems found." : $"{Count(errors, "error")}, {Count(warnings, "warning")}.";
        _vm.Status = "Validated: " + _vm.IssuesText;
        if (showPanel)
        {
            _vm.SidePanelTab = MainViewModel.IssuesTab;
            _vm.ShowSidePanel = true;
        }
        RecordTourAction(TourCondition.Validated);
        return issues;
    }

    private void Placed_DoubleClick(object sender, MouseButtonEventArgs e) => JumpToPlaced();

    private void Placed_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        JumpToPlaced();
        e.Handled = true;
    }

    /// <summary>A click on a row zooms the map to that prefab; it changes neither the tool nor the map selection.</summary>
    private void Placed_Click(object sender, MouseButtonEventArgs e)
    {
        // Only a click on a row: not on the scroll bar or the empty space under the last row.
        if (ItemsControl.ContainerFromElement(PlacedList, (DependencyObject)e.OriginalSource) is not ListBoxItem { DataContext: PlacedPrefab row }) return;
        if (_world is { } world) ZoomToPlaced(world, row);
    }

    /// <summary>Centres the map on the prefab picked in the Placed list and selects it, with the Select tool if need be.</summary>
    private void JumpToPlaced()
    {
        if (_vm.SelectedPlaced is not { } row || _world is not { } world || RefuseWhileBusy()) return;
        if (!world.Prefabs.Contains(row.Instance))
        {
            _vm.RefreshPlaced();
            return;
        }
        if (!_vm.IsPrefabTool && !_vm.IsSelectTool) _vm.SelectedTool = EditorTool.Select;
        ZoomToPlaced(world, row);
        _prefabTools.SelectPlaced(row.Instance);
    }

    /// <summary>
    /// Zooms in until the prefab is a good size on screen (never out) and centres the map on it. The view shows about
    /// eight times the prefab's size, at least 500 m, so the area around it shows too.
    /// </summary>
    private void ZoomToPlaced(World world, PlacedPrefab row)
    {
        var (sx, sz) = row.Info?.Footprint(row.Instance.Rotation) ?? (1, 1);
        double target = Math.Min(Map.ActualWidth, Map.ActualHeight) / Math.Clamp(Math.Max(sx, sz) * 8, 500, 2500);
        if (Map.Scale < target) Map.ZoomTo(target);
        Map.CenterOn(new Point(world.WorldToGrid(row.Instance.Position.X) + sx / 2.0, world.Size - world.WorldToGrid(row.Instance.Position.Z) - sz / 2.0));
    }

    private void Issue_DoubleClick(object sender, MouseButtonEventArgs e) => JumpToIssue();

    private void Issue_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.OriginalSource is Button) return;
        JumpToIssue();
        e.Handled = true;
    }

    /// <summary>Centres the map on the selected issue and zooms in to about a street tile across.</summary>
    private void JumpToIssue()
    {
        if (IssuesList.SelectedItem is not ValidationIssue { HasLocation: true } issue || _world is not { } world) return;
        double target = Math.Min(Map.ActualWidth, Map.ActualHeight) / 300;
        if (Map.Scale < target) Map.ZoomTo(target);
        Map.CenterOn(new Point(issue.X!.Value + 0.5, world.Size - issue.Z!.Value - 0.5));
    }

    // ---- close -------------------------------------------------------------

    private async void CloseWorld_Executed(object sender, ExecutedRoutedEventArgs e) => await _documentController.CloseWorldAsync();

    /// <summary>Goes back to the start screen with no world open: the document is cleared, and every tool and panel with it.</summary>
    private void ClearWorld()
    {
        EndTour();
        _tools.World = null;
        _document.Clear();
        _tools.CancelRoad();
        Map.LandOutline = null;
        ResetPlayerTracking();
        ResetPins();
        _vm.History = null;
        _prefabTools.World = null;
        _prefabTools.Refresh();
        _multiSelect.SetWorld(null);
        _vm.PlacedWorld = null;
        _townTools.World = null;
        _townTools.Refresh();
        _genTools.World = null;
        _bridgeTools.World = null;
        _ruler.World = null;
        _vm.Generate.HasWorld = false;
        _genTools.Refresh();
        _vm.Issues.Clear();
        ResetIssueSteps();
        _fixedIssues.Clear();
        _vm.HasFixedIssues = false;
        _vm.IssuesText = "Press Validate (F7) to check the world.";
        ClearWorldStatsRequest();
        _vm.WorldStats = null;
        _vm.WorldStatsStatus = "";
        _vm.WorldSizeText = "";
        _vm.CursorText = "";
        Map.Renderer = null;
        Overview.SetRenderer(null, _vm.Layers);
        StartPanel.Visibility = Visibility.Visible;
        UpdateTitle();
        UpdateToolState();
        CommandManager.InvalidateRequerySuggested();
        _vm.Status = "Closed. Open a world with File > Open (Ctrl+O), or start one with File > New World (Ctrl+N).";
        CancelOpenInGameWait("The world was closed.");
    }

    /// <summary>Set by Settings > Theme: the editor starts again once this window has closed.</summary>
    private bool _restartWhenClosed;

    /// <summary>The theme ticked under Settings > Theme. It starts when the editor restarts.</summary>
    private string _chosenTheme = AppSettings.FlatTheme;

    /// <summary>A click toggles a menu item's tick, so the ticks are set again after every click.</summary>
    private void TickChosenTheme()
    {
        ThemeFlatItem.IsChecked = _chosenTheme == AppSettings.FlatTheme;
        ThemeModernItem.IsChecked = _chosenTheme == AppSettings.ModernTheme;
    }

    /// <summary>Saves the chosen theme and offers to restart, because a theme only starts with the editor.</summary>
    private async void Theme_Click(object sender, RoutedEventArgs e)
    {
        string theme = (string)((MenuItem)sender).Tag;
        bool changed = theme != _chosenTheme;
        _chosenTheme = theme;
        TickChosenTheme();
        if (!changed) return;
        _settings.Theme = theme;
        _settings.Save();

        // Back to the theme that is running: nothing to restart for.
        if (theme == AppSettings.ModernTheme == _vm.IsModernTheme) return;
        if (ThemedMessageBox.Show(this, $"The {theme} theme starts when the editor restarts. Restart now?", "Theme",
                MessageBoxButton.YesNo, MessageBoxImage.Question, ["Restart now", "Later"]) != MessageBoxResult.Yes)
            return;
        if (_documentController.Activity.MustWaitToClose)
        {
            _vm.Status = $"The {theme} theme starts the next time you open the editor.";
            return;
        }
        if (!await _documentController.ConfirmDiscardAsync()) return;
        _documentController.CloseConfirmed = true;
        _restartWhenClosed = true;
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        CancelOpenInGameWait("The editor closed.");
        ClearWorldStatsRequest();
        StopGameLinkPolling();
        _vm.ShowPlayer = false;
        StopIssueHotkeys();
        _documentController.StopAutosave();
        _document.Autosaves.Dispose();
        base.OnClosed(e);
        if (!_restartWhenClosed || Environment.ProcessPath is not { } editor) return;
        var start = new ProcessStartInfo(editor) { UseShellExecute = false };
        // A test override must not hide the theme that was just chosen.
        start.Environment.Remove("GNOSTIC_THEME");
        if (_document.ReopenPath is { } open) start.ArgumentList.Add(open);
        Process.Start(start);
    }

    /// <summary>Closes the window when the current operation and the close prompt have finished.</summary>
    private void CloseIfWaiting() => _documentController.CloseIfWaiting();

    /// <summary>
    /// The work before the editor ends: stops the wait for the game, deletes the recovery copy, and saves the window
    /// position and the settings. A normal close and an update restart both run it.
    /// </summary>
    private void SaveStateForExit(string reason)
    {
        CancelOpenInGameWait(reason);
        _document.Autosaves.Discard();
        if (_vm.Autosave != _initialViewSettings.Autosave) _settings.Autosave = _vm.Autosave;
        if (_vm.RibbonMode != _initialViewSettings.RibbonMode) _settings.RibbonMode = _vm.RibbonMode;
        if (_vm.ShowMiniMap != _initialViewSettings.ShowMiniMap) _settings.ShowMiniMap = _vm.ShowMiniMap;
        if (_vm.PreferredSidePanelWidth != _initialViewSettings.SidePanelWidth)
            _settings.SidePanelWidth = _vm.PreferredSidePanelWidth;
        if (_vm.ShowSidePanel != _initialViewSettings.ShowSidePanel) _settings.ShowSidePanel = _vm.ShowSidePanel;
        if (_vm.SideBarOnRight != _initialViewSettings.SideBarOnRight) _settings.SideBarOnRight = _vm.SideBarOnRight;
        if (_vm.ShowMessages != _initialViewSettings.ShowMessages) _settings.ShowMessages = _vm.ShowMessages;
        if (_vm.MessagesHeight != _initialViewSettings.MessagesHeight) _settings.MessagesHeight = _vm.MessagesHeight;
        SaveWindowPlacement();
        _settings.Save();
    }

    // ---- generator ---------------------------------------------------------

    /// <summary>
    /// Shows the open world's generator settings in the Generate panel, making them first for a world that has none
    /// (an opened RWG world, or a project from before the generator).
    /// </summary>
    private void LoadGeneratorSettings()
    {
        if (_world is not { } world) return;
        var settings = _projectSettings.Generator ??= GeneratorSettings.ForNewWorld(Random.Shared.Next(1, 1_000_000),
            [EdgeStyle.Land, EdgeStyle.Land, EdgeStyle.Land, EdgeStyle.Land], 35);
        if (settings.Towns.Rows.Count == 0) settings.Towns.Rows = TownSiteStage.DefaultRows(_vm.Mixer);
        _townCells = null;
        var g = _vm.Generate;
        g.Load(settings, world.Size);
        g.HasWorld = true;
        g.TerrainStatus = settings.Done.Contains(GeneratorStage.Terrain)
            ? $"Generated before, with seed {settings.Terrain.Seed}."
            : "Not run yet. Generate replaces the whole map's ground, or an area's.";
        TownSiteStage.MarkBuilt(world, _vm.Prefabs, settings.Sites);
        int built = settings.Sites.Count(s => s.Built);
        g.TownStatus = settings.Sites.Count == 0 ? "Not run yet. Plan towns picks the sites; nothing is built until Build."
            : built > 0 ? $"{built} town{(built == 1 ? "" : "s")} built." : "Towns planned, not built yet.";
        g.RefreshFeatureRows(_vm.Mixer);
        int features = settings.PlacedFeatures.Count(f => f.Drawn);
        g.FeatureStatus = features > 0 ? $"{features} feature stamp{(features == 1 ? "" : "s")} in the world."
            : "Not run yet. Generate presses lakes, rivers, canyons and craters into the finished ground.";
        g.HighwayStatus = settings.PlacedRoads.Count > 0
            ? $"{settings.PlacedRoads.Count} road{(settings.PlacedRoads.Count == 1 ? "" : "s")} laid, {settings.PlacedRoads.Sum(r => r.Length) / 1000:0} km."
            : "Not run yet. Generate joins the built towns with highways.";
        g.RefreshHighways();
        g.Mixer = _vm.Mixer;
        int wild = settings.PlacedWilderness.Count(p => p.Drawn);
        g.WildernessStatus = wild > 0
            ? $"{wild} POI{(wild == 1 ? "" : "s")} placed, {settings.PlacedWilderness.Count(p => p.Road is not null)} with gravel roads."
            : "Not run yet. Generate places wilderness POIs away from the towns, each with a gravel road to the nearest road.";
        g.RefreshWilderness();
        int spawns = settings.PlacedSpawns.Count;
        g.SpawnStatus = spawns > 0
            ? $"{spawns} spawn{(spawns == 1 ? "" : "s")} placed; {world.Spawns.Count} in the world."
            : "Not run yet. Generate places spawns by the gravel roads near traders, then tops up to the minimum.";
        g.RefreshSpawns();
        _genTools.Refresh();
    }

    /// <summary>The stage card texts that a user action set and <see cref="PostStageNotes"/> has not yet sent, in stage order.</summary>
    private readonly SortedDictionary<GeneratorStage, string> _stageNotes = [];

    /// <summary>
    /// Sets a stage card's text after a user action, and keeps it for the Messages panel (#360). The card shows
    /// <paramref name="shortLine"/>, or the text's first sentence when it is null. Call <see cref="ShowRunStatus"/> or
    /// <see cref="PostStageNotes"/> after it. Undo, redo and loading a world set the card texts directly, so they post nothing.
    /// </summary>
    private void SetStageStatus(GeneratorStage stage, string text, string? shortLine = null)
    {
        var g = _vm.Generate;
        switch (stage)
        {
            case GeneratorStage.Terrain: g.TerrainStatus = text; g.TerrainStatusShort = shortLine; break;
            case GeneratorStage.TownSites: g.TownStatus = text; g.TownStatusShort = shortLine; break;
            case GeneratorStage.Features: g.FeatureStatus = text; g.FeatureStatusShort = shortLine; break;
            case GeneratorStage.Highways: g.HighwayStatus = text; g.HighwayStatusShort = shortLine; break;
            case GeneratorStage.Wilderness: g.WildernessStatus = text; g.WildernessStatusShort = shortLine; break;
            case GeneratorStage.Spawns: g.SpawnStatus = text; g.SpawnStatusShort = shortLine; break;
        }
        _stageNotes[stage] = text;
    }

    /// <summary>Shows a stage action's status bar text, then sends the stage card texts that the action set to the Messages panel.</summary>
    private void ShowRunStatus(string status)
    {
        _vm.Status = status;
        PostStageNotes();
    }

    /// <summary>
    /// Sends each stage card text that <see cref="SetStageStatus"/> kept to the Messages panel, in stage order, with the
    /// stage's name before it. The status bar text does not change.
    /// </summary>
    private void PostStageNotes()
    {
        foreach (var (stage, text) in _stageNotes)
        {
            string name = stage switch
            {
                GeneratorStage.Terrain => "Terrain",
                GeneratorStage.TownSites => "Town sites",
                GeneratorStage.Features => "Features",
                GeneratorStage.Highways => "Highways",
                GeneratorStage.Wilderness => "Wilderness",
                _ => "Spawn points",
            };
            _vm.Messages.Add($"{name}: {text}", MessageKind.Normal, stage.ToString());
        }
        _stageNotes.Clear();
    }

    private GeneratorStages StagesFor(World world, GeneratorSettings settings) =>
        new(world, settings, new GeneratorData(_vm.Stamps, _vm.Mixer, _vm.Prefabs, _vm.Biomes),
            _projectSettings.Bridges, _vm.BridgeWrecks);

    // ---- town sites ----------------------------------------------------------

    /// <summary>Which 150 m cells can take a town; worked out again after every edit.</summary>
    private TownCells? _townCells;

    private TownCells TownCellsNow(World world)
    {
        bool cross = _projectSettings.Generator?.Towns.CrossBorders ?? false;
        // Ticking "Let towns cross biome borders" changes which cells are usable.
        if (_townCells is null || _townCellsCross != cross)
        {
            _townCells = TownCells.Build(world, _vm.Biomes, _vm.Prefabs, _projectSettings.Generator?.TerrainPlan, cross);
            _townCellsCross = cross;
        }
        return _townCells;
    }

    private bool _townCellsCross;

    private bool TownsReady()
    {
        if (_vm.Mixer.Townships.Count == 0)
        {
            ThemedMessageBox.Show(this, "Town sites need the game's rwgmixer.xml and prefabs. Set the game folder under Settings > Game Folder.",
                "Town sites", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
        return true;
    }

    /// <summary>Plans the towns on every unbuilt site again (after an edit, undo, or a change to one of them) and shows them.</summary>
    private async Task ReplanTownsAsync()
    {
        if (_world is not { } world || _projectSettings.Generator is not { } gen || _vm.IsBusy) return;
        var g = _vm.Generate;
        var sites = gen.Sites.Where(s => !s.Built).ToList();
        if (sites.Count == 0)
        {
            g.Planned = [];
            _genTools.Refresh();
            return;
        }
        _vm.IsBusy = true;
        g.IsRunning = true;
        try
        {
            var stages = StagesFor(world, gen);
            var cells = TownCellsNow(world);
            var traders = gen.Towns.Traders;
            g.Planned = await Task.Run(() => stages.PlanTowns(cells, sites, traders));
        }
        catch (Exception ex)
        {
            // Often run without waiting for it, so a failure must be shown here or nobody sees it.
            App.LogError(ex);
            g.Planned = [];
            g.TownStatusShort = "Planning failed";
            _vm.Report($"Couldn't plan the towns: {ex.Message}. The world hasn't changed.", MessageKind.Error);
            _genTools.Refresh();
            g.IsRunning = false;
            _vm.IsBusy = false;
            CloseIfWaiting();
            return;
        }
        finally
        {
            g.IsRunning = false;
            _vm.IsBusy = false;
        }
        _genTools.Refresh();
        CloseIfWaiting();
    }

    private async void TownsPlan_Click(object sender, RoutedEventArgs e) => await PlanTownSitesAsync();

    private async void TownsReroll_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.IsBusy) return;
        await PlanTownSitesAsync(newSeed: Random.Shared.Next(1, 1_000_000));
    }

    /// <summary>
    /// Picks the sites (keeping built and pinned towns) and plans every town on them. The world doesn't change, unless
    /// unpinned towns are already built: built towns count toward each township's total, so planning would find nothing
    /// left to do. Those are taken down first, after asking (<see cref="TakeDownAndReplanAsync"/>).
    /// <paramref name="newSeed"/> is Re-roll's new town seed.
    /// </summary>
    private async Task PlanTownSitesAsync(int? newSeed = null)
    {
        if (_world is not { } world || RefuseWhileBusy() || _projectSettings.Generator is not { } gen) return;
        await _gameDataLoad;
        if (!CanResumeWorldWork(world)) return;
        if (!TownsReady()) return;
        if (gen.Sites.Any(s => s.Built && !s.Pinned))
        {
            await TakeDownAndReplanAsync(world, gen, newSeed);
            return;
        }
        var g = _vm.Generate;
        var options = gen.Towns.Clone();
        if (newSeed is { } seed) options.Seed = seed;
        var keep = gen.Sites.Where(s => s.Built || s.Pinned).ToList();
        var stages = StagesFor(world, gen);
        _vm.IsBusy = true;
        g.IsRunning = true;
        _vm.Status = "Planning the towns...";
        var sw = Stopwatch.StartNew();
        TownSiteResult result;
        List<PlannedTown> towns;
        try
        {
            var cells = TownCellsNow(world);
            (result, towns) = await Task.Run(() => stages.PlanTownSites(cells, options, keep));
        }
        catch (Exception ex)
        {
            App.LogError(ex);
            // Setting the full text clears the short line, so the short line comes second.
            g.TownStatus = $"Planning failed: {ex.Message}";
            g.TownStatusShort = "Planning failed";
            _vm.Report($"Couldn't plan the towns: {ex.Message}. The world and the sites list haven't changed.", MessageKind.Error);
            g.IsRunning = false;
            _vm.IsBusy = false;
            CloseIfWaiting();
            return;
        }
        finally
        {
            g.IsRunning = false;
            _vm.IsBusy = false;
        }
        if (!_edits.Run(world, newSeed is null ? "Plan towns" : "Re-roll towns", session =>
        {
            NoteGeneratorState(session, $"seed {options.Seed}");
            stages.ApplyTownPlan(session, result, options.Seed);
        }))
        {
            CloseIfWaiting();
            return;
        }
        g.Planned = towns;
        g.Refresh();
        int planned = towns.Count;
        SetStageStatus(GeneratorStage.TownSites,
            $"Planned {planned} town{(planned == 1 ? "" : "s")} with seed {options.Seed} in {sw.Elapsed.TotalSeconds:0.0} s."
            + (result.Shortfalls.Count > 0 ? " No room for all of: " + string.Join("; ", result.Shortfalls) + "." : ""),
            $"Planned {planned} town{(planned == 1 ? "" : "s")}, not built yet" + (result.Shortfalls.Count > 0 ? "; some didn't fit" : ""));
        ShowRunStatus("Towns planned. Check them on the map, then Build. Nothing has changed in the world yet.");
        _genTools.Refresh();
        CloseIfWaiting();
    }

    /// <summary>
    /// Plan towns or Re-roll after towns were built: takes the unpinned built towns down (and the highways and stage 5,
    /// which join them) and plans new sites, as one undo step. Pinned towns stay. Undo puts the towns, the sites list,
    /// the seed and the statuses back.
    /// </summary>
    private async Task TakeDownAndReplanAsync(World world, GeneratorSettings gen, int? newSeed)
    {
        var down = gen.Sites.Where(s => s.Built && !s.Pinned).ToList();
        // The highways join the towns, and stage 5 hangs off the highways, so they come out with them.
        bool laterStages = gen.PlacedRoads.Count > 0 || gen.PlacedWilderness.Any(p => p.Drawn);
        string later = laterStages ? " Every highway, and the wilderness POIs and spawns that follow them, will be taken out too." : "";
        if (ThemedMessageBox.Show(this,
                $"{down.Count} built town{(down.Count == 1 ? "" : "s")} will be taken down so new ones can be planned (pinned towns stay).{later}\n\n"
                + $"{(newSeed is null ? "Plan the towns again?" : "Re-roll the towns?")} Undo (Ctrl+Z) puts them back.",
                "Town sites", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;

        var g = _vm.Generate;
        var library = _vm.Prefabs;
        var stages = StagesFor(world, gen);
        StageRun<TownPlanResult>? run = null;
        EditSession? ran = null;
        int townSeed = gen.Towns.Seed;
        _vm.IsBusy = true;
        g.IsRunning = true;
        _vm.Status = "Taking the built towns down and planning new ones...";
        var sw = Stopwatch.StartNew();
        bool ok;
        try
        {
            ok = await _edits.RunInBackgroundAsync(world, newSeed is null ? "Plan towns again" : "Re-roll towns", session =>
            {
                ran = session;
                run = stages.ReplanTowns(session);
            }, session =>
            {
                // The seed changes inside the edit, so undo puts the old one back with the towns.
                NoteGeneratorState(session);
                if (newSeed is { } seed) g.TownSeed = seed;
                townSeed = gen.Towns.Seed;
                session.HistoryDetail = $"seed {townSeed}";
            });
        }
        finally
        {
            g.IsRunning = false;
            _vm.IsBusy = false;
        }
        _townCells = null;
        if (!ok || run is null || ran is null)
        {
            TownSiteStage.MarkBuilt(world, library, gen.Sites);
            CloseIfWaiting();
            return;
        }
        var (result, towns) = run.Result;
        int takenDown = run.Changes.Towns;
        g.Planned = towns;
        NoteHighwaysTakenDown(run.Changes);
        Map.InvalidateRegion(ran.Bounds);
        Map.InvalidateVisual();
        _prefabTools.Refresh();
        _townTools.Refresh();
        _genTools.Refresh();
        int planned = towns.Count;
        SetStageStatus(GeneratorStage.TownSites,
            $"Took {takenDown} built town{(takenDown == 1 ? "" : "s")} down and planned {planned} with seed {townSeed} in {sw.Elapsed.TotalSeconds:0.0} s."
            + (result.Shortfalls.Count > 0 ? " No room for all of: " + string.Join("; ", result.Shortfalls) + "." : ""),
            $"Planned {planned} town{(planned == 1 ? "" : "s")}, not built yet" + (result.Shortfalls.Count > 0 ? "; some didn't fit" : ""));
        g.RefreshDone();
        ShowRunStatus("Towns planned. Check them on the map, then Build. Undo (Ctrl+Z) puts the built towns back." + BridgeNote(run.Changes));
        CloseIfWaiting();
    }

    private void TownsDefaults_Click(object sender, RoutedEventArgs e)
    {
        if (_projectSettings.Generator is not { } gen) return;
        gen.Towns.Rows = TownSiteStage.DefaultRows(_vm.Mixer);
        _vm.Generate.RefreshTownRows();
        MarkSettingsChanged();
    }

    private void LoadTownPresets()
    {
        var presets = _vm.Generate.TownPresets;
        presets.Clear();
        foreach (var preset in _settings.TownPresets) presets.Add(preset);
        TownPresetBox.SelectedIndex = presets.Count > 0 ? 0 : -1;
    }

    private void TownPresetUse_Click(object sender, RoutedEventArgs e)
    {
        if (TownPresetBox.SelectedItem is not TownPreset preset || _projectSettings.Generator is not { } gen) return;
        preset.ApplyTo(gen.Towns, _vm.Mixer);
        _vm.Generate.RefreshTownSettings();
        MarkSettingsChanged();
        _vm.Status = $"Using the {preset.Name} town settings. Click Plan towns to plan with them.";
    }

    private void TownPresetSave_Click(object sender, RoutedEventArgs e)
    {
        if (_projectSettings.Generator is not { } gen) return;
        string name = _vm.Generate.TownPresetName.Trim();
        if (name.Length == 0)
        {
            _vm.Status = "Type a name for the town preset first.";
            return;
        }
        var preset = TownPreset.From(gen.Towns, name);
        _settings.TownPresets.RemoveAll(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        _settings.TownPresets.Add(preset);
        bool saved = _settings.Save();
        LoadTownPresets();
        TownPresetBox.SelectedItem = _vm.Generate.TownPresets.FirstOrDefault(p =>
            p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        _vm.Generate.TownPresetName = "";
        _vm.Status = saved ? $"Saved the town preset {name}."
            : $"Added the town preset {name}, but couldn't save the editor's settings, so it will be lost when the editor closes. Details are in crash.log.";
    }

    private void TownPresetDelete_Click(object sender, RoutedEventArgs e)
    {
        if (TownPresetBox.SelectedItem is not TownPreset preset) return;
        _settings.TownPresets.RemoveAll(p => p.Name.Equals(preset.Name, StringComparison.OrdinalIgnoreCase));
        bool saved = _settings.Save();
        LoadTownPresets();
        _vm.Status = saved ? $"Deleted the town preset {preset.Name}."
            : $"Removed the town preset {preset.Name}, but couldn't save the editor's settings. Details are in crash.log.";
    }

    private void TownsClear_Click(object sender, RoutedEventArgs e)
    {
        if (_world is not { } world || _projectSettings.Generator is not { } gen || _vm.IsBusy) return;
        if (gen.Sites.Any(s => !s.Built))
        {
            var stages = StagesFor(world, gen);
            if (!_edits.Run(world, "Clear town plan", session =>
            {
                NoteGeneratorState(session);
                stages.ClearTownPlan(session);
            })) return;
        }
        _vm.Generate.Planned = [];
        SetStageStatus(GeneratorStage.TownSites, "Plan cleared.");
        ShowRunStatus("Town plan cleared. Undo (Ctrl+Z) brings it back.");
        _genTools.Refresh();
    }

    private async void TownsBuild_Click(object sender, RoutedEventArgs e) => await BuildTownsAsync();

    /// <summary>Builds every planned town as one undo step, planned afresh so it fits the world as it is now.</summary>
    private async Task BuildTownsAsync()
    {
        if (_world is not { } world || RefuseWhileBusy() || _projectSettings.Generator is not { } gen) return;
        if (!gen.Sites.Any(s => !s.Built)) return;
        var g = _vm.Generate;
        var library = _vm.Prefabs;
        var stages = StagesFor(world, gen);
        var cells = TownCellsNow(world);
        _vm.IsBusy = true;
        g.IsRunning = true;
        _vm.Status = "Building the towns...";
        var sw = Stopwatch.StartNew();
        StageRun<TownBuildResult>? run = null;
        EditSession? ran = null;
        bool ok;
        try
        {
            ok = await _edits.RunInBackgroundAsync(world, "Build towns", session =>
            {
                ran = session;
                run = stages.Towns(session, cells);
            }, session => NoteGeneratorState(session, $"seed {gen.Towns.Seed}"));
        }
        finally
        {
            g.IsRunning = false;
            _vm.IsBusy = false;
        }
        if (!ok || run is null || ran is null)
        {
            TownSiteStage.MarkBuilt(world, library, gen.Sites);
            return;
        }
        var (towns, featuresOut) = run.Result;
        g.Planned = [];
        Map.InvalidateRegion(ran.Bounds);
        Map.InvalidateVisual();
        _prefabTools.Refresh();
        _townTools.Refresh();
        _genTools.Refresh();
        int pois = towns.Sum(t => t.Plan.PoiCount), traders = towns.Sum(t => t.Plan.TraderCount);
        var byName = towns.SelectMany(t => t.Plan.Prefabs).Where(p => library.Find(p.Name) is { IsTrader: true, IsPart: false })
            .GroupBy(p => p.Name.StartsWith("trader_", StringComparison.OrdinalIgnoreCase) ? p.Name[7..] : p.Name, StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase).Select(x => $"{x.Key} {x.Count()}").ToList();
        SetStageStatus(GeneratorStage.TownSites,
            $"Built {towns.Count} towns: {pois:N0} POIs and {traders} traders{(byName.Count > 0 ? $" ({string.Join(", ", byName)})" : "")}, in {sw.Elapsed.TotalSeconds:0.0} s."
            + (featuresOut > 0 ? $" {featuresOut} feature stamp{(featuresOut == 1 ? " was" : "s were")} in the way and came out." : ""),
            $"Built {towns.Count} towns, {pois:N0} POIs, {traders} traders");
        g.RefreshFeatures();
        NoteHighwaysTakenDown(run.Changes);
        ShowRunStatus($"Built {towns.Count} towns in {sw.Elapsed.TotalSeconds:0.0} s. Undo (Ctrl+Z) takes them all down again." + BridgeNote(run.Changes));
        _vm.SelectedTool = EditorTool.Select;
        CloseIfWaiting();
    }

    // ---- features --------------------------------------------------------------

    private bool FeaturesReady()
    {
        if (FeatureStage.Order.All(k => _vm.Stamps.WithPrefix(FeatureStage.StampPrefix(k)).Count == 0))
        {
            ThemedMessageBox.Show(this, "Features are made from the game's own lake, river, canyon and crater stamps, and none were found. Set the game folder under Settings > Game Folder.",
                "Features", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
        return true;
    }

    private async void FeaturesGenerate_Click(object sender, RoutedEventArgs e) => await GenerateFeaturesAsync();

    private async void FeaturesReroll_Click(object sender, RoutedEventArgs e)
    {
        await RerollAsync(() => _vm.Generate.FeatureSeed = Random.Shared.Next(1, 1_000_000), GenerateFeaturesAsync);
    }

    /// <summary>
    /// Runs the features stage in the background as one edit: the last run's features come out (placed and pinned
    /// ones stay) and new ones are pressed in.
    /// </summary>
    private async Task GenerateFeaturesAsync()
    {
        if (_world is not { } world || RefuseWhileBusy() || _projectSettings.Generator is not { } gen) return;
        await _gameDataLoad;
        if (!CanResumeWorldWork(world)) return;
        if (!FeaturesReady()) return;
        var g = _vm.Generate;
        g.RefreshFeatureRows(_vm.Mixer);
        int seed = gen.Features.Seed;
        var stages = StagesFor(world, gen);
        using var cancel = new CancellationTokenSource();
        _generateCancel = cancel;
        _vm.IsBusy = true;
        g.IsRunning = true;
        g.Progress = 0;
        _vm.Status = "Pressing in lakes, rivers, canyons and craters...";
        var progress = new Progress<double>(v => g.Progress = v);
        var sw = Stopwatch.StartNew();
        StageRun<FeatureResult>? run = null;
        EditSession? ran = null;
        bool ok;
        try
        {
            ok = await _edits.RunInBackgroundAsync(world, "Generate features", session =>
            {
                ran = session;
                run = stages.Features(session, progress, cancel.Token);
            }, session => NoteGeneratorState(session, $"seed {seed}"));
        }
        finally
        {
            _generateCancel = null;
            g.IsRunning = false;
            _vm.IsBusy = false;
        }
        g.RefreshFeatures();
        if (!ok || run is null || ran is null) return;

        var result = run.Result;
        NoteHighwaysTakenDown(run.Changes);
        var counts = string.Join(", ", result.Added.Where(f => f.Chain == 0 || f.Kind == FeatureKind.River)
            .GroupBy(f => f.Chain != 0 ? -f.Chain : f.GetHashCode()).Select(c => c.First().Kind)
            .GroupBy(k => k).OrderBy(k => k.Key).Select(k => $"{k.Count()} {(k.Count() == 1 ? FeatureRowViewModel.NameOf(k.Key).ToLowerInvariant() : FeatureStage.Plural(k.Key))}"));
        SetStageStatus(GeneratorStage.Features,
            (counts.Length == 0 ? "Nothing placed" : "Placed " + counts) + $" with seed {seed} in {sw.Elapsed.TotalSeconds:0.0} s."
            + (result.Shortfalls.Count > 0 ? " " + string.Join(" ", result.Shortfalls) : ""),
            counts.Length == 0 ? "Nothing placed" : "Placed " + counts);
        Map.InvalidateRegion(ran.Bounds);
        Map.InvalidateVisual();
        _genTools.Refresh();
        ShowRunStatus($"Features done in {sw.Elapsed.TotalSeconds:0.0} s. Undo (Ctrl+Z) takes them all out again." + BridgeNote(run.Changes));
        CloseIfWaiting();
        if (gen.Sites.Any(s => !s.Built)) await ReplanTownsAsync();
    }

    private void FeaturesDefaults_Click(object sender, RoutedEventArgs e)
    {
        if (_projectSettings.Generator is not { } gen) return;
        gen.Features.Rows = FeatureStage.DefaultRows(_vm.Mixer);
        _vm.Generate.RefreshFeatureRows(_vm.Mixer);
        MarkSettingsChanged();
    }

    private void FeaturesRemove_Click(object sender, RoutedEventArgs e)
    {
        if (_world is not { } world || RefuseWhileBusy() || _projectSettings.Generator is not { } gen || gen.PlacedFeatures.Count == 0) return;
        if (!RemoveFeatures(world, gen, gen.PlacedFeatures, "Remove features", all: true)) return;
        SetStageStatus(GeneratorStage.Features, "Every feature taken out.");
        PostStageNotes();
    }

    private void FeaturesPlace_Click(object sender, RoutedEventArgs e)
    {
        _vm.SelectedTool = EditorTool.Features;
        Map.Focus();
    }

    private void FeatureDrop_Click(object sender, RoutedEventArgs e)
    {
        if (_world is not { } world || RefuseWhileBusy() || _projectSettings.Generator is not { } gen || _vm.Generate.SelectedFeature is not { } f) return;
        RemoveFeatures(world, gen, [f], "Drop feature");
    }

    private bool RemoveFeatures(World world, GeneratorSettings gen, IReadOnlyList<Feature> which, string name, bool all = false)
    {
        var stages = StagesFor(world, gen);
        // What comes out, a long river whole, so the map redraws all of it.
        var chains = which.Where(f => f.Chain != 0).Select(f => f.Chain).ToHashSet();
        var reach = gen.PlacedFeatures.Where(f => which.Contains(f) || f.Chain != 0 && chains.Contains(f.Chain))
            .Aggregate(GridRect.Empty, (r, f) => r.Union(f.Reach(world.Size)));
        if (!_edits.Run(world, name, session =>
            {
                NoteGeneratorState(session);
                if (all) stages.Remove(GeneratorStage.Features, session);
                else stages.DropFeatures(session, which);
            })) return false;
        _vm.Generate.RefreshFeatures();
        Map.InvalidateRegion(reach);
        Map.InvalidateVisual();
        _genTools.Refresh();
        _vm.Status = $"{name}: done. Undo (Ctrl+Z) puts it back.";
        return true;
    }

    /// <summary>The Place features tool: a click on a feature picks it; anywhere else presses in a pinned one.</summary>
    private async void FeatureClicked(float x, float z)
    {
        if (_world is not { } world || _vm.IsBusy || _projectSettings.Generator is not { } gen) return;
        var g = _vm.Generate;
        (int cx, int cz) = ((int)(x / FeatureStage.Cell), (int)(z / FeatureStage.Cell));
        // The smallest feature under the click, so one inside a bigger one's box can still be picked.
        var hit = gen.PlacedFeatures.Where(f => f.Drawn && f.Cells.Any(c => c[0] == cx && c[1] == cz)).OrderBy(f => f.Cells.Count).FirstOrDefault();
        if (hit is not null)
        {
            g.SelectedFeature = hit;
            _genTools.Refresh();
            return;
        }
        await _gameDataLoad;
        if (!CanResumeWorldWork(world)) return;
        if (!FeaturesReady()) return;
        g.RefreshFeatureRows(_vm.Mixer);
        var kind = g.PlaceKind;
        if (_vm.Stamps.WithPrefix(FeatureStage.StampPrefix(kind)).Count == 0)
        {
            _vm.Status = $"No {FeatureStage.StampPrefix(kind)} stamps in the game's Data/Stamps.";
            return;
        }
        List<Feature> made = [];
        var (stamps, mixer, library) = (_vm.Stamps, _vm.Mixer, _vm.Prefabs);
        if (!_edits.Run(world, "Place " + FeatureStage.StampPrefix(kind), session =>
            {
                NoteGeneratorState(session);
                made = FeatureStage.PlaceByHand(world, kind, x, z, gen.Features, gen.PlacedFeatures, stamps, mixer, library, gen.Sites,
                    gen.TerrainPlan, gen.Terrain.BaseHeight, Random.Shared.Next(1, 1_000_000), session);
            }))
            return;
        if (made.Count == 0)
        {
            _vm.Status = "No river fits there: it needs free ground running downhill.";
            return;
        }
        g.SelectedFeature = made[0];
        g.RefreshFeatures();
        Map.InvalidateRegion(made.Aggregate(GridRect.Empty, (r, f) => r.Union(f.Reach(world.Size))));
        Map.InvalidateVisual();
        _genTools.Refresh();
        _vm.Status = $"Placed a {FeatureStage.StampPrefix(kind)}{(made.Count > 1 ? $" of {made.Count} stamps" : "")}, pinned. Undo (Ctrl+Z) takes it out.";
    }

    // ---- highways --------------------------------------------------------------

    private async void HighwaysGenerate_Click(object sender, RoutedEventArgs e) => await GenerateHighwaysAsync();

    private async void HighwaysReroll_Click(object sender, RoutedEventArgs e)
    {
        await RerollAsync(() => _vm.Generate.HighwaySeed = Random.Shared.Next(1, 1_000_000), GenerateHighwaysAsync);
    }

    /// <summary>Runs the highways stage in the background as one edit: the last run's roads come out and new ones go in.</summary>
    private async Task GenerateHighwaysAsync()
    {
        if (_world is not { } world || RefuseWhileBusy() || _projectSettings.Generator is not { } gen) return;
        await _gameDataLoad;
        if (!CanResumeWorldWork(world)) return;
        var g = _vm.Generate;
        int seed = gen.Highways.Seed;
        var stages = StagesFor(world, gen);
        using var cancel = new CancellationTokenSource();
        _generateCancel = cancel;
        _vm.IsBusy = true;
        g.IsRunning = true;
        g.Progress = 0;
        _vm.Status = "Laying the highways...";
        var progress = new Progress<double>(v => g.Progress = v);
        var sw = Stopwatch.StartNew();
        StageRun<HighwayResult>? run = null;
        EditSession? ran = null;
        bool ok;
        try
        {
            ok = await _edits.RunInBackgroundAsync(world, "Generate highways", session =>
            {
                ran = session;
                run = stages.Highways(session, progress, cancel.Token);
            }, session => NoteGeneratorState(session, $"seed {seed}"));
        }
        finally
        {
            _generateCancel = null;
            g.IsRunning = false;
            _vm.IsBusy = false;
        }
        g.RefreshHighways();
        g.RefreshWilderness();
        if (!ok || run is null || ran is null) return;

        var result = run.Result;
        NoteWildernessTakenDown(run.Changes);
        var parts = new List<string>();
        void Part(HighwayKind kind, string one, string many)
        {
            int n = result.Count(kind);
            if (n > 0) parts.Add($"{n} {(n == 1 ? one : many)}");
        }
        Part(HighwayKind.Highway, "highway", "highways");
        Part(HighwayKind.Ring, "ring road", "ring roads");
        Part(HighwayKind.Country, "country road", "country roads");
        Part(HighwayKind.JoinUp, "join-up", "join-ups");
        Part(HighwayKind.Bridge, "bridge", "bridges");
        SetStageStatus(GeneratorStage.Highways,
            (parts.Count == 0 ? "No roads laid" : $"Laid {string.Join(", ", parts)}, {result.Kilometres:0} km,")
            + $" with seed {seed} in {sw.Elapsed.TotalSeconds:0.0} s." + (result.Notes.Count > 0 ? " " + string.Join(" ", result.Notes) : ""),
            parts.Count == 0 ? "No roads laid" : $"{string.Join(", ", parts)}, {result.Kilometres:0} km");
        Map.InvalidateRegion(new GridRect(0, 0, world.Size, world.Size));
        Map.InvalidateVisual();
        // Bridges are prefabs.
        _prefabTools.Refresh();
        _genTools.Refresh();
        ShowRunStatus($"Highways done in {sw.Elapsed.TotalSeconds:0.0} s. Undo (Ctrl+Z) takes them all out again." + BridgeNote(run.Changes));
        CloseIfWaiting();
    }

    private void HighwaysRemove_Click(object sender, RoutedEventArgs e)
    {
        if (_world is not { } world || RefuseWhileBusy() || _projectSettings.Generator is not { } gen || gen.PlacedRoads.Count == 0) return;
        var stages = StagesFor(world, gen);
        StageChanges changes = new();
        if (!_edits.Run(world, "Remove highways", session =>
            {
                NoteGeneratorState(session);
                changes = stages.Remove(GeneratorStage.Highways, session);
            })) return;
        NoteWildernessTakenDown(changes);
        _vm.Generate.RefreshHighways();
        SetStageStatus(GeneratorStage.Highways, "Every road this stage laid was taken out.");
        Map.InvalidateRegion(new GridRect(0, 0, world.Size, world.Size));
        Map.InvalidateVisual();
        _prefabTools.Refresh();
        ShowRunStatus("Highways taken out. Undo (Ctrl+Z) puts them back.");
    }

    private static string BridgeNote(StageChanges changes)
    {
        int dropped = changes.BridgesDropped, rebuilt = changes.BridgesRebuilt;
        if (dropped > 0)
            return $" {dropped} bridge{(dropped == 1 ? " couldn't" : "s couldn't")} be built again and {(dropped == 1 ? "was" : "were")} dropped.";
        return rebuilt == 0 ? "" : $" {rebuilt} bridge{(rebuilt == 1 ? " was" : "s were")} rebuilt on the new ground.";
    }

    private void NoteHighwaysTakenDown(StageChanges changes)
    {
        NoteWildernessTakenDown(changes);
        int count = changes.Highways;
        if (count == 0) return;
        _vm.Generate.RefreshHighways();
        SetStageStatus(GeneratorStage.Highways, $"{count} road{(count == 1 ? " was" : "s were")} taken out as an earlier stage changed; Generate lays them again.");
    }

    // ---- wilderness POIs and gravel roads ----------------------------------------

    private bool WildernessReady()
    {
        if (!_vm.Prefabs.All.Any(p => p.HasTag("wilderness")))
        {
            ThemedMessageBox.Show(this, "Wilderness POIs come from the game's own prefabs, and none tagged wilderness were found. Set the game folder under Settings > Game Folder.",
                "Wilderness POIs", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
        return true;
    }

    private async void WildernessGenerate_Click(object sender, RoutedEventArgs e) => await GenerateWildernessAsync();

    private async void WildernessReroll_Click(object sender, RoutedEventArgs e)
    {
        await RerollAsync(() => _vm.Generate.WildernessSeed = Random.Shared.Next(1, 1_000_000), GenerateWildernessAsync);
    }

    /// <summary>Runs the wilderness stage in the background as one edit: the last run's POIs and roads come out (pinned ones stay) and new ones go in.</summary>
    private async Task GenerateWildernessAsync()
    {
        if (_world is not { } world || RefuseWhileBusy() || _projectSettings.Generator is not { } gen) return;
        await _gameDataLoad;
        if (!CanResumeWorldWork(world)) return;
        if (!WildernessReady()) return;
        var g = _vm.Generate;
        int seed = gen.Wilderness.Seed;
        bool roads = gen.Wilderness.Roads;
        var stages = StagesFor(world, gen);
        using var cancel = new CancellationTokenSource();
        _generateCancel = cancel;
        _vm.IsBusy = true;
        g.IsRunning = true;
        g.Progress = 0;
        _vm.Status = "Placing wilderness POIs...";
        var progress = new Progress<double>(v => g.Progress = v);
        var sw = Stopwatch.StartNew();
        StageRun<WildernessResult>? run = null;
        EditSession? ran = null;
        bool ok;
        try
        {
            ok = await _edits.RunInBackgroundAsync(world, "Generate wilderness", session =>
            {
                ran = session;
                run = stages.Wilderness(session, progress, cancel.Token);
            }, session => NoteGeneratorState(session, $"seed {seed}"));
        }
        finally
        {
            _generateCancel = null;
            g.IsRunning = false;
            _vm.IsBusy = false;
        }
        g.RefreshWilderness();
        if (!ok || run is null || ran is null) return;

        var result = run.Result;
        NoteSpawnsTakenDown(run.Changes.Spawns);
        int pinned = gen.PlacedWilderness.Count(p => p.Pinned);
        SetStageStatus(GeneratorStage.Wilderness,
            $"Placed {result.Added.Count} POIs ({result.Prefabs:N0} prefabs){(pinned > 0 ? $", kept {pinned} pinned" : "")}, "
            + (roads ? $"{result.Roads} gravel roads, {result.RoadKilometres:0} km," : "no roads,")
            + $" with seed {seed} in {sw.Elapsed.TotalSeconds:0.0} s." + (result.Notes.Count > 0 ? " " + string.Join(" ", result.Notes) : ""),
            $"{result.Added.Count} POIs, " + (roads ? $"{result.Roads} gravel roads, {result.RoadKilometres:0} km" : "no roads"));
        Map.InvalidateRegion(new GridRect(0, 0, world.Size, world.Size));
        Map.InvalidateVisual();
        _prefabTools.Refresh();
        _genTools.Refresh();
        ShowRunStatus($"Wilderness done in {sw.Elapsed.TotalSeconds:0.0} s. Undo (Ctrl+Z) takes it all out again." + BridgeNote(run.Changes));
        CloseIfWaiting();
    }

    private void WildernessDefaults_Click(object sender, RoutedEventArgs e)
    {
        if (_projectSettings.Generator is not { } gen) return;
        int seed = gen.Wilderness.Seed;
        gen.Wilderness = new WildernessOptions { Seed = seed };
        _vm.Generate.Refresh();
        MarkSettingsChanged();
    }

    private void WildernessRemove_Click(object sender, RoutedEventArgs e)
    {
        if (_world is not { } world || RefuseWhileBusy() || _projectSettings.Generator is not { } gen || gen.PlacedWilderness.Count == 0) return;
        const string name = "Remove wilderness POIs";
        var reach = PoiReach(world, gen.PlacedWilderness);
        var stages = StagesFor(world, gen);
        StageChanges changes = new();
        EditSession? ran = null;
        if (!_edits.Run(world, name, session =>
            {
                ran = session;
                NoteGeneratorState(session);
                changes = stages.Remove(GeneratorStage.Wilderness, session);
            })) return;
        NoteSpawnsTakenDown(changes.Spawns);
        _vm.Generate.RefreshWilderness();
        // The gravel road banks reach further than the road points, so redraw all the session touched too.
        Map.InvalidateRegion(ran is null ? reach : reach.Union(ran.Bounds));
        Map.InvalidateVisual();
        _prefabTools.Refresh();
        _genTools.Refresh();
        SetStageStatus(GeneratorStage.Wilderness, "Every POI and gravel road this stage placed was taken out.");
        ShowRunStatus($"{name}: done. Undo (Ctrl+Z) puts it back.");
    }

    /// <summary>What POIs and their roads can have changed on the map.</summary>
    private GridRect PoiReach(World world, IEnumerable<WildernessPoi> pois)
    {
        var r = GridRect.Empty;
        foreach (var p in pois)
        {
            if (_vm.Prefabs.Find(p.Name) is { } info)
            {
                var f = PrefabPlacer.Footprint(world, info, p.X, p.Z, p.Rotation);
                r = r.Union(new GridRect(f.X0 - 40, f.Z0 - 40, f.X1 + 40, f.Z1 + 40));
            }
            if (p.Road is { } road)
                foreach (var pt in road.Points) r = r.Union(new GridRect((int)pt[0] - 30, (int)pt[1] - 30, (int)pt[0] + 30, (int)pt[1] + 30));
        }
        return r.Clamp(world.Size, world.Size);
    }

    private void NoteWildernessTakenDown(StageChanges changes)
    {
        NoteSpawnsTakenDown(changes.Spawns);
        int count = changes.Wilderness;
        if (count == 0) return;
        _vm.Generate.RefreshWilderness();
        _prefabTools.Refresh();
        SetStageStatus(GeneratorStage.Wilderness, $"{count} wilderness POI{(count == 1 ? " was" : "s were")} taken out as an earlier stage changed; Generate places them again.");
    }

    // ---- stage 6: spawns ----------------------------------------------------------

    private void NoteSpawnsTakenDown(int count)
    {
        if (count == 0) return;
        _vm.Generate.RefreshSpawns();
        _prefabTools.Refresh();
        SetStageStatus(GeneratorStage.Spawns, $"{count} spawn{(count == 1 ? " was" : "s were")} taken out as an earlier stage changed; Generate places them again.");
    }

    private async void SpawnsGenerate_Click(object sender, RoutedEventArgs e) => await GenerateSpawnsAsync();

    private async void SpawnsReroll_Click(object sender, RoutedEventArgs e)
    {
        await RerollAsync(() => _vm.Generate.SpawnSeed = Random.Shared.Next(1, 1_000_000), GenerateSpawnsAsync);
    }

    /// <summary>Runs the spawns stage as one edit: the last run's spawns come out (hand-placed ones stay) and new ones go in.</summary>
    private async Task GenerateSpawnsAsync()
    {
        if (_world is not { } world || RefuseWhileBusy() || _projectSettings.Generator is not { } gen) return;
        await _gameDataLoad;
        if (!CanResumeWorldWork(world)) return;
        var g = _vm.Generate;
        int seed = gen.Spawns.Seed;
        var stages = StagesFor(world, gen);
        _vm.IsBusy = true;
        g.IsRunning = true;
        _vm.Status = "Placing spawn points...";
        var sw = Stopwatch.StartNew();
        StageRun<SpawnResult>? run = null;
        bool ok;
        try
        {
            ok = await _edits.RunInBackgroundAsync(world, "Generate spawns", session =>
                run = stages.Spawns(session),
                session => NoteGeneratorState(session, $"seed {seed}"));
        }
        finally
        {
            g.IsRunning = false;
            _vm.IsBusy = false;
        }
        g.RefreshSpawns();
        if (!ok || run is null) return;

        var result = run.Result;
        SetStageStatus(GeneratorStage.Spawns,
            $"Placed {result.Added} spawns ({result.ByRoad} by gravel roads, {result.TopUp} topping up)"
            + (result.Kept > 0 ? $", kept {result.Kept} already there" : "")
            + $"; {world.Spawns.Count} in all, {result.Traders} traders, seed {seed}."
            + (result.Notes.Count > 0 ? " " + string.Join(" ", result.Notes) : ""),
            $"{world.Spawns.Count} spawns ({result.ByRoad} by roads, {result.TopUp} top-up" + (result.Kept > 0 ? $", {result.Kept} kept" : "") + ")");
        Map.InvalidateVisual();
        _prefabTools.Refresh();
        ShowRunStatus($"Spawns done in {sw.Elapsed.TotalSeconds:0.0} s. Undo (Ctrl+Z) takes them out again.");
        CloseIfWaiting();
    }

    private void SpawnsDefaults_Click(object sender, RoutedEventArgs e)
    {
        if (_projectSettings.Generator is not { } gen) return;
        int seed = gen.Spawns.Seed;
        // The starter-trader tick is the editor's own, not a game setting, so it stays.
        gen.Spawns = new SpawnOptions { Seed = seed, NearStarterTrader = gen.Spawns.NearStarterTrader };
        _vm.Generate.Refresh();
        MarkSettingsChanged();
    }

    private void SpawnsRemove_Click(object sender, RoutedEventArgs e)
    {
        if (_world is not { } world || RefuseWhileBusy() || _projectSettings.Generator is not { } gen || gen.PlacedSpawns.Count == 0) return;
        var stages = StagesFor(world, gen);
        int n = 0;
        if (!_edits.Run(world, "Remove spawns", session =>
            {
                NoteGeneratorState(session);
                n = stages.Remove(GeneratorStage.Spawns, session).Spawns;
            })) return;
        _vm.Generate.RefreshSpawns();
        SetStageStatus(GeneratorStage.Spawns, $"Took out the {n} spawn{(n == 1 ? "" : "s")} this stage placed; {world.Spawns.Count} left.");
        Map.InvalidateVisual();
        _prefabTools.Refresh();
        ShowRunStatus("Spawns taken out. Undo (Ctrl+Z) puts them back.");
    }

    private void SpawnsEdit_Click(object sender, RoutedEventArgs e)
    {
        _vm.SelectedTool = EditorTool.Spawn;
        Map.Focus();
    }


    /// <summary>Generator settings changed (a preset, a seed): the project has something new to save.</summary>
    /// <summary>
    /// Saves the generator's Done marks, plans and status lines in a generator edit's undo step, so undo and redo
    /// bring them back with the ground (#15). Call it on the UI thread before the edit changes anything.
    /// </summary>
    private void NoteGeneratorState(EditSession session, string? historyDetail = null)
    {
        session.HistoryDetail = historyDetail;
        if (_projectSettings.Generator is { } gen) GeneratorUndoState.Touch(session, gen, _vm.Generate, _seedsBeforeReroll);
        _seedsBeforeReroll = null;
    }

    /// <summary>The seeds from before a Re-roll changed one, for its run's undo step; null outside a Re-roll.</summary>
    private int[]? _seedsBeforeReroll;

    /// <summary>
    /// A stage's Re-roll: a new seed, then the run. The seed changes before the run starts, so the run's undo step is
    /// given the seeds from before it, and Ctrl+Z puts the old seed back with the old result.
    /// </summary>
    private async Task RerollAsync(Action newSeed, Func<Task> run)
    {
        if (_world is not { } world || RefuseWhileBusy()) return;
        // Don't change the seed while the stage is still waiting for game data.
        await _gameDataLoad;
        if (!CanResumeWorldWork(world)) return;
        _seedsBeforeReroll = _projectSettings.Generator is { } gen ? GeneratorEditState.SeedsOf(gen) : null;
        try
        {
            newSeed();
            await run();
        }
        finally
        {
            // A run that stopped before its edit (a refused or cancelled run) must not hand them to a later one.
            _seedsBeforeReroll = null;
        }
    }

    private void MarkSettingsChanged()
    {
        if (_document.MarkSettingsChanged()) UpdateTitle();
    }

    private void LoadPresets()
    {
        var presets = _vm.Generate.Presets;
        presets.Clear();
        foreach (var p in BuiltInPresets.All) presets.Add(p);
        foreach (var p in _settings.GeneratorPresets) presets.Add(p);
        PresetBox.SelectedIndex = 0;
    }

    private void Generate_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        _vm.SidePanelTab = MainViewModel.GenerateTab;
        _vm.ShowSidePanel = true;
    }

    private void GenerateNewWorldSeed_Click(object sender, RoutedEventArgs e) =>
        _vm.Generate.WorldSeed = Random.Shared.Next(1, 1_000_000);

    private void PresetUse_Click(object sender, RoutedEventArgs e)
    {
        if (PresetBox.SelectedItem is not GeneratorPreset preset) return;
        _vm.Generate.Settings.Apply(preset, _vm.Mixer);
        _vm.Generate.RefreshTownRows();
        _vm.Generate.RefreshFeatureRows(_vm.Mixer);
        _vm.Generate.Refresh();
        MarkSettingsChanged();
        _vm.Status = $"Using the {preset.Name} settings. Press Generate to make the terrain with them.";
    }

    private void PresetSave_Click(object sender, RoutedEventArgs e)
    {
        string name = _vm.Generate.PresetName.Trim();
        if (name.Length == 0)
        {
            _vm.Status = "Type a name for the preset first.";
            return;
        }
        if (BuiltInPresets.IsBuiltIn(name))
        {
            _vm.Status = "That name is a built-in preset's; pick another.";
            return;
        }
        var preset = _vm.Generate.Settings.ToPreset(name);
        _settings.GeneratorPresets.RemoveAll(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        _settings.GeneratorPresets.Add(preset);
        bool saved = _settings.Save();
        LoadPresets();
        PresetBox.SelectedItem = _vm.Generate.Presets.FirstOrDefault(p => p.Name == name);
        _vm.Generate.PresetName = "";
        _vm.Status = saved ? $"Saved the preset {name}."
            : $"Added the preset {name}, but couldn't save the editor's settings, so it will be lost when the editor closes. Details are in crash.log.";
    }

    private void PresetDelete_Click(object sender, RoutedEventArgs e)
    {
        if (PresetBox.SelectedItem is not GeneratorPreset preset) return;
        if (preset.BuiltIn)
        {
            _vm.Status = $"{preset.Name} comes with the editor and can't be deleted.";
            return;
        }
        _settings.GeneratorPresets.RemoveAll(p => p.Name.Equals(preset.Name, StringComparison.OrdinalIgnoreCase));
        _settings.Save();
        LoadPresets();
        _vm.Status = $"Deleted the preset {preset.Name}.";
    }

    private void GenerateSelectArea_Click(object sender, RoutedEventArgs e)
    {
        _vm.Generate.IsArea = true;
        _vm.SelectedTool = EditorTool.GenerateArea;
        Map.Focus();
    }

    private void GenerateCancel_Click(object sender, RoutedEventArgs e) => _generateCancel?.Cancel();

    private async void TerrainGenerate_Click(object sender, RoutedEventArgs e) => await GenerateTerrainAsync();

    private async void TerrainReroll_Click(object sender, RoutedEventArgs e)
    {
        await RerollAsync(() => _vm.Generate.TerrainSeed = Random.Shared.Next(1, 1_000_000), GenerateTerrainAsync);
    }

    /// <summary>
    /// A new biome layout on the ground as it is: no terrain run, so a terrain the user likes stays (#26). The new seed
    /// is set inside the edit, so undo puts the old one back with the old biomes.
    /// </summary>
    private async void BiomeReroll_Click(object sender, RoutedEventArgs e)
    {
        var g = _vm.Generate;
        if (_vm.IsBusy || _world is not { } world || _projectSettings.Generator is not { Biomes: { } layout } gen || !g.WholeMap) return;
        var stamps = _vm.Stamps;
        var shape = gen.Terrain.Shape.Clone();
        int seed = Random.Shared.Next(1, 1_000_000);
        _vm.IsBusy = true;
        g.IsRunning = true;
        _vm.Status = "Planning the biomes again...";
        bool ok;
        try
        {
            ok = await _edits.RunInBackgroundAsync(world, "Re-roll biomes", session =>
            {
                if (!TerrainStage.PlanBiomes(world, layout, shape, stamps, session))
                    throw new InvalidOperationException("The biome map isn't the size New World made it.");
            }, session =>
            {
                NoteGeneratorState(session, $"seed {seed}");
                layout.Seed = seed;
                layout.PlannedFor = shape.Clone();
                // The last run's mountain biome was painted over the old layout; the next terrain run must not put it back.
                g.LastMask = null;
            });
        }
        finally
        {
            g.IsRunning = false;
            _vm.IsBusy = false;
        }
        g.Refresh();
        if (!ok) return;
        Map.InvalidateRegion(new GridRect(0, 0, world.Size, world.Size));
        _vm.Status = $"Planned the biomes again with seed {seed}. The ground is unchanged.";
    }

    private async void CoastReroll_Click(object sender, RoutedEventArgs e)
    {
        await RerollAsync(() => _vm.Generate.CoastSeed = Random.Shared.Next(1, 1_000_000), GenerateTerrainAsync);
    }

    /// <summary>
    /// Runs the terrain stage in the background as one edit: the whole map, or the area picked in the panel. Cancel
    /// rolls it back.
    /// </summary>
    private Task GenerateTerrainAsync() => GenerateTerrainAsync(null);

    private async Task GenerateTerrainAsync(LandDrawing? drawing)
    {
        if (_world is not { } world || RefuseWhileBusy()) return;
        await _gameDataLoad;
        if (!CanResumeWorldWork(world)) return;
        var g = _vm.Generate;
        var stamps = _vm.Stamps;
        string action = drawing is null ? "Generate terrain" : "Build World";
        if (drawing is null && !g.CanGenerateLandShape)
        {
            _vm.Status = "Click Edit land to draw the land first.";
            return;
        }
        if (drawing is null && stamps.WithPrefix("plains").Count + stamps.WithPrefix("hills").Count + stamps.WithPrefix("mountains").Count == 0)
        {
            ThemedMessageBox.Show(this, "The terrain is made from the game's own stamps, and none were found. Set the game folder under Settings > Game Folder.",
                "Generate terrain", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (world.Biomes is null)
        {
            _vm.Status = "This world has no biome map, which the terrain follows. Paint biomes first.";
            return;
        }
        GridRect? area = drawing is not null || g.WholeMap ? null : g.Area;
        if (drawing is null && !g.WholeMap && area is null)
        {
            _vm.Status = "Select an area first: press Select area in the Generate panel, then drag on the map.";
            return;
        }

        var options = g.Settings.Terrain.Clone();
        var drawingBefore = g.Settings.Terrain.Shape.Drawing;
        if (drawing is not null) options.Shape.Drawing = drawing;
        var mask = g.LastMask;
        var replan = area is null && (g.ReplanBiomes || drawing is not null && !options.Shape.SameLand(g.Settings.Biomes?.PlannedFor))
            ? g.Settings.Biomes?.Clone() : null;
        var library = _vm.Prefabs;
        // New ground clears the later stages: built towns come down in the same edit. After a whole-map run the town
        // plan is cleared; an area run drops the sites in the area and its blend band (#348).
        var gen = _projectSettings.Generator;
        var builtSites = gen?.Sites.Where(s => s.Built).ToList() ?? [];
        bool hasFeatures = gen?.PlacedFeatures.Any(f => f.Drawn) == true;
        bool hasRoads = gen?.PlacedRoads.Count > 0;
        bool hasWild = gen?.PlacedWilderness.Any(p => p.Drawn) == true;
        // Nothing built stays on new ground: POIs and towns from other tools, roads and spawn points come down too (#302).
        var region = TerrainStage.RunRegion(area, world.Size);
        bool hasOther = TerrainStage.HasBuilt(world, library, region)
                        || _projectSettings.Bridges.Any(b => BridgeTool.Near(b, region, world.Size));
        bool plannedToClear = area is null && gen?.Sites.Any(s => !s.Built && !s.Pinned) == true;
        // The same sites as the run takes down or drops (#321).
        string? townsLater = area is null
            ? (builtSites.Count > 0 || plannedToClear
                ? (builtSites.Count > 0 ? $"{builtSites.Count} built town{(builtSites.Count == 1 ? "" : "s")} will be taken down and the town plan cleared" : "the town plan will be cleared")
                  + " (pinned towns stay where the land still fits)"
                : null)
            : AreaTownsLater(gen is null ? [] : TownSiteStage.UnderNewGround(gen.Sites, region));
        // A run takes down all the Spawn points stage's spawn points, also outside the area (#321).
        bool spawnsLater = area is not null && gen?.PlacedSpawns.Count > 0;
        string later = string.Join(" and ", new[]
        {
            townsLater,
            hasFeatures ? "lakes, rivers, canyons and craters will be taken out (pinned ones come back on the next Features run)" : null,
            hasRoads ? "every highway will be taken out" : null,
            hasWild ? "every wilderness POI and gravel road will be taken out (pinned ones come back on the next Wilderness run)" : null,
            spawnsLater ? "every spawn point from the Spawn points stage, on the whole map, will be taken down" : null,
            hasOther ? "every other POI, street tile, bridge, road and spawn point will be taken down" : null,
        }.Where(t => t is not null));
        if (later.Length > 0 && ThemedMessageBox.Show(this,
                $"New ground clears everything built on it: {(area is null ? "" : "in or near the area, ")}{later}.\n\n{action}?",
                action, MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        var stages = StagesFor(world, g.Settings);
        using var cancel = new CancellationTokenSource();
        _generateCancel = cancel;
        _vm.IsBusy = true;
        g.IsRunning = true;
        g.Progress = 0;
        _vm.Status = drawing is not null ? "Building the world..." : area is null ? "Generating the terrain..." : "Generating the terrain in the area...";
        var progress = new Progress<double>(v => g.Progress = v);
        var sw = Stopwatch.StartNew();
        StageRun<TerrainRunResult>? run = null;
        EditSession? ran = null;
        bool ok;
        try
        {
            ok = await _edits.RunInBackgroundAsync(world, drawing is null ? "Generate terrain" : "Build World", session =>
            {
                ran = session;
                run = stages.Terrain(session, options, area, mask, replan, drawing is not null, progress, cancel.Token);
            }, session =>
            {
                // The drawing stays in the settings after undo, so undoing Build World can go back to Land mode with it.
                session.BuildsWorld = drawing is not null;
                NoteGeneratorState(session, drawing is null ? $"seed {options.Seed}"
                    : $"{drawing.Boxes.Count} land {(drawing.Boxes.Count == 1 ? "box" : "boxes")}"
                        + (drawing.Strokes.Count == 0 ? "" : $", {drawing.Strokes.Count} {(drawing.Strokes.Count == 1 ? "outline" : "outlines")}"));
                if (drawing is not null) g.Settings.Terrain.Shape.Drawing = drawing;
            });
        }
        finally
        {
            _generateCancel = null;
            g.IsRunning = false;
            _vm.IsBusy = false;
        }
        if (!ok || run is null || ran is null)
        {
            // A cancelled or failed run rolled the towns back up. The drawing was not built, so the settings keep the old one.
            if (drawing is not null) g.Settings.Terrain.Shape.Drawing = drawingBefore;
            if (gen is not null) TownSiteStage.MarkBuilt(world, library, gen.Sites);
            g.RefreshFeatures();
            CloseIfWaiting();
            return;
        }
        g.RefreshFeatures();
        var (result, sitesCleared, sitesUnusable, built) = run.Result;
        int featuresOut = run.Changes.Features, takenDown = run.Changes.Towns;
        NoteHighwaysTakenDown(run.Changes);
        if (featuresOut > 0)
            SetStageStatus(GeneratorStage.Features, $"{featuresOut} feature stamp{(featuresOut == 1 ? " was" : "s were")} taken out for the new ground; Generate presses them in again.");
        g.LastPlan = result.Plan;
        g.LastMask = result.Mask;
        g.ShapeChanged();
        _townCells = null;
        if (takenDown > 0 || sitesCleared > 0 || sitesUnusable > 0)
        {
            string dropped = sitesUnusable > 0
                ? $" {sitesUnusable} planned town{(sitesUnusable == 1 ? " was" : "s were")} dropped because {(sitesUnusable == 1 ? "its" : "their")} ground is now water, mountains or radiation."
                : "";
            string down = takenDown > 0 ? $"{takenDown} town{(takenDown == 1 ? " was" : "s were")} taken down for the new ground. " : "";
            SetStageStatus(GeneratorStage.TownSites, area is null
                ? down + "Town plan cleared for the new ground; Plan towns picks new sites." + dropped
                : (AreaTownsDown(takenDown, sitesCleared) + dropped).Trim());
        }
        // The planned outlines show only the sites left: none, and Build is off, when no unbuilt site is left (#250).
        if (gen?.Sites.Any(s => !s.Built) != true) g.Planned = [];
        string where = area is null ? "the whole map" : "the area";
        string biomesNote = result.BiomesPlanned ? " The biomes were planned again for the land." : "";
        SetStageStatus(GeneratorStage.Terrain, $"Generated {where} with seed {options.Seed}: {result.Stamps:N0} stamps in {sw.Elapsed.TotalSeconds:0.0} s.{biomesNote}",
            $"Generated {where}, {result.Stamps:N0} stamps");
        if (drawing is not null)
        {
            g.RefreshDone();
            g.Refresh();
            ExitLandMode();
        }
        Map.InvalidateRegion(ran.Bounds);
        Map.InvalidateVisual();
        _prefabTools.Refresh();
        _townTools.Refresh();
        _genTools.Refresh();
        ShowRunStatus($"Generated the terrain for {where} in {sw.Elapsed.TotalSeconds:0.0} s.{biomesNote} Undo (Ctrl+Z) puts the old ground back."
                      + BuiltNote(built)
                      + BridgeNote(run.Changes));
        CloseIfWaiting();
        if (gen?.Sites.Any(s => !s.Built) == true) await ReplanTownsAsync();
    }

    /// <summary>
    /// What an area terrain run does to the town sites in the area and its blend band
    /// (<see cref="TownSiteStage.UnderNewGround"/>), for the question before it, or null for none (#321).
    /// </summary>
    private static string? AreaTownsLater(List<TownSite> sites)
    {
        var built = sites.Where(s => s.Built).ToList();
        var planned = sites.Where(s => !s.Built).ToList();
        var parts = new List<string>();
        if (built.Count > 0)
            parts.Add($"{built.Count} built town{(built.Count == 1 ? "" : "s")} ({Townships(built)}) will be taken down for good");
        if (planned.Count > 0)
            parts.Add($"{planned.Count} planned town{(planned.Count == 1 ? "" : "s")} ({Townships(planned)}) will be dropped");
        return parts.Count == 0 ? null : string.Join(" and ", parts);

        static string Townships(List<TownSite> list)
        {
            var names = list.Select(s => GameNames.Township(s.Township)).ToList();
            return names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];
        }
    }

    /// <summary>The Towns status after an area terrain run that took towns down or dropped planned ones (#348).</summary>
    private static string AreaTownsDown(int takenDown, int plannedDropped)
    {
        string down = takenDown > 0 ? $"{takenDown} town{(takenDown == 1 ? " was" : "s were")} taken down" : "";
        string planned = plannedDropped > 0
            ? $"{plannedDropped} planned town{(plannedDropped == 1 ? " was" : "s were")} dropped" : "";
        string both = down.Length > 0 && planned.Length > 0 ? $"{down} and {planned}" : down + planned;
        return both.Length == 0 ? "" : $"{both} for the new ground. To put a town there, use the Town tool.";
    }

    /// <summary>The status note for what else a terrain run took down: other POIs, bridges, spawn points and roads (#302).</summary>
    private static string BuiltNote(BuiltTakenDown built)
    {
        var parts = new List<string>();
        if (built.Prefabs > 0) parts.Add(built.Prefabs == 1 ? "1 other POI" : $"{built.Prefabs:N0} other POIs and street tiles");
        if (built.Bridges > 0) parts.Add(built.Bridges == 1 ? "1 bridge" : $"{built.Bridges:N0} bridges");
        if (built.Spawns > 0) parts.Add(built.Spawns == 1 ? "1 spawn point" : $"{built.Spawns:N0} spawn points");
        if (built.Roads) parts.Add("the roads");
        if (parts.Count == 0) return "";
        string list = parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1];
        bool one = parts.Count == 1 && (built.Prefabs == 1 || built.Bridges == 1 || built.Spawns == 1);
        return $" {char.ToUpperInvariant(list[0])}{list[1..]} {(one ? "was" : "were")} taken down for the new ground.";
    }

    // ---- heightmap import/export -------------------------------------------

    private void ImportHeightmap_Click(object sender, RoutedEventArgs e)
    {
        if (_world is not { } world || RefuseWhileBusy()) return;
        var dialog = new OpenFileDialog { Title = "Import heightmap", Filter = "Heightmaps (*.png;*.raw)|*.png;*.raw" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var imported = HeightmapFile.Import(dialog.FileName, world.Size);
            var all = new GridRect(0, 0, world.Size, world.Size);
            if (!_edits.Run(world, "Import Heightmap", session =>
                {
                    session.Touch(world.Height, all);
                    imported.Data.CopyTo(world.Height.Data, 0);
                }))
                return;
            Map.InvalidateRegion(all);
            _vm.Status = "Imported " + Path.GetFileName(dialog.FileName);
        }
        catch (Exception ex) when (IsBadInput(ex))
        {
            ThemedMessageBox.Show(this, ex.Message, "Import Heightmap", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ExportHeightmap_Click(object sender, RoutedEventArgs e)
    {
        if (_world is not { } world) return;
        var dialog = new SaveFileDialog
        {
            Title = "Export heightmap",
            Filter = "16-bit PNG (*.png)|*.png|Game RAW (*.raw)|*.raw",
            FileName = world.Name + "_height",
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            HeightmapFile.Export(world.Height, dialog.FileName);
            _vm.Status = "Exported " + Path.GetFileName(dialog.FileName);
        }
        catch (Exception ex) when (IsWriteError(ex))
        {
            _vm.Report("Heightmap export failed", MessageKind.Error);
            ThemedMessageBox.Show(this, ex.Message, "Export Heightmap", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>
    /// Saves the whole world as a PNG. The starting choice uses the map view's layers, POIs and world grid.
    /// The picture is drawn off the UI thread while edits are held off.
    /// </summary>
    private async void ExportMapImage_Click(object sender, RoutedEventArgs e)
    {
        if (_world is not { } world || RefuseWhileBusy()) return;
        var dialog = new MapImageDialog(world.Size, _vm.Layers, _vm.ShowPrefabs, _vm.ShowWorldGrid) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Options is not { } options) return;
        var save = new SaveFileDialog
        {
            Title = "Export map image",
            Filter = "PNG image (*.png)|*.png",
            FileName = world.Name + "_map",
            DefaultExt = ".png",
        };
        if (save.ShowDialog(this) != true) return;

        string path = save.FileName;
        _vm.IsBusy = true;
        _vm.Report("Drawing the map image...", MessageKind.Progress);
        try
        {
            var sw = Stopwatch.StartNew();
            var progress = new Progress<double>(f => _vm.Report($"Drawing the map image... {f:P0}", MessageKind.Progress));
            var biomes = _vm.Biomes;
            var prefabs = _vm.Prefabs;
            await Task.Run(() => new MapImage(world, biomes, prefabs, options).WritePng(path, progress));
            RecordHistoryEvent($"Export Map Image: {Path.GetFileName(path)}");
            _vm.Status = $"Exported {Path.GetFileName(path)} in {sw.Elapsed.TotalSeconds:0.0} s";
        }
        catch (Exception ex) when (IsWriteError(ex) || ex is OutOfMemoryException)
        {
            _vm.Report("Map image export failed", MessageKind.Error);
            ThemedMessageBox.Show(this, ex.Message, "Export Map Image", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _vm.IsBusy = false;
        }
    }

    // ---- project history --------------------------------------------------

    private void BeginHistory(string text)
    {
        var history = new ProjectHistory(_undo, _projectSettings.History);
        history.RecordEvent(HistoryEntry.Event(text));
        _vm.History = history;
    }

    private void RecordHistoryEvent(string text) => RecordHistoryEvent(HistoryEntry.Event(text));

    private void RecordHistoryEvent(HistoryEntry entry)
    {
        _vm.History?.RecordEvent(entry);
        _vm.RefreshHistory();
    }

    private void History_Click(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(HistoryList, (DependencyObject)e.OriginalSource) is ListBoxItem { DataContext: HistoryEntry entry })
            JumpToHistory(entry);
    }

    private void History_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.OriginalSource is Button || HistoryList.SelectedItem is not HistoryEntry entry) return;
        JumpToHistory(entry);
        e.Handled = true;
    }

    private void JumpToHistory(HistoryEntry entry)
    {
        if (_world is not { } world || entry.Bounds is not { } area) return;
        area = area.Clamp(world.Size, world.Size);
        if (area.IsEmpty) return;
        double span = Math.Max(500, 1.15 * Math.Max(area.X1 - area.X0, area.Z1 - area.Z0));
        Map.ZoomTo(Math.Min(Map.ActualWidth, Map.ActualHeight) / span);
        Map.CenterOn(new Point((area.X0 + area.X1) / 2.0, world.Size - (area.Z0 + area.Z1) / 2.0));
    }

    private void HistoryMove_CanExecute(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = !_vm.IsLandMode && CanChangeUndoHistory && e.Parameter is HistoryEntry entry
            && _vm.History?.ActionFor(entry) is HistoryAction.Undo or HistoryAction.Redo;

    private void HistoryMove_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (_vm.IsLandMode || !CanChangeUndoHistory || e.Parameter is not HistoryEntry entry || _vm.History is not { } history) return;
        var action = history.ActionFor(entry);
        if (history.MoveTo(entry, action) is { } move)
            AfterUndoRedo(move.Bounds, move.LastStep.Name, redo: action == HistoryAction.Redo, move.LastStep.BuildsWorld);
    }

    // ---- undo --------------------------------------------------------------

    private bool CanChangeUndoHistory => !_vm.IsBusy && _tools is { IsStroking: false }
        && _prefabTools is { IsDragging: false } && _multiSelect is { IsDragging: false } && _townTools is { IsDragging: false }
        && _bridgeTools is { IsDragging: false };

    private void Undo_CanExecute(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = _vm.IsLandMode ? _landTools is not null && CanUndoLand(redo: false) : _undo.CanUndo && CanChangeUndoHistory;

    private void Redo_CanExecute(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = _vm.IsLandMode ? _landTools is not null && (CanUndoLand(redo: true) || CanRedoBuildWorld) : _undo.CanRedo && CanChangeUndoHistory;

    private void Undo_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (_vm.IsLandMode) { UndoLand(redo: false); return; }
        if (_vm.History?.Undo() is { } step) AfterUndoRedo(step.Bounds, step.Name, redo: false, step.BuildsWorld);
    }

    private void Redo_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (_vm.IsLandMode && !CanRedoBuildWorld) { UndoLand(redo: true); return; }
        if (_vm.History?.Redo() is { } step) AfterUndoRedo(step.Bounds, step.Name, redo: true, step.BuildsWorld);
    }

    /// <summary>
    /// In Land mode, Redo builds the world again when Land mode has nothing of its own to undo or redo and the next
    /// step in the history is the Build World that was undone.
    /// </summary>
    private bool CanRedoBuildWorld => _vm.IsLandMode && !_vm.IsBusy && !_landTools.IsDragging
        && _landTools.UndoName is null && _landTools.RedoName is null && _undo.RedoBuildsWorld;

    /// <param name="buildsWorld">The step was Build World: undo goes back to Land mode, redo leaves it.</param>
    private void AfterUndoRedo(GridRect bounds, string editName, bool redo, bool buildsWorld = false)
    {
        _vm.RefreshHistory();
        _townCells = null;
        _vm.Generate.RefreshFeatures();
        _vm.Generate.RefreshHighways();
        _vm.Generate.RefreshWilderness();
        // Undo can bring back a copy taken before a game-folder change converted it.
        if (_world is not null) GroundLevel.Resolve(_world, _vm.Prefabs);
        Map.InvalidateRegion(bounds);
        _prefabTools.Refresh();
        _townTools.Refresh();
        OnWorldEdited();
        // Planning reads the prefab positions and the town cells, so it starts only when both are final.
        if (_world is not null && _projectSettings.Generator is { } gen)
        {
            if (gen.Sites.Count > 0) TownSiteStage.MarkBuilt(_world, _vm.Prefabs, gen.Sites);
            _ = ReplanTownsAsync();
        }
        if (buildsWorld)
        {
            if (!redo) EnterLandMode(newWorld: false);
            else if (_vm.IsLandMode) ExitLandMode();
        }
        _vm.Status = $"{(redo ? "Redid" : "Undid")} {editName}";
    }

    private void UpdateUndoText()
    {
        _vm.UndoText = (_vm.IsLandMode ? _landTools.UndoName : _undo.UndoName) is { } u ? $"Undo {u}" : "Undo";
        _vm.RedoText = (_vm.IsLandMode ? _landTools.RedoName : _undo.RedoName) is { } r ? $"Redo {r}" : "Redo";
        CommandManager.InvalidateRequerySuggested();
    }

    private void OnWorldEdited()
    {
        _clipboard.Cancel();
        UpdateLandOutline();
        QueueWorldStats();
        _townCells = null;
        // Edits, undo and redo move the history; the document's IsDirty compares it with the save point.
        UpdateTitle();
        _vm.RefreshPlaced();
        _multiSelect.Refresh();
        if (Map.Renderer is { } renderer) Overview.SetRenderer(renderer, _vm.Layers);
    }

    /// <summary>An edit threw partway and was rolled back: redraw where it reached, and say so.</summary>
    private void OnEditFailed(EditFailedEventArgs e)
    {
        if (e.Error is OperationCanceledException)
        {
            Map.InvalidateRegion(e.Session.Bounds);
            _vm.Status = $"{e.Session.Name} cancelled; nothing was changed.";
            return;
        }
        App.LogError(e.Error);
        Map.InvalidateRegion(e.Session.Bounds);
        Map.InvalidateVisual();
        _prefabTools.Refresh();
        _townTools.Refresh();
        _multiSelect.Refresh();
        _vm.Report($"{e.Session.Name} failed; nothing was changed.", MessageKind.Error);
        // Shown after the input event that ran the edit, so a stroke's mouse handling isn't cut off by a dialog.
        string message = $"{e.Session.Name} failed, so it was undone and the world is as it was.\n\n{e.Error.Message}"
                         + $"\n\nDetails were written to {App.CrashLogPath}.";
        _ = Dispatcher.BeginInvoke(() =>
            ThemedMessageBox.Show(this, message, App.ProductName, MessageBoxButton.OK, MessageBoxImage.Error));
    }

    private void UpdateTitle() =>
        Title = _world is null ? App.ProductName : $"{(_document.IsDirty ? "*" : "")}{_world.Name} - {App.ProductName}";

    // ---- palette, panels and help --------------------------------------------

    /// <summary>A biome swatch picks that biome and the biome brush, as clicking a colour in Paint picks it.</summary>
    private void BiomeSwatch_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not BiomeDefinition biome) return;
        _vm.SelectedBiome = biome;
        _vm.SelectedTool = EditorTool.Biome;
    }

    private void RoadSwatch_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not Swatch { Road: { } road }) return;
        _vm.RoadType = road;
        _vm.SelectedTool = EditorTool.Road;
    }

    private void LayersPopup_Closed(object? sender, EventArgs e) => LayersButton.IsChecked = false;

    private void ShowPrefabBrowser_Click(object sender, RoutedEventArgs e)
    {
        _vm.SidePanelTab = MainViewModel.PrefabsTab;
        _vm.ShowSidePanel = true;
    }

    /// <summary>Turns the side panel's tabs into the Modern theme's activity bar and side bar. Flat never comes here.</summary>
    private void UseModernLayout()
    {
        _vm.IsModernTheme = true;
        UseModernTitleBar();
        System.Windows.Data.BindingOperations.ClearBinding(SidePanel, VisibilityProperty);
        SidePanel.Visibility = Visibility.Visible;
        SidePanel.SetBinding(WidthProperty, nameof(MainViewModel.SideBarOuterWidth));
        SidePanelClose.Visibility = Visibility.Collapsed;
        SideTabs.Margin = new Thickness(0);
        SideTabs.Style = (Style)FindResource("ModernSideTabs");
        SidePanelEdge.Template = (System.Windows.Controls.ControlTemplate)FindResource("ModernSash");
        SidePanelEdge.Width = 9;

        // The ribbon becomes one row of named tools. Its palette and brush rail move to the tool options row.
        var toolGroup = (Style)FindResource("ModernToolGroup");
        foreach (var group in new[] { NavigateGroup, TerrainGroup, PaintGroup, BuildGroup }) group.Style = toolGroup;
        PaletteGroup.Visibility = Visibility.Collapsed;
        PaletteDivider.Visibility = Visibility.Collapsed;
        BuildDivider.Visibility = Visibility.Collapsed;
        LayersDivider.Visibility = Visibility.Collapsed;

        // Layers and the world's actions become bordered buttons at the right of the toolbar.
        RibbonTools.Children.Remove(LayersGroup);
        RibbonTools.Children.Remove(WorldGroup);
        var actions = new System.Windows.Controls.StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        System.Windows.Controls.DockPanel.SetDock(actions, System.Windows.Controls.Dock.Right);
        actions.Children.Add(LayersGroup);
        actions.Children.Add(WorldGroup);
        RibbonDock.Children.Insert(1, actions);
        // The options toggle lines up with the buttons, with a gap after Package.
        ToolOptionsToggle.VerticalAlignment = VerticalAlignment.Center;
        ToolOptionsToggle.Margin = new Thickness(8, 0, 0, 0);
        ToolOptionsToggle.Width = 30;
        ToolOptionsToggle.Height = 30;
        var action = (Style)FindResource("ModernAction");
        UseModernAction(LayersButton, action, Icons.Layers, "Layers", dropDown: true);
        UseModernAction(GenerateAction, action, Icons.Generate, "Generate");
        UseModernAction(ValidateAction, action, Icons.Validate, "Validate");
        UseModernAction(ExportAction, (Style)FindResource("ModernExportAction"), Icons.Export, "Export");
        UseModernAction(PackageAction, action, Icons.Package, "Package");

        LeftRail.Visibility = Visibility.Collapsed;
        ToolHintLines.Visibility = Visibility.Collapsed;
        System.Windows.Data.BindingOperations.ClearBinding(ToolHintLine, VisibilityProperty);
        ToolHintLine.Visibility = Visibility.Collapsed;

        System.Windows.Media.Geometry[] icons = [Icons.Prefab, Icons.ActivityPlaced, Icons.ActivityIssues, Icons.ActivityWorld, Icons.Generate, Icons.ActivityHistory];
        for (int i = 0; i < icons.Length; i++)
        {
            var item = (System.Windows.Controls.TabItem)SideTabs.Items[i];
            string name = ((string)item.Header).Replace("_", "");
            item.Tag = icons[i];
            if (i == MainViewModel.IssuesTab)
            {
                item.Uid = "IssuesView";
                item.SetBinding(System.Windows.Automation.AutomationProperties.HelpTextProperty, nameof(MainViewModel.IssuesText));
            }
            ReserveScrollBarRoom(item.Content);
            item.ToolTip = name;
            System.Windows.Automation.AutomationProperties.SetName(item, name);
        }

        UseModernStages(((System.Windows.Controls.TabItem)SideTabs.Items[MainViewModel.GenerateTab]).Content);
        _vm.Issues.CollectionChanged += (_, _) => _vm.RefreshIssueCounts();

        // Alt+G or the arrow keys pick a view while the side bar is closed: show it.
        SideTabs.SelectionChanged += (_, e) =>
        {
            if (IsLoaded && ReferenceEquals(e.OriginalSource, SideTabs)) _vm.ShowSidePanel = true;
        };
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.SideBarOnRight) or nameof(MainViewModel.SidePanelVisible)) PlaceSideBar();
        };
        PlaceSideBar();
    }

    /// <summary>Gives each Generate stage the Modern row: a numbered circle, its name and status, and Done or Not run.</summary>
    private void UseModernStages(object? node)
    {
        if (node is System.Windows.Controls.Expander { Header: System.Windows.Controls.StackPanel header } stage
            && header.Children.Count == 2 && header.Children[1] is System.Windows.Controls.TextBlock status
            && header.Children[0] is System.Windows.Controls.WrapPanel { Children.Count: 2 } row
            && row.Children[0] is System.Windows.Controls.TextBlock title && row.Children[1] is System.Windows.Controls.Border done)
        {
            string[] name = title.Text.Split("  ", 2);
            string donePath = System.Windows.Data.BindingOperations.GetBinding(done, VisibilityProperty).Path.Path;
            header.Children.Remove(status);
            row.Children.Remove(done);
            done.Margin = new Thickness(8, 0, 0, 0);
            done.VerticalAlignment = VerticalAlignment.Top;

            var number = new System.Windows.Controls.Border
            {
                Style = (Style)FindResource("ModernStageNumber"),
                Child = new System.Windows.Controls.TextBlock
                {
                    Text = name[0], FontSize = 12, FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            var notRun = new System.Windows.Controls.Border
            {
                Style = (Style)FindResource("ModernNotRunPill"),
                Child = new System.Windows.Controls.TextBlock { Text = "Not run" },
            };
            notRun.SetBinding(VisibilityProperty, new System.Windows.Data.Binding(donePath) { Converter = new InverseBoolToVisibilityConverter() });

            var words = new System.Windows.Controls.StackPanel();
            words.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = name[^1], FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
            });
            words.Children.Add(status);

            var line = new System.Windows.Controls.DockPanel();
            System.Windows.Controls.DockPanel.SetDock(number, System.Windows.Controls.Dock.Left);
            System.Windows.Controls.DockPanel.SetDock(done, System.Windows.Controls.Dock.Right);
            System.Windows.Controls.DockPanel.SetDock(notRun, System.Windows.Controls.Dock.Right);
            line.Children.Add(number);
            line.Children.Add(done);
            line.Children.Add(notRun);
            line.Children.Add(words);

            stage.Header = line;
            stage.Margin = new Thickness(0, name[0] == "1" ? 12 : 0, 0, 0);
            stage.Style = (Style)FindResource("ModernStageExpander");
            return;
        }
        if (node is DependencyObject parent)
            foreach (object child in LogicalTreeHelper.GetChildren(parent)) UseModernStages(child);
    }

    /// <summary>Scroll bars are drawn over a view's content, so keeps its buttons and text clear of them.</summary>
    private static void ReserveScrollBarRoom(object? node)
    {
        const double room = 14;
        if (node is System.Windows.Controls.ListBox list)
        {
            list.Padding = new Thickness(list.Padding.Left, list.Padding.Top, room, list.Padding.Bottom);
            return;
        }
        if (node is System.Windows.Controls.ScrollViewer { Content: FrameworkElement content })
            content.Margin = new Thickness(content.Margin.Left, content.Margin.Top, room, content.Margin.Bottom);
        if (node is DependencyObject parent)
            foreach (object child in LogicalTreeHelper.GetChildren(parent)) ReserveScrollBarRoom(child);
    }

    /// <summary>Draws the Modern title bar in the window's own area, with the menus in it.</summary>
    private void UseModernTitleBar()
    {
        var chrome = new System.Windows.Shell.WindowChrome
        {
            CaptionHeight = 36,
            ResizeBorderThickness = SystemParameters.WindowResizeBorderThickness,
            GlassFrameThickness = new Thickness(0, 0, 0, 1),
            UseAeroCaptionButtons = false,
        };
        System.Windows.Shell.WindowChrome.SetWindowChrome(this, chrome);

        // A slim title row: the menus and quick-access buttons fit inside the window buttons' height.
        MenuRow.Margin = new Thickness(4, 0, 4, 0);
        // The theme's menu items are taller than their text needs: let them overlap the row's edges.
        MainMenu.Margin = new Thickness(0, -7, 0, -7);

        // The whole title row drags the window, also the part a maximized window pushes down.
        void FitCaption() => chrome.CaptionHeight = TitleRow.ActualHeight + RootDock.Margin.Top;
        TitleRow.SizeChanged += (_, _) => FitCaption();
        StateChanged += (_, _) => FitCaption();
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(MenuRow, true);
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(WindowControls, true);
        StateChanged += (_, _) => ShowWindowState();
        ShowWindowState();
        SourceInitialized += (_, _) =>
            System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(this).Handle)?.AddHook(TitleBarHook);
    }

    /// <summary>A maximized window reaches past the screen's edges by its frame, so keeps the content on screen.</summary>
    private void ShowWindowState()
    {
        bool maximized = WindowState == WindowState.Maximized;
        RootDock.Margin = maximized ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);
        MaximizeGlyph.Text = maximized ? "\uE923" : "\uE922";
        MaximizeButton.ToolTip = maximized ? "Restore" : "Maximize";
        System.Windows.Automation.AutomationProperties.SetName(MaximizeButton, maximized ? "Restore" : "Maximize");
    }

    /// <summary>Tells Windows where the maximize button is, so that hovering it shows the Windows 11 snap layouts.</summary>
    private nint TitleBarHook(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        const int hitTest = 0x84, buttonDown = 0xA1, buttonUp = 0xA2, mouseLeave = 0x2A2, maximizeArea = 9;
        switch (message)
        {
            case hitTest:
                var point = MaximizeButton.PointFromScreen(new Point((short)(lParam & 0xFFFF), (short)(lParam >> 16 & 0xFFFF)));
                bool over = MaximizeButton.IsVisible && point.X >= 0 && point.Y >= 0
                    && point.X < MaximizeButton.ActualWidth && point.Y < MaximizeButton.ActualHeight;
                MaximizeButton.Tag = over ? "Hover" : null;
                if (!over) break;
                handled = true;
                return maximizeArea;
            case buttonDown when wParam == maximizeArea:
                handled = true;
                break;
            case buttonUp when wParam == maximizeArea:
                handled = true;
                ToggleMaximized();
                break;
            case mouseLeave:
                MaximizeButton.Tag = null;
                break;
        }
        return 0;
    }

    private void ToggleMaximized()
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    private void WindowMinimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void WindowMaximize_Click(object sender, RoutedEventArgs e) => ToggleMaximized();

    private void WindowClose_Click(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

    private void LayoutPopup_Closed(object? sender, EventArgs e) => LayoutButton.IsChecked = false;

    /// <summary>Gives a toolbar button the Modern look: a small icon with its word beside it.</summary>
    private void UseModernAction(System.Windows.Controls.Primitives.ButtonBase button, Style style, System.Windows.Media.Geometry icon, string text, bool dropDown = false)
    {
        var iconStyle = (Style)FindResource("IconPath");
        var content = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        content.Children.Add(new System.Windows.Shapes.Path { Data = icon, Style = iconStyle, Width = 16, Height = 16 });
        var word = new System.Windows.Controls.TextBlock { Text = text, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        word.SetBinding(VisibilityProperty, new System.Windows.Data.Binding(nameof(MainViewModel.ActionTextShown))
        {
            Converter = (System.Windows.Data.IValueConverter)FindResource("BoolToVisibility"),
        });
        content.Children.Add(word);
        if (dropDown)
            content.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Icons.ChevronDown, Style = iconStyle, Width = 12, Height = 12, Margin = new Thickness(6, 0, 0, 0),
            });
        button.Style = style;
        button.Content = content;
    }

    /// <summary>Puts the Modern theme's side bar on its chosen side, outside the brush rail.</summary>
    private void PlaceSideBar()
    {
        bool right = _vm.SideBarOnRight;
        var side = right ? System.Windows.Controls.Dock.Right : System.Windows.Controls.Dock.Left;
        // Moving the panel reloads its contents, so only move it when the side changes.
        if (System.Windows.Controls.DockPanel.GetDock(SidePanel) != side)
        {
            RootDock.Children.Remove(SidePanel);
            int rail = RootDock.Children.IndexOf(LeftRail);
            RootDock.Children.Insert(right ? rail + 1 : rail, SidePanel);
            System.Windows.Controls.DockPanel.SetDock(SidePanel, side);
        }
        SideTabs.TabStripPlacement = side;
        SidePanelEdge.HorizontalAlignment = right ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        SidePanelEdge.Visibility = _vm.SidePanelVisible ? Visibility.Visible : Visibility.Collapsed;
        double line = _vm.SidePanelVisible ? 1 : 0;
        SidePanel.BorderThickness = right ? new Thickness(line, 0, 0, 0) : new Thickness(0, 0, line, 0);
    }

    /// <summary>The Modern status bar's error and warning counts open the Issues view.</summary>
    private void IssueCounter_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.IsLandMode) return;
        _vm.SidePanelTab = MainViewModel.IssuesTab;
        _vm.ShowSidePanel = true;
    }

    /// <summary>A click on the open view's icon closes the side bar; a click on another icon opens that view.</summary>
    private void ActivityItem_PreviewMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        // A click inside the open view also passes through its tab: only the icon itself counts.
        var item = (System.Windows.Controls.TabItem)sender;
        if (e.OriginalSource is not System.Windows.Media.Visual source || !item.IsAncestorOf(source)) return;

        if (item.IsSelected && _vm.ShowSidePanel)
        {
            _vm.ShowSidePanel = false;
            Map.Focus();
            e.Handled = true;
        }
        else _vm.ShowSidePanel = true;
    }

    /// <summary>Dragging the inner edge towards the map widens the panel from its shown width.</summary>
    private void SidePanelEdge_DragDelta(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        double change = _vm.IsModernTheme && !_vm.SideBarOnRight ? e.HorizontalChange : -e.HorizontalChange;
        _vm.PreferredSidePanelWidth = SidePanelWidth.Dragged(_vm.PreferredSidePanelWidth, change, _vm.SidePanelAvailableWidth);
    }

    private void CloseSidePanel_Click(object sender, RoutedEventArgs e)
    {
        _vm.ShowSidePanel = false;
        Map.Focus();
    }

    private void WorldInfo_Click(object sender, RoutedEventArgs e)
    {
        _vm.SidePanelTab = MainViewModel.WorldTab;
        _vm.ShowSidePanel = true;
    }

    private void Shortcuts_Click(object sender, RoutedEventArgs e) => ShowShortcuts();

    private ShortcutsWindow? _shortcuts;

    private void ShowShortcuts()
    {
        if (_shortcuts is { } open)
        {
            open.Activate();
            return;
        }
        _shortcuts = new ShortcutsWindow(_vm.Tools.Where(t => t.Shortcut.Length > 0)) { Owner = this };
        _shortcuts.Closed += (_, _) => _shortcuts = null;
        _shortcuts.Show();
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.IsUpdateRunning) return;
        _vm.IsUpdateRunning = true;
        try
        {
            var result = await Updates.CheckAsync(_settings);
            if (result.Update is null)
            {
                ThemedMessageBox.Show(this, result.Message, "Check for Updates", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (ThemedMessageBox.Show(this, result.Message + "\n\nInstall it now? The editor restarts.", "Check for Updates",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            await InstallUpdateAsync(result);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            App.LogError(ex);
            _vm.Report("Update failed: " + ex.Message, MessageKind.Error);
        }
        finally
        {
            _vm.IsUpdateRunning = false;
        }
    }

    /// <summary>
    /// Installs a found update. The caller holds <see cref="MainViewModel.IsUpdateRunning"/>. The close is confirmed and
    /// the recovery copy deleted only after the download is complete, so a failure leaves the editor as it was.
    /// </summary>
    private async Task InstallUpdateAsync(Updates.Result result)
    {
        if (!_documentController.Activity.CanInstallUpdate || !IsVisible)
        {
            _vm.Status = "The editor is busy or closing. Try the update again when the editor is idle.";
            return;
        }
        if (_vm.IsLandMode && !ConfirmDiscardLand()) return;
        if (!_newLandWorld && !await _documentController.ConfirmDiscardAsync()) return;
        _vm.Status = "Downloading the update...";
        _vm.IsBusy = true;
        try
        {
            await Updates.DownloadAsync(result);
            if (_vm.IsLandMode) CancelLand();
            _documentController.CloseConfirmed = true;
            SaveStateForExit("The editor is restarting.");
            Updates.Restart(result);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _documentController.CloseConfirmed = false;
            if (ex is not (System.Net.Http.HttpRequestException or IOException)) App.LogError(ex);
            _vm.Report("Update failed: " + ex.Message, MessageKind.Error);
        }
        finally
        {
            _vm.IsBusy = false;
        }
    }

    private void CheckUpdatesAtStart_Click(object sender, RoutedEventArgs e)
    {
        _settings.CheckForUpdatesAtStart = CheckUpdatesAtStartItem.IsChecked;
        if (!_settings.Save()) _vm.Report("Couldn't save the update setting. Details are in crash.log.", MessageKind.Warning);
    }

    /// <summary>Offers an update after start-up work has finished.</summary>
    private async Task CheckUpdatesAtStartupAsync()
    {
        if (_vm.IsUpdateRunning) return;
        _vm.IsUpdateRunning = true;
        try
        {
            Updates.Result result;
            try
            {
                result = await Updates.CheckAsync(_settings);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                App.LogError(ex);
                return;
            }
            if (result.Update is null) return;

            await _gameDataLoad;
            // A project can also be opened (or its Open dialog shown) while the update check is in progress.
            while (_documentController.Activity.OpeningOrBusy) await Task.Delay(250);
            var activity = _documentController.Activity;
            if (!IsVisible || activity.ClosePending || activity.ConfirmingClose || !_settings.CheckForUpdatesAtStart) return;

            _vm.Status = result.Message + " Use Help > Check for Updates to install it.";
            if (ThemedMessageBox.Show(this, result.Message + "\n\nInstall it now? The editor restarts.", "Check for Updates",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, labels: ["Install", "Later"]) == MessageBoxResult.Yes)
                await InstallUpdateAsync(result);
        }
        finally
        {
            _vm.IsUpdateRunning = false;
        }
    }

    private void About_Click(object sender, RoutedEventArgs e)
    {
        ThemedMessageBox.Show(this,
            $"{App.ProductName} {Updates.Version}\n\nMakes and edits 7 Days to Die worlds. Game assets are read from your own install " +
            "and never shipped with the editor.\n\nNot made by or affiliated with The Fun Pimps.",
            "About", MessageBoxButton.OK, MessageBoxImage.Information);
    }


    // ---- tools and view ----------------------------------------------------

    private void Vm_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.IsBusy):
                if (_vm.IsBusy) _clipboard.Cancel();
                UpdateWorldStatsWhileBusy();
                // Commands that check IsBusy are not re-queried by WPF on their own.
                CommandManager.InvalidateRequerySuggested();
                UpdateIssueStepControls();
                CloseIfWaiting();
                break;
            case nameof(MainViewModel.GameLinkConnected):
                UpdateIssueStepControls();
                break;
            case nameof(MainViewModel.Layers) when Map.Renderer is { } renderer:
                Overview.SetRenderer(renderer, _vm.Layers);
                break;
            case nameof(MainViewModel.ShowPlayer):
                UpdatePlayerPolling();
                break;
            case nameof(MainViewModel.FollowPlayer):
                KeepPlayerInView(centre: true);
                break;
            case nameof(MainViewModel.SelectedTool):
                _tools.EndStroke();
                _prefabTools.FinishDrag();
                _clipboard.Cancel();
                if (_vm.IsWorldMode && !_vm.IsModernTheme) Map.PreservePositionOnNextLayout();
                if (_vm.SelectedTool == EditorTool.Prefab)
                {
                    _vm.SidePanelTab = MainViewModel.PrefabsTab;
                    _vm.ShowSidePanel = true;
                }
                if (!_vm.IsRoadTool) _tools.CancelRoad();
                if (!_vm.IsBridgeTool) _bridgeTools.Reset();
                else _bridgeTools.Refresh();
                if (!_vm.IsRulerTool) _ruler.Cancel();
                if (!_vm.IsSpawnTool) Map.SpawnGhost = null;
                // The trader starts facing north, as a new pick in the browser does.
                if (_vm.IsTraderTool && _vm.SelectedTrader is { } trader) _vm.PrefabRotation = trader.RotationToFaceNorth & 3;
                _prefabTools.Refresh();
                _multiSelect.Refresh();
                _townTools.Refresh();
                _genTools.Refresh();
                UpdateToolState();
                break;
            case nameof(MainViewModel.SidePanelTab) or nameof(MainViewModel.ShowSidePanel):
                _genTools.Refresh();
                break;
            case nameof(MainViewModel.PlacedMatches):
                Map.SearchMatches = _vm.PlacedMatches;
                break;
            case nameof(MainViewModel.SelectedTrader):
            case nameof(MainViewModel.SelectedPrefabInfo):
            case nameof(MainViewModel.PickingReplacement):
            case nameof(MainViewModel.PrefabRotation):
                _prefabTools.UpdateGhost();
                UpdateToolState();
                break;
            case nameof(MainViewModel.BridgeDeck):
                _bridgeTools.DeckEdited();
                break;
            case nameof(MainViewModel.RoadType):
            case nameof(MainViewModel.RoadWidth):
                _tools.RefreshRoadPreview();
                UpdateToolState();
                break;
            case nameof(MainViewModel.BrushRadius):
            case nameof(MainViewModel.StampSize):
            case nameof(MainViewModel.StampRotation):
            case nameof(MainViewModel.SelectedStamp):
            case nameof(MainViewModel.BrushShape):
            case nameof(MainViewModel.BrushRotation):
                UpdateToolState();
                break;
        }
    }

    private void UpdateToolState()
    {
        _vm.SelectionSizeText = _vm.HasSize ? _vm.SizeText : "";
        Map.ToolActive = _vm.IsLandMode || _vm.SelectedTool != EditorTool.Select;
        // With Select, a left press goes to the tool when a paste is pending or an item can be grabbed.
        Map.GrabTest = _vm.IsSelectTool ? at => _clipboard.IsPasting || _prefabTools.CanGrab(at) : null;
        Map.ShowLots = _vm.IsPrefabTool;
        Map.RoadSnapper = _vm.IsRoadTool ? _tools.SnapCursor : null;
        if (!_vm.IsPrefabTool) Map.HoverPrefab = null;
        Map.BrushCursor = _vm.SelectedTool switch
        {
            EditorTool.Select or EditorTool.MultiSelect or EditorTool.Water or EditorTool.Prefab or EditorTool.Trader or EditorTool.Spawn or EditorTool.Town or EditorTool.Bridge
                or EditorTool.GenerateArea or EditorTool.Features or EditorTool.Ruler => null,
            EditorTool.Road => new BrushCursor(_vm.RoadWidth),
            EditorTool.Stamp => new BrushCursor(_vm.StampSize, Square: true, _vm.StampRotation,
                _vm.SelectedStamp is { } stamp ? StampPicture.Get(_vm.Stamps, stamp, UpdateToolState) : null),
            _ => new BrushCursor(_vm.BrushRadius * 2, _vm.IsSquareBrush, _vm.BrushRotation),
        };
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        // Windows ignores Alt+F4 while the map holds the mouse for a stroke or drag, so close here (the close finishes it).
        if (!e.Handled && e.Key == Key.System && e.SystemKey == Key.F4 && Keyboard.Modifiers == ModifierKeys.Alt &&
            ((IDocumentHost)this).GestureUnderWay)
        {
            e.Handled = true;
            Close();
            return;
        }
        if (!e.Handled && e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.Shift &&
            (CancelLeaveWait() || CancelNewPlaytestSave()))
        {
            e.Handled = true;
            return;
        }
        if (!e.Handled && e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.Shift &&
            _openInGameStatus is { } opening && _vm.Status == opening &&
            CancelOpenInGameWait("Automatic teleport cancelled."))
        {
            e.Handled = true;
            return;
        }
        if (!e.Handled && e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.Shift && _rebuildWaitActive &&
            CancelOpenInGameWait("The game can still finish the rebuild."))
        {
            e.Handled = true;
            return;
        }
        if (!e.Handled && e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.Shift && _pictureBatch is { } pictures)
        {
            pictures.Cancel();
            _vm.Status = "Cancelling pictures...";
            e.Handled = true;
            return;
        }
        if (TourTip.IsKeyboardFocusWithin && e.Key is Key.Enter or Key.Space) return;
        if (_vm.IsLandMode && HandleLandKey(e)) return;
        if (AltTurnsOffSnapping(e)) return;
        // Leave typing in text boxes alone.
        if (e.Handled || Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase or PasswordBox) return;
        // The map's Ctrl+C and Ctrl+V don't act in the Messages panel: Ctrl+C in its list copies the lines (#393).
        if (Keyboard.Modifiers == ModifierKeys.Control && !MessagesPanel.IsKeyboardFocusWithin && _clipboard.HandleShortcut(e.Key))
        {
            e.Handled = true;
            return;
        }
        // A stroke can start with Shift held, for example to erase a road.
        if (Keyboard.Modifiers != ModifierKeys.None &&
            !(e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.Shift && _tools.IsStroking)) return;
        // In the Messages panel the keys scroll and select its lines (#393): of the keys below, only F1 and F12 still act.
        if (MessagesPanel.IsKeyboardFocusWithin && e.Key is not (Key.F1 or Key.F12)) return;
        if (e.Key != Key.F1 && RefuseWhileBusy())
        {
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            // An open list or menu closes itself with Esc.
            if (Keyboard.FocusedElement is ComboBoxItem or MenuItem or ComboBox { IsDropDownOpen: true }) return;
            Escape();
            e.Handled = true;
            return;
        }
        // While a paste is on the pointer, these keys must not reach the originals that are still selected.
        if (_clipboard.IsPasting && e.Key is Key.Delete or Key.PageUp or Key.PageDown)
        {
            if (e.Key == Key.Delete && _clipboard.Cancel()) _vm.Status = "Paste canceled.";
            e.Handled = true;
            return;
        }
        if (_vm.IsTownTool && e.Key == Key.Enter && _townTools.Accept()) { e.Handled = true; return; }
        if (_vm.IsBridgeTool)
        {
            if (e.Key == Key.Enter && _bridgeTools.Build()) { e.Handled = true; return; }
            if (e.Key == Key.Delete && _bridgeTools.DeleteSelected()) { e.Handled = true; return; }
        }
        if (_vm.IsMultiSelectTool && e.Key is Key.Delete or Key.PageUp or Key.PageDown)
        {
            if (e.Key == Key.Delete) _multiSelect.Delete();
            else _multiSelect.NudgeHeight(e.Key == Key.PageUp ? 1 : -1);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Delete && (_vm.IsPrefabTool || _vm.IsSpawnTool || _vm.IsSelectTool)) { _prefabTools.DeleteSelected(); e.Handled = true; return; }
        if (e.Key is Key.PageUp or Key.PageDown && (_vm.IsPrefabTool || _vm.IsSelectTool))
        {
            _prefabTools.NudgeHeight(e.Key == Key.PageUp ? 1 : -1);
            e.Handled = true;
            return;
        }

        if (_tools.IsDrawingRoad)
        {
            switch (e.Key)
            {
                case Key.Enter: _tools.FinishRoad(); e.Handled = true; return;
                case Key.Back: _tools.UndoRoadPoint(); e.Handled = true; return;
            }
        }

        if (_vm.IsRulerTool &&
            (e.Key == Key.Enter && _ruler.Finish() || e.Key == Key.Back && _ruler.RemoveLastPoint()))
        {
            e.Handled = true;
            return;
        }

        var tool = _vm.Tools.FirstOrDefault(t => t.Shortcut == e.Key.ToString());
        if (tool is not null)
        {
            _vm.SelectedTool = tool.Tool;
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.OemOpenBrackets: Resize(1 / 1.2); break;
            case Key.OemCloseBrackets: Resize(1.2); break;
            case Key.Q: Rotate(-15); break;
            case Key.E: Rotate(15); break;
            case Key.F12: SaveSnapshot(); break;
            case Key.F1: ShowShortcuts(); break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>
    /// Esc, as in CAD programs (#35), one step at a time. In any other tool a first Esc stops what that tool is doing (a
    /// road, a bridge or a town being drawn, a pick in the browser, its selection) and stays in the tool; an Esc with
    /// nothing to stop goes back to Select and clears the selection. Esc finishes a prefab or spawn drag like a mouse
    /// release. In Select, the next Esc clears the browser's replacement pick or the selection.
    /// </summary>
    private void Escape()
    {
        _tools.EndStroke();
        if (_clipboard.Cancel()) { _vm.Status = "Paste canceled."; return; }
        if (_vm.IsSelectTool)
        {
            _prefabTools.Cancel();
            return;
        }
        // Only the active tool's own work counts, so something left selected in another tool doesn't take an extra Esc.
        bool stopped = _vm.IsRoadTool && _tools.CancelRoad()
                       || _vm.IsBridgeTool && _bridgeTools.Cancel()
                       || _vm.IsRulerTool && _ruler.Cancel()
                       || _vm.IsTownTool && _townTools.Cancel()
                       || _vm.IsMultiSelectTool && _multiSelect.Cancel()
                       || (_vm.IsPrefabTool || _vm.IsSpawnTool) && _prefabTools.Cancel();
        if (stopped) return;
        _vm.SelectedPrefabInfo = null;
        _vm.SelectedTool = EditorTool.Select;
        while (_prefabTools.Cancel()) { }
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        base.OnPreviewKeyUp(e);
        if (_vm.IsLandMode && e.SystemKey is Key.LeftAlt or Key.RightAlt)
        {
            e.Handled = true;
            return;
        }
        AltTurnsOffSnapping(e);
    }

    /// <summary>
    /// With the road, prefab, trader and town tools, Alt is held to place without snapping, so it redraws the preview and
    /// doesn't open the menu.
    /// </summary>
    private bool AltTurnsOffSnapping(KeyEventArgs e)
    {
        bool draggingPrefab = _prefabTools.IsDragging;
        bool draggingGroup = _multiSelect.IsDragging;
        if (!(_vm.IsRoadTool || _vm.IsPrefabTool || _vm.IsTownTool || draggingPrefab || draggingGroup || _clipboard.IsPasting)
            || e.Key != Key.System || e.SystemKey is not (Key.LeftAlt or Key.RightAlt)) return false;
        if (_vm.IsPrefabTool || draggingPrefab) _prefabTools.SnappingChanged();
        if (draggingGroup) _multiSelect.SnappingChanged();
        _clipboard.UpdatePreview();
        Map.InvalidateVisual();
        e.Handled = true;
        return true;
    }

    private void Rotate(double degrees)
    {
        // Prefabs turn a quarter at a time; positive quarter turns are counter-clockwise, so Q (-) gives +1.
        if (_clipboard.Rotate(degrees < 0 ? 1 : -1)) return;
        if (_vm.IsPrefabTool) _prefabTools.Rotate(degrees < 0 ? 1 : -1);
        else if (_vm.IsSpawnTool) _prefabTools.RotateSpawn(degrees < 0 ? -45 : 45);
        else if (_vm.IsSelectTool && _prefabTools.HasSpawnSelected) _prefabTools.RotateSpawn(degrees < 0 ? -45 : 45);
        else if (_vm.IsSelectTool) _prefabTools.Rotate(degrees < 0 ? 1 : -1);
        else if (_vm.IsMultiSelectTool) _multiSelect.Rotate(degrees < 0 ? 1 : -1);
        else if (_vm.SelectedTool == EditorTool.Stamp) _vm.StampRotation = (_vm.StampRotation + degrees + 360) % 360;
        else if (_vm.HasRadius && _vm.IsSquareBrush) _vm.BrushRotation = (_vm.BrushRotation + degrees + 360) % 360;
    }

    private void Resize(double factor)
    {
        if (_vm.SelectedTool == EditorTool.Stamp) _vm.StampSize = Math.Clamp(_vm.StampSize * factor, 32, 4000);
        else _vm.BrushRadius = Math.Clamp(_vm.BrushRadius * factor, 2, 800);
    }

    /// <summary>
    /// The map's right-click menu at map point <paramref name="map"/>. Build every item here, so the menu stays one
    /// list. Right drags still pan; MapView only asks for the menu when the click didn't move.
    /// </summary>
    private void ShowMapMenu(Point map)
    {
        if (_world is not { } world || _vm.IsBusy) return;
        int x = (int)Math.Floor(map.X);
        int z = world.Size - 1 - (int)Math.Floor(map.Y);
        if (TeleportCommand.CoordinatesForCell(world, x, z) is not { } target) return;

        var menu = new ContextMenu { PlacementTarget = Map, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };

        var teleportHere = new MenuItem { Header = "Teleport Here" };
        teleportHere.Click += async (_, _) => await RunGameLinkActionAsync(world, target.X, target.Z);
        menu.Items.Add(teleportHere);

        var teleport = new MenuItem { Header = "Copy _teleport command" };
        foreach (var (header, facing) in new (string, Facing?)[]
                 {
                     ("Facing _north", Facing.N), ("Facing _east", Facing.E), ("Facing _south", Facing.S), ("Facing _west", Facing.W),
                     ("No _facing", null),
                 })
        {
            string command = TeleportCommand.ForCell(world, x, z, facing)!;
            var item = new MenuItem { Header = header, InputGestureText = command };
            item.Click += (_, _) => CopyToClipboard(command, "Copied: " + command + ". Paste it into the game's console (F1).");
            teleport.Items.Add(item);
        }
        menu.Items.Add(teleport);

        if (GameLinkWorld.WaypointAt(world, target.X, target.Z, _vm.Prefabs) is { } waypoint)
        {
            var addWaypoint = new MenuItem { Header = new TextBlock { Text = $"Add Waypoint: {waypoint.Name}" } };
            addWaypoint.Click += async (_, _) =>
                await RunGameLinkActionAsync(world, waypoint.X, waypoint.Z, waypointPrefab: waypoint.Name);
            menu.Items.Add(addWaypoint);
        }

        if (_vm.GameLinkInstalled)
        {
            var poi = GameLinkWorld.PoiAt(world, target.X, target.Z, _vm.Prefabs);
            var picture = new MenuItem
            {
                Header = new TextBlock { Text = poi is null ? "Take Picture" : $"Take Picture: {poi.Name}" },
                IsEnabled = !_gameLinkActionRunning,
            };
            picture.Click += async (_, _) => await TakeGameLinkPicturesAsync(world,
                [poi is not null ? PictureOfPrefab(world, poi) : new("spot", GameLinkPicture.ForSpot(world, target.X, target.Z))],
                batch: false);
            menu.Items.Add(picture);

            if (_vm.IsMultiSelectTool && _multiSelect.SelectedPrefabs is { Count: > 0 } selected)
            {
                var selectionPictures = new MenuItem { Header = "Take pictures of selection", IsEnabled = !_gameLinkActionRunning };
                selectionPictures.Click += async (_, _) => await TakeGameLinkPicturesAsync(world,
                    selected.Select(p => PictureOfPrefab(world, p)).ToArray(), batch: true);
                menu.Items.Add(selectionPictures);
            }
        }

        menu.IsOpen = true;
    }

    private void CopyToClipboard(string text, string status)
    {
        try
        {
            Clipboard.SetText(text);
            _vm.Status = status;
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            _vm.Report("Couldn't copy: another program is using the clipboard. Try again.", MessageKind.Warning);
        }
    }

    private void Map_CursorMoved(object? sender, Point? map)
    {
        if (_vm.IsLandMode) _landTools.UpdateCursor(map);
        if (map is not { } m || _world is not { } world)
        {
            _vm.CursorText = "";
            Map.HoverPrefab = null;
            return;
        }
        int x = (int)Math.Floor(m.X);
        int z = world.Size - 1 - (int)Math.Floor(m.Y);
        if (_vm.IsLandMode)
        {
            _vm.CursorText = (uint)x < world.Size && (uint)z < world.Size ? $"X {x - world.Size / 2}, Z {z - world.Size / 2}" : "";
            return;
        }
        var info = WorldQuery.At(world, x, z, _vm.Biomes, _vm.Prefabs);
        _vm.CursorText = info is null ? "" : MainViewModel.FormatPoint(info);
        Map.HoverPrefab = _vm.ShowPrefabs && (_vm.SelectedTool == EditorTool.Select || _vm.IsPrefabTool && _vm.PlacingPrefab is null)
            ? info?.Prefab : null;
    }

    private bool _syncingZoom;

    /// <summary>Zoom is shown as a percentage: 100% is one screen pixel (DIP) per metre.</summary>
    private void UpdateZoomText()
    {
        if (Map.Renderer is null)
        {
            _vm.ZoomPercentText = "";
            return;
        }
        double percent = Map.Scale * 100;
        _vm.ZoomPercentText = percent >= 10 ? $"{percent:0}%" : $"{percent:0.#}%";
        _syncingZoom = true;
        _vm.ZoomLog = Math.Log2(Map.Scale);
        _syncingZoom = false;
    }

    private void ZoomSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingZoom || Map.Renderer is null) return;
        Map.ZoomTo(Math.Pow(2, e.NewValue));
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => Map.ZoomBy(1.25);

    private void ZoomOut_Click(object sender, RoutedEventArgs e) => Map.ZoomBy(1 / 1.25);

    private void ZoomMenu_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = ZoomMenuButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
        var fit = new MenuItem { Header = "Fit to window" };
        fit.Click += (_, _) => Map.FitToView();
        menu.Items.Add(fit);
        menu.Items.Add(new Separator());
        foreach (double percent in new double[] { 1600, 800, 400, 200, 100, 50, 25, 10, 5, 2 })
        {
            var item = new MenuItem { Header = $"{percent}%", IsChecked = Math.Abs(Map.Scale * 100 - percent) < 0.5 };
            item.Click += (_, _) => Map.ZoomTo(percent / 100);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void Fit_Click(object sender, RoutedEventArgs e) => Map.FitToView();

    /// <summary>The least width the status bar keeps for its message, so a long spawn text trims instead of hiding it (#243).</summary>
    private const double StatusMessageMinWidth = 120;

    /// <summary>
    /// Caps the spawn text so the status message keeps room. An Auto column never shrinks its text, so the cap is what
    /// is left of the bar after the other fixed parts and the message's least width (never under the text's own MinWidth).
    /// </summary>
    private void StatusBarGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var columns = StatusBarGrid.ColumnDefinitions;
        double others = 0;
        for (int i = 0; i < columns.Count - 1; i++)
            if (i != Grid.GetColumn(StatusSelectionBlock)) others += columns[i].ActualWidth;
        double room = StatusBarGrid.ActualWidth - others - StatusMessageMinWidth - StatusSelectionBlock.Margin.Left;
        StatusSelectionBlock.MaxWidth = Math.Max(StatusSelectionBlock.MinWidth, room);
    }


    // ---- prefab info card --------------------------------------------------

    private void TownReroll_Click(object sender, RoutedEventArgs e) => WithMapFocus(_townTools.Reroll);

    private void TraderRandom_Click(object sender, RoutedEventArgs e) => WithMapFocus(_vm.PickRandomTrader);
    private void TownBuild_Click(object sender, RoutedEventArgs e) => WithMapFocus(() => _townTools.Accept());
    private void TownCancel_Click(object sender, RoutedEventArgs e) => WithMapFocus(() => _townTools.Cancel());

    private void BridgeBuild_Click(object sender, RoutedEventArgs e) => WithMapFocus(() => _bridgeTools.Build());
    private void BridgeCancel_Click(object sender, RoutedEventArgs e) => WithMapFocus(() => _bridgeTools.Cancel());
    private void BridgeDelete_Click(object sender, RoutedEventArgs e) => WithMapFocus(() => _bridgeTools.DeleteSelected());
    private void BridgeRebuildAll_Click(object sender, RoutedEventArgs e) => WithMapFocus(() => _bridgeTools.RebuildAll());

    /// <summary>Enter in the deck height box applies it and hands the keyboard back to the map.</summary>
    private void BridgeDeck_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        (sender as TextBox)?.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        WithMapFocus(() => { });
        e.Handled = true;
    }

    private void PrefabCardClose_Click(object sender, RoutedEventArgs e) => _prefabTools.Deselect();
    private void PrefabCardBack_Click(object sender, RoutedEventArgs e) => _vm.EndReplacement();

    /// <summary>
    /// A click on a row in the Prefabs list starts the Prefabs tool with it (#386). A click on a new row has already done
    /// that through the selection change; this also covers the row that was already picked, which changes no selection.
    /// </summary>
    private void PrefabRow_Click(object sender, MouseButtonEventArgs e)
    {
        // Only a click on a row: not on the scroll bar, the empty space under the last row, or a row's ☆.
        if (e.OriginalSource is not DependencyObject source || sender is not ItemsControl list) return;
        if (ItemsControl.ContainerFromElement(list, source) is not ListBoxItem { DataContext: PrefabInfo row } item) return;
        for (DependencyObject? d = source; d is not null && d != item; d = d is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is System.Windows.Controls.Primitives.ButtonBase) return;
        if (row == _vm.SelectedPrefabInfo) _vm.PlacePick();
    }

    private void FavouriteRow_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is PrefabInfo p) ToggleFavourite(p);
    }

    private void CardFavourite_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.CardPrefab is { } p) ToggleFavourite(p);
    }

    /// <summary>Saves favourites as soon as they change, so they survive a crash.</summary>
    private void ToggleFavourite(PrefabInfo prefab)
    {
        var names = new HashSet<string>(_settings.FavouritePrefabs, StringComparer.OrdinalIgnoreCase);
        if (_vm.Favourites.Contains(prefab.Name)) names.Remove(prefab.Name);
        else names.Add(prefab.Name);
        _settings.FavouritePrefabs = names.Order(StringComparer.OrdinalIgnoreCase).ToList();
        bool saved = _settings.Save();
        _vm.Favourites = new HashSet<string>(_settings.FavouritePrefabs, StringComparer.OrdinalIgnoreCase);
        if (!saved) _vm.Report("Couldn't save favourites; they'll be lost when the editor closes. Details are in crash.log.", MessageKind.Warning);
    }
    private void PrefabTurnLeft_Click(object sender, RoutedEventArgs e) => WithMapFocus(() => _prefabTools.Rotate(1));
    private void PrefabTurnRight_Click(object sender, RoutedEventArgs e) => WithMapFocus(() => _prefabTools.Rotate(-1));
    private void PrefabRaise_Click(object sender, RoutedEventArgs e) => WithMapFocus(() => _prefabTools.NudgeHeight(1));
    private void PrefabLower_Click(object sender, RoutedEventArgs e) => WithMapFocus(() => _prefabTools.NudgeHeight(-1));
    /// <summary>Replace… waits for the replacement to be picked in the Prefabs tab (and shows the tab); then Replace swaps it in.</summary>
    private void PrefabReplace_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.PickingReplacement)
        {
            WithMapFocus(_prefabTools.ReplaceSelected);
            return;
        }
        WithMapFocus(_prefabTools.StartReplace);
        if (!_vm.PickingReplacement) return;
        _vm.SidePanelTab = MainViewModel.PrefabsTab;
        _vm.ShowSidePanel = true;
    }
    private void PrefabDelete_Click(object sender, RoutedEventArgs e) => WithMapFocus(_prefabTools.DeleteSelected);

    /// <summary>Card buttons act on the map selection even while a prefab is picked for placing.</summary>
    private void WithMapFocus(Action action)
    {
        if (RefuseWhileBusy()) return;
        action();
        Map.Focus();
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>Refills File > Open Recent each time the File menu opens.</summary>
    private void FileMenu_SubmenuOpened(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource != sender) return;
        RecentMenu.Items.Clear();
        for (int i = 0; i < _settings.RecentFiles.Count; i++)
        {
            string path = _settings.RecentFiles[i];
            bool isProject = path.EndsWith(ProjectStore.Extension, StringComparison.OrdinalIgnoreCase);
            string name = isProject ? Path.GetFileNameWithoutExtension(path) : Path.GetFileName(path.TrimEnd('\\', '/')) + " (world folder)";
            // Underscores in names are doubled so they aren't taken as access keys.
            string accessKey = i < 9 ? $"_{i + 1} " : "";
            var item = new MenuItem { Header = accessKey + name.Replace("_", "__"), ToolTip = path, Tag = path };
            item.Click += RecentItem_Click;
            RecentMenu.Items.Add(item);
        }
        if (RecentMenu.Items.Count > 0)
        {
            RecentMenu.Items.Add(new Separator());
            var clear = new MenuItem { Header = "_Clear Recent List" };
            clear.Click += (_, _) =>
            {
                _settings.ClearRecent();
                _settings.Save();
            };
            RecentMenu.Items.Add(clear);
        }
        RecentMenu.IsEnabled = RecentMenu.Items.Count > 0;
    }

    private async void RecentItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string path }) await _documentController.OpenRecentAsync(path);
    }

    /// <summary>F12 saves what the window draws to %TEMP%\mapeditor-snapshot.png (a debugging aid).</summary>
    private void SaveSnapshot()
    {
        double dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var content = (FrameworkElement)Content;
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
            (int)(content.ActualWidth * dpi), (int)(content.ActualHeight * dpi), 96 * dpi, 96 * dpi, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(content);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        string path = Path.Combine(Path.GetTempPath(), "mapeditor-snapshot.png");
        using (var file = File.Create(path)) encoder.Save(file);
        _vm.Status = "Snapshot saved to " + path;
    }
}
