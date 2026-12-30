using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.Ops;

/// <summary>What stops the Town tool from drawing a town: another town, an asphalt road or a tunnel in the selection (#1036).</summary>
public static class TownObstacles
{
    /// <summary>
    /// Says what is in the way in <paramref name="selection"/> (grid metres), or null when a town can be planned there.
    /// Gravel roads and other prefabs aren't in the way.
    /// </summary>
    /// <param name="stages">Has the organic towns, whose land counts as well as their street tiles.</param>
    /// <param name="tunnels">Their buffers, including the approaches, are kept clear.</param>
    public static string? Find(World world, PrefabLibrary library, GeneratorSettings stages, GridRect selection,
        IReadOnlyList<PlacedTunnel>? tunnels = null)
    {
        selection = selection.Clamp(world.Size, world.Size);
        var towns = Towns(world, library, stages).Where(t => GroupGroundEdit.Overlaps(t, selection)).ToList();
        bool road = world.Roads is { } roads && HasRoad(roads, selection, towns);
        bool tunnel = TunnelBuffer.Overlaps(tunnels, selection);
        return (towns.Count > 0, road, tunnel) switch
        {
            (true, true, true) => "another town, an asphalt road and a tunnel are in the way",
            (true, true, false) => "another town and an asphalt road are in the way",
            (true, false, true) => "another town and a tunnel are in the way",
            (false, true, true) => "an asphalt road and a tunnel are in the way",
            (true, false, false) => "another town is in the way",
            (false, true, false) => "an asphalt road is in the way",
            (false, false, true) => "a tunnel is in the way",
            _ => null,
        };
    }

    /// <summary>The street tiles in the world and the land of the organic towns that still stand.</summary>
    private static IEnumerable<GridRect> Towns(World world, PrefabLibrary library, GeneratorSettings stages)
    {
        foreach (var p in world.Prefabs)
            if (TownGroups.StreetTileFootprint(world, p, library.Find(p.Name)) is { } tile) yield return tile;
        foreach (var town in OutskirtStage.Standing(world, library, stages.DrawnOutskirts)) yield return town.Area;
        foreach (var site in stages.Sites)
        {
            // A town deleted by hand is still in the list. Its POIs tell whether it stands: a tile on its cells can be a newer
            // town's, and a part is easily left behind.
            if (site.Land is not { } land || site.Outskirts is not { } outskirts
                || !PlacedPrefab.FindMatches(world.Prefabs, outskirts.Prefabs).Any(m => library.Find(m.Prefab.Name) is not { IsPart: true })) continue;
            foreach (var c in land) yield return new GridRect(c[0], c[1], c[0] + 1, c[1] + 1).Scale(TownSiteStage.Cell);
        }
    }

    /// <summary>Whether there is asphalt in <paramref name="area"/> outside the <paramref name="towns"/>, whose streets are their own.</summary>
    private static bool HasRoad(Grid<byte> roads, GridRect area, List<GridRect> towns)
    {
        for (int z = area.Z0; z < area.Z1; z++)
        {
            var row = roads.Row(z);
            for (int x = area.X0; x < area.X1;)
            {
                int next = row[x..area.X1].IndexOf((byte)RoadType.Asphalt);
                if (next < 0) break;
                x += next;
                int town = towns.FindIndex(t => t.Contains(x, z));
                if (town < 0) return true;
                x = towns[town].X1;
            }
        }
        return false;
    }
}
