using MapEditor.Core.IO;

namespace MapEditor.Core.Tests;

public sealed class BundlePickerTests
{
    [Fact]
    public void Reuses_plan_for_the_same_worlds_in_any_order_or_casing()
    {
        var calls = new List<IReadOnlyList<string>>();
        var cache = new BundlePlanCache(worlds =>
        {
            calls.Add(worlds);
            return new BundlePlan([], [], 0, []);
        });

        string alpha = Path.GetFullPath("Alpha");
        string beta = Path.GetFullPath("Beta");
        Assert.Empty(cache.GetPlan([]).Prefabs);
        Assert.Empty(calls);

        var first = cache.GetPlan(["Alpha", beta]);
        Assert.Equal([alpha, beta], Assert.Single(calls).Order(StringComparer.OrdinalIgnoreCase));
        Assert.Same(first, cache.GetPlan([beta.ToUpperInvariant(), alpha + Path.DirectorySeparatorChar, "Alpha"]));
        Assert.Single(calls);

        Assert.NotSame(first, cache.GetPlan([alpha]));
        Assert.Equal(2, calls.Count);
        cache.GetPlan([]);
        Assert.Equal(2, calls.Count);
        cache.GetPlan([alpha]);
        Assert.Equal(3, calls.Count);
    }

    [Fact]
    public void Plans_again_after_invalidate_for_the_same_worlds()
    {
        int calls = 0;
        var cache = new BundlePlanCache(_ =>
        {
            calls++;
            return new BundlePlan([], [], 0, []);
        });

        string alpha = Path.GetFullPath("Alpha");
        cache.GetPlan([alpha]);
        cache.GetPlan([alpha]);
        Assert.Equal(1, calls);

        cache.Invalidate();
        cache.GetPlan([alpha]);
        cache.GetPlan([alpha]);
        Assert.Equal(2, calls);
    }

    [Fact]
    public void Ignores_malformed_paths_and_passes_missing_folders_to_the_planner()
    {
        IReadOnlyList<string>? selection = null;
        var cache = new BundlePlanCache(worlds =>
        {
            selection = worlds;
            return new BundlePlan([], [], 0, []);
        });

        string missing = Path.GetFullPath(Guid.NewGuid().ToString());
        cache.GetPlan(["\0", "", " ", missing]);
        Assert.Equal([missing], selection);
    }

    [Theory]
    [InlineData(0, 0, "0 of 0 selected")]
    [InlineData(2, 4, "2 of 4 selected")]
    [InlineData(4, 4, "4 of 4 selected")]
    public void Shows_selection_count(int selected, int total, string expected) =>
        Assert.Equal(expected, BundlePickerText.SelectionCount(selected, total));

    [Fact]
    public void Shows_prefabs_only_after_selecting_maps()
    {
        var plan = new BundlePlan([], [], 0, []);
        Assert.Equal("Pick one or more maps.", BundlePickerText.PrefabSummary(0, plan));
        Assert.Equal("0 prefabs from LocalPrefabs will be included (0 of the game's own are left out).",
            BundlePickerText.PrefabSummary(1, plan));
    }

    [Fact]
    public void Shows_included_vanilla_excluded_and_missing_prefabs()
    {
        var plan = new BundlePlan([new("local_house", [], false)], ["missing_tower"], 2,
            [new("SomeMod", ["mod_house"]), new(null, ["unknown_house"])]);

        Assert.Equal("""
            1 prefab from LocalPrefabs will be included (2 of the game's own are left out).
            local_house

            Left out, because they aren't from LocalPrefabs. Players must install the listed mods.
            SomeMod: mod_house
            Unknown prefab source: unknown_house

            Not found anywhere, so not included (1): missing_tower
            """.ReplaceLineEndings("\n"), BundlePickerText.PrefabSummary(1, plan));
    }
}
