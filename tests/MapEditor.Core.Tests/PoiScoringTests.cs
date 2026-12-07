using System.Numerics;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;

namespace MapEditor.Core.Tests;

public sealed class PoiScoringTests
{
    private static readonly PrefabInfo Cabin = new("cabin_01", "POIs", new Int3(11, 8, 21), 0, 0, 3, ["wilderness"], null)
    {
        ThemeTags = ["camp"],
    };

    private static World EmptyWorld() => new() { Name = "T", Size = 100, Height = new Grid<ushort>(100, 100) };

    [Fact]
    public void Size_checks_allow_either_orientation()
    {
        Assert.True(PoiScoring.SizeValid(Cabin, 11, 21, 11, 21));
        Assert.True(PoiScoring.SizeValid(Cabin, 21, 11, 21, 11));
        Assert.False(PoiScoring.SizeValid(Cabin, 12, 12, 0, 0));
        Assert.False(PoiScoring.SizeValid(Cabin, 0, 0, 20, 20));
    }

    [Fact]
    public void Repeat_checks_use_the_rotated_grid_centre()
    {
        var scoring = new PoiScoring(EmptyWorld(), PrefabLibrary.Of([Cabin]), new RwgMixer(), static tier => tier, static cap => cap);
        var other = Cabin with { Name = "camp_01", ThemeTags = ["CAMP"] };
        var candidate = scoring.MakeCandidate(other);
        scoring.Register(new PrefabInstance { Name = "CABIN_01", Rotation = 1 });

        var near = new Vector2(64, 55);
        var atLimit = new Vector2(65, 55);
        Assert.False(scoring.NameValid(Cabin, near, 5));
        Assert.True(scoring.NameValid(Cabin, atLimit, 5));
        Assert.True(scoring.NameValid(other, near, 5));
        Assert.False(scoring.ThemeValid(candidate, near, 5));
        Assert.True(scoring.ThemeValid(candidate, atLimit, 5));
    }

    [Fact]
    public void Score_uses_the_first_rule_repeat_count_and_supplied_tier_and_cap()
    {
        var mixer = new RwgMixer();
        mixer.SpawnAdjusts.Add(new SpawnAdjust("CABIN", [], ["forest"], Weight: 3, Bias: 2, MinCount: 2, MaxCount: 2));
        mixer.SpawnAdjusts.Add(new SpawnAdjust("", ["wilderness"], [], Weight: 0, Bias: 0, MinCount: 0, MaxCount: 0));
        var scoring = new PoiScoring(EmptyWorld(), PrefabLibrary.Of([Cabin]), mixer, static tier => tier * 2f, static cap => cap + 1);
        var candidate = scoring.MakeCandidate(Cabin);
        var placed = new PrefabInstance { Name = Cabin.Name };

        Assert.Equal(float.MinValue, scoring.Score(candidate, "desert"));
        Assert.Equal(33f, scoring.Score(candidate, "forest"));
        scoring.Register(placed);
        Assert.Equal(15f, scoring.Score(candidate, "forest"));
        scoring.Register(placed);
        Assert.Equal(9f, scoring.Score(candidate, "forest"));
        scoring.Register(placed);
        Assert.Equal(0f, scoring.Score(candidate, "forest"));
    }
}
