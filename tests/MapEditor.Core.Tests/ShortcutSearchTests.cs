using MapEditor.Core.Shortcuts;

namespace MapEditor.Core.Tests;

public sealed class ShortcutSearchTests
{
    private static readonly IReadOnlyList<ShortcutGroup> Groups = ShortcutCatalogue.Create(
        [new("Select", "V"), new("Raise", "R"), new("Smooth", "S"), new("Trader", "A")]);

    private static string[] Find(string query, ShortcutCategory? category = null) =>
        ShortcutSearch.Find(Groups, query, category).SelectMany(group => group.Shortcuts).Select(shortcut => shortcut.Action).ToArray();

    [Theory]
    [InlineData("")]
    [InlineData("  \t ")]
    public void AnEmptyQueryShowsEverything(string query)
    {
        var found = ShortcutSearch.Find(Groups, query);

        Assert.Equal(Enum.GetValues<ShortcutCategory>(), found.Select(group => group.Category));
        Assert.Equal(33, found.Sum(group => group.Shortcuts.Count));
    }

    [Theory]
    [InlineData("F7", "Validate")]
    [InlineData("f1", "Keyboard shortcuts")]
    [InlineData("[", "Smaller / larger brush")]
    [InlineData("+", "Zoom")]
    [InlineData("-", "Zoom")]
    [InlineData("zoom +", "Zoom")]
    [InlineData("ctrl+,", "Open Settings")]
    [InlineData("right-click", "Map menu \u00b7 Copy a teleport command")]
    [InlineData("right click", "Map menu \u00b7 Copy a teleport command")]
    [InlineData("pgdn", "Raise / lower one block")]
    [InlineData("ctrl+z", "Undo / redo")]
    [InlineData("shift + ctrl + s", "Save project as")]
    public void AKeyQueryFindsItsShortcut(string query, string action)
    {
        Assert.Equal([action], Find(query));
    }

    [Theory]
    [InlineData("ctrl s")]
    [InlineData("ctrl+s")]
    [InlineData("CTRL + S")]
    [InlineData(" s  ctrl ")]
    public void CtrlAndSFindBothSaves(string query)
    {
        Assert.Equal(["Save", "Save project as"], Find(query));
    }

    [Fact]
    public void EscFindsEveryCombinationWithEsc()
    {
        Assert.Equal(["Cancel the current action. Press again to return to Select. In Select, deselect.",
            "Stop a group of pictures or a wait for the game (always on)"], Find("esc"));
    }

    [Theory]
    [InlineData("v", new[] { "Select", "Copy / paste in Select or Multi-select" })]
    [InlineData("A", new[] { "Trader" })]
    [InlineData("s", new[] { "Smooth", "Save", "Save project as" })]
    public void OneCharacterFindsOnlyTheKeyWithThatName(string query, string[] actions)
    {
        Assert.Equal(actions, Find(query));
    }

    [Theory]
    [InlineData("copy a teleport command", new[] { "Map menu \u00b7 Copy a teleport command" })]
    [InlineData("undo / redo", new[] { "Undo / redo" })]
    [InlineData("ctrl+a", new[] { "Teleport to previous stop", "Teleport to next stop" })]
    public void OneCharacterIsPartOfATextWhenNoKeyMatches(string query, string[] actions)
    {
        Assert.Equal(actions, Find(query));
    }

    [Fact]
    public void EveryWordMustMatch()
    {
        Assert.Equal(["Teleport to next stop"], Find("NEXT teleport"));
        Assert.Equal(["Save project as"], Find("project ctrl"));
        Assert.Empty(Find("teleport brush"));
    }

    [Fact]
    public void TheKeysOfOneWordMustBeInOneCombination()
    {
        Assert.Equal(["Undo / redo"], Find("z y"));
        Assert.Empty(Find("z+y"));
    }

    [Fact]
    public void AnUnfinishedCombinationMatchesTheKeysSoFar()
    {
        Assert.Equal(Find("ctrl"), Find("ctrl+"));
        Assert.Equal(["Save project as"], Find("ctrl+sh"));
    }

    [Fact]
    public void ACategoryShowsOnlyItsGroupAndWorksWithTheSearch()
    {
        var group = Assert.Single(ShortcutSearch.Find(Groups, "", ShortcutCategory.GameLink));
        Assert.Equal("Game Link", group.Title);
        Assert.Equal("Enable teleport shortcuts in Issues", group.Note);
        Assert.Equal(3, group.Shortcuts.Count);

        Assert.Equal(["Copy / paste in Select or Multi-select"], Find("ctrl", ShortcutCategory.Prefabs));
    }

    [Fact]
    public void ACategoryWithoutTheKeyDoesNotFallBackToText()
    {
        Assert.Empty(Find("s", ShortcutCategory.Snapping));
    }

    [Fact]
    public void PlusSplitsACombinationButStaysAKey()
    {
        Assert.Equal([["Ctrl", "Shift", "S"], ["+"], ["Ctrl", "+"]],
            new Shortcut("Test", "Ctrl+Shift+S", "+", "Ctrl++").Combinations);
    }
}
