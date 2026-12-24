namespace MapEditor.Core.Edit;

/// <summary>
/// The editor refuses an edit on purpose, because of the state of the world, the plan, the settings or the game data.
/// The user sees the message as it is: it gives the reason and what to do. Any other exception from an edit is a bug (#860).
/// </summary>
public sealed class EditRefusedException(string message) : InvalidOperationException(message);
