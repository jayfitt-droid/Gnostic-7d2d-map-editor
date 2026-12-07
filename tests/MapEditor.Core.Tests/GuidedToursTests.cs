using MapEditor.Core.Tours;

namespace MapEditor.Core.Tests;

public sealed class GuidedToursTests
{
    [Fact]
    public void NextBackAndClose()
    {
        var runner = new TourRunner(GuidedTours.DrawIslands, _ => false);
        Assert.False(runner.CanGoBack);
        runner.Back();
        Assert.Equal("new-world", runner.Current?.Id);

        runner.Next();
        Assert.Equal("rectangle", runner.Current?.Id);
        Assert.True(runner.CanGoBack);
        runner.Back();
        Assert.Equal("new-world", runner.Current?.Id);

        runner.Close();
        runner.Next();
        runner.Back();
        runner.Update();
        Assert.True(runner.IsFinished);
        Assert.Null(runner.Current);
    }

    [Fact]
    public void CompletingAnActionAdvancesButBackCanReviewIt()
    {
        var state = new HashSet<TourCondition> { TourCondition.WorldOpen, TourCondition.OutsideLandMode };
        var runner = new TourRunner(GuidedTours.StagesAndTools, state.Contains);
        Assert.Equal("terrain", runner.Current?.Id);
        runner.Update();
        Assert.Equal("terrain", runner.Current?.Id);

        state.Add(TourCondition.TerrainGenerated);
        runner.Update();
        Assert.Equal("raise", runner.Current?.Id);
        runner.Back();
        runner.Update();
        Assert.Equal("terrain", runner.Current?.Id);
        runner.Next();
        Assert.Equal("raise", runner.Current?.Id);
    }

    [Theory]
    [InlineData(false, "terrain")]
    [InlineData(true, "move-poi")]
    public void WorldTourAdvancesWhenLeavingLandMode(bool changeWorld, string nextStep)
    {
        var state = new HashSet<TourCondition> { TourCondition.WorldOpen };
        var tour = changeWorld ? GuidedTours.ChangeWorld : GuidedTours.StagesAndTools;
        var runner = new TourRunner(tour, state.Contains);
        Assert.Equal("leave-land", runner.Current?.Id);

        state.Add(TourCondition.OutsideLandMode);
        runner.Update();
        Assert.Equal(nextStep, runner.Current?.Id);
        Assert.False(runner.CanGoBack);
    }

    [Theory]
    [InlineData(false, "terrain")]
    [InlineData(true, "move-poi")]
    public void WorldTourSkipsLeaveLandOutsideLandMode(bool changeWorld, string firstStep)
    {
        var state = new HashSet<TourCondition> { TourCondition.WorldOpen, TourCondition.OutsideLandMode };
        var tour = changeWorld ? GuidedTours.ChangeWorld : GuidedTours.StagesAndTools;
        var runner = new TourRunner(tour, state.Contains);
        Assert.Equal(firstStep, runner.Current?.Id);
        Assert.False(runner.CanGoBack);
    }

    [Theory]
    [InlineData(false, "rectangle")]
    [InlineData(true, "import-picture")]
    public void DrawingTourWaitsForADrawnWorld(bool tracePicture, string firstDrawingStep)
    {
        var state = new HashSet<TourCondition> { TourCondition.OutsideLandMode };
        var tour = tracePicture ? GuidedTours.TracePicture : GuidedTours.DrawIslands;
        var runner = new TourRunner(tour, state.Contains);
        Assert.Equal("new-world", runner.Current?.Id);

        state.Add(TourCondition.WorldOpen);
        runner.Update();
        Assert.Equal("new-world", runner.Current?.Id);
        Assert.Equal("new-world", new TourRunner(tour, state.Contains).Current?.Id);

        state.Add(TourCondition.DrawnWorldOpen);
        state.Remove(TourCondition.OutsideLandMode);
        runner.Update();
        Assert.Equal(firstDrawingStep, runner.Current?.Id);
        Assert.False(runner.CanGoBack);
    }

