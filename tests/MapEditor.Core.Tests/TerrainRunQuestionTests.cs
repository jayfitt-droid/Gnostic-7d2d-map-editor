using MapEditor.Core.Generate;

namespace MapEditor.Core.Tests;

public sealed class TerrainRunQuestionTests
{
    private static readonly TerrainRunQuestionInput Empty = new("Generate terrain", BuiltTowns: 0, PlannedToClear: false,
        AreaSites: null, HasFeatures: false, HasRoads: false, HasWild: false, SpawnsLater: false, HasOther: false);

    [Fact]
    public void NothingToClearNeedsNoQuestion()
    {
        Assert.Null(TerrainRunQuestion.Build(Empty));
        Assert.Null(TerrainRunQuestion.Build(Empty with { AreaSites = [] }));
    }

    [Theory]
    [InlineData(1, false, "1 built town will be taken down and the town plan cleared")]
    [InlineData(2, true, "2 built towns will be taken down and the town plan cleared")]
    [InlineData(0, true, "the town plan will be cleared")]
    public void WholeMapListsTownsAndKeepsThePinnedTownNote(int builtTowns, bool plannedToClear, string towns)
    {
        var input = Empty with { Action = "Build World", BuiltTowns = builtTowns, PlannedToClear = plannedToClear };
        Assert.Equal($"New ground clears everything built on it: {towns} (pinned towns stay where the land still fits).\n\nBuild World?",
            TerrainRunQuestion.Build(input));
    }

    [Theory]
    [InlineData(true, "1 built town (Old West) will be taken down for good")]
    [InlineData(false, "1 planned town (Old West) will be dropped")]
    public void AreaNamesOneTown(bool built, string towns)
    {
        var input = Empty with { AreaSites = [new() { Township = "oldwest", Built = built }] };
        Assert.Equal($"New ground clears everything built on it: in or near the area, {towns}.\n\nGenerate terrain?",
            TerrainRunQuestion.Build(input));
    }

    [Fact]
    public void AreaListsBuiltAndPlannedTownsInOrder()
    {
        var input = Empty with
        {
            BuiltTowns = 10,
            AreaSites =
            [
                new() { Township = "oldwest", Built = true },
                new() { Township = "forest_countrytown" },
                new() { Township = "citybig", Built = true },
                new() { Township = "roadside" },
                new() { Township = "wasteland_city", Built = true },
                new() { Township = "bforest_countrytown" },
            ],
        };
        Assert.Equal("New ground clears everything built on it: in or near the area, "
            + "3 built towns (Old West, Big city and Wasteland city) will be taken down for good and "
            + "3 planned towns (Forest village, Roadside stop and Burnt forest village) will be dropped.\n\nGenerate terrain?",
            TerrainRunQuestion.Build(input));
    }

    [Fact]
    public void AreaJoinsAllOtherChangesInStageOrder()
    {
        var input = Empty with
        {
            AreaSites = [], HasFeatures = true, HasRoads = true, HasWild = true, SpawnsLater = true, HasOther = true,
        };
        Assert.Equal("New ground clears everything built on it: in or near the area, "
            + "lakes, rivers, canyons and craters will be taken out (pinned ones come back on the next Features run) and "
            + "every highway will be taken out and "
            + "every wilderness POI and gravel road will be taken out (pinned ones come back on the next Wilderness run) and "
            + "every spawn point from the Spawn points stage, on the whole map, will be taken down and "
            + "every other POI, street tile, bridge, road and spawn point will be taken down.\n\nGenerate terrain?",
            TerrainRunQuestion.Build(input));
    }

    [Fact]
    public void SpawnStageGetsItsOwnLineOfTextOnlyForAnArea()
    {
        var input = Empty with { SpawnsLater = true };
        Assert.Null(TerrainRunQuestion.Build(input));
        Assert.Equal("New ground clears everything built on it: in or near the area, "
            + "every spawn point from the Spawn points stage, on the whole map, will be taken down.\n\nGenerate terrain?",
            TerrainRunQuestion.Build(input with { AreaSites = [] }));
    }
}
