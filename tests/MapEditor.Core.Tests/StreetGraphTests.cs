using System.Numerics;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.Tests;

public sealed class StreetGraphTests
{
    /// <summary>A street along x from 0 to 120, in 12 m pieces, that starts at the town.</summary>
    private static (StreetGraph Graph, List<int> Nodes) Straight()
    {
        var graph = new StreetGraph();
        var nodes = new List<int> { graph.AddNode(new(0, 0), root: true) };
        for (int i = 1; i <= 10; i++)
        {
            nodes.Add(graph.AddNode(new(i * 12, 0)));
            graph.Connect(nodes[i - 1], nodes[i]);
        }
        return (graph, nodes);
    }

    [Fact]
    public void A_street_that_would_cross_another_ends_on_it_in_a_junction()
    {
        var (graph, _) = Straight();
        int from = graph.AddNode(new(54, -8), root: true);

        var (result, node) = graph.Grow(from, new(54, 8), 0);

        Assert.Equal(StreetGraph.Growth.Joined, result);
        Assert.Equal(3, graph.Next(node).Count);
        Assert.Equal(0, graph.At(node).Y, 3);
    }

    [Fact]
    public void Trim_takes_off_the_end_that_nothing_uses()
    {
        var (graph, nodes) = Straight();

        graph.Trim([new(60, 0)], null);

        Assert.NotEmpty(graph.Next(nodes[4]));
        Assert.Empty(graph.Next(nodes[10]));
    }
}
