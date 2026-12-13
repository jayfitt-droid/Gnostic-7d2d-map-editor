using MapEditor.Core.Generate;

namespace MapEditor.Core.Tests;

public sealed class StagePlacementCountsTests
{
    [Fact]
    public void Distinct_unchained_features_with_the_same_hash_each_count_once()
    {
        // Feature is sealed and uses object identity hashes. Find a collision with real feature instances.
        var byHash = new Dictionary<int, Feature>();
        for (int i = 0; i < 250_000; i++)
        {
            var feature = new Feature { Kind = FeatureKind.Crater };
            int hash = feature.GetHashCode();
            if (byHash.TryAdd(hash, feature)) continue;

            var first = byHash[hash];
            Assert.NotSame(first, feature);
            Assert.Equal((FeatureKind.Crater, 2), Assert.Single(StagePlacementCounts.Features([first, feature, first])));
            return;
        }

        Assert.Fail("No feature identity hash collision found after 250,000 allocations.");
    }

    [Fact]
    public void A_river_chain_with_three_stamps_counts_once()
    {
        Feature[] chain =
        [
            new() { Chain = 1, Kind = FeatureKind.Lake },
            new() { Chain = 1, Kind = FeatureKind.River },
            new() { Chain = 1, Kind = FeatureKind.River },
        ];

        Assert.Equal((FeatureKind.River, 1), Assert.Single(StagePlacementCounts.Features(chain)));
    }

    [Fact]
    public void No_highways_gives_an_empty_list()
    {
        Assert.Empty(StagePlacementCounts.Highways([]));
    }

    [Fact]
    public void Highway_counts_follow_display_order_and_omit_absent_kinds()
    {
        HighwayRoad[] roads =
        [
            new() { Kind = HighwayKind.Bridge },
            new() { Kind = HighwayKind.Highway },
            new() { Kind = HighwayKind.JoinUp },
            new() { Kind = HighwayKind.Highway },
        ];

        Assert.Equal([(HighwayKind.Highway, 2), (HighwayKind.JoinUp, 1), (HighwayKind.Bridge, 1)],
            StagePlacementCounts.Highways(roads));
    }
}
