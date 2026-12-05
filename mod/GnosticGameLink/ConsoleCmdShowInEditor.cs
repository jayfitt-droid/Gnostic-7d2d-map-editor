using MapEditor.Core.GameLink;

namespace GnosticGameLink;

/// <summary>Queues the host's position for the editor from the local game console.</summary>
public sealed class ConsoleCmdShowInEditor : ConsoleCmdAbstract
{
    private const string Command = "editor";

    public override string[] getCommands() => [Command];
    public override string getDescription() => "Show your place in Gnostic - 7D2D Map Editor.";
    public override string getHelp() => "Usage: " + Command;

    public override void Execute(List<string> args, CommandSenderInfo sender)
    {
        var console = SdtdConsole.Instance;
        var connection = ConnectionManager.Instance;
        if (!sender.IsLocalGame || connection == null || !connection.IsServer || connection.IsClient ||
            GameManager.Instance?.World?.GetPrimaryPlayer() is not { } player || player.IsDead() || !player.IsSpawned())
        {
            console.Output("Enter a world in single-player or as host to show your place in the editor.");
            return;
        }

        var position = player.GetPosition();
        var request = new GameLinkPin(Guid.NewGuid(), position.x, position.y, position.z,
            GameLinkPlayerHeading.GetYaw(player), GamePrefs.GetString(EnumGamePrefs.GameWorld) ?? string.Empty,
            GamePrefs.GetString(EnumGamePrefs.GameName) ?? string.Empty, DateTimeOffset.UtcNow, string.Empty);

        console.Output(GameLinkShowQueue.TryAdd(request)
            ? "The editor will show this place."
            : "Could not save the request for the editor.");
    }
}
