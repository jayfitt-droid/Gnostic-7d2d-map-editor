using UnityEngine;

namespace GnosticGameLink;

internal static class GameLinkPlayerHeading
{
    internal static float GetYaw(EntityPlayerLocal player)
    {
        float yaw = player.rotation.y;
        // Use camera yaw to match the game compass while riding.
        var camera = player.playerCamera;
        if (player.AttachedToEntity is EntityVehicle && camera != null)
            yaw = camera.transform.eulerAngles.y;

        return Mathf.Repeat(yaw, 360f);
    }
}
