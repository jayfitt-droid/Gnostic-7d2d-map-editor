#if GAME2
using Platform;
using UnityEngine;

namespace GnosticGameLink;

public sealed partial class GameLinkMod
{
    private static bool TrySetPoiWaypoint(EntityPlayerLocal player, PrefabInstance instance)
    {
        var waypoint = new ConsoleCmdPOIWaypoints.POIWaypoint
        {
            pos = instance.boundingBoxPosition + instance.boundingBoxSize / 2,
            icon = "ui_game_symbol_map_trader",
        };
        waypoint.name.Update(instance.prefab.PrefabName, PlatformManager.MultiPlatform.User.PlatformUserId);
        if (player.Waypoints.ContainsWaypoint(waypoint)) return false;

        var marker = NavObjectManager.Instance.RegisterNavObject("waypoint", waypoint.pos, waypoint.icon, hiddenOnCompass: false);
        marker.name = waypoint.name.Text;
        marker.OverrideColor = Color.cyan;
        marker.UseOverrideColor = true;
        marker.IsActive = true;
        waypoint.navObject = marker;
        player.Waypoints.Collection.Add(waypoint);
        return true;
    }
}
#endif
