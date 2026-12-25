namespace MapEditor.Core;

public static class UserManual
{
    public const string Repository = "https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor";

    // The pages in docs/manual that the Generate stages open.
    public const string TerrainPage = "stage-1-terrain.md";
    public const string TownPage = "stage-2-town-sites.md";
    public const string FeaturePage = "stage-3-water-and-landforms.md";
    public const string HighwayPage = "stage-4-highways.md";
    public const string WildernessPage = "stage-5-wilderness-pois.md";
    public const string SpawnPage = "stage-6-spawn-points.md";

    /// <summary>One page of the manual, or the contents page.</summary>
    public static string Url(string version, string? page = null)
    {
        string reference = ReleaseTag(version) ?? "main";
        string file = page is null ? "USER-MANUAL.md" : $"manual/{page}";
        return $"{Repository}/blob/{reference}/docs/{file}";
    }

    /// <summary>The release page of this version, or the list of releases for a build that was not released (#782).</summary>
    public static string ReleaseNotesUrl(string version) =>
        ReleaseTag(version) is { } tag ? $"{Repository}/releases/tag/{tag}" : $"{Repository}/releases";

    private static string? ReleaseTag(string version)
    {
        version = version.Split('+', 2)[0].Trim();
        return version.Length == 0 || version.Contains("-dev", StringComparison.OrdinalIgnoreCase) ? null : $"v{version}";
    }
}
