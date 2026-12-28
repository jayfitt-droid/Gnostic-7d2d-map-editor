using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.IO;

/// <summary>Gets a world ready to write as a game world folder: a main.ttw the game can load and at least one spawn point.</summary>
public static class ExportPreparation
{
    public enum Status { Ready, NoDryGround, EditFailed }

    /// <param name="WrongLevel">The replaced main.ttw, when the game shows no ground with it.</param>
    public readonly record struct Result(Status Outcome, byte[]? Template, bool ReplacedLevel, SpawnPoint? AddedSpawn,
        byte[]? WrongLevel = null, int RenewedTunnels = 0)
    {
        public string? TunnelMessage => TunnelExport.RenewedNote(RenewedTunnels);

        public string? SpawnMessage => AddedSpawn is { } spawn
            ? $"Added a spawn point at {spawn.X:0}, {spawn.Z:0} because the world had none."
            : null;

        /// <summary>The world ID in the destination folder that a replaced main.ttw keeps, or null. Read it before the write.</summary>
        public string? ReadFolderGuid(string folder) =>
            ReplacedLevel ? LevelFile.ReadWorldGuid(folder, Template, WrongLevel) : null;

        /// <param name="folderGuid">The world ID that the destination folder had before the write (<see cref="ReadFolderGuid"/>).</param>
        public string? LevelMessage(byte[]? writtenLevel, string? folderGuid)
        {
            if (!ReplacedLevel) return null;
            string message = WrongLevel is null
                ? "Replaced main.ttw for game 2.x"
                : "Replaced main.ttw, because the game shows no ground with the old one,";
            if (LevelFile.GetWorldGuid(writtenLevel) is not { } writtenGuid) message = message.TrimEnd(',');
            else if (writtenGuid == LevelFile.GetWorldGuid(WrongLevel)) message += " and kept the world's ID";
            else message += writtenGuid == folderGuid ? " and kept the world folder's ID" : " and gave the world a new ID";
            return message + ".";
        }
    }

    /// <summary>
    /// Finds or creates a main.ttw template if the world needs one, then adds a spawn point through
    /// <paramref name="edits"/> if it has none, and new pieces to tunnels that another version of the editor built differently.
    /// </summary>
    /// <param name="preserveLevel">Keep a main.ttw that is too new for game 2.x. One that shows no ground is still replaced.</param>
    public static Result Prepare(World world, EditRunner edits, GameInstall? install, bool preserveLevel = false,
        List<PlacedTunnel>? tunnels = null)
    {
        byte[]? existingLevel = world.ExtraFiles.GetValueOrDefault(WorldFiles.Level);
        byte[]? wrongLevel = LevelFile.ShowsNoGround(existingLevel) ? existingLevel : null;
        bool replacedLevel = wrongLevel is not null || (!preserveLevel && LevelFile.NeedsCompatibleTemplate(existingLevel, install));
        byte[]? template = existingLevel is null || replacedLevel ? LevelFile.LoadTemplate(install) : null;

        SpawnPoint? addedSpawn = null;
        if (world.Spawns.Count == 0)
        {
            if (!edits.Run(world, "Add spawn", session => addedSpawn = SpawnHelper.EnsureOne(world, session)))
                return new(Status.EditFailed, template, replacedLevel, null, wrongLevel);
            if (addedSpawn is null) return new(Status.NoDryGround, template, replacedLevel, null, wrongLevel);
        }
        return TunnelExport.Renew(world, tunnels ?? [], edits) is { } renewed
            ? new(Status.Ready, template, replacedLevel, addedSpawn, wrongLevel, renewed)
            : new(Status.EditFailed, template, replacedLevel, addedSpawn, wrongLevel);
    }
}
