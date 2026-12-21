using MapEditor.Core.GameLink;
using UnityEngine;

namespace GnosticGameLink;

internal static class GameLinkFlight
{
    private const float LookAhead = 30f;
    private const float Tilt = 12f;
    private const int ViewRadius = 12;
    private const float StableStartSeconds = 1f;

    public static IEnumerator<object> Fly(World world, EntityPlayerLocal player, Camera camera, GUIWindowManager hud,
        GameLinkFlightRequest request, Vector3i min, Vector3i max, string id, bool protect)
    {
        var points = request.Points.Select(p => new Vector3(p.X, p.Y, p.Z)).ToArray();
        var distances = new double[points.Length];
        for (int i = 1; i < points.Length; i++)
            distances[i] = distances[i - 1] + Vector3.Distance(points[i - 1], points[i]);
        double length = distances[distances.Length - 1];

        var manager = world.m_ChunkManager;
        var view = camera.transform;
        var cameraView = new GameLinkCameraView(player, camera, hud);
        ChunkManager.ChunkObserver? observer = null;
        ChunkManager.ChunkObserver? previousObserver = null;
        GameLinkPlayerProtection? protection = null;
        Quaternion rotation = view.rotation;
        string reason = "interrupted";
        Log.Out($"[Gnostic Game Link] Flight {id} started, the player is {(protect ? "protected" : "not protected")}.");
        try
        {
            // Before the wait for the start chunks: the player can be attacked from the first frame (#777).
            if (protect) protection = new GameLinkPlayerProtection(player);
            var start = points[0];
            var observerChunk = ChunkAt(start);
            observer = manager.AddChunkObserver(start, true, ViewRadius, -1);
            cameraView.Detach();
            var area = (
                World.toChunkXZ(Math.Max(min.x, (int)Math.Floor(start.x) - 16)),
                World.toChunkXZ(Math.Max(min.z, (int)Math.Floor(start.z) - 16)),
                World.toChunkXZ(Math.Min(max.x, (int)Math.Floor(start.x) + 16)),
                World.toChunkXZ(Math.Min(max.z, (int)Math.Floor(start.z) + 16)));
            float nextCheck = Time.realtimeSinceStartup;
            float deadline = nextCheck + GameLinkCapture.MaximumRenderSeconds;
            float readySince = -1f;
            while (true)
            {
                if (StopReason() is { } stopped)
                {
                    reason = stopped;
                    yield break;
                }
                PositionCamera(0);
                float now = Time.realtimeSinceStartup;
                if (now >= nextCheck)
                {
                    // As for a picture: the chunks must stay drawn for a second, as the flags can be set too early.
                    if (!GameLinkCapture.TargetChunksAreDrawn(world.ChunkCache, area)) readySince = -1f;
                    else if (readySince < 0f) readySince = now;
                    else if (now - readySince >= StableStartSeconds) break;
                    nextCheck = now + 0.25f;
                }
                if (now >= deadline)
                {
                    reason = "start chunks did not finish drawing";
                    yield break;
                }
                yield return null!;
            }

            float started = Time.realtimeSinceStartup;
            while (true)
            {
                if (StopReason() is { } stopped)
                {
                    reason = stopped;
                    yield break;
                }

                double distance = Math.Min(length, (Time.realtimeSinceStartup - started) * request.Speed);
                PositionCamera(distance);
                if (distance >= length)
                {
                    reason = "reached the end";
                    yield break;
                }

                Vector3 ahead = At(Math.Min(length, distance + LookAhead));
                var nextChunk = ChunkAt(ahead);
                if (nextChunk != observerChunk)
                {
                    // Register the new view first so nearby chunks remain observed during the handoff.
                    previousObserver = observer;
                    observer = manager.AddChunkObserver(ahead, true, ViewRadius, -1);
                    if (previousObserver != null) manager.RemoveChunkObserver(previousObserver);
                    previousObserver = null;
                    observerChunk = nextChunk;
                }

                yield return null!;
            }
        }
        finally
        {
            try
            {
                try
                {
                    if (observer != null) manager.RemoveChunkObserver(observer);
                }
                finally
                {
                    if (previousObserver != null && !ReferenceEquals(previousObserver, observer))
                        manager.RemoveChunkObserver(previousObserver);
                }
            }
            finally
            {
                try { cameraView.Dispose(); }
                finally
                {
                    try { protection?.Dispose(); }
                    finally { Log.Out($"[Gnostic Game Link] Flight {id} ended: {reason}."); }
                }
            }
        }

        static (int X, int Z) ChunkAt(Vector3 position) =>
            (World.toChunkXZ((int)Math.Floor(position.x)), World.toChunkXZ((int)Math.Floor(position.z)));

        string? StopReason()
        {
            if (GameManager.Instance?.World != world || player == null || view == null) return "world changed";
            if (player.IsDead()) return "player died";
            if (GameManager.Instance.IsPaused()) return "game paused";
            return Input.GetKeyDown(KeyCode.Escape) ? "Esc pressed" : null;
        }

        Vector3 At(double distance)
        {
            int end = Array.BinarySearch(distances, distance);
            if (end >= 0) return points[end];
            end = ~end;
            int start = end - 1;
            return Vector3.Lerp(points[start], points[end], (float)((distance - distances[start]) /
                (distances[end] - distances[start])));
        }

        void PositionCamera(double distance)
        {
            Vector3 position = At(distance);
            Vector3 ahead = At(Math.Min(length, distance + LookAhead));
            Vector3 direction = ahead - position;
            float horizontal = new Vector2(direction.x, direction.z).magnitude;
            if (horizontal > 0.001f)
            {
                direction.y -= horizontal * Mathf.Tan(Tilt * Mathf.Deg2Rad);
                rotation = Quaternion.LookRotation(direction, Vector3.up);
            }
            player.OverrideLookAt = position + rotation * Vector3.forward * LookAhead;
            view!.SetPositionAndRotation(position - Origin.position, rotation);
        }
    }
}
