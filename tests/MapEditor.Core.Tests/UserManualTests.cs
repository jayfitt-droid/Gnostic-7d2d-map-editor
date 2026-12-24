using MapEditor.Core;

namespace MapEditor.Core.Tests;

public sealed class UserManualTests
{
    [Theory]
    [InlineData("2.8.0", "v2.8.0")]
    [InlineData("2.8.0-beta.1", "v2.8.0-beta.1")]
    [InlineData("2.0.0-dev", "main")]
    [InlineData("", "main")]
    [InlineData("  ", "main")]
    [InlineData("2.8.0+abc", "v2.8.0")]
    public void UrlUsesTheVersionOrMain(string version, string reference)
    {
        Assert.Equal($"https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/blob/{reference}/docs/USER-MANUAL.md",
            UserManual.Url(version));
    }

    [Theory]
    [InlineData("2.9.0", "/releases/tag/v2.9.0")]
    [InlineData("2.10.0-beta.1", "/releases/tag/v2.10.0-beta.1")]
    [InlineData("2.9.0+abc", "/releases/tag/v2.9.0")]
    [InlineData("2.0.0-dev", "/releases")]
    [InlineData("", "/releases")]
    [InlineData("  ", "/releases")]
    public void ReleaseNotesUrlUsesTheVersionOrTheListOfReleases(string version, string page)
    {
        Assert.Equal(UserManual.Repository + page, UserManual.ReleaseNotesUrl(version));
    }

    [Theory]
    [InlineData(UserManual.FeatureHeading, "stage-3-water--landforms-lakes-rivers-canyons-craters")]
    [InlineData(UserManual.WildernessHeading, "stage-5-wilderness-pois-pois-and-gravel-roads")]
    [InlineData("A_B - C\tD", "a_b---cd")]
    public void AnchorKeepsSpacesHyphensAndUnderscores(string heading, string anchor)
    {
        Assert.Equal(anchor, UserManual.Anchor(heading));
        Assert.Equal($"{UserManual.Url("2.8.0")}#{anchor}", UserManual.Url("2.8.0", heading));
    }

    [Theory]
    [InlineData(UserManual.TerrainHeading)]
    [InlineData(UserManual.TownHeading)]
    [InlineData(UserManual.FeatureHeading)]
    [InlineData(UserManual.HighwayHeading)]
    [InlineData(UserManual.WildernessHeading)]
    [InlineData(UserManual.SpawnHeading)]
    public void StageHeadingExistsInTheManual(string heading)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "MapEditor.slnx")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        string manualPath = Path.Combine(directory.FullName, "docs", "USER-MANUAL.md");
        Assert.Contains($"### {heading}", File.ReadLines(manualPath));
    }
}
