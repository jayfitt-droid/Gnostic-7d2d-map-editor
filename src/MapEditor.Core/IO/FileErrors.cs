namespace MapEditor.Core.IO;

/// <summary>The errors that reading or writing a file can cause, which the editor shows as a message, not a crash.</summary>
public static class FileErrors
{
    /// <summary>Errors a damaged or unexpected file can cause while opening it.</summary>
    public static bool IsBadInput(Exception ex) =>
        ex is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException
            or System.Text.Json.JsonException or System.Xml.XmlException or FormatException or OverflowException
            or ArgumentException or IndexOutOfRangeException;

    /// <summary>Errors writing a file can cause (disk, permissions, a bad path).</summary>
    public static bool IsWriteError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException
            or NotSupportedException or System.Security.SecurityException;
}
