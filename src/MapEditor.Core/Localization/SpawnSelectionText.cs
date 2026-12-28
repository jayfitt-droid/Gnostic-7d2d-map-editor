using MapEditor.Core.Model;

namespace MapEditor.Core.Localization;

public static class SpawnSelectionText
{
    public static (string Details, string? Status) For(SpawnPoint? spawn)
    {
        if (spawn is null) return ("", null);

        var text = LocalizedText.Shared;
        return (
            text.Format("Spawn_Details", spawn.X, spawn.Z, spawn.Y, spawn.RotationY),
            text.Format("Spawn_Status", spawn.X, spawn.Z, spawn.Y, spawn.RotationY));
    }
}
