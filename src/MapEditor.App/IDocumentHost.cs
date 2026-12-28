using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Tours;
using MapEditor.Core.Validate;

namespace MapEditor.App;

/// <summary>
/// What <see cref="DocumentController"/> needs from the main window: its game data, its tools and panels, and the
/// Game Link steps after an export. The window shows the world; the controller decides when.
/// </summary>
internal interface IDocumentHost
{
    /// <summary>The game data load. Every open and export waits for it.</summary>
    Task GameDataLoad { get; }

    /// <summary>Whether the document has a map to show in Recent.</summary>
    bool CanRenderRecentThumbnail { get; }

    /// <summary>Whether a command can continue on the same document after waiting.</summary>
    bool CanResumeWorldWork(World? world);

    /// <summary>The game install, or null if no game folder is set or it couldn't be read.</summary>
    GameInstall? Install { get; }

    Task<bool> ChangeGameFolderForProjectAsync(string folder);

    bool ReplaceMissingPois(World world, IReadOnlyList<MissingPoi> missing);

    /// <summary>A stroke or drag is under way.</summary>
    bool GestureUnderWay { get; }

    /// <summary>
    /// Ends a stroke or drag under way as the map ends it when it loses the mouse: a terrain stroke becomes one undo
    /// step, and a drag that changes the world only on release is dropped.
    /// </summary>
    void FinishGesture();

    /// <summary>Applies pending text before a command checks or saves the document.</summary>
    void CommitFocusedField();

    /// <summary>The world is new and unsaved, with no Land mode drawing or guide picture.</summary>
    bool IsNewLandWorld { get; }

    /// <summary>The old playtest save is being backed up and deleted before the game starts a new one (#395).</summary>
    bool PlaytestSaveStepRunning { get; }

    /// <summary>A modal dialog, message box or file picker is open.</summary>
    bool DialogOpen { get; }

    /// <summary>A Game Link action, or the wait for the game after an export, is under way.</summary>
    bool GameLinkRunning { get; }

    /// <summary>The layouts the game still holds for exported folders (#245).</summary>
    GameLinkLoadedLayouts LoadedLayouts { get; }

    /// <summary>The chunks that exports changed since the last rebuild, per export folder (#311).</summary>
    GameLinkRebuildPending RebuildPending { get; }

    /// <summary>The wait for the game after the last export, if one runs.</summary>
    Task OpenInGameTask { get; }

    /// <summary>The player marker from the game and its status line, so a failed Save As can put them back.</summary>
    (GameLinkPlayerMarker? Marker, string? Status) PlayerMarker { get; }

    /// <summary>Shows another world: every tool and panel starts on it. The document is replaced as part of this.</summary>
    void SetWorld(World world, string? sourcePath, bool dirty, string? recoveryPath = null, bool creating = false);

    /// <summary>Shows the opened project's tools and history, and resumes Land mode if it has a draft.</summary>
    void ShowProject(ProjectStore.ProjectSettings settings, bool recovered, string historyText);

    /// <summary>Updates the tools after the project was saved.</summary>
    void ProjectSaved();

    /// <summary>Starts the History panel for the world just opened, with this first event.</summary>
    void BeginHistory(string text);

    /// <summary>Adds an event (a save, an export) to the History panel.</summary>
    void RecordHistoryEvent(HistoryEntry entry);

    /// <summary>Shows the world's generator settings in the Generate panel.</summary>
    void LoadGeneratorSettings(GeneratorPreset? preset);

    /// <summary>Checks for game data and shows the game folder message if it is missing.</summary>
    bool GenerationGameDataReady(string title);

    /// <summary>Runs the remaining generator stages for the current world.</summary>
    Task<GenerateAllResult> GenerateAllAsync();

    /// <summary>Opens Land mode for a new world with a drawn shape.</summary>
    void EnterLandModeForNewWorld();

    /// <summary>A guided tour can carry on, or be offered, now that a world was made.</summary>
    void TourWorldReady(bool offerTour);

    /// <summary>Tells the guided tour that the user did this.</summary>
    void RecordTourAction(TourCondition action);

    /// <summary>Plans the towns on the unbuilt town sites again.</summary>
    Task ReplanTownsAsync();

    /// <summary>Goes back to the start screen with no world open. The document is cleared as part of this.</summary>
    void ClearWorld();

    /// <summary>Shows the world's name, and whether it is unsaved, in the title bar.</summary>
    void UpdateTitle();

    /// <summary>Works out the world statistics again.</summary>
    void QueueWorldStats();

    /// <summary>Undoes the edit at this history position if it is still the latest undo step.</summary>
    void UndoIfCurrent(object position);

    /// <summary>The pin batches the game can be told were saved, from the project just written.</summary>
    void SetSavedPinAcks(IReadOnlyDictionary<string, Guid> saved);

    /// <summary>Removes the player marker from the game.</summary>
    void ClearPlayerMarker();

    /// <summary>Puts back a player marker and its status line kept from <see cref="PlayerMarker"/>.</summary>
    void RestorePlayerMarker((GameLinkPlayerMarker? Marker, string? Status) marker);

    /// <summary>Stops the wait for the game after an export. Returns true if a wait was stopped.</summary>
    bool CancelOpenInGameWait(string reason);

    /// <summary>Validates the world without opening the Issues panel. Returns null if validation stops early.</summary>
    Task<IReadOnlyList<ValidationIssue>?> ValidateAsync();

    /// <summary>Asks Game Link for the game's state, for the Export dialog.</summary>
    Task<(GameLinkStatus? Status, GameLinkError Error)> ReadExportGameStatusAsync();

    /// <summary>Where the playtest moves the player: the centre of the map view, or null if that is outside the world.</summary>
    (int X, int Z)? PlaytestDestination(World world);

    /// <summary>Shows an issue double-clicked in the Export dialog in the Issues panel and on the map (#27).</summary>
    void ShowIssue(ValidationIssue issue);

    /// <summary>
    /// Checks the game and asks before "Rebuild changed chunks in the open save". Null cancels the export.
    /// </summary>
    Task<RebuildExport?> PrepareRebuildExportAsync(string folder, World world, GameInstall install, GameLinkStatus initial);

    /// <summary>Keeps the status line as the rebuild's result, so the player marker's status doesn't replace it.</summary>
    void KeepRebuildResultStatus();

    /// <summary>
    /// Checks the game and asks it to leave its save before a playtest export. True after leaving a save, false if
    /// there was none to leave, null to cancel the export. <paramref name="startNew"/> is true when the export
    /// starts the playtest save new.
    /// </summary>
    Task<bool?> PreparePlaytestExportAsync(string save, bool startNew);

    /// <summary>Asks the game to rebuild the changed chunks from the exported folder.</summary>
    void StartRebuild(RebuildExport rebuild, string exportFolder);

    /// <summary>
    /// Opens the playtest save in the game. With <paramref name="startNew"/>, it first backs up and deletes the old
    /// playtest save, so the game makes a new one (#373). With <paramref name="movePlayer"/>, it then moves the player to
    /// <paramref name="destination"/>, or says that the centre of the map view was outside the world if that is null.
    /// </summary>
    void StartOpenInGame(GameInstall install, string world, string save, bool startNew, bool movePlayer, (int X, int Z)? destination,
        string exportFolder);

    /// <summary>Stops the generator stage that runs. Returns false if none runs.</summary>
    bool CancelGenerator();

    /// <summary>Stops the wait for the game, deletes the recovery copy, and saves the window position and settings.</summary>
    void SaveStateForExit(string reason);
}
