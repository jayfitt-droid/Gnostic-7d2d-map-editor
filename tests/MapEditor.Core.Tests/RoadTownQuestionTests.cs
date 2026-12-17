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
    [InlineData(1, "1 planned town is not built yet.")]
    [InlineData(2, "2 planned towns are not built yet.")]
    public void PlanCountsOnlyUnbuiltSites(int unbuilt, string expected)
    {
        List<TownSite> sites = [new() { Built = true }];
        sites.AddRange(Enumerable.Range(0, unbuilt).Select(_ => new TownSite()));

        var question = Assert.IsType<RoadTownQuestion>(RoadTownQuestion.Build(sites, hasBuiltTowns: true, buildPlan: false));
        Assert.Equal(expected + " Roads join only built towns.", question.Text);
        Assert.Equal("Plan roads anyway", question.AnywayLabel);
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "Build roads anyway")]
    public void BuildExplainsThatThePlanWillBeCleared(bool hasBuiltTowns, string? anywayLabel)
    {
        var question = Assert.IsType<RoadTownQuestion>(RoadTownQuestion.Build([new()], hasBuiltTowns, buildPlan: true));
        Assert.Equal("1 planned town is not built yet. Roads join only built towns.\n\n"
            + "Building the towns clears the road plan. Then the editor plans the roads again.", question.Text);
        Assert.Equal(anywayLabel, question.AnywayLabel);
    }

    [Fact]
    public void WarnsWhenBuildingTheTownsTakesDownLaterStages()
    {
        var question = Assert.IsType<RoadTownQuestion>(
            RoadTownQuestion.Build([new()], hasBuiltTowns: true, buildPlan: false, takesDown: true));
        Assert.EndsWith("Building the towns takes down the highways, wilderness POIs and spawns placed by Generate. "
            + "Undo (Ctrl+Z) puts everything back.", question.Text);
        Assert.DoesNotContain("takes down",
            RoadTownQuestion.Build([new()], hasBuiltTowns: true, buildPlan: false)!.Text);
    }

    [Fact]
    public void ReRollWarnsThatBuildingTheTownsDropsThePlanEdits()
    {
        var question = Assert.IsType<RoadTownQuestion>(
            RoadTownQuestion.Build([new()], hasBuiltTowns: true, buildPlan: false, takesDown: true, keepsPlanEdits: true));
        Assert.Contains("Building the towns clears the road plan, with the roads you added or changed.", question.Text);
        Assert.Contains("Building the towns also takes down", question.Text);
    }

    [Fact]
    public void PlanOffersNoBypassWhenThereAreNoBuiltTowns()
    {
        // A hand-built or imported town has no generator site, so the caller reads the built towns from the world.
        var question = Assert.IsType<RoadTownQuestion>(RoadTownQuestion.Build([new()], hasBuiltTowns: false, buildPlan: false));
        Assert.Null(question.AnywayLabel);
    }
}
