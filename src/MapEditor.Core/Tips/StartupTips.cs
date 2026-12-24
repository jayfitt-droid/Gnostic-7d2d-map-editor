using System.Text.RegularExpressions;

namespace MapEditor.Core.Tips;

public enum TipIcon
{
    Ruler, Pan, Brush, MultiSelect, Flatten, Prefab, Layers, MountainRange, Search, Road, Swap,
    Stamp, Star, Water, Validate, CameraPath, Messages, Archive, Info
}

public sealed record StartupTip(string Title, string Body, TipIcon Icon);

public enum TipPartKind { Text, Key, Bold }

public readonly record struct TipPart(TipPartKind Kind, string Text);

public static class StartupTips
{
    private static readonly Regex Markup = new(@"\{([^{}\r\n]+)\}|\*\*([^*\r\n]+)\*\*");

    public static IReadOnlyList<StartupTip> All { get; } = Array.AsReadOnly<StartupTip>(
    [
        new("Measure a winding route", "Press {K} for the **Ruler**. Click each bend in the road, then press {Enter} to finish. **Total** shows the distance.", TipIcon.Ruler),
        new("Move the map with any tool", "Drag with the right mouse button to move the map. Press {Home} to see the whole map.", TipIcon.Pan),
        new("Change the brush size", "Press {[} to make the brush smaller and {]} to make it larger.", TipIcon.Brush),
        new("Move many items at once", "Press {M} for **Multi-select**. Drag a box around the items, then drag one of them to move them all.", TipIcon.MultiSelect),
        new("Copy a height from the map", "With **Flatten**, hold {Ctrl} and click to take the height at that place. Then drag to level the ground to it.", TipIcon.Flatten),
        new("Place without snapping", "Hold {Alt} when you click to place a POI, trader or street tile without snapping.", TipIcon.Prefab),
        new("See how hard each POI is", "Click **Layers** and select **POI tiers** to colour the POIs by difficulty.", TipIcon.Layers),
        new("Trace a mountain range", "Press {X} for **Mountain range**. Trace an area on the map, set the options, then click **Build**.", TipIcon.MountainRange),
        new("Find a prefab fast", "Press {Ctrl}+{F} to search the prefabs. On the **Placed** tab, it searches the prefabs in your world.", TipIcon.Search),
        new("Erase part of a road", "With the **Road** tool, hold {Shift} and drag over a road to remove it.", TipIcon.Road),
        new("Replace a POI", "Select a POI and click **Replace…** on its info card. Pick the new POI in **Prefabs**, then click **Replace**.", TipIcon.Swap),
        new("Turn a stamp", "With the **Stamp** tool, press {Q} or {E} to turn the stamp before you click the map.", TipIcon.Stamp),
        new("Keep your favourite prefabs", "Click the star next to a prefab. Then choose **Favourites** in the category list to see only those.", TipIcon.Star),
        new("Match a water level", "With **Water fill**, hold {Ctrl} and click water on the map to take its level.", TipIcon.Water),
        new("Check before you export", "Press {F7} to validate the world. The **Issues** tab lists the problems that it finds.", TipIcon.Validate),
        new("Fly over your world", "Press {J} for **Camera path**. Click two or more points, then click **Play in game** when Game Link is connected.", TipIcon.CameraPath),
        new("Read an earlier message", "Press {Ctrl}+{M} to show the **Messages** panel. It keeps the messages of this session.", TipIcon.Messages),
        new("Save a group of POIs", "With **Multi-select**, select two or more prefabs and click **Save as group...** to use them in any project.", TipIcon.Prefab),
        new("Back up your worlds", "Use **File > Back Up World...** to save worlds from **GeneratedWorlds** as zip files. You can include their saves.", TipIcon.Archive),
        new("Find roads that go nowhere", "Click **Layers** and select **Dead ends** to mark street tile exits that do not connect to a road or another tile.", TipIcon.Layers),
        new("Keep a world in Recent", "On the start screen, right-click a world under **Recent** and click **Pin to Recent**.", TipIcon.Info),
        new("Take a guided tour", "**Help > Guided tours** shows you the main steps, one at a time, in the editor.", TipIcon.Info),
        new("See all the shortcuts", "Press {F1} to see the list of keyboard shortcuts.", TipIcon.Info),
    ]);

    /// <summary>Starts over if the saved index no longer points to a tip.</summary>
    public static (StartupTip Tip, int NextIndex) Choose(int index)
    {
        if (index < 0 || index >= All.Count) index = 0;
        return (All[index], (index + 1) % All.Count);
    }

    /// <summary>Recognizes complete key caps and bold text. Unclosed markup stays readable as plain text.</summary>
    public static IEnumerable<TipPart> Parse(string body)
    {
        int start = 0;
        foreach (Match match in Markup.Matches(body))
        {
            if (start < match.Index) yield return new(TipPartKind.Text, body[start..match.Index]);
            var key = match.Groups[1];
            yield return key.Success ? new(TipPartKind.Key, key.Value) : new(TipPartKind.Bold, match.Groups[2].Value);
            start = match.Index + match.Length;
        }
        if (start < body.Length) yield return new(TipPartKind.Text, body[start..]);
    }

    /// <summary>Gives screen readers the body without the visual markup.</summary>
    public static string PlainText(IEnumerable<TipPart> parts) => string.Concat(parts.Select(part => part.Text));
}
