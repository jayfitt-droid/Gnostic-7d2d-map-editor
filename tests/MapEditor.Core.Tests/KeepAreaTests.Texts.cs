using MapEditor.Core.Edit;
using MapEditor.Core.Generate;
using MapEditor.Core.Layout;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

// What the editor asks and says about Keep areas.
public sealed partial class KeepAreaTests
{
    [Fact]
    public void The_terrain_question_counts_everything_without_keep_areas()
    {
        Everything();
        _settings.Sites.Add(new() { Township = "town", Cells = [[1, 1]] });
        _settings.GroupSites = [new GroupSite("a", "A", 100, 100, 0, 60, 40)];
        var all = _stages.WhatTerrainClears(Library, null);
        Assert.Equal((_settings.Sites.Count(s => s.Built), true, null), (all.BuiltTowns, all.PlannedToClear, all.AreaSites));
        Assert.Equal((true, true, true, false, true), (all.HasFeatures, all.HasRoads, all.HasWild, all.SpawnsLater, all.HasOther));
        Assert.Equal((TownOutput.Groups(_world).Count, 1, false, false), (all.BuiltGroups, all.PlannedGroups, all.HasKeepAreas, all.BuildsWorld));

        var part = _stages.WhatTerrainClears(Library, new GridRect(0, 0, 100, 100));
        Assert.True(part.SpawnsLater);
        Assert.False(part.PlannedToClear);
        Assert.Equal(TownSiteStage.UnderNewGround(_settings.Sites, TerrainStage.RunRegion(new GridRect(0, 0, 100, 100), Size)), part.AreaSites);
    }

    [Fact]
    public void The_terrain_question_leaves_out_what_stays()
    {
        Everything();
        Keep(new GridRect(0, 0, Size, Size));
        Assert.Null(TerrainRunQuestion.Build(_stages.WhatTerrainClears(Library, null)));
        Assert.Null(TerrainRunQuestion.Build(_stages.WhatTerrainClears(Library, new GridRect(400, 400, 600, 600))));
        Assert.Equal((0, 0, false), _stages.TownsToTakeDown());

        Keep();
        Assert.Equal((_settings.Sites.Count(s => s.Built), TownOutput.Groups(_world).Count, true), _stages.TownsToTakeDown());
    }

    /// <summary>The question names a kind only if the run takes one of it down or cuts it.</summary>
    [Fact]
    public void The_terrain_question_agrees_with_the_run()
    {
        Everything();
        Keep(Box);
        var asked = _stages.WhatTerrainClears(Library, null);
        var toGo = _stages.TownsToTakeDown();
        int towns = _settings.Sites.Count, groups = TownOutput.Groups(_world).Count;
        Run(s => _stages.Terrain(s));
        Assert.True(asked.HasKeepAreas);
        Assert.Equal((towns - _settings.Sites.Count, groups - TownOutput.Groups(_world).Count), (asked.BuiltTowns, asked.BuiltGroups));
        Assert.Equal((asked.BuiltTowns, asked.BuiltGroups, true), toGo);
        Assert.Equal((0, 0, false), _stages.TownsToTakeDown());
        // Nothing more to take down on the same ground.
        var again = _stages.WhatTerrainClears(Library, null);
        Assert.Equal((0, 0, false, false, false), (again.BuiltTowns, again.BuiltGroups, again.HasFeatures, again.HasRoads, again.HasWild));
    }

    [Fact]
    public void Drawing_an_area_changes_nothing_else_and_undo_covers_it()
    {
        Everything();
        _settings.RoadPlan = new RoadPlan(1, false, [], [], []);
        var before = Take();
        var (done, plan) = (_settings.Done.ToArray(), _settings.RoadPlan);
        Keep(Box);
        Assert.Equal(done, _settings.Done);
        Assert.Same(plan, _settings.RoadPlan);
        AssertWorld(before, Take());
        _undo.Undo();
        Assert.Empty(_settings.KeepAreas);
        Assert.Equal(before.Settings, Take().Settings);
        _undo.Redo();
        Assert.Single(_settings.KeepAreas);
    }

