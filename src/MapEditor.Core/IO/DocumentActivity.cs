using MapEditor.Core.Model;

namespace MapEditor.Core.IO;

/// <summary>Whether a command can continue on the document it captured before waiting.</summary>
public enum WorldWorkState
{
    /// <summary>The document is current and the editor is idle.</summary>
    Ready,

    /// <summary>The document is current, but another operation is running.</summary>
    Busy,

    /// <summary>The document changed or the editor is closing.</summary>
    Unavailable,
}

/// <summary>
/// What the editor is doing at one moment, and which document commands may run then. A save, export or load writes
/// or replaces the live world on another thread, a generator stage changes it, and a stroke or drag is not in the
/// undo history until it ends, so the commands that save or close the world wait for them.
/// </summary>
public readonly record struct DocumentActivity
{
    /// <summary>A world is open.</summary>
    public bool HasWorld { get; init; }

    /// <summary>The world differs from what was last saved.</summary>
    public bool Dirty { get; init; }

    /// <summary>A save, export, load, generator stage or Game Link check is running.</summary>
    public bool Busy { get; init; }

    /// <summary>Land mode is open.</summary>
    public bool LandMode { get; init; }

    /// <summary>A stroke or drag is under way.</summary>
    public bool Gesture { get; init; }

    /// <summary>New, Open or Open World Folder is under way (its question or dialog is open).</summary>
    public bool Opening { get; init; }

    /// <summary>The autosave is writing the recovery copy.</summary>
    public bool Autosaving { get; init; }

    /// <summary>
    /// The editor backs up and deletes the old playtest save before the game starts a new one (#373). It changes only
    /// the save and its backups, so the commands on the world can run, but a close or an update waits for it (#395).
    /// </summary>
    public bool PlaytestSaveStep { get; init; }

    /// <summary>Autosave is on.</summary>
    public bool AutosaveOn { get; init; }

    /// <summary>A new, unsaved world in Land mode with no drawing or guide picture.</summary>
    public bool NewLandWorld { get; init; }

    /// <summary>The window was asked to close while work was running; it closes once that work is done.</summary>
    public bool ClosePending { get; init; }

    /// <summary>The close question ("Save changes?") is open.</summary>
    public bool ConfirmingClose { get; init; }

    /// <summary>The user already agreed to close (or restart), so the close asks nothing more.</summary>
    public bool CloseConfirmed { get; init; }

    /// <summary>A modal dialog, message box or file picker is open. Back Up, Restore and Package work inside theirs (#960).</summary>
    public bool DialogOpen { get; init; }

    /// <summary>A Game Link action, or the wait for the game after an export, is under way.</summary>
    public bool GameLinkRunning { get; init; }

    /// <summary>
    /// New, Open, Open World Folder and Open Recent are available: not while one is open or work runs. In Land mode
    /// they ask about unsaved changes, which include the drawing (#506).
    /// </summary>
    public bool CanOpen => !Opening && !Busy;

    /// <summary>A New or Open command is under way, or work is running.</summary>
    public bool OpeningOrBusy => Opening || Busy;

    /// <summary>Save and Save As are available when a world is open and no work or gesture is under way.</summary>
    public bool CanSave => HasWorld && !Busy && !Gesture;

    /// <summary>Close is available when Save is, also in Land mode.</summary>
    public bool CanClose => CanSave;

    /// <summary>Export, Validate and Generate also require Land mode to be closed.</summary>
    public bool CanUseWorld => CanSave && !LandMode;

    /// <summary>
    /// Checks the world by identity after a wait. New World can also pass null for the empty document it started on.
    /// </summary>
    public WorldWorkState WorldWorkAfterWait(World? expectedWorld, World? currentWorld)
    {
        if (ClosePending || ConfirmingClose || CloseConfirmed || !ReferenceEquals(expectedWorld, currentWorld))
            return WorldWorkState.Unavailable;
        return Busy ? WorldWorkState.Busy : WorldWorkState.Ready;
    }

    /// <summary>The autosave can write now: it is on, there is unsaved work, and nothing else writes or changes the world.</summary>
    public bool CanAutosave => AutosaveOn && !Autosaving && Dirty && HasWorld && !Busy && !NewLandWorld && !Gesture;

    /// <summary>
    /// Closing now would cut off a save or autosave that is writing, or the playtest save step, so the close waits for it.
    /// </summary>
    public bool MustWaitToClose => Busy || Autosaving || PlaytestSaveStep;

    /// <summary>The close can go ahead without asking about unsaved changes.</summary>
    public bool CanCloseWithoutAsking => CloseConfirmed || NewLandWorld || !Dirty;

    /// <summary>The window was asked to close earlier and the work it waited for is done.</summary>
    public bool ReadyToClose => ClosePending && !Busy && !Autosaving && !PlaytestSaveStep && !ConfirmingClose;

    /// <summary>An update can be installed: no work runs, no file question is open, and the editor isn't closing.</summary>
    public bool CanInstallUpdate => !Busy && !Autosaving && !PlaytestSaveStep && !Opening && !ClosePending && !ConfirmingClose;

    /// <summary>The update question can open now: it would not cover a dialog or interrupt drawing or work (#960).</summary>
    public bool CanAskToUpdate => CanInstallUpdate && !DialogOpen && !GameLinkRunning && !Gesture && !LandMode;

    /// <summary>
    /// The editor can restart into a downloaded update without cutting off work. This ignores <see cref="Busy"/>,
    /// because the update itself holds the busy state.
    /// </summary>
    public bool CanRestartToUpdate =>
        !Opening && !Autosaving && !PlaytestSaveStep && !DialogOpen && !GameLinkRunning && !ConfirmingClose;
}
