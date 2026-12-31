using MapEditor.Core.Edit;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Outskirts;

/// <summary>
/// Plans the outskirts of the organic towns in a town plan, for the map, the way the Towns stage builds them: after every
/// core, and one after another, so each counts the POIs of those before it. Like <see cref="OutskirtDraft"/>, make it where
/// the world may be read, then plan on any thread.
/// </summary>
public sealed class TownsDraft
{
    /// <summary>As in <see cref="OutskirtDraft"/>.</summary>
    private static readonly Lock OneAtATime = new();

    /// <inheritdoc cref="OutskirtDraft.Layers"/>
    internal GroundLayerPool Layers { get; set; } = GroundLayerPool.Shared;

    private readonly GeneratorData _data;
    private readonly IReadOnlyList<PlannedTown> _towns;
    private readonly IReadOnlyList<PrefabInstance> _groups;
    private readonly TunnelRoom? _tunnels;
    private readonly Func<int, int, bool>? _usable;
    private readonly IReadOnlySet<PrefabInstance>? _leaving;
    private readonly GroundCopy _ground;

    /// <param name="groups">The prefabs of the POI groups planned with the towns.</param>
    /// <param name="usable">Which cells of a town's land it can still use, or null for all.</param>
    /// <param name="leaving">The prefabs in the world that a build takes down first.</param>
    internal TownsDraft(World world, GeneratorData data, IReadOnlyList<PlannedTown> towns, IReadOnlyList<PrefabInstance> groups,
        TunnelRoom? tunnels = null, Func<int, int, bool>? usable = null, IReadOnlySet<PrefabInstance>? leaving = null)
    {
        _leaving = leaving;
        _data = data;
        _towns = towns;
        _groups = groups;
        _tunnels = tunnels;
        _usable = usable;
        _ground = new GroundCopy(world, towns.Where(t => HasOutskirts(t)).Select(t => LandOf(t.Site).Aggregate(t.Plan.Bounds, (r, c) => r.Union(c))), OutskirtDraft.Margin);
    }

    internal static bool HasOutskirts(PlannedTown town) => town.Site.Land is { Count: > 0 } && town.Plan.Tiles.Count > 0;

    /// <summary>The cells an organic town's outskirts may use, in metres.</summary>
    internal static List<GridRect> LandOf(TownSite site, Func<int, int, bool>? usable = null) =>
        [.. (site.Land ?? []).Where(c => usable?.Invoke(c[0], c[1]) != false).Select(c => new GridRect(c[0], c[1], c[0] + 1, c[1] + 1).Scale(TownSiteStage.Cell))];

    /// <summary>Tells <paramref name="planned"/> the outskirts of each organic town as they are ready. The world and the plans aren't changed.</summary>
    /// <exception cref="OperationCanceledException"/>
    public void Plan(IProgress<(PlannedTown Town, OutskirtPlan Outskirts)> planned, CancellationToken cancel = default)
    {
        lock (OneAtATime)
        {
            using var ground = _ground.Open(Layers, cancel);
            Plan(ground.World, ground.Session, planned, cancel);
        }
    }

    private void Plan(World world, EditSession session, IProgress<(PlannedTown Town, OutskirtPlan Outskirts)> planned, CancellationToken cancel)
    {
        if (_leaving is { Count: > 0 }) world.Prefabs.RemoveAll(_leaving.Contains);
        world.Prefabs.AddRange(_groups);
        foreach (var town in _towns)
        {
            cancel.ThrowIfCancellationRequested();
            TownGenerator.Apply(world, _data.Prefabs, town.Plan, session);
        }
        foreach (var town in _towns.Where(HasOutskirts))
        {
            // Without land, the outskirts would take all the ground round the town.
            if (LandOf(town.Site, _usable) is not { Count: > 0 } land) continue;
            if (OutskirtStage.Plan(world, _data.Prefabs, _data.Mixer, _data.Biomes, town.Plan.Township, town.Site.Seed,
                    [.. town.Plan.Tiles.Select(t => t.Cells)], land, [], session, cancel, tunnels: _tunnels, avoidRepeats: town.Plan.AvoidRepeats) is not { } plan) continue;
            planned.Report((town, plan));
            OutskirtBuilder.Apply(world, _data.Prefabs, plan, session);
        }
    }
}
