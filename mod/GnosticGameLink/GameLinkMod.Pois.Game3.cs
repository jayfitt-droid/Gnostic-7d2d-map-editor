#if !GAME2
namespace GnosticGameLink;

public sealed partial class GameLinkMod
{
    private static IEnumerable<PrefabInstance> WorldPrefabs(DynamicPrefabDecorator decorator)
    {
        var prefabs = new List<PrefabInstance>();
        decorator.GetWorldPrefabs(prefabs);
        return prefabs;
    }
}
#endif
