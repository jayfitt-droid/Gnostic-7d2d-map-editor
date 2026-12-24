using MapEditor.Core.GameData;

namespace MapEditor.Core.Tests;

/// <summary>Which stamp is selected after a game folder loads (#843).</summary>
public sealed class StampSelectionTests
{
    private static readonly string[] Names = ["canyon_01", "lake_01", "mountains_01", "mountains_02"];

    [Theory]
    [InlineData("lake_01")]
    [InlineData("mountains_02")]
    public void Keeps_the_stamp_when_the_new_folder_has_it(string previous) =>
        Assert.Equal(previous, StampLibrary.ChooseSelection(Names, previous));

    [Fact]
    public void Keeps_the_stamp_under_the_new_folders_spelling() =>
        Assert.Equal("lake_01", StampLibrary.ChooseSelection(Names, "Lake_01"));

    [Fact]
    public void Selects_the_first_mountain_when_the_stamp_is_missing() =>
        Assert.Equal("mountains_01", StampLibrary.ChooseSelection(Names, "river_01"));

    [Fact]
    public void Selects_the_first_mountain_when_nothing_was_selected() =>
        Assert.Equal("mountains_01", StampLibrary.ChooseSelection(Names, null));

    [Fact]
    public void Selects_the_first_stamp_when_there_is_no_mountain() =>
        Assert.Equal("canyon_01", StampLibrary.ChooseSelection(["canyon_01", "lake_01"], "river_01"));

    [Fact]
    public void Selects_nothing_when_there_are_no_stamps() =>
        Assert.Null(StampLibrary.ChooseSelection([], "lake_01"));
}