    [Fact]
    public void IslandsTourFromOfferEndsWithATipAfterBuildWorld()
    {
        var state = new HashSet<TourCondition> { TourCondition.WorldOpen, TourCondition.DrawnWorldOpen };
        var runner = new TourRunner(GuidedTours.DrawIslands, state.Contains);
        Assert.Equal("rectangle", runner.Current?.Id);

        state.Add(TourCondition.LandBoxDrawn);
        runner.Update();
        Assert.Equal("select-boxes", runner.Current?.Id);
        runner.Next();
        Assert.Equal("build-world", runner.Current?.Id);
        runner.Update();
        Assert.Equal("build-world", runner.Current?.Id);

        state.UnionWith([TourCondition.OutsideLandMode, TourCondition.DrawnTerrainBuilt, TourCondition.TerrainGenerated]);
        runner.Update();
        Assert.Equal("next-tour", runner.Current?.Id);
        Assert.Contains("Help > Guided tours > Stages and tools together", runner.Tip?.Body);
        Assert.Equal("next-tour", new TourRunner(GuidedTours.DrawIslands, state.Contains).Current?.Id);

        runner.Next();
        Assert.True(runner.IsFinished);
    }

    [Fact]
    public void IslandsTourHasOnlyDrawingStepsAndAnUnanchoredFinalTip()
    {
        Assert.Equal(
            [TourTarget.NewWorld, TourTarget.Rectangle, TourTarget.SelectBoxes, TourTarget.BuildWorld, TourTarget.None],
            GuidedTours.DrawIslands.Steps.Select(step => step.Target));
    }

    [Fact]
    public void TerrainTipTextFollowsTheBuiltWorldWhileShown()
    {
        var state = new HashSet<TourCondition> { TourCondition.WorldOpen, TourCondition.DrawnWorldOpen, TourCondition.OutsideLandMode };
        var runner = new TourRunner(GuidedTours.TracePicture, state.Contains);
        Assert.Equal("terrain", runner.Current?.Id);
        var before = runner.Tip;

        state.Add(TourCondition.DrawnTerrainBuilt);
        runner.Update();
        Assert.Equal("terrain", runner.Current?.Id);
        Assert.NotEqual(before, runner.Tip);
        Assert.Equal("Build World made the terrain. Click Next.", runner.Tip?.Body);

        state.Remove(TourCondition.DrawnTerrainBuilt);
        runner.Update();
        Assert.Equal("terrain", runner.Current?.Id);
        Assert.Equal(before, runner.Tip);

        state.UnionWith([TourCondition.DrawnTerrainBuilt, TourCondition.TerrainGenerated]);
        runner = new TourRunner(GuidedTours.TracePicture, state.Contains);
        Assert.Equal("terrain", runner.Current?.Id);
        Assert.Equal("Build World made the terrain. Click Next.", runner.Tip?.Body);
        runner.Next();
        Assert.Equal("town-sites", runner.Current?.Id);
    }

