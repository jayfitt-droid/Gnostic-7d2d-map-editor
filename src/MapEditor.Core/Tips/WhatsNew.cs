namespace MapEditor.Core.Tips;

public enum WhatsNewPicture { MountainTunnel, KeepAreas, RepeatPois }

/// <summary>One new feature. The body uses the markup of <see cref="StartupTips.Parse"/>, without key caps.</summary>
public sealed record WhatsNewCard(string Title, string Body, WhatsNewPicture Picture);

public enum StartupDialog { None, WhatsNew, QuickTip }

/// <summary>The What's new dialog (#782). A release with new features changes the cards and raises the edition.</summary>
public static class WhatsNew
{
    /// <summary>Raise this by one when the cards change, so the dialog shows once again. Never lower it.</summary>
    public const int Edition = 3;

    public static IReadOnlyList<WhatsNewCard> Cards { get; } = Array.AsReadOnly<WhatsNewCard>(
    [
        new("Tunnels through mountains", "In the **Mountain range** tool, trace over a built road and choose **Make a tunnel**. The road goes through the mountain.", WhatsNewPicture.MountainTunnel),
        new("Keep the areas you like", "In the **Generate** panel, draw **Keep areas**. No stage changes the ground, towns or roads in them.", WhatsNewPicture.KeepAreas),
        new("Fewer repeat POIs", "Turn on **Avoid repeat POIs** in the **Town** tool. **Layers › Repeat POIs** marks the copies on the map.", WhatsNewPicture.RepeatPois),
    ]);

    /// <summary>What to show on the start screen. New cards go before the quick tip, which waits for the next start.</summary>
    public static StartupDialog AtStart(int editionSeen, bool showTips) =>
        editionSeen < Edition ? StartupDialog.WhatsNew : showTips ? StartupDialog.QuickTip : StartupDialog.None;

    /// <summary>The edition to save when the dialog has shown. An older editor keeps the newer edition already seen.</summary>
    public static int MarkSeen(int editionSeen) => Math.Max(editionSeen, Edition);
}
