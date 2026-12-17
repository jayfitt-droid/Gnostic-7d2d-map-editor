using MapEditor.Core.Model;
using MapEditor.Core.Validate;

namespace MapEditor.Core.GameLink;

/// <summary>Compares the exported prefab positions with the bounding boxes in the game.</summary>
public static class GameLinkPoiCheck
{
    public static List<ValidationIssue> Compare(IReadOnlyList<PrefabInstance> exported, IReadOnlyList<GameLinkPoi> game, int worldSize)
    {
        var matches = new Dictionary<int, int>();
        var used = new bool[game.Count];
        var byName = Enumerable.Range(0, game.Count).ToLookup(i => game[i].Name, StringComparer.OrdinalIgnoreCase);
        var nearest = new PriorityQueue<(int Export, int Game), (double Distance, bool Rotated, int Export, int Game)>();

        void QueueNearest(int index)
        {
            var expected = exported[index];
            int best = -1;
            var priority = (Distance: double.PositiveInfinity, Rotated: true, Export: index, Game: int.MaxValue);
            foreach (int candidate in byName[expected.Name])
            {
                if (used[candidate]) continue;
                var actual = game[candidate];
                double dx = (double)actual.X - expected.Position.X;
                double dy = actual.Y - ExpectedY(expected, actual);
                double dz = (double)actual.Z - expected.Position.Z;
                var rank = (dx * dx + dy * dy + dz * dz, actual.Rotation != expected.Rotation, index, candidate);
                if (rank.CompareTo(priority) >= 0) continue;
                priority = rank;
                best = candidate;
            }
            if (best >= 0) nearest.Enqueue((index, best), priority);
        }

        for (int i = 0; i < exported.Count; i++) QueueNearest(i);
        while (nearest.TryDequeue(out var pair, out _))
        {
            // When an earlier pair claimed this POI, find the next nearest unused instance.
            if (used[pair.Game]) QueueNearest(pair.Export);
            else
            {
                matches.Add(pair.Export, pair.Game);
                used[pair.Game] = true;
            }
        }

        var issues = new List<ValidationIssue>();
        void Add(string kind, string message, int x, int z, string subject, string? value = null, string? valueName = null) =>
            issues.Add(new ValidationIssue(IssueSeverity.Warning, message,
                (int)Math.Clamp((long)x + worldSize / 2, 0, worldSize - 1),
                (int)Math.Clamp((long)z + worldSize / 2, 0, worldSize - 1), kind,
                Check: kind, Subject: subject, Value: value, ValueName: valueName));

        for (int i = 0; i < exported.Count; i++)
        {
            var expected = exported[i];
            var (x, _, z) = expected.Position;
            if (!matches.TryGetValue(i, out int found))
            {
                Add("Missing in game", $"{expected.Name} is missing in the game.", x, z, expected.Name);
                continue;
            }

            var actual = game[found];
            long dy = actual.Y - ExpectedY(expected, actual);
            if (actual.X != x || actual.Z != z || actual.Rotation != expected.Rotation)
            {
                double dx = (double)actual.X - x, dz = (double)actual.Z - z;
                Add("Moved", $"{expected.Name} moved in the game. Expected ({x}, {z}), rotation {expected.Rotation}. " +
                    $"Found ({actual.X}, {actual.Z}), rotation {actual.Rotation}.", actual.X, actual.Z,
                    expected.Name, FormattableString.Invariant($"{Math.Sqrt(dx * dx + dz * dz):0} m"), "Moved");
            }
            else if (dy != 0)
            {
                Add("Other height", $"{expected.Name} is {Math.Abs(dy)} m {(dy < 0 ? "lower" : "higher")} in the game.",
                    actual.X, actual.Z, expected.Name, FormattableString.Invariant($"{dy:+0;-0} m"), "Height");
            }
        }

        for (int i = 0; i < game.Count; i++)
        {
            var actual = game[i];
            if (!used[i]) Add("Not in prefabs.xml", $"{actual.Name} is in the game but missing from prefabs.xml.", actual.X, actual.Z, actual.Name);
        }
        return issues;
    }

    private static long ExpectedY(PrefabInstance expected, GameLinkPoi actual) =>
        (long)expected.Position.Y + (expected.NeedsGroundLevelOffset ? actual.YOffset : 0);
}