    [Fact]
    public void Undoing_an_area_leaves_a_seed_typed_after_it()
    {
        Run(s => GeneratorEditState.SetKeepAreas(s, _settings, [KeepArea.Box(Box)]));
        _settings.Terrain.Seed = 555;
        _undo.Undo();
        Assert.Empty(_settings.KeepAreas);
        Assert.Equal(555, _settings.Terrain.Seed);
        _undo.Redo();
        Assert.Single(_settings.KeepAreas);
    }

    [Fact]
    public void The_question_says_what_stays()
    {
        var input = new TerrainRunQuestionInput("Valley", 2, false, null, true, true, true, false, true) { HasKeepAreas = true };
        var question = TerrainRunQuestion.Build(input)!;
        Assert.Equal("New ground clears everything built outside the Keep areas.", question.BoxTitle);
        Assert.Contains("• Every highway outside the Keep areas will be taken out.", question.Box, StringComparison.Ordinal);
        Assert.Equal(GenerateSettingsText.KeepAreasStay, question.Body);
        Assert.DoesNotContain("Keep area", TerrainRunQuestion.Build(input with { HasKeepAreas = false })!.ToString(), StringComparison.Ordinal);

        Assert.EndsWith(GenerateSettingsText.KeepAreasStay, GenerateSettingsText.ReplanTownsQuestion(1, 0, reroll: false, keepAreas: true).Body, StringComparison.Ordinal);
        Assert.DoesNotContain("Keep area", GenerateSettingsText.ReplanTownsQuestion(1, 0, reroll: false).ToString(), StringComparison.Ordinal);
        Assert.Contains("Keep areas", GenerateSettingsText.ImportOverKeepAreasQuestion("Valley").ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_text_says_what_stayed()
    {
        Assert.Equal("", GenerateSettingsText.Kept(KeptItems.None));
        Assert.Equal(" Keep areas: 1 town stayed.", GenerateSettingsText.Kept(new(Towns: 1)));
        Assert.Equal(" Keep areas: 2 towns, 5 roads and 1 spawn point stayed.", GenerateSettingsText.Kept(new(Towns: 2, Highways: 5, Spawns: 1)));
        Assert.Equal("Every road this stage laid was taken out.", GenerateSettingsText.Removed(GeneratorStage.Highways, KeptItems.None));
        Assert.Equal("The roads this stage laid outside the Keep areas were taken out. Keep areas: 2 roads stayed.",
            GenerateSettingsText.Removed(GeneratorStage.Highways, new(Highways: 2)));
        Assert.Equal("", GenerateSettingsText.KeepAreasLeft(0));
        Assert.Equal(" The Keep areas stayed as they were.", GenerateSettingsText.KeepAreasLeft(2));
        Assert.Equal(["", "1 area", "2 areas"], new[] { 0, 1, 2 }.Select(GenerateSettingsText.KeepAreaCount));
        Assert.Equal(new KeptItems(Towns: 2, Highways: 5, Spawns: 1), new KeptItems(Towns: 2, Highways: 3).Or(new(Towns: 1, Highways: 5, Spawns: 1)));
    }

    [Fact]
    public void The_map_card_tells_what_the_tool_does_now()
    {
        static string Text(ToolCard card) => string.Concat(card.Instruction.Select(s => s.Text));
        Assert.Contains("draw a Keep area", Text(ToolCards.KeepArea(false, null)), StringComparison.Ordinal);
        Assert.Contains("trace a Keep area", Text(ToolCards.KeepArea(true, null)), StringComparison.Ordinal);
        Assert.Contains("resize", Text(ToolCards.KeepArea(true, true)), StringComparison.Ordinal);
        Assert.DoesNotContain("resize", Text(ToolCards.KeepArea(false, false)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(900, true, false, false, 248, 128)]
    [InlineData(900, true, true, true, 248, 128)]
    [InlineData(700, true, true, true, 156, 76)]
    [InlineData(560, true, true, true, 48, 64)]
    [InlineData(500, true, false, true, 112, 64)]
    [InlineData(300, true, true, true, 48, 32)]
    public void Open_sections_leave_room_for_the_stage(double panel, bool world, bool areas, bool list, double worldHeight, double listHeight) =>
        Assert.Equal((worldHeight, listHeight), GeneratePanelHeight.Largest(panel, world, areas, list));
}
