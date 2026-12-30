using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Localization;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Outskirts;

public static class DrawnTown
{
    public readonly record struct Result(GridRect Changed, int FeaturesDropped);

    /// <summary>
    /// Builds the town in the caller's edit. A changed town invalidates the road plan, and the outskirts record
    /// captures the ground after the tiles are built, before their streets are laid.
    /// </summary>
    /// <param name="tunnels">The tunnels in the world, which a project with Keep areas reads for the order of what stands there.</param>
    public static Result Build(World world, PrefabLibrary library, TownPlan plan, GridRect box,
        GeneratorSettings settings, BridgeOwners? bridges, EditSession session, IReadOnlyList<PlacedTunnel>? tunnels = null)
    {
        if (tunnels is not null && !TunnelBuffer.AreasOf(tunnels).SequenceEqual(plan.Tunnels.Buffer))
            throw new EditRefusedException(LocalizedText.Shared.Get("Tunnel_TownPlanChanged"));
        StandingGround.EnsureOrder(world, settings, bridges?.ToolList, tunnels, session);
        var changed = TownGenerator.Apply(world, library, plan, session, bridges, settings.PlacedWilderness);
        if (changed.IsEmpty) return new(changed, 0);

        GeneratorStages.ClearRoadPlan(settings, session);
        // Also for an ordinary town. A town that was deleted by hand has no place in the order any more.
        OutskirtStage.ForgetGone(world, library, settings.DrawnOutskirts, session, plan.Prefabs);
        OutskirtStage.BuildDrawn(world, library, plan, box, settings.DrawnOutskirts, StandingGround.CountFrom(settings, session), session);
        int dropped = FeatureStage.DropWaiting(settings.PlacedFeatures, plan, box, session);
        return new(changed, dropped);
    }
}
