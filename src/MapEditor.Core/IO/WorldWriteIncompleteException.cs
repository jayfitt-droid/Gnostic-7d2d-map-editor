namespace MapEditor.Core.IO;

/// <summary>An export failed and the writer could not restore the world folder.</summary>
public sealed class WorldWriteIncompleteException(string message, Exception innerException) : IOException(message, innerException) { }