    [Fact]
    public void TipDoesNotChangeWhenTheStepTextIgnoresTheWorld()
    {
        var state = new HashSet<TourCondition> { TourCondition.WorldOpen, TourCondition.DrawnWorldOpen };
        var runner = new TourRunner(GuidedTours.DrawIslands, state.Contains);
        Assert.Equal("rectangle", runner.Current?.Id);
        var before = runner.Tip;

        state.Add(TourCondition.PictureImported);
        runner.Update();
        Assert.Equal(before, runner.Tip);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LastStepFinishesByNextOrExport(bool exported)
    {
        var runner = new TourRunner(GuidedTours.StagesAndTools,
            condition => condition == TourCondition.Exported && exported);
        for (int i = 1; i < GuidedTours.StagesAndTools.Steps.Count; i++) runner.Next();
        if (exported)
        {
            // Forward navigation skips an export already completed.
            Assert.True(runner.IsFinished);
        }
        else
        {
            Assert.Equal("export", runner.Current?.Id);
            runner.Next();
            Assert.True(runner.IsFinished);
        }
        Assert.Null(runner.Current);
    }

    [Fact]
    public void ExportCompletesTheCurrentStep()
    {
        var state = new HashSet<TourCondition>(Enum.GetValues<TourCondition>());
        state.Remove(TourCondition.Exported);
        var runner = new TourRunner(GuidedTours.StagesAndTools, state.Contains);
        Assert.Equal("export", runner.Current?.Id);
        state.Add(TourCondition.Exported);
        runner.Update();
        Assert.True(runner.IsFinished);
    }

    [Fact]
    public void TracePictureAdvancesAfterImportAndApply()
    {
        var state = new HashSet<TourCondition> { TourCondition.WorldOpen, TourCondition.DrawnWorldOpen };
        var runner = new TourRunner(GuidedTours.TracePicture, state.Contains);
        Assert.Equal("import-picture", runner.Current?.Id);

        state.Add(TourCondition.PictureImported);
        runner.Update();
        Assert.Equal("picture", runner.Current?.Id);
        runner.Next();
        Assert.Equal("trace", runner.Current?.Id);

        state.Add(TourCondition.PictureTraced);
        runner.Update();
        Assert.Equal("fix-coast", runner.Current?.Id);
        runner.Next();
        Assert.Equal("build-world", runner.Current?.Id);
    }

    [Fact]
    public void TracePictureSkipsLandStepsWhenLeavingLandMode()
    {
        var state = new HashSet<TourCondition> { TourCondition.WorldOpen, TourCondition.DrawnWorldOpen };
        var runner = new TourRunner(GuidedTours.TracePicture, state.Contains);
        Assert.Equal("import-picture", runner.Current?.Id);

        state.Add(TourCondition.OutsideLandMode);
        runner.Update();
        Assert.Equal("terrain", runner.Current?.Id);
        Assert.False(runner.CanGoBack);
    }

    [Fact]
    public void ChangeWorldAdvancesAfterOpenMoveReplaceAndFreshSpawns()
    {
        var state = new HashSet<TourCondition> { TourCondition.OutsideLandMode };
        var runner = new TourRunner(GuidedTours.ChangeWorld, state.Contains);
        Assert.Equal("open-world", runner.Current?.Id);

        state.UnionWith([TourCondition.WorldOpen, TourCondition.SpawnsGenerated]);
        runner.Update();
        Assert.Equal("move-poi", runner.Current?.Id);

        state.Add(TourCondition.PrefabMoved);
        runner.Update();
        Assert.Equal("replace-poi", runner.Current?.Id);

        state.Add(TourCondition.PrefabReplaced);
        runner.Update();
        Assert.Equal("spawns", runner.Current?.Id);

        state.Add(TourCondition.SpawnStageRan);
        runner.Update();
        Assert.Equal("validate", runner.Current?.Id);
    }

    [Fact]
    public void ChangeWorldSkipsOpenWithAWorldAlreadyOpen()
    {
        var state = new HashSet<TourCondition> { TourCondition.WorldOpen, TourCondition.OutsideLandMode };
        var runner = new TourRunner(GuidedTours.ChangeWorld, state.Contains);
        Assert.Equal("move-poi", runner.Current?.Id);
        Assert.False(runner.CanGoBack);
    }

    [Fact]
    public void OnlyMatchingTargetsKeepTheTourOnAWorldChange()
    {
        var targets = Enum.GetValues<TourTarget>();
        Assert.Equal([TourTarget.NewWorld], targets.Where(target => target.MatchesWorldChange(creating: true)));
        Assert.Equal([TourTarget.OpenWorld], targets.Where(target => target.MatchesWorldChange(creating: false)));
    }

    [Fact]
    public void StepsHaveUniqueIdsAndText()
    {
        Tour[] tours = [GuidedTours.DrawIslands, GuidedTours.StagesAndTools, GuidedTours.TracePicture, GuidedTours.ChangeWorld];
        Assert.All(tours, tour =>
        {
            Assert.Equal(tour.Steps.Count, tour.Steps.Select(step => step.Id).Distinct().Count());
            Assert.All(tour.Steps, step =>
            {
                Assert.False(string.IsNullOrWhiteSpace(step.Title));
                Assert.False(string.IsNullOrWhiteSpace(step.Text));
            });
        });
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void OfferForNewWorldDependsOnImmediateGeneration(bool generate, bool offer)
    {
        Assert.Equal(offer, TourOffer.ForNewWorld(generate));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void OfferStaysOpenUntilGenerationStarts(bool generateRunning, bool staysOpen)
    {
        Assert.Equal(staysOpen, TourOffer.StaysOpen(generateRunning));
    }

    [Theory]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, false, false, true)]
    [InlineData(true, false, false, false)]
    public void OfferFollowsTheSavedChoice(bool dismissed, bool started, bool dontShowAgain, bool showAgain)
    {
        Assert.Equal(!dismissed, TourOffer.ShouldShow(dismissed));
        Assert.Equal(showAgain, TourOffer.ShouldShow(TourOffer.IsDismissed(dismissed, started, dontShowAgain)));
    }
}
