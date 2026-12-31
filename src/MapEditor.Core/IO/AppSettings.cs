using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;
using MapEditor.Core.Generate;

namespace MapEditor.Core.IO;

/// <summary>Per-user settings, stored as JSON in the file given to <see cref="Load"/>.</summary>
public sealed class AppSettings
{
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };
    private static readonly TimeSpan LockTimeout = TimeSpan.FromMilliseconds(500);

    // Set by Load only. There is no default path, so an instance made another way can't write over the user's file.
    private string? _filePath;
    private Action<Exception>? _logError;
    private Action<string>? _logNote;

    private JsonObject? _baseline;
    private bool _offerStarterPresets;
    private bool _migrateRecentFiles;
    private bool _hasRecentFiles;
    private List<string> _recentFiles = [];
    private readonly HashSet<string> _openedRecentFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _removedRecentFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _openedGameFolders = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _removedGameFolders = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Settings written by later versions that this version does not use.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? UnknownSettings { get; set; }

    public string? GameFolder { get; set; }
    public List<string> RecentGameFolders { get; set; } = [];
    public Dictionary<string, string> UserDataFolders { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, PrefabSources> PrefabSourcesByGameFolder { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public void RememberGameFolder(string folder)
    {
        folder = WorldFiles.NormalizeFolder(folder);
        _openedGameFolders.Add(folder);
        // Folders no longer on this PC are dropped here and from the merged file too.
        _removedGameFolders.UnionWith(RecentGameFolders.Where(path => !GameInstall.IsValid(path)));
        RecentGameFolders = [folder, .. RecentGameFolders.Where(path => GameInstall.IsValid(path)
            && !WorldFiles.SameFolder(folder, path)).Take(SettingsMerge.MaxRecentGameFolders - 1)];
        Save();
    }

    public string? UserDataFolderFor(string gameFolder)
    {
        string key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(gameFolder));
        return UserDataFolders.FirstOrDefault(pair =>
            StringComparer.OrdinalIgnoreCase.Equals(Path.TrimEndingDirectorySeparator(pair.Key), key)).Value;
    }

    public void SetUserDataFolder(string gameFolder, string? userDataFolder)
    {
        string key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(gameFolder));
        var folders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, folder) in UserDataFolders)
            folders.TryAdd(Path.TrimEndingDirectorySeparator(path), folder);
        UserDataFolders = folders;
        if (userDataFolder is null) UserDataFolders.Remove(key);
        else UserDataFolders[key] = userDataFolder;
    }
    public string? LastWorldFolder { get; set; }

    /// <summary>Where File > Back Up World puts its zips; null for the default.</summary>
    public string? WorldBackupFolder { get; set; }
    public NewWorldPreferences? NewWorld { get; set; }
    public AfterExportAction? AfterExport { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? OpenInGameAfterExport { get; set; }
    public bool Autosave { get; set; } = true;

    /// <summary>Whether a playtest export moves the player to the centre of the map view (#696).</summary>
    public bool TeleportAfterExport { get; set; } = true;

    /// <summary>Whether Show player turns on when the game has the open world (#696).</summary>
    public bool ShowPlayerOnConnect { get; set; }

    /// <summary>Whether "editor" in the game brings the editor to the front instead of only flashing it (#696).</summary>
    public bool EditorToFrontOnShow { get; set; }

    /// <summary>The save backups that stay after a rebuild or a new playtest save, 1 to 10 (#777).</summary>
    public int SaveBackupsToKeep { get; set; } = 3;

    /// <summary>Whether Game Link keeps enemies from hurting the player during a camera flight (#777).</summary>
    public bool ProtectPlayerInFlight { get; set; }

    /// <summary>Whether the new-world guided tour offer was dismissed for future worlds.</summary>
    public bool TourOfferDismissed { get; set; }

    /// <summary>The side panel's width (DIPs); 0 for the default.</summary>
    public double SidePanelWidth { get; set; }

    /// <summary>Whether the side panel was open when the editor last closed. Shown on a first run.</summary>
    public bool ShowSidePanel { get; set; } = true;

    /// <summary>In the Modern theme, whether the side bar is on the right of the map.</summary>
    public bool SideBarOnRight { get; set; }

    /// <summary>In the Flat theme, whether the side panel is on the left of the map (#698). Off keeps it on the right.</summary>
    public bool FlatSidePanelOnLeft { get; set; }

    /// <summary>Whether the tool panel is on the right of the map (#773).</summary>
    public bool ToolPanelOnRight { get; set; }

    /// <summary>Whether the map card shows only its header and facts (#911).</summary>
    public bool MapCardCollapsed { get; set; }

    /// <summary>Whether View > Mini Map is on.</summary>
    public bool ShowMiniMap { get; set; } = true;

    /// <summary>Whether View > Map Card is on (#920).</summary>
    public bool ShowMapCard { get; set; } = true;

    /// <summary>Whether the Dead ends layer is on.</summary>
    public bool ShowDeadEnds { get; set; }

    /// <summary>Whether the Town districts layer is on (#581).</summary>
    public bool ShowTownDistricts { get; set; }

    /// <summary>Whether the POI tiers layer is on (#652).</summary>
    public bool ShowPoiTiers { get; set; }

    /// <summary>Whether the Repeat POIs layer is on (#1055).</summary>
    public bool ShowRepeatPois { get; set; }

    /// <summary>Whether the Messages panel was open when the editor last closed (#225).</summary>
    public bool ShowMessages { get; set; }

    /// <summary>The Messages panel's height (DIPs); 0 for the default.</summary>
    public double MessagesHeight { get; set; }

    /// <summary>Projects (.7dmap) and world folders opened or saved lately, newest first.</summary>
    public List<string> RecentFiles
    {
        get => _recentFiles;
        set
        {
            _recentFiles = value;
            _hasRecentFiles = true;
        }
    }

    /// <summary>Projects and world folders kept at the top of Recent, in the order they were pinned.</summary>
    public List<string> PinnedFiles { get; set; } = [];

    public const int MaxRecentFiles = 10;
    public event EventHandler? RecentFilesChanged;

    /// <summary>Prefab names starred in the browser, kept by name so they carry across worlds and game updates.</summary>
    public List<string> FavouritePrefabs { get; set; } = [];

    /// <summary>Puts a project or world folder at the top of <see cref="RecentFiles"/>.</summary>
    public void AddRecent(string path)
    {
        path = Path.GetFullPath(path);
        _removedRecentFiles.Remove(path);
        _openedRecentFiles.Add(path);
        RecentFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        RecentFiles.Insert(0, path);
        if (RecentFiles.Count > MaxRecentFiles) RecentFiles.RemoveRange(MaxRecentFiles, RecentFiles.Count - MaxRecentFiles);
        RecentFilesChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool IsPinned(string path) => PinnedFiles.Contains(path, StringComparer.OrdinalIgnoreCase);

    public void PinRecent(string path)
    {
        if (IsPinned(path)) return;
        PinnedFiles.Add(path);
        RecentFilesChanged?.Invoke(this, EventArgs.Empty);
    }

    public void UnpinRecent(string path)
    {
        if (PinnedFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)) > 0)
            AddRecent(path);
    }

    /// <summary>Removes a recent entry and its pin, even if the entry has fallen off the recent list.</summary>
    public void RemoveRecent(string path)
    {
        int unpinned = PinnedFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        if (RecentFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)) > 0 || unpinned > 0)
        {
            _removedRecentFiles.Add(path);
            RecentFilesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Clears the unpinned paths this window knows about.</summary>
    public void ClearRecent()
    {
        _removedRecentFiles.UnionWith(RecentFiles.Where(path => !IsPinned(path)));
        if (RecentFiles.RemoveAll(path => !IsPinned(path)) > 0)
            RecentFilesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The interface theme: "Flat" or "Modern". Text, so a value this version doesn't know can't reset the other settings.</summary>
    public string Theme { get; set; } = FlatTheme;

    /// <summary>The language of the editor: "System" for the Windows language, or a culture name. Text, so a language this version doesn't have stays in the file.</summary>
    public string Language { get; set; } = Localization.LanguageOptions.System;

    /// <summary>The colour mode: "System", "Light" or "Dark". Text, so a value this version doesn't know can't reset the other settings.</summary>
    public string ColourMode { get; set; } = "System";

    public const string FlatTheme = "Flat", ModernTheme = "Modern";

    /// <summary>
    /// Whether this run uses the Modern theme. The GNOSTIC_THEME environment variable overrides the saved setting for
    /// one run, for testing.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool UsesModernTheme =>
        string.Equals(Environment.GetEnvironmentVariable("GNOSTIC_THEME") ?? Theme, ModernTheme, StringComparison.OrdinalIgnoreCase);

    /// <summary>Generator presets saved from the Generate panel ("Game defaults" isn't stored).</summary>
    public List<MapEditor.Core.Generate.GeneratorPreset> GeneratorPresets { get; set; } = [];

    /// <summary>Town presets saved from the Town sites card.</summary>
    public List<TownPreset> TownPresets { get; set; } = [];

    /// <summary>Names of the starter town presets already offered, so a deleted starter doesn't come back.</summary>
    public List<string> OfferedTownPresets { get; set; } = [];

    /// <summary>Checks for updates when the editor starts.</summary>
    public bool CheckForUpdatesAtStart { get; set; } = true;

    /// <summary>Whether a quick tip shows when the editor starts on the start screen (#857).</summary>
    public bool ShowTipsAtStart { get; set; } = true;

    /// <summary>The index of the quick tip to show next. A list that got shorter starts over (#857).</summary>
    public int NextTip { get; set; }

    /// <summary>The last edition of the What's new cards that has shown; 0 before the first (#782).</summary>
    public int WhatsNewSeen { get; set; }

    /// <summary>Overrides the release feed for update checks (see Updates).</summary>
    public string? UpdateUrl { get; set; }

    /// <summary>The main window's last size (DIPs) and whether it was maximized.</summary>
    public double WindowWidth { get; set; }
    public double WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }

    /// <summary>The main window's normal position in desktop pixels; null before a position has been saved.</summary>
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }

    /// <summary>
    /// Reads the settings. A value that can't be read uses its default and the others are kept (#246); each reset is
    /// given to <paramref name="logNote"/>, with a copy of the file as it was.
    /// </summary>
    /// <param name="filePath">The settings file, which <see cref="Save()"/> writes too. It need not exist yet.</param>
    /// <param name="logError">Gets each error that <see cref="Load"/> or <see cref="Save()"/> doesn't throw.</param>
    /// <param name="logNote">Gets a line for each value that was reset.</param>
    /// <param name="findGameFolders">Finds game installs when the saved folder is missing or not valid; null for
    /// <see cref="GameInstall.FindCandidates"/>.</param>
    public static AppSettings Load(string filePath, Action<Exception> logError, Action<string> logNote,
        Func<IEnumerable<string>>? findGameFolders = null)
    {
        filePath = Path.GetFullPath(filePath);
        AppSettings settings;
        var notes = new List<string>();
        try
        {
            settings = TolerantJson.ReadFile<AppSettings>(filePath, notes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logError(ex);
            settings = new AppSettings();
        }
        foreach (string note in notes) logNote(note);
        settings._filePath = filePath;
        settings._logError = logError;
        settings._logNote = logNote;

        // Compare edits with the names this window saw. Apply the same migration to the latest file under the save lock.
        BuiltInPresets.RenameClashes(settings.GeneratorPresets);
        settings._baseline = Snapshot(settings);
        settings.AfterExport = GameLinkRebuild.ExportPreference(settings.AfterExport, settings.OpenInGameAfterExport);
        settings.OpenInGameAfterExport = null;
        settings._offerStarterPresets = StarterTownPresets.AddNew(settings.TownPresets, settings.OfferedTownPresets);
        if (settings._offerStarterPresets)
        {
            // Seed the newest list again under the lock. Compare user edits to what this window actually offered.
            settings._baseline[nameof(TownPresets)] = JsonSerializer.SerializeToNode(settings.TownPresets);
            settings._baseline[nameof(OfferedTownPresets)] = JsonSerializer.SerializeToNode(settings.OfferedTownPresets);
        }

        if (settings.GameFolder is null || !GameInstall.IsValid(settings.GameFolder))
            settings.GameFolder = (findGameFolders ?? GameInstall.FindCandidates)().FirstOrDefault();
        settings._migrateRecentFiles = settings.MigrateRecentFiles();
        if (settings._migrateRecentFiles)
            settings._baseline[nameof(RecentFiles)] = JsonSerializer.SerializeToNode(settings.RecentFiles);
        return settings;
    }

    private bool MigrateRecentFiles()
    {
        // Settings from before the recent list still know the last world.
        if (_hasRecentFiles || LastWorldFolder is not { } last || !(File.Exists(last) || Directory.Exists(last)))
            return false;
        AddRecent(last);
        return true;
    }

    /// <summary>
    /// Writes the settings to a temporary file and moves it into place, so a crash mid-write can't leave a broken file
    /// (which <see cref="Load"/> would read as defaults). A failure is logged, not thrown: it must never turn a
    /// save, export or open that worked into a reported failure (#18). Returns whether the settings were written.
    /// </summary>
    /// <exception cref="InvalidOperationException">The settings didn't come from <see cref="Load"/>.</exception>
    public bool Save() => Save(null, out _);

    /// <summary>Checks the new name against changes saved by other windows under the same lock as the write.</summary>
    public bool SaveNewPreset(string name, bool town, out PresetNameRefusal refusal) => Save((name, town), out refusal);

    private bool Save((string Name, bool Town)? newPreset, out PresetNameRefusal refusal)
    {
        refusal = PresetNameRefusal.None;
        if (_filePath is not { } filePath || _logError is not { } logError || _logNote is not { } logNote)
            throw new InvalidOperationException("These settings have no file to save to: only settings from AppSettings.Load can be saved.");
        string temp = filePath + ".tmp";
        var notes = new List<string>();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            using var settingsLock = LockFile(filePath);
            var latest = TolerantJson.ReadFile<AppSettings>(filePath, notes, failOnInvalidJson: true);
            BuiltInPresets.RenameClashes(latest.GeneratorPresets);
            if (_offerStarterPresets) StarterTownPresets.AddNew(latest.TownPresets, latest.OfferedTownPresets);
            if (newPreset is { } candidate)
            {
                refusal = candidate.Town ? PresetRules.TownNameRefusal(candidate.Name, latest.TownPresets)
                    : PresetRules.WorldNameRefusal(candidate.Name, latest.GeneratorPresets);
                if (refusal != PresetNameRefusal.None) return false;
            }
            if (_migrateRecentFiles) latest.MigrateRecentFiles();
            var merged = SettingsMerge.Merge(_baseline!, Snapshot(this), Snapshot(latest),
                MaxRecentFiles, _openedRecentFiles, _removedRecentFiles, _openedGameFolders, _removedGameFolders);
            var saved = merged.Deserialize<AppSettings>()!;
            try
            {
                File.WriteAllText(temp, merged.ToJsonString(WriteOptions));
                File.Move(temp, filePath, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                try { File.Delete(temp); }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
                throw;
            }

            bool recentsChanged = !RecentFiles.SequenceEqual(saved.RecentFiles, StringComparer.Ordinal)
                || !PinnedFiles.SequenceEqual(saved.PinnedFiles, StringComparer.Ordinal);
            CopySettings(saved);
            _baseline = merged;
            _offerStarterPresets = false;
            _migrateRecentFiles = false;
            _openedRecentFiles.Clear();
            _removedRecentFiles.Clear();
            _openedGameFolders.Clear();
            _removedGameFolders.Clear();
            if (recentsChanged) RecentFilesChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            logError(ex);
            return false;
        }
        finally
        {
            foreach (string note in notes) logNote(note);
        }
    }

    private static JsonObject Snapshot(AppSettings settings) => (JsonObject)JsonSerializer.SerializeToNode(settings)!;

    private void CopySettings(AppSettings source)
    {
        foreach (var property in JsonSerializerOptions.Default.GetTypeInfo(typeof(AppSettings)).Properties)
            if (property.Get is { } get && property.Set is { } set) set(this, get(source));
    }

    /// <summary>Opens a persistent lock file exclusively, retrying Windows sharing and lock violations.</summary>
    private static FileStream LockFile(string filePath)
    {
        var start = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            try { return new FileStream(filePath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33 && start.Elapsed < LockTimeout)
            {
                System.Threading.Thread.Sleep(25);
            }
        }
    }
}
