using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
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
    public static Result Build(World world, PrefabLibrary library, TownPlan plan, GridRect box,
        GeneratorSettings settings, BridgeOwners? bridges, EditSession session)
    {
        var changed = TownGenerator.Apply(world, library, plan, session, bridges, settings.PlacedWilderness);
        if (changed.IsEmpty) return new(changed, 0);

        GeneratorStages.ClearRoadPlan(settings, session);
        OutskirtStage.BuildDrawn(world, library, plan, box, settings.DrawnOutskirts, session);
        int dropped = FeatureStage.DropWaiting(settings.PlacedFeatures, plan, box, session);
        return new(changed, dropped);
    }
}
