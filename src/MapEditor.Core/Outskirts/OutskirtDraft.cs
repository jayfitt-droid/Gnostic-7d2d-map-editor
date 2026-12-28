using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Outskirts;

/// <summary>
/// Plans the outskirts of a town that isn't built yet, for the Town tool. Those of a big town take a second or two, so
/// they are planned on a copy of the ground near it: make the draft where the world may be read, then plan on any thread.
/// </summary>
public sealed class OutskirtDraft
{
    /// <summary>
    /// How far past a town, its land and its link roads the ground is copied, in metres: further than the blend round the
    /// tiles, the banks of the roads and the smoothing of the ground reach.
    /// </summary>
    internal const int Margin = 200;

    /// <summary>A plan on a big map holds much memory, so a new one waits until the one it replaces has stopped.</summary>
    private static readonly Lock OneAtATime = new();

    /// <summary>Where the layers to plan on come from. Tests use their own.</summary>
    internal GroundLayerPool Layers { get; set; } = GroundLayerPool.Shared;

    private readonly GroundCopy _ground;
    private readonly TownPlan _town;
    private readonly GridRect _land;

    public OutskirtDraft(World world, TownPlan town, GridRect land)
    {
        _town = town.Copy();
        _land = land;
        var near = town.Roads.SelectMany(r => r.Points).Aggregate(land.Union(town.Bounds), (r, p) => r.Union(new((int)p.X, (int)p.Y, (int)p.X + 1, (int)p.Y + 1)));
        _ground = new GroundCopy(world, [near, .. town.Replaced.Select(o => o.Area)], Margin,
            // Where a replaced town goes, a lake can fill its ground again (#952).
            fillsWater: town.Replaced.Count > 0);
    }

    /// <summary>The planned outskirts, or null when the plan has no town. The world isn't changed.</summary>
    /// <exception cref="OperationCanceledException"/>
    public OutskirtPlan? Plan(PrefabLibrary library, RwgMixer mixer, BiomeTable biomes, CancellationToken cancel = default)
    {
        if (_town.Tiles.Count == 0) return null;
        lock (OneAtATime)
        {
            using var ground = _ground.Open(Layers, cancel);
            return Plan(ground.World, ground.Session, library, mixer, biomes, cancel);
        }
    }

    private OutskirtPlan? Plan(World world, EditSession session, PrefabLibrary library, RwgMixer mixer, BiomeTable biomes, CancellationToken cancel)
    {
        TownGenerator.Apply(world, library, _town, session);
        return OutskirtStage.Plan(world, library, mixer, biomes, _town.Township, _town.Seed, [.. _town.Tiles.Select(t => t.Cells)], [_land], _town.Roads, session, cancel, _town.AddParts, _town.BridgeAreas, _town.Ramps);
    }

    /// <summary>Reads what the planning needs of every POI ahead, so that the first plan doesn't wait for it.</summary>
    public static void ReadPois(PrefabLibrary library) => PoiAccess.ReadAll(library);
}
