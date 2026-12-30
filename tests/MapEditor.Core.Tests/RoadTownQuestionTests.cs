using MapEditor.Core.Generate;

namespace MapEditor.Core.Tests;

public sealed class RoadTownQuestionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoUnbuiltSitesNeedsNoQuestion(bool buildPlan)
    {
        Assert.Null(RoadTownQuestion.Build([], hasBuiltTowns: false, buildPlan));
        Assert.Null(RoadTownQuestion.Build([new() { Built = true }], hasBuiltTowns: true, buildPlan));
    }

    [Theory]
    [InlineData(1, "1 planned town isn't built yet.")]
    [InlineData(2, "2 planned towns aren't built yet.")]
    public void PlanCountsOnlyUnbuiltSites(int unbuilt, string expected)
    {
        List<TownSite> sites = [new() { Built = true }];
        sites.AddRange(Enumerable.Range(0, unbuilt).Select(_ => new TownSite()));

        var question = Assert.IsType<RoadTownQuestion>(RoadTownQuestion.Build(sites, hasBuiltTowns: true, buildPlan: false));
        Assert.Equal(expected + " Roads join only built towns.", question.Content.Line);
        Assert.Equal("", question.Content.BoxTitle + question.Content.Box);
        Assert.Equal("Plan roads anyway", question.AnywayLabel);
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "Build roads anyway")]
    public void BuildExplainsThatThePlanWillBeCleared(bool hasBuiltTowns, string? anywayLabel)
    {
        var question = Assert.IsType<RoadTownQuestion>(RoadTownQuestion.Build([new()], hasBuiltTowns, buildPlan: true));
        Assert.Equal("Building the towns clears the road plan.", question.Content.BoxTitle);
        Assert.Equal("Then the editor plans the roads again.", question.Content.Box);
        Assert.Equal(anywayLabel, question.AnywayLabel);
    }

    [Fact]
    public void WarnsWhenBuildingTheTownsTakesDownLaterStages()
    {
        var question = Assert.IsType<RoadTownQuestion>(
            RoadTownQuestion.Build([new()], hasBuiltTowns: true, buildPlan: false, takesDown: true));
        Assert.Equal("Building the towns takes down the highways, wilderness POIs and spawns placed by Generate.", question.Content.BoxTitle);
        Assert.Equal("Undo (Ctrl+Z) puts everything back.", question.Content.Box);
        Assert.DoesNotContain("takes down",
            RoadTownQuestion.Build([new()], hasBuiltTowns: true, buildPlan: false)!.Content.ToText());
    }

    [Fact]
    public void ReRollWarnsThatBuildingTheTownsDropsThePlanEdits()
    {
        var question = Assert.IsType<RoadTownQuestion>(
            RoadTownQuestion.Build([new()], hasBuiltTowns: true, buildPlan: false, takesDown: true, keepsPlanEdits: true));
        Assert.Equal("Building the towns clears the road plan, with the roads you added or changed.", question.Content.BoxTitle);
        Assert.Equal("Re-roll then plans all the roads again. Building the towns also takes down the highways, wilderness POIs and "
            + "spawns placed by Generate. Undo (Ctrl+Z) puts everything back.", question.Content.Box);
    }

    [Fact]
    public void PlanOffersNoBypassWhenThereAreNoBuiltTowns()
    {
        // A hand-built or imported town has no generator site, so the caller reads the built towns from the world.
        var question = Assert.IsType<RoadTownQuestion>(RoadTownQuestion.Build([new()], hasBuiltTowns: false, buildPlan: false));
        Assert.Null(question.AnywayLabel);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Building_first_leaves_the_keep_areas_alone(bool buildPlan)
    {
        string Text(bool keepAreas) => RoadTownQuestion.Build([new()], hasBuiltTowns: true, buildPlan, takesDown: true, keepAreas: keepAreas)!.Content.ToText();
        Assert.Contains("placed by Generate outside the Keep areas.", Text(true));
        Assert.DoesNotContain("Keep areas", Text(false));
    }
}
