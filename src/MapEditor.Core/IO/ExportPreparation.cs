using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.IO;

/// <summary>Gets a world ready to write as a game world folder: a main.ttw the game can load and at least one spawn point.</summary>
public static class ExportPreparation
{
    public enum Status { Ready, NoTemplate, NoDryGround, EditFailed }

    public readonly record struct Result(Status Outcome, byte[]? Template, bool ReplacedLevel, SpawnPoint? AddedSpawn)
    {
        public string? SpawnMessage => AddedSpawn is { } spawn
            ? $"Added a spawn point at {spawn.X:0}, {spawn.Z:0} because the world had none."
            : null;

        /// <param name="folderGuid">The world ID that the destination folder had before the write.</param>
        public string? LevelMessage(byte[]? writtenLevel, string? folderGuid)
        {
            if (!ReplacedLevel) return null;
            string message = "Replaced main.ttw for game 2.x";
            if (LevelFile.GetWorldGuid(writtenLevel) is { } writtenGuid)
                message += writtenGuid == folderGuid ? " and kept the world folder's ID" : " and gave the world a new ID";
            return message + ".";
        }
    }

    /// <summary>
    /// Finds a main.ttw template if the world needs one, then adds a spawn point through <paramref name="edits"/> if it has
    /// none. The template comes first, so a missing one leaves the world as it was.
    /// </summary>
    public static Result Prepare(World world, EditRunner edits, GameInstall? install, bool preserveLevel = false)
    {
        byte[]? existingLevel = world.ExtraFiles.GetValueOrDefault(WorldFiles.Level);
        bool replacedLevel = !preserveLevel && LevelFile.NeedsCompatibleTemplate(existingLevel, install);
        byte[]? template = null;
        if (existingLevel is null || replacedLevel)
        {
            template = LevelFile.LoadTemplate(install);
            if (template is null) return new(Status.NoTemplate, null, replacedLevel, null);
        }

        SpawnPoint? addedSpawn = null;
        if (world.Spawns.Count == 0)
        {
            if (!edits.Run(world, "Add spawn", session => addedSpawn = SpawnHelper.EnsureOne(world, session)))
                return new(Status.EditFailed, template, replacedLevel, null);
            if (addedSpawn is null) return new(Status.NoDryGround, template, replacedLevel, null);
        }
        return new(Status.Ready, template, replacedLevel, addedSpawn);
    }
}
