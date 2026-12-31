using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using MapEditor.App.Editing;
using MapEditor.App.Map;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Layout;
using MapEditor.Core.Localization;
using MapEditor.Core.Messages;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Rendering;
using MapEditor.Core.Theming;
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
    public static readonly RoutedUICommand ImportHeightmapCommand = new("Import Heightmap", nameof(ImportHeightmapCommand), typeof(MainWindow));
    public static readonly RoutedUICommand ExportHeightmapCommand = new("Export Heightmap", nameof(ExportHeightmapCommand), typeof(MainWindow));
    public static readonly RoutedUICommand ExportMapImageCommand = new("Export Map Image", nameof(ExportMapImageCommand), typeof(MainWindow));
    public static readonly RoutedUICommand CloseWorldCommand = new("Close", nameof(CloseWorldCommand), typeof(MainWindow));
    public static readonly RoutedUICommand ValidateCommand = new("Validate", nameof(ValidateCommand), typeof(MainWindow));
    public static readonly RoutedUICommand GenerateCommand = new("Generate", nameof(GenerateCommand), typeof(MainWindow));
    public static readonly RoutedUICommand PackageCommand = new("Package Maps", nameof(PackageCommand), typeof(MainWindow));
    public static readonly RoutedUICommand BackupCommand = new("Back Up World", nameof(BackupCommand), typeof(MainWindow));
    public static readonly RoutedUICommand FindCommand = new("Find", nameof(FindCommand), typeof(MainWindow));
    public static readonly RoutedUICommand UndoCommand = new("Undo", nameof(UndoCommand), typeof(MainWindow));
    public static readonly RoutedUICommand RedoCommand = new("Redo", nameof(RedoCommand), typeof(MainWindow));
    public static readonly RoutedUICommand HistoryMoveCommand = new("Move to history entry", nameof(HistoryMoveCommand), typeof(MainWindow));

    private readonly MainViewModel _vm = new();
    private readonly AppSettings _settings;
    private (bool Autosave, bool ShowMiniMap, bool ShowMapCard, bool ShowDeadEnds, bool ShowTownDistricts, bool ShowPoiTiers, bool ShowRepeatPois,
        double SidePanelWidth, bool ShowSidePanel, bool SideBarOnRight, bool ToolPanelOnRight, bool MapCardCollapsed, bool ShowMessages, double MessagesHeight) _initialViewSettings;
    private readonly UndoStack _undo = new();
    /// <summary>Every edit goes through this: it commits as one undo step or rolls back if it fails.</summary>
    private readonly EditRunner _edits;
    private readonly TerrainToolController _tools;
    private readonly PrefabToolController _prefabTools;
    private readonly PoiGroupToolController _poiGroupTools;
    private readonly MultiSelectToolController _multiSelect;
    private readonly PrefabClipboardController _clipboard;
    private readonly TownToolController _townTools;
    private readonly MountainRangeToolController _mountainRangeTools;
    private readonly GenerateToolController _genTools;
    private readonly RoadPlanToolController _roadPlanTools;
    private readonly KeepAreaToolController _keepAreaTools;
    private readonly BridgeToolController _bridgeTools;
    private readonly RulerToolController _ruler;
    private readonly CameraPathToolController _cameraPathTools;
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
    /// <summary>
    /// Whether the world has edits since the export: null if that is not known, also after a restore replaced the export
    /// folder while the project was not open (#838). A world opened from the restored folder itself matches it.
    /// </summary>
    private bool? ExportHasChanges => _document.ExportHasChanges is false && GameLinkExportFolder is { } folder
        && !(_document.ProjectPath is null && WorldFiles.SameFolder(folder, _document.SourcePath))
        && _rebuildPending.IsRestored(folder) ? null : _document.ExportHasChanges;
    /// <summary>The window was asked to close while work was running; it closes once that work is done.</summary>
    private bool _closeWhenIdle => _documentController.ClosePending;
    private readonly GameLinkLoadedLayouts _loadedLayouts = new(Path.Combine(
        CacheFolders.SettingsFolder, "loaded-layouts"));
    private readonly GameLinkRebuildPending _rebuildPending = new(Path.Combine(
        CacheFolders.SettingsFolder, "rebuild-pending"));

    public MainWindow()
    {
        _settings = ((App)Application.Current).Settings;
        var colourMode = ColourModeSetting.Parse(_settings.ColourMode);
        // App.xaml already starts in System: setting it again would load Fluent's colours twice.
        if (colourMode != ColourMode.System) ApplyColourMode(colourMode);
        if (_settings.UsesModernTheme) ModernTheme.Start();
        // Before InitializeComponent: the commands' CanExecute handlers run while it builds the window.
        _edits = new EditRunner(_undo);
        _documentController = new DocumentController(this, this, _vm, _settings, _undo, _edits);
        _document = _documentController.Document;
        InitializeComponent();
        DataContext = _vm;
        // Fix, undo, redo and world changes all update the records on the UI thread.
        _fixedIssues.Changed += () => _vm.HasFixedIssues = !_fixedIssues.Records.IsEmpty;
        GroupIssuesByCheck();
        InitializeStartScreen();
        StepThroughList.SelectedValue = TourList.Issues;
        Overview.Target = Map;
        PlayerOverlay.Target = Map;
        PlayerTrailOverlay.Attach(Map, _playerTrail);
        PinOverlay.Target = Map;
        PinsList.ItemsSource = _pinRows;
        _gameLinkPollTimer.Tick += PollGameLink_Tick;
        Map.CursorMoved += Map_CursorMoved;
        Map.MenuRequested += (_, p) =>
        {
            if (_cameraPathTools?.RemoveAt(p) != true) ShowMapMenu(p);
        };
        Map.ViewChanged += (_, _) =>
        {
            if (!_centeringOnPlayer) _vm.FollowPlayer = false;
            UpdateZoomText();
        };
        _worldStatsTimer.Tick += async (_, _) => await RefreshWorldStatsAsync();
        _gameTourTimer.Tick += (_, _) =>
        {
            if (CanChangeUndoHistory) RebuildGameTour();
        };
        _vm.PropertyChanged += Vm_PropertyChanged;
        InitializeMapCard();
        RootDock.SizeChanged += (_, e) => _vm.SidePanelLayoutWidth = e.NewSize.Width;
        MessagesPanel.SizeChanged += (_, e) => _vm.MessagesPanelWidth = e.NewSize.Width;
        // The automatic ribbon goes compact below this height (DIPs): 1366×768 at 100%, or 1080p at 150%.
        SizeChanged += (_, _) =>
        {
            _vm.WindowIsShort = ActualHeight < 800;
            // The Messages panel gets lower with the window, so the map keeps its room (#394).
            MessagesPanel.MaxHeight = MessagesPanelHeight.Largest(ActualHeight);
        };

        _edits.Committed += (_, edit) =>
        {
            _vm.History?.RecordEdit(edit);
            _vm.RefreshHistory();
            OnWorldEdited();
        };
        _edits.Failed += (_, e) => OnEditFailed(e);
        _landTools = new LandToolController(Map, _vm);
        _landTools.PictureChanged += LandPictureChanged;
        LandTools.DataContext = LandPanel.DataContext = _landTools;
        _landTools.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LandToolController.Card)) _vm.LandCard = _landTools.Card;
            if (e.PropertyName is nameof(LandToolController.Tool) or nameof(LandToolController.IsTracing)) LandPanelScroll.ScrollToTop();
        };
        Map.LandToolInput += _landTools.OnToolInput;
        _landTools.HistoryChanged += LandHistoryChanged;
        _tools = new TerrainToolController(Map, _vm, _edits) { StoredPrefabs = () => _projectSettings.PrefabFacts };
        _tools.BrushUsed += _vm.BrushUsed;
        Map.ToolInput += (_, e) => { if (e.Phase == ToolPhase.Up) UpdateRoadEraser(); }; // after _tools has ended the stroke
        _prefabTools = new PrefabToolController(Map, _vm, _edits) { StoredPrefabs = () => _projectSettings.PrefabFacts };
        BridgeOwners CurrentBridges() => new(_projectSettings.Bridges, _projectSettings.Generator?.PlacedRoads);
        _townTools = new TownToolController(Map, _vm, _edits) { Bridges = CurrentBridges, Tunnels = () => _projectSettings.Tunnels };
        _mountainRangeTools = new MountainRangeToolController(Map, _vm, _edits)
        {
            StoredPrefabs = () => _projectSettings.PrefabFacts,
            CurrentRoadPlan = () => _projectSettings.Generator?.RoadPlan,
            TunnelProject = () => (_projectSettings.Tunnels, _projectSettings.Bridges, _projectSettings.Generator),
        };
        InitializeTours();
        _genTools = new GenerateToolController(Map, _vm)
        {
            Stages = world => _projectSettings.Generator is { } gen ? StagesFor(world, gen) : null,
        };
        _bridgeTools = new BridgeToolController(Map, _vm, _edits) { Bridges = () => _projectSettings.Bridges, Tunnels = () => _projectSettings.Tunnels };
        _ruler = new RulerToolController(Map, _vm);
        _cameraPathTools = new CameraPathToolController(Map, _vm, () => _projectSettings.CameraPaths,
            MarkSettingsChanged, UpdateCameraPathPlay, ShowArea);
        CameraPathOptions.DataContext = CameraPathButtons.DataContext = _cameraPathTools;
        // Roads snap to the ends of the Bridge tool's bridges and the Highways stage's, at deck height.
        _tools.BridgeEnds = () => _bridgeTools.Ends(_projectSettings.Generator?.PlacedRoads);
        // A click on a piece or ramp of one of the tool's bridges picks the whole bridge, in the Bridge tool.
        _prefabTools.Bridges = CurrentBridges;
        _prefabTools.TownPois = Map.TownPois = CurrentTownPois;
        _prefabTools.TunnelProject = () => (_projectSettings.Tunnels, _projectSettings.Bridges, _projectSettings.Generator);
        _prefabTools.AskDeleteTunnel = AskDeleteTunnel;
        _prefabTools.BridgeAt = _bridgeTools.BridgeAt;
        _multiSelect = new MultiSelectToolController(Map, _vm, _edits, CurrentBridges, () => _projectSettings.Tunnels);
        Map.ToolInput += _multiSelect.OnToolInput;
        _clipboard = new PrefabClipboardController(Map, _vm, _edits, _prefabTools, _multiSelect);
        _poiGroupTools = new PoiGroupToolController(Map, _vm, _edits, () => _projectSettings.PrefabFacts, CurrentBridges,
            () => _projectSettings.Generator?.PlacedWilderness, _prefabTools.Deselect, () => _projectSettings.Tunnels);
        _prefabTools.BridgePicked += (_, bridge) =>
        {
            _vm.SelectedTool = EditorTool.Bridge;
            _bridgeTools.Select(bridge);
        };
        // The panel's seeds, weights and rows are generator settings, which the project saves (#14).
        _vm.Generate.SettingsChanged += (_, _) =>
        {
            _vm.SeaLevel = _vm.Generate.Settings.SeaLevel;
            MarkSettingsChanged();
        };
        _keepAreaTools = new KeepAreaToolController(Map, _vm, _edits);
        _vm.Generate.PropertyChanged += (_, _) =>
        {
            _genTools.Refresh();
            _keepAreaTools.Refresh();
        };
        // A stage's map tool (Place features, Spawn points, ...) is put down when another stage card opens, so a
        // click made while working on stage 4 can't still place a stage 3 lake.
        _vm.Generate.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(GenerateViewModel.OpenStage)) return;
            int? owner = _vm.SelectedTool switch
            {
                EditorTool.GenerateArea => 1,
                EditorTool.Features => 3,
                EditorTool.RoadPlan => 4,
                EditorTool.Spawn => 6,
                _ => null,
            };
            if (owner is { } stage && stage != _vm.Generate.OpenStage) _vm.SelectedTool = EditorTool.Select;
        };
        _genTools.FeatureClicked += (_, p) => FeatureClicked(p.X, p.Z);
        _roadPlanTools = new RoadPlanToolController(Map, _vm, at => _prefabTools.CanGrab(at) || _prefabTools.IsTunnelAt(at), ReadRoadPlanTowns, PrepareRoadPlanDragAsync, CommitRoadPlanDrag);
        _vm.Generate.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(GenerateViewModel.PlannedRoads)
                && _vm.Generate.PlannedRoads is null && _vm.SelectedTool == EditorTool.RoadPlan)
                _vm.SelectedTool = EditorTool.Select;
            else if (e.PropertyName is nameof(GenerateViewModel.PlannedRoads) or nameof(GenerateViewModel.EditorBusy))
                _roadPlanTools.Refresh();
        };
        _mapTools =
        [
            new MapTool(() => _tools.IsStroking, Restore: _ => _tools.RefreshRoadSnaps()),
            new MapTool(() => _prefabTools.IsDragging, world =>
            {
                _prefabTools.World = world;
                _prefabTools.Refresh();
            }, session => _prefabTools.Refresh(session)),
            new MapTool(() => _multiSelect.IsDragging, world =>
            {
                _multiSelect.SetWorld(world);
                _vm.PlacedWorld = world;
            }),
            new MapTool(() => _townTools.IsDragging, world => _townTools.World = world, _ => _townTools.Refresh()),
            new MapTool(() => _mountainRangeTools.IsDragging, world =>
            {
                _mountainRangeTools.World = world;
                // Clear the town preview before the Generate and Road Plan worlds are cleared.
                if (world is null) _townTools.Refresh();
            }, _ => _mountainRangeTools.Cancel(announceQueued: false)),
            new MapTool(() => _genTools.IsDragging, world => _genTools.World = world, _ => _genTools.Refresh()),
            new MapTool(() => _roadPlanTools.IsDragging, world => _roadPlanTools.World = world),
            new MapTool(() => _keepAreaTools.IsDragging, world => _keepAreaTools.World = world, _ => _keepAreaTools.Refresh()),
            new MapTool(() => _bridgeTools.IsDragging, world => _bridgeTools.World = world),
            new MapTool(() => false, world => _ruler.World = world),
            new MapTool(() => _cameraPathTools.HasPress),
            new MapTool(() => _landTools.IsDragging, BlocksWorldUndo: false),
        ];
        _edits.Started += (_, _) => _roadPlanTools.InvalidateGround();
        _undo.Changed += (_, _) => UpdateUndoText();

        _chosenTheme = _settings.UsesModernTheme ? AppSettings.ModernTheme : AppSettings.FlatTheme;
        _vm.SideBarOnRight = _settings.UsesModernTheme ? _settings.SideBarOnRight : !_settings.FlatSidePanelOnLeft;
        if (_settings.UsesModernTheme) UseModernLayout();
        FitToolbarToWidth();
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.SideBarOnRight) or nameof(MainViewModel.SidePanelVisible)) PlaceSideBar();
        };
        PlaceSideBar();
        TourTip.RefreshColours(_vm.IsModernTheme);
        FluentTheme.WatchSystemChanges(this, RefreshThemeColours);

        Loaded += async (_, _) =>
        {
            _gameDataLoad = LoadGameDataAsync();
            _vm.Autosave = _settings.Autosave;
            _vm.ShowMiniMap = _settings.ShowMiniMap;
            _vm.ShowMapCard = _settings.ShowMapCard;
            _vm.ShowDeadEnds = _settings.ShowDeadEnds;
            _vm.ShowTownDistricts = _settings.ShowTownDistricts;
            _vm.ShowPoiTiers = _settings.ShowPoiTiers;
            _vm.ShowRepeatPois = _settings.ShowRepeatPois;
            _vm.ShowSidePanel = _settings.ShowSidePanel;
            _vm.ToolPanelOnRight = _settings.ToolPanelOnRight;
            _vm.MapCardCollapsed = _settings.MapCardCollapsed;
            if (_settings.SidePanelWidth > 0)
                _vm.PreferredSidePanelWidth = Math.Clamp(_settings.SidePanelWidth, SidePanelWidth.Min, SidePanelWidth.Max);
            _vm.ShowMessages = _settings.ShowMessages;
            if (_settings.MessagesHeight > 0)
                _vm.MessagesHeight = Math.Clamp(_settings.MessagesHeight, MessagesPanelHeight.Min, MessagesPanelHeight.Max);
            _vm.Favourites = new HashSet<string>(_settings.FavouritePrefabs, StringComparer.OrdinalIgnoreCase);
            _initialViewSettings = (_vm.Autosave, _vm.ShowMiniMap, _vm.ShowMapCard, _vm.ShowDeadEnds, _vm.ShowTownDistricts, _vm.ShowPoiTiers, _vm.ShowRepeatPois,
                _vm.PreferredSidePanelWidth, _vm.ShowSidePanel, _vm.SideBarOnRight, _vm.ToolPanelOnRight,
                _vm.MapCardCollapsed, _vm.ShowMessages, _vm.MessagesHeight);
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
            await OfferStartupDialogAsync();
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
    private async Task<bool> LoadGameDataAsync(bool rememberFolder = false)
    {
        _poiGroupTools.Cancel();
        if (_settings.GameFolder is not { } folder || !GameInstall.IsValid(folder))
        {
            _vm.NeedsGameFolder = true;
            UseNoGameData("Not set. Use Edit > Game Folder so biomes, prefabs and stamps are available.");
            return false;
        }

        _vm.NeedsGameFolder = false;
        _vm.GameFolderPath = "";
        _vm.GameFolderStatus = "(loading prefabs...)";
        _vm.GameFolderLoadSucceeded = false;
        _vm.GameFolderLoadNote = "";
        ShowGameInstallDetails(null);
        var sw = Stopwatch.StartNew();
        GameInstall? install = null;
        BiomeTable biomes;
        PrefabLibrary prefabs;
        StampLibrary stamps;
        GameNames names;
        try
        {
            _vm.GameFolderPath = WorldFiles.NormalizeFolder(folder);
            string? userDataOverride = _settings.UserDataFolderFor(folder);
            var selected = await Task.Run(() => GameInstall.Open(folder, userDataOverride));
            install = selected;
            UseGameInstall(install);
            (biomes, prefabs, stamps, names) = await Task.Run(() =>
                (BiomeTable.Load(selected), PrefabLibrary.Load(selected), StampLibrary.Load(selected), GameNames.Load(selected)));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            App.LogError(ex);
            UseNoGameData($"Couldn't be read, so biomes, prefabs and stamps are unavailable: {ex.Message}", install, _vm.GameFolderPath);
            _vm.Report("Couldn't read the game folder: " + ex.Message, MessageKind.Error);
            return false;
        }
        _clipboard.Cancel();
        GameNames.Current = names; // before the lists below, which show these names
        _vm.Biomes = biomes;
        _vm.Prefabs = prefabs;
        AddTunnelPieces(readFolder: true);
        _vm.RefreshPlaced(); // Setting the library filled it before the tunnels were known.
        _townCells = null; // worked out from the old prefabs and biomes
        _prefabGameFolder = install.Root;
        _vm.Stamps = stamps;
        // Read these first: clearing the list also clears the picker's selection (#843).
        var previousStamp = _vm.SelectedStamp;
        bool fillWater = _vm.StampWater;
        _vm.StampNames.Clear();
        foreach (var name in stamps.Names) _vm.StampNames.Add(name);
        // Keep the stamp picked before only if this game folder has it too (#19).
        _vm.SelectedStamp = StampLibrary.ChooseSelection(_vm.StampNames, previousStamp);
        // Selecting a stamp sets Fill water to its default. A kept stamp keeps the user's choice.
        if (previousStamp is not null && previousStamp.Equals(_vm.SelectedStamp, StringComparison.OrdinalIgnoreCase))
            _vm.StampWater = fillWater;
        UpdateToolState();
        Map.Prefabs = prefabs;
        LoadMixer();
        RebuildGameTour();
        Map.InvalidateVisual();
        _vm.GameFolderPath = install.Root;
        _vm.GameFolderStatus = WorldStatsDisplay.GameFolderStatus(prefabs.Count, stamps.Names.Count, biomes.Biomes.Count, sw.Elapsed);
        _vm.GameFolderLoadSucceeded = true;
        _vm.GameFolderLoadNote = prefabs.Skipped == 0 ? "" :
            $"{prefabs.Skipped:N0} prefab file{(prefabs.Skipped == 1 ? "" : "s")} or folder{(prefabs.Skipped == 1 ? "" : "s")} couldn't be read and were left out.";
        if (rememberFolder || !_settings.RecentGameFolders.Any(path => GameInstall.IsValid(path) && WorldFiles.SameFolder(install.Root, path)))
            _settings.RememberGameFolder(install.Root);
        UpdateGeneratorPrefabs();
        _groupRowsLoad = InstallGroupRows(install, _vm.GeneratorPrefabs);
        await _groupRowsLoad;
        OfferPrefabSources(install.Root, prefabs);
        _settingsDialog?.RefreshGameFolders();
        return true;
    }

    private void UseGameInstall(GameInstall? install)
    {
        _gameLinkPollRequest?.Cancel();
        _install = install;
        RefreshGameLinkInstallation();
        ShowGameLinkStatus(null);
        UpdatePlayerPolling();

        ShowGameInstallDetails(install);
    }

    private void ShowGameInstallDetails(GameInstall? install)
    {
        _vm.GameVersionLabel = install is null ? "" : $"Game {install.VersionLabel}";
        _vm.GameUserDataPath = install?.UserData.Root ?? "";
        _vm.GameUserDataSource = install is null ? "" : $"({install.UserData.SourceText})";

        var notes = new List<string>();
        if (install?.UserData.HasUndeadLegacy == true)
            notes.Add(@"Undead Legacy: worlds and saves in UndeadLegacy\GeneratedWorlds and UndeadLegacy\Saves.");
        if (install?.SavedUserDataFolderWarning is { } warning) notes.Add(warning);
        _vm.GameUserDataNotes = notes;
    }

    /// <summary>Carries on without game data: the game's vanilla biome colours, no prefabs or stamps.</summary>
    private void UseNoGameData(string status, GameInstall? install = null, string folder = "")
    {
        _clipboard.Cancel();
        if (!ReferenceEquals(_install, install) || install is null) UseGameInstall(install);
        _vm.GameFolderPath = install?.Root ?? folder;
        _vm.GameFolderStatus = status;
        _vm.GameFolderLoadSucceeded = false;
        _vm.GameFolderLoadNote = "";
        GameNames.Current = GameNames.Empty;
        _vm.Biomes = BiomeTable.Vanilla;
        _vm.Prefabs = PrefabLibrary.Empty;
        _townCells = null;
        _prefabGameFolder = null;
        UpdateGeneratorPrefabs();
        _groupRowsLoad = InstallGroupRows(null, PrefabLibrary.Empty);
        _vm.Stamps = StampLibrary.Empty;
        _vm.StampNames.Clear();
        _vm.SelectedStamp = null;
        Map.Prefabs = PrefabLibrary.Empty;
        LoadMixer();
        RebuildGameTour();
        Map.InvalidateVisual();
        _settingsDialog?.RefreshGameFolders();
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
        Map.DistrictMixer = _vm.Mixer;
        _vm.Generate.Mixer = _vm.Mixer;
        _vm.Generate.RefreshWilderness();
    }

    private async void GameFolder_Click(object sender, RoutedEventArgs e) => await BrowseGameFolderAsync(this);

    internal async Task BrowseGameFolderAsync(Window owner)
    {
        if (!CanChangeGameFolder(owner, "Game Folder")) return;

        var dialog = new OpenFolderDialog
        {
            Title = "Select the 7 Days to Die game folder (the one containing Data)",
            InitialDirectory = _settings.GameFolder ?? "",
        };
        if (dialog.ShowDialog(owner) != true || !CanChangeGameFolder(owner, "Game Folder")) return;

        if (!GameInstall.IsValid(dialog.FolderName))
        {
            ThemedMessageBox.Show(owner, new("This doesn't look like the game folder", "That folder has no Data\\Config\\biomes.xml.")
                {
                    Body = "Select the 7 Days to Die folder that contains Data.",
                },
                "Game Folder", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        await ChangeGameFolderAsync(dialog.FolderName);
    }

    private void GameFolders_SubmenuOpened(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource != sender || sender is not MenuItem menu) return;
        menu.Items.Clear();
        foreach (var (path, isCurrent) in GetRecentGameFolders())
        {
            var item = new MenuItem
            {
                Header = path.Replace("_", "__"), ToolTip = path, Tag = path,
                IsCheckable = true, IsChecked = isCurrent,
            };
            item.Click += RecentGameFolder_Click;
            menu.Items.Add(item);
        }
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        var browse = new MenuItem { Header = "_Browse..." };
        browse.Click += GameFolder_Click;
        menu.Items.Add(browse);
    }

    private async void RecentGameFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string path } item)
        {
            item.IsChecked = WorldFiles.SameFolder(path, _install?.Root);
            await SelectRecentGameFolderAsync(this, path);
        }
    }

    internal IReadOnlyList<RecentGameFolder> GetRecentGameFolders() =>
        RecentGameFolder.ForDisplay(_settings.RecentGameFolders, _install?.Root);

    internal async Task SelectRecentGameFolderAsync(Window owner, string path)
    {
        if (!WorldFiles.SameFolder(path, _install?.Root) && CanChangeGameFolder(owner, "Game Folder") && GameInstall.IsValid(path))
            await ChangeGameFolderAsync(path);
    }

    private async Task ChangeGameFolderAsync(string folder, bool refreshWorld = true)
    {
        _documentController.CapturePrefabFacts();
        _settings.GameFolder = WorldFiles.NormalizeFolder(folder);
        await ReloadGameDataAsync(refreshWorld, rememberFolder: true);
    }

    internal async Task ChangeUserDataFolderAsync(Window owner)
    {
        if (!CanChangeGameFolder(owner, "User Data Folder") || _install is not { } install) return;
        var dialog = new OpenFolderDialog
        {
            Title = "Select the user data folder for this game",
            InitialDirectory = install.UserData.Root,
        };
        if (dialog.ShowDialog(owner) != true || !CanChangeGameFolder(owner, "User Data Folder")) return;
        string folder = WorldFiles.NormalizeFolder(dialog.FolderName);
        bool isDetectedFolder = WorldFiles.SameFolder(folder, install.DetectedUserData.Root);
        if (!isDetectedFolder && install.UserDataFolderWarning(folder) is { } warning &&
            ThemedMessageBox.Show(owner, warning, "User Data Folder", MessageBoxButton.YesNo, MessageBoxImage.Warning,
                ["Use this folder", "Cancel"], MessageBoxResult.No) != MessageBoxResult.Yes) return;

        _settings.SetUserDataFolder(install.Root, isDetectedFolder ? null : folder);
        await ReloadGameDataAsync();
    }

    /// <summary>
    /// Checks that no work uses the current folders. Settings covers the status bar, so it shows the reason in a box,
    /// and the status bar keeps the line of the work that runs (#988).
    /// </summary>
    private bool CanChangeGameFolder(Window owner, string title)
    {
        bool loading = !_gameDataLoad.IsCompleted;
        if (!_vm.IsBusy && !loading && !_gameLinkActionRunning && _openInGameTask.IsCompleted) return true;
        if (owner != this)
            ThemedMessageBox.Show(owner, _gameWait.FolderChangeRefusal(loading, _vm.IsBusy), title,
                MessageBoxButton.OK, MessageBoxImage.Information);
        else if (!RefuseWhileBusy())
            _vm.Status = "Wait for the current game operation to finish.";
        return false;
    }

    private async Task ReloadGameDataAsync(bool refreshWorld = true, bool rememberFolder = false)
    {
        bool wasBusy = _vm.IsBusy;
        _vm.IsBusy = true;
        try
        {
            _vm.Report("Loading game data...", MessageKind.Normal, icon: MessageIcon.Open);
            _settings.Save();
            var load = LoadGameDataAsync(rememberFolder);
            _gameDataLoad = load;
            bool loaded = await load;
            if (refreshWorld && _world is { } world)
            {
                _mountainRangeTools.Cancel();
                // Prefabs the old folder didn't have can be converted now.
                GroundLevel.Resolve(world, _vm.Prefabs);
                _documentController.CapturePrefabFacts();
                _prefabTools.Refresh();
                _townTools.Refresh();
                ShowWorld(world, keepView: true);
            }
            if (loaded && !_documentController.ClosePending)
                _vm.Report("Game data loaded.", MessageKind.Normal, icon: MessageIcon.Done);
        }
        finally
        {
            _vm.IsBusy = wasBusy;
            if (!wasBusy) _documentController.CloseIfWaiting();
        }
        if (refreshWorld && !_documentController.ClosePending && IsLoaded) await ReplanTownsAsync();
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
        if (_vm.IsLandMode) ExitLandMode();
        TourWorldChanging(creating);
        CancelOpenInGameWait("A different world was opened.");
        // The files of tunnels in a world folder can be newer than the library.
        TunnelExport.AddPieces(_vm.Prefabs, world, [], readFolder: true);
        // Prefabs saved at ground level by the game's editor get box Y, which everything here works in.
        GroundLevel.Resolve(world, _vm.Prefabs);
        // Terrain ends any old stroke while the old document is still attached.
        _tools.World = world;
        _document.Replace(world, sourcePath, recoveryPath);
        UpdateTunnels(); // ShowProject does it again with a project's own.
        ResetPlayerTracking();
        ResetPins();
        _vm.Issues.Clear();
        ResetIssueSteps();
        _fixedIssues.Clear();
        _vm.IssuesText = "Press Validate (F7) to check the world.";
        _tools.CancelRoad();
        foreach (var tool in _mapTools!) tool.SetWorld?.Invoke(world);
        // The camera reads the map renderer instead of keeping a world of its own.
        _cameraPathTools.ResetSelection();
        _vm.SelectedTool = EditorTool.Select;
        _townTools.Refresh();
        LoadMixer();
        LoadGeneratorSettings();
        _document.SetFolderSaveBaseline();
        _document.SetDirty(dirty);
        ShowWorld(world, keepView: false);
    }

    private void ShowWorld(World world, bool keepView)
    {
        _poiGroupTools.SetWorld(world);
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
        _vm.HasWorld = true;
        UpdateTitle();
        UpdateZoomText();
        UpdateToolState();
        Map.Focus();
    }

    // ---- save --------------------------------------------------------------

    private void HasWorld_CanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = _documentController.Activity.CanUseWorld;

    private void CanSave_CanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = _documentController.Activity.CanSave;

    private void CanClose_CanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = _documentController.Activity.CanClose;

    /// <summary>
    /// True (and says so) while the editor is busy: a save, export or load, a validation, a Generate stage, town
    /// planning, a heightmap import or export, a map image export or an update download. Most of these read or write
    /// the live world on another thread, so nothing may edit it until they finish.
    /// </summary>
    private bool RefuseWhileBusy()
    {
        if (!_vm.IsBusy) return false;
        _vm.Status = "Wait for the current operation to finish.";
        return true;
    }

    /// <summary>Re-checks a command's world after a wait, reporting only a refusal due to busy work.</summary>
    private bool CanResumeWorldWork(World? world, bool ownsBusyState = false)
    {
        if (!IsLoaded) return false;
        var state = _documentController.Activity.WorldWorkAfterWait(world, _world);
        if (state == WorldWorkState.Busy && ownsBusyState) return true;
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

    /// <summary>Package maps: zip worlds from GeneratedWorlds and their prefabs from LocalPrefabs as a mod. Needs no open world.</summary>
    private void Package_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (_install is null)
        {
            ThemedMessageBox.Show(this, new("Set the game folder first", "The editor needs it to find the game's prefabs and installed mods.")
                {
                    Body = "Set the game folder under Edit > Game Folder.",
                },
                "Package Maps", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var dialog = new PackageDialog(_install, _vm.Prefabs, _vm.IsModernTheme) { Owner = this };
        dialog.Packaged += (_, file) => RecordHistoryEvent($"Package: {file}");
        dialog.ShowDialog();
    }

    private void Backup_Executed(object sender, ExecutedRoutedEventArgs e) =>
        new BackupDialog(this, UserData, _vm.IsModernTheme) { Owner = this }.ShowDialog();

    internal bool IsWorldFolderOpen(string folder) =>
        WorldFiles.SameFolder(folder, _document.SourcePath) || WorldFiles.SameFolder(folder, _document.SavePath)
        || WorldFiles.SameFolder(folder, _document.ExportFolder);

    internal GameLinkRebuildPending RebuildPending => _rebuildPending;

    internal PrefabLibrary PrefabLibrary => _vm.Prefabs;

    internal Task WorldFolderRestoredAsync(string folder)
    {
        _document.WorldFolderReplaced(folder);
        return _documentController.InvalidateRecentThumbnailAsync(folder);
    }

    // ---- close -------------------------------------------------------------

    private async void CloseWorld_Executed(object sender, ExecutedRoutedEventArgs e) => await _documentController.CloseWorldAsync();

    /// <summary>Goes back to the start screen with no world open: the document is cleared, and every tool and panel with it.</summary>
    private void ClearWorld()
    {
        var closed = new WeakReference(_world?.Height.Data);
        // A pending paste holds the world.
        _clipboard.Cancel();
        _poiGroupTools.SetWorld(null);
        if (_vm.IsLandMode) ExitLandMode();
        EndTour();
        // Terrain ends any old stroke while the old document is still attached.
        _tools.World = null;
        _document.Clear();
        UpdateTunnels();
        _tools.CancelRoad();
        Map.LandOutline = null;
        ResetPlayerTracking();
        ResetPins();
        _vm.History = null;
        foreach (var tool in _mapTools!) tool.SetWorld?.Invoke(null);
        _vm.Issues.Clear();
        ResetIssueSteps();
        _fixedIssues.Clear();
        _vm.IssuesText = "Press Validate (F7) to check the world.";
        ClearWorldStatsRequest();
        _vm.WorldStats = null;
        _vm.WorldStatsStatus = "";
        _vm.WorldSizeText = "";
        _vm.CursorText = "";
        Map.Renderer = null;
        // Clear the renderer before the camera refresh reads it.
        _cameraPathTools.ResetSelection();
        _vm.Generate.Clear();
        // The planning of organic towns holds the world: the refresh stops it once their plan is gone.
        _genTools.Refresh();
        Overview.SetRenderer(null, _vm.Layers);
        _vm.HasWorld = false;
        UpdateTitle();
        UpdateToolState();
        CommandManager.InvalidateRequerySuggested();
        _vm.Status = MainViewModel.StartStatus;
        CancelOpenInGameWait("The world was closed.");
        ReleaseWorldMemorySoon(closed);
    }

    /// <summary>
    /// Gives the closed world's memory back, unless another world is open by then. It waits until the UI is idle: until
    /// then, bindings and the method that closed the world can still refer to it.
    /// </summary>
    /// <param name="closed">Refers to the closed world's heights, its largest layer.</param>
    private void ReleaseWorldMemorySoon(WeakReference closed) => Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, async () =>
    {
        try
        {
            await ClosedWorldMemory.ReleaseAsync(closed, () => _document.World is not null, TimeSpan.FromSeconds(2));
        }
        catch (Exception ex)
        {
            // The world is closed either way; the editor only uses more memory.
            App.LogError(ex);
        }
    });

    /// <summary>The editor starts again once this window has closed.</summary>
    private bool _restartWhenClosed;

    /// <summary>The theme selected in Settings. It starts when the editor restarts.</summary>
    private string _chosenTheme = AppSettings.FlatTheme;

    private static void ApplyColourMode(ColourMode mode)
    {
#pragma warning disable WPF0001
        Application.Current.ThemeMode = mode switch
        {
            ColourMode.Light => ThemeMode.Light,
            ColourMode.Dark => ThemeMode.Dark,
            _ => ThemeMode.System,
        };
#pragma warning restore WPF0001
    }

    internal void SetColourMode(ColourMode mode)
    {
        if (_settings.ColourMode == ColourModeSetting.ToText(mode)) return;
        ApplyColourMode(mode);
        RefreshThemeColours();
        _settings.ColourMode = ColourModeSetting.ToText(mode);
        _settings.Save();
    }

    private void RefreshThemeColours()
    {
        if (_vm.IsModernTheme) ModernTheme.Refresh();
        TourTip.RefreshColours(_vm.IsModernTheme);
    }

    protected override void OnClosed(EventArgs e)
    {
        _mountainRangeTools.Cancel();
        CancelOpenInGameWait("The editor closed.");
        ClearWorldStatsRequest();
        StopGameLinkPolling();
        _vm.ShowPlayer = false;
        StopIssueHotkeys();
        _gameTourTimer.Stop();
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
        if (_vm.ShowMiniMap != _initialViewSettings.ShowMiniMap) _settings.ShowMiniMap = _vm.ShowMiniMap;
        if (_vm.ShowMapCard != _initialViewSettings.ShowMapCard) _settings.ShowMapCard = _vm.ShowMapCard;
        if (_vm.ShowDeadEnds != _initialViewSettings.ShowDeadEnds) _settings.ShowDeadEnds = _vm.ShowDeadEnds;
        if (_vm.ShowTownDistricts != _initialViewSettings.ShowTownDistricts) _settings.ShowTownDistricts = _vm.ShowTownDistricts;
        if (_vm.ShowPoiTiers != _initialViewSettings.ShowPoiTiers) _settings.ShowPoiTiers = _vm.ShowPoiTiers;
        if (_vm.ShowRepeatPois != _initialViewSettings.ShowRepeatPois) _settings.ShowRepeatPois = _vm.ShowRepeatPois;
        if (_vm.PreferredSidePanelWidth != _initialViewSettings.SidePanelWidth)
            _settings.SidePanelWidth = _vm.PreferredSidePanelWidth;
        if (_vm.ShowSidePanel != _initialViewSettings.ShowSidePanel) _settings.ShowSidePanel = _vm.ShowSidePanel;
        // Each theme keeps its own side.
        if (_vm.SideBarOnRight != _initialViewSettings.SideBarOnRight)
        {
            if (_vm.IsModernTheme) _settings.SideBarOnRight = _vm.SideBarOnRight;
            else _settings.FlatSidePanelOnLeft = !_vm.SideBarOnRight;
        }
        if (_vm.ToolPanelOnRight != _initialViewSettings.ToolPanelOnRight) _settings.ToolPanelOnRight = _vm.ToolPanelOnRight;
        if (_vm.MapCardCollapsed != _initialViewSettings.MapCardCollapsed) _settings.MapCardCollapsed = _vm.MapCardCollapsed;
        if (_vm.ShowMessages != _initialViewSettings.ShowMessages) _settings.ShowMessages = _vm.ShowMessages;
        if (_vm.MessagesHeight != _initialViewSettings.MessagesHeight) _settings.MessagesHeight = _vm.MessagesHeight;
        SaveWindowPlacement();
        _settings.Save();
    }

    // ---- heightmap import/export -------------------------------------------

    private async void ImportHeightmap_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (RefuseWhileBusy() || _world is not { } world) return;
        var dialog = new OpenFileDialog { Title = "Import Heightmap", Filter = "Heightmaps (*.png;*.raw)|*.png;*.raw" };
        if (dialog.ShowDialog(this) != true || !CanResumeWorldWork(world)) return;

        string path = dialog.FileName;
        int size = world.Size;
        var gen = _projectSettings.Generator;
        if (gen is { KeepAreas.Count: > 0 } && ThemedMessageBox.Show(this, GenerateSettingsText.ImportOverKeepAreasQuestion(world.Name), "Import Heightmap",
                MessageBoxButton.OKCancel, MessageBoxImage.Warning, ["Import Heightmap", "Cancel"], defaultResult: MessageBoxResult.Cancel,
                dismissResult: MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        if (!CanResumeWorldWork(world)) return;
        var prefabs = _vm.GeneratorPrefabs;
        var bridges = _projectSettings.Bridges;
        var panel = _vm.Generate;
        bool reading = true;
        _vm.IsBusy = true;
        try
        {
            _vm.Report("Reading the heightmap...", MessageKind.Progress);
            var progress = new Progress<double>(f =>
            {
                // Progress posts to the dispatcher and can arrive after the read has finished.
                if (reading) _vm.Report($"Reading the heightmap... {f:P0}", MessageKind.Progress);
            });
            var imported = await Task.Run(() => HeightmapFile.Import(path, size, progress));
            reading = false;
            // The window was asked to close during the read: don't change a world that is on its way out.
            if (!CanResumeWorldWork(world, ownsBusyState: true))
            {
                _vm.Status = "Heightmap import stopped; nothing was changed.";
                return;
            }

            // The import takes the features out of the world and clears the Features mark (#704).
            int featuresOut = gen is null ? 0 : StagePlacementCounts.DrawnFeatureStamps(gen.PlacedFeatures);
            bool featuresRan = gen is not null && GeneratorPlan.IsComplete(gen, GeneratorStage.Features);
            bool townsRan = gen is not null && GeneratorPlan.Mark(gen, GeneratorStage.TownSites) != StageMark.NotRun;
            bool spawnsRan = gen is not null && GeneratorPlan.IsComplete(gen, GeneratorStage.Spawns);
            // Generate's settings controls use IsRunning, including the seeds captured for undo.
            panel.IsRunning = true;
            _vm.Report("Applying the heightmap...", MessageKind.Progress);
            // Restore the card text after undo restores the generator's completion marks.
            if (await HeightmapFile.ApplyImportedAsync(_edits, world, imported, gen, prefabs, bridges,
                    prepare: gen is null ? null : session => GeneratorUndoState.TouchPanel(session, panel), _projectSettings.Tunnels) is not { } result)
                return;
            _vm.Generate.RefreshFeatures();
            if (featuresOut > 0)
                SetStageStatus(GeneratorStage.Features, $"{featuresOut} feature stamp{(featuresOut == 1 ? " was" : "s were")} taken out for the imported ground; Generate presses them in again.");
            else if (featuresRan)
                SetStageStatus(GeneratorStage.Features, "Not run on the imported ground yet.");
            if (result.TownsTakenDown + result.GroupsTakenDown > 0)
                SetStageStatus(GeneratorStage.TownSites, $"{GenerateSettingsText.TownsDown(result.TownsTakenDown, result.GroupsTakenDown, "taken down")} for the imported ground. Generate builds them again.");
            else if (townsRan)
                SetStageStatus(GeneratorStage.TownSites, "Not run on the imported ground yet.");
            if (result.SpawnsRemoved > 0)
                SetStageStatus(GeneratorStage.Spawns, $"{result.SpawnsRemoved} spawn point{(result.SpawnsRemoved == 1 ? " was" : "s were")} taken out for the imported ground. Generate places them again.");
            else if (spawnsRan)
                SetStageStatus(GeneratorStage.Spawns, "Not run on the imported ground yet.");
            _vm.Generate.RefreshDone();
            PostStageNotes();
            Map.InvalidateRegion(new GridRect(0, 0, world.Size, world.Size));
            _prefabTools.Refresh();
            _townTools.Refresh();
            if (gen is null)
                _genTools.Refresh();
            string fileName = Path.GetFileName(path);
            string tunnelsDown = result.TunnelsTakenDown == 0 ? "" : "." + TunnelText.TakenDown(result.TunnelsTakenDown);
            _vm.Report("Imported " + fileName + tunnelsDown, MessageKind.Normal, icon: MessageIcon.Done, names: [fileName]);
        }
        catch (Exception ex) when (IsBadInput(ex) || ex is OutOfMemoryException)
        {
            reading = false;
            _vm.Report("Heightmap import failed", MessageKind.Error);
            ThemedMessageBox.Show(this, new("Couldn't import the heightmap", "There was a problem with ", Path.GetFileName(path), ".")
            {
                Box = ex.Message,
            }, "Import Heightmap", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        finally
        {
            reading = false;
            panel.IsRunning = false;
            _vm.IsBusy = false;
        }

        // Planning is skipped while the editor is busy, so it starts only now.
        if (gen is not null) _ = ReplanTownsAsync();
    }

    private async void ExportHeightmap_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (RefuseWhileBusy() || _world is not { } world) return;
        var dialog = new SaveFileDialog
        {
            Title = "Export Heightmap",
            Filter = "16-bit PNG (*.png)|*.png|Game RAW (*.raw)|*.raw",
            FileName = world.Name + "_height",
        };
        if (dialog.ShowDialog(this) != true || !CanResumeWorldWork(world)) return;

        string path = dialog.FileName;
        var height = world.Height;
        bool exporting = true;
        _vm.IsBusy = true;
        try
        {
            _vm.Report("Exporting the heightmap...", MessageKind.Progress);
            var progress = new Progress<double>(f =>
            {
                if (exporting) _vm.Report($"Exporting the heightmap... {f:P0}", MessageKind.Progress);
            });
            await Task.Run(() => HeightmapFile.Export(height, path, progress));
            exporting = false;
            string fileName = Path.GetFileName(path);
            _vm.Report("Exported " + fileName, MessageKind.Normal, icon: MessageIcon.Done, names: [fileName]);
        }
        catch (Exception ex) when (IsWriteError(ex) || ex is OutOfMemoryException)
        {
            exporting = false;
            _vm.Report("Heightmap export failed", MessageKind.Error);
            ThemedMessageBox.Show(this, new("Couldn't export the heightmap", "There was a problem with ", Path.GetFileName(path), ".")
            {
                Box = ex.Message,
            }, "Export Heightmap", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            exporting = false;
            _vm.IsBusy = false;
        }
    }

    /// <summary>
    /// Saves the whole world as a PNG. The starting choice uses the map view's layers, POIs and world grid.
    /// The picture is drawn off the UI thread while edits are held off.
    /// </summary>
    private async void ExportMapImage_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (_world is not { } world || RefuseWhileBusy()) return;
        var dialog = new MapImageDialog(world.Size, _vm.Layers, _vm.ShowPrefabs, _vm.ShowWorldGrid, _vm.IsModernTheme) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Options is not { } options) return;
        var save = new SaveFileDialog
        {
            Title = "Export Map Image",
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
            var (prefabs, tunnels) = (_vm.Prefabs, _vm.Tunnels);
            await Task.Run(() => new MapImage(world, biomes, prefabs, options, tunnels).WritePng(path, progress));
            RecordHistoryEvent($"Export Map Image: {Path.GetFileName(path)}");
            string fileName = Path.GetFileName(path);
            _vm.Report($"Exported {fileName} in {sw.Elapsed.TotalSeconds:0.0} s", MessageKind.Normal,
                icon: MessageIcon.Done, names: [fileName]);
        }
        catch (Exception ex) when (IsWriteError(ex) || ex is OutOfMemoryException)
        {
            _vm.Report("Map image export failed", MessageKind.Error);
            ThemedMessageBox.Show(this, new("Couldn't export the map image", "There was a problem with ", Path.GetFileName(path), ".")
            {
                Box = ex.Message,
            }, "Export Map Image", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _vm.IsBusy = false;
        }
    }

    // ---- panels and help -----------------------------------------------------

    private void LayersPopup_Closed(object? sender, EventArgs e) => LayersButton.IsChecked = false;

    private void ShowPrefabBrowser_Click(object sender, RoutedEventArgs e)
    {
        _vm.SidePanelTab = MainViewModel.PrefabsTab;
        _vm.ShowSidePanel = true;
    }

    /// <summary>The Modern status bar's error and warning counts open the Issues view.</summary>
    private void IssueCounter_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.IsLandMode) return;
        StepThroughList.SelectedValue = TourList.Issues;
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

    /// <summary>Puts the side panel (the Modern theme's side bar) on its chosen side, outside the tool panel.</summary>
    private void PlaceSideBar()
    {
        bool right = _vm.SideBarOnRight;
        var side = right ? System.Windows.Controls.Dock.Right : System.Windows.Controls.Dock.Left;
        // RootDock holds the side panel before the tool panel, so on either side it is the outer one.
        System.Windows.Controls.DockPanel.SetDock(SidePanel, side);
        // The Flat theme's tabs stay on top.
        if (_vm.IsModernTheme) SideTabs.TabStripPlacement = side;
        SidePanelEdge.HorizontalAlignment = right ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        SidePanelEdge.Visibility = _vm.SidePanelVisible ? Visibility.Visible : Visibility.Collapsed;
        double line = _vm.SidePanelVisible ? 1 : 0;
        SidePanel.BorderThickness = right ? new Thickness(line, 0, 0, 0) : new Thickness(0, 0, line, 0);
        // On the left, the resize edge is at the panel's right: keep the close button and the Land controls clear of it.
        SidePanelClose.Margin = new Thickness(0, 4, right ? 4 : 8, 0);
        LandPanel.Margin = new Thickness(0, 0, right ? 0 : SidePanelEdge.Width, 0);
    }

    /// <summary>Dragging the inner edge towards the map widens the panel from its shown width.</summary>
    private void SidePanelEdge_DragDelta(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        double change = _vm.SideBarOnRight ? -e.HorizontalChange : e.HorizontalChange;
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

    private void About_Click(object sender, RoutedEventArgs e) =>
        new AboutDialog(_vm.IsModernTheme) { Owner = this }.ShowDialog();


    // ---- tools and view ----------------------------------------------------

    private void Vm_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.IsLandMode):
                _cameraPathTools?.ResetSelection();
                if (_vm.IsLandMode) _poiGroupTools.Cancel();
                break;
            case nameof(MainViewModel.IsBusy):
                _cameraPathTools?.ResetSelection();
                _vm.Generate.EditorBusy = _vm.IsBusy;
                if (_vm.IsBusy)
                {
                    _clipboard.Cancel();
                    _mountainRangeTools.Cancel(showStatus: true);
                }
                UpdateWorldStatsWhileBusy();
                // Commands that check IsBusy are not re-queried by WPF on their own.
                CommandManager.InvalidateRequerySuggested();
                UpdateIssueStepControls();
                CloseIfWaiting();
                break;
            case nameof(MainViewModel.GameLinkConnected):
            case nameof(MainViewModel.GameLinkPlayerReady):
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
            case nameof(MainViewModel.ToolPanelOnRight):
                if (_vm.IsWorldMode) Map.PreservePositionOnNextLayout();
                break;
            case nameof(MainViewModel.TownWarning):
                AnnounceTownWarning();
                break;
            case nameof(MainViewModel.MountainRangeRoadWarning):
                AnnounceMountainRangeRoadWarning();
                break;
            case nameof(MainViewModel.MountainRangeTunnelNote):
                AnnounceMountainRangeTunnelNote();
                break;
            case nameof(MainViewModel.SelectedTool):
                _mountainRangeTools.Cancel(showStatus: true);
                _tools.EndStroke();
                _prefabTools.FinishDrag();
                _clipboard.Cancel();
                // The tool panel comes and goes with the tool: the map stays where it is (#776).
                if (_vm.IsWorldMode) Map.PreservePositionOnNextLayout();
                if (_vm.SelectedTool == EditorTool.Prefab)
                {
                    _vm.SidePanelTab = MainViewModel.PrefabsTab;
                    _vm.ShowSidePanel = true;
                }
                if (!_vm.IsRoadTool) _tools.CancelRoad();
                if (!_vm.IsBridgeTool) _bridgeTools.Reset();
                else _bridgeTools.Refresh();
                if (!_vm.IsRulerTool) _ruler.Cancel();
                _cameraPathTools.ResetSelection();
                if (!_vm.IsSpawnTool) Map.SpawnGhost = null;
                // The trader starts facing north, as a new pick in the browser does.
                if (_vm.IsTraderTool && _vm.SelectedTrader is { } trader) _vm.PrefabRotation = trader.RotationToFaceNorth & 3;
                _prefabTools.Refresh();
                _multiSelect.Refresh();
                _townTools.Refresh();
                _genTools.Refresh();
                _roadPlanTools.Refresh();
                _keepAreaTools.Refresh();
                UpdateToolState();
                break;
            case nameof(MainViewModel.SidePanelTab) or nameof(MainViewModel.ShowSidePanel):
                _genTools.Refresh();
                _keepAreaTools.Refresh();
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
            case nameof(MainViewModel.RoadEraserSize):
            case nameof(MainViewModel.StampSize):
            case nameof(MainViewModel.StampRotation):
            case nameof(MainViewModel.SelectedStamp):
            case nameof(MainViewModel.BrushShape):
            case nameof(MainViewModel.BrushRotation):
                UpdateToolState();
                break;
        }
    }

    /// <summary>Whether the Road tool's outline is its eraser's (#774), as the last tool update drew it.</summary>
    private bool _showRoadEraser;

    /// <summary>While Shift is held, or an erasing stroke runs, the Road tool's outline is the eraser and not the road's width.</summary>
    private void UpdateRoadEraser()
    {
        if (_vm.IsRoadTool && _showRoadEraser != RoadEraserActive) UpdateToolState();
    }

    private bool RoadEraserActive => _tools.IsStroking || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);

    private void UpdateToolState()
    {
        _showRoadEraser = _vm.IsRoadTool && RoadEraserActive;
        _vm.SelectionSizeText = _vm.HasSize ? _vm.SizeText : "";
        Map.ToolActive = _vm.IsLandMode || _vm.SelectedTool != EditorTool.Select;
        // With Select, a left press goes to the tool when a paste is pending or an item can be grabbed.
        Map.GrabTest = _vm.IsSelectTool ? at => _clipboard.IsPasting || _prefabTools.CanGrab(at) || _prefabTools.TakesPress(at) || _roadPlanTools.CanGrab(at) : null;
        Map.ShowLots = _vm.IsPrefabTool;
        Map.RoadSnapper = _vm.IsRoadTool ? _tools.SnapCursor : null;
        if (!_vm.IsPrefabTool) Map.HoverPrefab = null;
        Map.BrushCursor = _vm.SelectedTool switch
        {
            EditorTool.Select or EditorTool.MultiSelect or EditorTool.Water or EditorTool.Prefab or EditorTool.Trader or EditorTool.Spawn or EditorTool.Town or EditorTool.Bridge
                or EditorTool.GenerateArea or EditorTool.Features or EditorTool.RoadPlan or EditorTool.Ruler or EditorTool.MountainRange or EditorTool.CameraPath or EditorTool.KeepArea => null,
            EditorTool.Road => _showRoadEraser
                ? new BrushCursor(_vm.RoadEraserSize, _vm.IsSquareBrush, _vm.BrushRotation) : new BrushCursor(_vm.RoadWidth),
            EditorTool.Stamp => new BrushCursor(_vm.StampSize, Square: true, _vm.StampRotation,
                _vm.SelectedStamp is { } stamp ? StampPicture.Get(_vm.Stamps, stamp, UpdateToolState) : null),
            _ => new BrushCursor(_vm.BrushRadius * 2, _vm.IsSquareBrush, _vm.BrushRotation),
        };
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
        // Game Link items show only while the game replies, and work only once the player is in a world (#560).
        // Copy teleport command always shows.
        bool gameLink = _vm.GameLinkConnected;
        bool canAct = _vm.GameLinkPlayerReady && !_gameLinkActionRunning;

        if (gameLink)
        {
            var teleportHere = new MenuItem { Header = "Teleport Here", IsEnabled = canAct };
            teleportHere.Click += async (_, _) => await RunGameLinkActionAsync(world, target.X, target.Z);
            menu.Items.Add(teleportHere);
        }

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

        if (gameLink && GameLinkWorld.WaypointAt(world, target.X, target.Z, _vm.Prefabs) is { } waypoint)
        {
            var addWaypoint = new MenuItem { Header = new TextBlock { Text = $"Add Waypoint: {waypoint.Name}" }, IsEnabled = canAct };
            addWaypoint.Click += async (_, _) =>
                await RunGameLinkActionAsync(world, waypoint.X, waypoint.Z, waypointPrefab: waypoint.Name);
            menu.Items.Add(addWaypoint);
        }

        if (_vm.GameLinkInstalled && gameLink)
        {
            var poi = GameLinkWorld.PoiAt(world, target.X, target.Z, _vm.Prefabs);
            var picture = new MenuItem
            {
                Header = new TextBlock { Text = poi is null ? "Take Picture" : $"Take Picture: {poi.Name}" },
                IsEnabled = canAct,
            };
            picture.Click += async (_, _) => await TakeGameLinkPicturesAsync(world,
                [poi is not null ? PictureOfPrefab(world, poi) : new("spot", GameLinkPicture.ForSpot(world, target.X, target.Z))],
                batch: false);
            menu.Items.Add(picture);

            // A box also selects loose parts, such as billboards. They don't each need a picture.
            var selected = _multiSelect.SelectedPrefabs
                .Where(p => p.Group is not null || _vm.Prefabs.Find(p.Name) is not { IsPart: true }).ToArray();
            if (_vm.IsMultiSelectTool && selected.Length > 0)
            {
                var selectionPictures = new MenuItem { Header = "Take pictures of selection", IsEnabled = canAct };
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
        UpdateRoadEraser();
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
        var info = WorldQuery.At(world, x, z, _vm.Biomes, _vm.Prefabs, _vm.Tunnels);
        _vm.CursorText = info is null ? "" : MainViewModel.FormatPoint(info);
        Map.HoverPrefab = _vm.ShowPrefabs && (_vm.SelectedTool == EditorTool.Select ||
            _vm.IsPrefabTool && _vm.PlacingPrefab is null && _vm.SelectedGroup is null)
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
    private void MountainRangeReroll_Click(object sender, RoutedEventArgs e) => WithMapFocus(_mountainRangeTools.Reroll);
    private void MountainRangeBuild_Click(object sender, RoutedEventArgs e) => WithMapFocus(() => BuildMountainRange());
    private void MountainRangeCancel_Click(object sender, RoutedEventArgs e) => WithMapFocus(() => CancelMountainRange());

    /// <summary>Enter and the Build button. A bad number in the Seed box builds nothing: the range would get the last good seed.</summary>
    private bool BuildMountainRange()
    {
        if (!Validation.GetHasError(MountainRangeSeedBox)) return _mountainRangeTools.Accept();
        _vm.Status = "Enter a whole number from -2147483648 to 2147483647 for Seed.";
        return true;
    }

    /// <summary>Esc and the Cancel button.</summary>
    private bool CancelMountainRange() => _mountainRangeTools.Cancel(showStatus: true);

    private void TraderRandom_Click(object sender, RoutedEventArgs e) => WithMapFocus(_vm.PickRandomTrader);
    private void TownBuild_Click(object sender, RoutedEventArgs e) => WithMapFocus(() => _townTools.Accept());
    private void TownCancel_Click(object sender, RoutedEventArgs e) => WithMapFocus(() => _townTools.Cancel());

    private void BridgeBuild_Click(object sender, RoutedEventArgs e) => WithMapFocus(() => _bridgeTools.Build());
    private void BridgeCancel_Click(object sender, RoutedEventArgs e) => WithMapFocus(() => _bridgeTools.Cancel());
    private void BridgeDelete_Click(object sender, RoutedEventArgs e) => WithMapFocus(() => _bridgeTools.DeleteSelected());
    private void BridgeRebuildAll_Click(object sender, RoutedEventArgs e)
    {
        if (RefuseWhileBusy() || _world is not { } world) return;
        int count = _projectSettings.Bridges.Count;
        if (count == 0) return;
        // It changes every bridge at once, so it asks first (#776). Cancel has the focus: a held Enter can't rebuild.
        var answer = ThemedMessageBox.Show(this, ToolCardText.RebuildQuestion(count, _vm.Generate.Settings.RoadPlan is not null), "Rebuild All Bridges",
            MessageBoxButton.OKCancel, MessageBoxImage.Warning, ["Rebuild all", "Cancel"], defaultResult: MessageBoxResult.Cancel);
        // The dialog lets the window run on: the world may have changed, or work may have started.
        if (answer == MessageBoxResult.OK && ReferenceEquals(world, _world) && !RefuseWhileBusy()) _bridgeTools.RebuildAll();
        Map.Focus();
    }

    /// <summary>Cancel has the focus: a held Enter can't delete the tunnel.</summary>
    private bool? AskDeleteTunnel(TunnelOpenProblem? problem)
    {
        var answer = ThemedMessageBox.Show(this, TunnelText.DeleteQuestion(problem), TunnelText.DeleteCaption,
            problem is null ? MessageBoxButton.YesNoCancel : MessageBoxButton.OKCancel, MessageBoxImage.Warning,
            problem is null ? [TunnelText.OpenCutting, TunnelText.SolidGround, "Cancel"] : [TunnelText.SolidGround, "Cancel"],
            defaultResult: MessageBoxResult.Cancel);
        Map.Focus();
        return answer == MessageBoxResult.Cancel || RefuseWhileBusy() ? null : answer == MessageBoxResult.Yes;
    }

    /// <summary>Screen readers read Town's warning when it changes.</summary>
    private void AnnounceTownWarning() => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
    {
        if (_vm.HasTownWarning)
            UIElementAutomationPeer.CreatePeerForElement(TownWarningText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    });

    private void AnnounceMountainRangeRoadWarning() => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
    {
        if (_vm.HasMountainRangeRoadWarning)
            UIElementAutomationPeer.CreatePeerForElement(MountainRangeRoadWarningText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    });

    private void AnnounceMountainRangeTunnelNote() => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
    {
        if (_vm.HasMountainRangeTunnelNote)
            UIElementAutomationPeer.CreatePeerForElement(MountainRangeTunnelNoteText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    });

    /// <summary>Enter in the deck height box applies it and hands the keyboard back to the map.</summary>
    private void BridgeDeck_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        (sender as TextBox)?.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        WithMapFocus(() => { });
        e.Handled = true;
    }

    /// <summary>A click on Cancel or Delete drops a typed height, before the box loses the focus and applies it.</summary>
    private void BridgeDeck_Discard(object sender, MouseButtonEventArgs e) =>
        BridgeDeckBox.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();

    /// <summary>An empty box or a bad number goes back to the deck's height, once the binding has taken a good one.</summary>
    private void BridgeDeck_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) =>
        Dispatcher.BeginInvoke(() =>
        {
            if (!BridgeDeckBox.IsKeyboardFocused) BridgeDeckBox.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
        });

    private void Ungroup_Click(object sender, RoutedEventArgs e) => WithMapFocus(_prefabTools.Ungroup);
    private void RemoveMissing_Click(object sender, RoutedEventArgs e) => WithMapFocus(_prefabTools.RemoveMissing);

    // The short list of missing prefabs scrolls inside the card, and hands the wheel on at its ends.
    private void MissingPieces_PreviewMouseWheel(object sender, MouseWheelEventArgs e) =>
        DialogAppearance.ScrollOuterAtBoundary((ScrollViewer)sender, PrefabCardScroll, e);

    private void ReplaceMissing_Click(object sender, RoutedEventArgs e) => WithMapFocus(() =>
    {
        if (_prefabTools.MissingRows() is not var (group, rows)) return;
        var world = _world;
        var dialog = new ReplaceMissingDialog(group.Name, rows, _vm.IsModernTheme) { Owner = this };
        if (dialog.ShowDialog() == true && CanResumeWorldWork(world)) _prefabTools.ReplaceMissing(group, dialog.Picked);
    });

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
        var paths = RecentList.Display(_settings.RecentFiles, _settings.PinnedFiles, AppSettings.MaxRecentFiles);
        int pinnedCount = _settings.PinnedFiles.Count;
        for (int i = 0; i < paths.Count; i++)
        {
            if (i > 0 && i == pinnedCount) RecentMenu.Items.Add(new Separator());
            string path = paths[i];
            bool isProject = RecentWorld.IsProject(path);
            string name = isProject ? Path.GetFileNameWithoutExtension(path) : Path.GetFileName(path.TrimEnd('\\', '/')) + " (world folder)";
            // Underscores in names are doubled so they aren't taken as access keys.
            string accessKey = i < 9 ? $"_{i + 1} " : "";
            var item = new MenuItem { Header = accessKey + name.Replace("_", "__"), ToolTip = path, Tag = path };
            if (i < pinnedCount)
            {
                var pin = new TextBlock
                {
                    Text = "\uE718",
                    FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                    FontSize = 12,
                };
                pin.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
                item.Icon = pin;
            }
            item.Click += RecentItem_Click;
            RecentMenu.Items.Add(item);
        }
        if (RecentMenu.Items.Count > 0)
        {
            RecentMenu.Items.Add(new Separator());
            var clear = new MenuItem
            {
                Header = pinnedCount > 0 ? "_Clear Unpinned Items" : "_Clear Recent List",
                IsEnabled = paths.Count > pinnedCount,
            };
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
        if (sender is FrameworkElement { Tag: string path }) await _documentController.OpenRecentAsync(path);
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
