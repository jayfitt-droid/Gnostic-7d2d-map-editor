namespace MapEditor.Core.Messages;

/// <summary>The question about a found update, at start-up and from Help > Check for Updates.</summary>
public static class UpdateQuestion
{
    public static MessageBoxContent Build(string version, string? current) =>
        new("Install the update now?", "Version ", version, $" is available (you have {current}).")
        {
            Body = "The editor restarts to install it.",
        };
}
