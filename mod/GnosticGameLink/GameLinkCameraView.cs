using UnityEngine;

namespace GnosticGameLink;

/// <summary>Temporarily detaches the player's camera and restores its original view on disposal.</summary>
internal sealed class GameLinkCameraView(EntityPlayerLocal player, Camera camera, GUIWindowManager hud) : IDisposable
{
    private readonly Transform view = camera.transform;
    private readonly Transform parent = camera.transform.parent;
    private readonly Vector3 position = camera.transform.parent == null
        ? camera.transform.position + Origin.position : camera.transform.localPosition;
    private readonly Quaternion rotation = camera.transform.localRotation;
    private readonly int sibling = camera.transform.GetSiblingIndex();
    private readonly int mask = camera.cullingMask;
    private readonly float fov = camera.fieldOfView;
    private readonly float overrideFov = player.OverrideFOV;
    private readonly float lastOverrideFov = player.lastOverrideFOV;
    private readonly Vector3 look = player.OverrideLookAt;
    private readonly bool locked = player.vp_FPCamera.Locked3rdPerson;
    private bool hudHidden;
    private bool detached;

    public void Detach()
    {
        hudHidden = true;
        hud.TempHUDDisable();
        detached = true;
        player.SetCameraAttachedToPlayer(false, true);
        player.ShowHoldingItemLayer(false);
    }

    public void Dispose()
    {
        if (!detached && !hudHidden) return;
        try
        {
            if (detached && view != null)
            {
                view.SetParent(parent, false);
                view.SetSiblingIndex(sibling);
                view.SetLocalPositionAndRotation(parent == null ? position - Origin.position : position, rotation);
            }
            if (detached && player != null)
            {
                player.OverrideFOV = overrideFov;
                player.lastOverrideFOV = lastOverrideFov;
                player.OverrideLookAt = look;
                if (player.vp_FPCamera != null) player.vp_FPCamera.Locked3rdPerson = locked;
            }
        }
        finally
        {
            detached = false;
            if (camera != null)
            {
                camera.cullingMask = mask;
                camera.fieldOfView = fov;
            }
            if (hudHidden && hud != null)
            {
                hudHidden = false;
                hud.ReEnableHUD();
            }
        }
    }
}
