using System.Text;
using System.Text.RegularExpressions;
using MapEditor.Core;

namespace MapEditor.Core.Tests;

public sealed partial class UserManualTests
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
    [InlineData(UserManual.TerrainPage, "Stage 1: Terrain")]
    [InlineData(UserManual.TownPage, "Stage 2: Town sites")]
    [InlineData(UserManual.FeaturePage, "Stage 3: Water & landforms")]
    [InlineData(UserManual.HighwayPage, "Stage 4: Highways")]
    [InlineData(UserManual.WildernessPage, "Stage 5: Wilderness POIs")]
    [InlineData(UserManual.SpawnPage, "Stage 6: Spawn points")]
    public void StageHelpOpensItsPage(string page, string title)
    {
        Assert.Equal($"{UserManual.Repository}/blob/v2.10.0/docs/manual/{page}", UserManual.Url("2.10.0", page));
        Assert.Equal($"# {title}", File.ReadLines(Path.Combine(Root, "docs", "manual", page)).First());
    }

    /// <summary>Every relative link in the README and the docs leads to a file, and to a heading in it.</summary>
    [Fact]
    public void LinksInTheDocsWork()
    {
        string docs = Path.Combine(Root, "docs");
        string[] files = [Path.Combine(Root, "README.md"), .. Directory.GetFiles(docs, "*.md"),
            .. Directory.GetFiles(Path.Combine(docs, "manual"), "*.md")];
        var broken = new List<string>();
        foreach (string file in files)
            foreach (Match link in LinkPattern().Matches(File.ReadAllText(file)))
            {
                string target = link.Groups["target"].Value;
                if (target.Contains(':')) continue;
                string[] parts = target.Split('#', 2);
                string path = parts[0].Length == 0 ? file : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, parts[0]));
                bool works = parts.Length == 1 ? Path.Exists(path) : File.Exists(path) && Anchors(path).Contains(parts[1]);
                if (!works) broken.Add($"{Path.GetFileName(file)}: {target}");
            }

        Assert.Empty(broken);
    }

    /// <summary>Each picture says what it shows, for readers who can't see it, and each picture file is used.</summary>
    [Fact]
    public void PicturesHaveAltTextAndAreUsed()
    {
        string docs = Path.Combine(Root, "docs");
        string text = string.Concat(Directory.GetFiles(Path.Combine(docs, "manual"), "*.md").Select(File.ReadAllText));
        Assert.Equal(Regex.Count(text, "<img "), Regex.Count(text, @"<img src=""[^""]+"" alt=""[^""]{10,}"" width=""\d+"">"));
        Assert.All(Directory.GetFiles(Path.Combine(docs, "images", "manual")),
            file => Assert.Contains($"/images/manual/{Path.GetFileName(file)}\"", text));
    }

    /// <summary>A note for a picture that is still to come is an HTML comment, so readers don't see it.</summary>
    [Fact]
    public void PictureNotesAreHidden() =>
        Assert.All(Directory.GetFiles(Path.Combine(Root, "docs", "manual"), "*.md"),
            page => Assert.DoesNotContain("**Picture:**", File.ReadAllText(page)));

    [Fact]
    public void ContentsPageLinksToEveryPage()
    {
        string contents = File.ReadAllText(Path.Combine(Root, "docs", "USER-MANUAL.md"));
        Assert.All(Directory.GetFiles(Path.Combine(Root, "docs", "manual"), "*.md"),
            page => Assert.Contains($"](manual/{Path.GetFileName(page)})", contents));
    }

    [Theory]
    [InlineData("Stage 3: Water & landforms", "stage-3-water--landforms")]
    [InlineData("A_B - C\tD", "a_b---cd")]
    public void AnchorKeepsSpacesHyphensAndUnderscores(string heading, string anchor) => Assert.Equal(anchor, Anchor(heading));

    private static string Root { get; } = FindRoot();

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "MapEditor.slnx")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        return directory.FullName;
    }

    private static HashSet<string> Anchors(string path) =>
        [.. File.ReadLines(path).Where(line => line.StartsWith('#')).Select(line => Anchor(line.TrimStart('#').Trim()))];

    /// <summary>The anchor that GitHub gives a heading.</summary>
    private static string Anchor(string heading)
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

    [GeneratedRegex(@"\]\((?<target>[^)\s]+)\)|<img src=""(?<target>[^""]+)""")]
    private static partial Regex LinkPattern();
}
