#if GAME2
namespace GnosticGameLink;

public sealed partial class GameLinkMod
{
    private static IEnumerable<PrefabInstance> WorldPrefabs(DynamicPrefabDecorator decorator) =>
        decorator.GetDynamicPrefabs();
}
#endif
