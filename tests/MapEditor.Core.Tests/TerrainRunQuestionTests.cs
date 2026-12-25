using MapEditor.Core.Generate;
using MapEditor.Core.Messages;

namespace MapEditor.Core.Tests;

public sealed class TerrainRunQuestionTests
{
    private static readonly TerrainRunQuestionInput Empty = new("Valley", BuiltTowns: 0, PlannedToClear: false,
        AreaSites: null, HasFeatures: false, HasRoads: false, HasWild: false, SpawnsLater: false, HasOther: false);

    [Fact]
    public void NothingToClearNeedsNoQuestion()
    {
        Assert.Null(TerrainRunQuestion.Build(Empty));
        Assert.Null(TerrainRunQuestion.Build(Empty with { AreaSites = [] }));
    }

    [Theory]
    [InlineData(1, false, "• 1 built town will be taken down and the town plan cleared.")]
    [InlineData(2, true, "• 2 built towns will be taken down and the town plan cleared.")]
    [InlineData(0, true, "• All planned towns will be cleared.")]
    public void WholeMapListsTownsToTakeDownAndPlansToClear(int builtTowns, bool plannedToClear, string towns)
    {
        var input = Empty with { BuildsWorld = true, BuiltTowns = builtTowns, PlannedToClear = plannedToClear };
        Assert.Equal(new MessageBoxContent("Build the world?", "This replaces the ground in ", "Valley", ".")
        {
            BoxTitle = "New ground clears everything built on it.",
            Box = towns,
        }, TerrainRunQuestion.Build(input));
    }

    [Theory]
    [InlineData(true, "1 built town (Old West) will be taken down for good")]
    [InlineData(false, "1 planned town (Old West) will be dropped")]
    public void AreaNamesOneTown(bool built, string towns)
    {
        var input = Empty with { AreaSites = [new() { Township = "oldwest", Built = built }] };
        Assert.Equal(new MessageBoxContent("Generate terrain?", "This replaces the ground in a part of ", "Valley", ".")
        {
            BoxTitle = "New ground clears everything built on it.",
            Box = $"In or near the area:\n• {towns}.",
        }, TerrainRunQuestion.Build(input));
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
        Assert.Equal("In or near the area:\n"
            + "• 3 built towns (Old West, Big city and Wasteland city) will be taken down for good.\n"
            + "• 3 planned towns (Forest village, Roadside stop and Burnt forest village) will be dropped.",
            TerrainRunQuestion.Build(input)!.Box);
    }

    [Fact]
    public void AreaJoinsAllOtherChangesInStageOrder()
    {
        var input = Empty with
        {
            AreaSites = [], HasFeatures = true, HasRoads = true, HasWild = true, SpawnsLater = true, HasOther = true,
        };
        Assert.Equal("In or near the area:\n"
            + "• Lakes, rivers, canyons and craters will be taken out (ones placed by hand come back on the next Features run).\n"
            + "• Every highway will be taken out.\n"
            + "• Every wilderness POI and gravel road will be taken out (ones placed by hand come back on the next Wilderness run).\n"
            + "• Every spawn point from the Spawn points stage, on the whole map, will be taken down.\n"
            + "• Every other POI, street tile, bridge, road and spawn point will be taken down.",
            TerrainRunQuestion.Build(input)!.Box);
    }

    [Fact]
    public void OtherWorkOnItsOwnIsNotCalledOther() =>
        Assert.Equal("• Every POI, street tile, bridge, road and spawn point will be taken down.",
            TerrainRunQuestion.Build(Empty with { HasOther = true })!.Box);

    [Fact]
    public void SpawnStageGetsItsOwnLineOfTextOnlyForAnArea()
    {
        var input = Empty with { SpawnsLater = true };
        Assert.Null(TerrainRunQuestion.Build(input));
        Assert.Equal("In or near the area:\n• Every spawn point from the Spawn points stage, on the whole map, will be taken down.",
            TerrainRunQuestion.Build(input with { AreaSites = [] })!.Box);
    }

    [Fact]
    public void PlacedGroupsStayAndOnlyLoosePoisGo()
    {
        var question = TerrainRunQuestion.Build(Empty with { HasOther = true, HasGroups = true })!;
        Assert.Equal("New ground clears other work.", question.BoxTitle);
        Assert.Equal("• Loose POIs, street tiles, bridges, roads and spawn points will be taken down.", question.Box);
        Assert.Equal("Placed groups and prefabs on them will stay.", question.Body);
    }
}
