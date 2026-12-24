using System.Text;

namespace MapEditor.Core;

public static class UserManual
{
    public const string Repository = "https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor";

    public const string TerrainHeading = "Stage 1: Terrain";
    public const string TownHeading = "Stage 2: Town sites";
    public const string FeatureHeading = "Stage 3: Water & landforms (lakes, rivers, canyons, craters)";
    public const string HighwayHeading = "Stage 4: Highways";
    public const string WildernessHeading = "Stage 5: Wilderness POIs (POIs and gravel roads)";
    public const string SpawnHeading = "Stage 6: Spawn points";

    public static string Url(string version, string? heading = null)
    {
        string reference = ReleaseTag(version) ?? "main";
        string fragment = heading is null ? "" : $"#{Anchor(heading)}";
        return $"{Repository}/blob/{reference}/docs/USER-MANUAL.md{fragment}";
    }

    /// <summary>The release page of this version, or the list of releases for a build that was not released (#782).</summary>
    public static string ReleaseNotesUrl(string version) =>
        ReleaseTag(version) is { } tag ? $"{Repository}/releases/tag/{tag}" : $"{Repository}/releases";

    private static string? ReleaseTag(string version)
    {
        version = version.Split('+', 2)[0].Trim();
        return version.Length == 0 || version.Contains("-dev", StringComparison.OrdinalIgnoreCase) ? null : $"v{version}";
    }

    public static string Anchor(string heading)
    {
        var anchor = new StringBuilder(heading.Length);
        foreach (Rune character in heading.ToLowerInvariant().EnumerateRunes())
        {
            if (character.Value == ' ')
                anchor.Append('-');
            else if (Rune.IsLetterOrDigit(character) || character.Value is '-' or '_')
                anchor.Append(character.ToString());
        }

        return anchor.ToString();
    }
}
