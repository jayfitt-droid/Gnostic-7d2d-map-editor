using MapEditor.Core.Edit;
using MapEditor.Core.Model;

namespace MapEditor.App;

public partial class MainWindow
{
    /// <summary>
    /// The map tools in the order they take a new world and refresh. Null while InitializeComponent builds the window.
    /// </summary>
    private readonly MapTool[]? _mapTools;

    /// <param name="HasGesture">Whether a stroke, drag or press is under way.</param>
    /// <param name="SetWorld">Gives the tool the open world, or null when it closes.</param>
    /// <param name="Restore">Drops what the tool holds of a world whose state was put back. It gets the session that was rolled back, if any.</param>
    /// <param name="BlocksWorldUndo">Whether the gesture blocks undo of the world. Land mode has its own undo.</param>
    private sealed record MapTool(Func<bool> HasGesture, Action<World?>? SetWorld = null,
        Action<EditSession?>? Restore = null, bool BlocksWorldUndo = true);
}
