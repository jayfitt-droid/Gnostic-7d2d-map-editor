namespace MapEditor.Core.Tips;

public enum WhatsNewPicture { PoiGroup, BiomeUnderTown, WorldBackup }

public enum WhatsNewLink { None, BackUpWorld }

/// <summary>One new feature. The body uses the markup of <see cref="StartupTips.Parse"/>, without key caps.</summary>
public sealed record WhatsNewCard(string Title, string Body, WhatsNewPicture Picture, WhatsNewLink Link = WhatsNewLink.None);

public enum StartupDialog { None, WhatsNew, QuickTip }

/// <summary>The What's new dialog (#782). A release with new features changes the cards and raises the edition.</summary>
public static class WhatsNew
{
    /// <summary>Raise this by one when the cards change, so the dialog shows once again. Never lower it.</summary>
    public const int Edition = 1;

    public static IReadOnlyList<WhatsNewCard> Cards { get; } = Array.AsReadOnly<WhatsNewCard>(
    [
        new("Place a whole POI group", "In **Prefabs › Groups**, choose a saved group or one from a mod. Place, move or rotate the entire group at once.", WhatsNewPicture.PoiGroup),
        new("Change the biome under a town", "In **Terrain**, turn on **Also repaint under towns**. Repaint the biome and keep the streets, traders and POIs in place.", WhatsNewPicture.BiomeUnderTown),
        new("Back up and restore worlds", "Open **File › Back Up World...** to back up a world with or without its saves. Restore it from the same window.", WhatsNewPicture.WorldBackup, WhatsNewLink.BackUpWorld),
    ]);

    /// <summary>What to show on the start screen. New cards go before the quick tip, which waits for the next start.</summary>
    public static StartupDialog AtStart(int editionSeen, bool showTips) =>
        editionSeen < Edition ? StartupDialog.WhatsNew : showTips ? StartupDialog.QuickTip : StartupDialog.None;

    /// <summary>The edition to save when the dialog has shown. An older editor keeps the newer edition already seen.</summary>
    public static int MarkSeen(int editionSeen) => Math.Max(editionSeen, Edition);
}
