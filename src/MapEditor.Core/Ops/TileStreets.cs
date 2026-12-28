using System.Runtime.CompilerServices;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>
/// Finds how far a street tile's streets are from the middle of its edges, by reading the tile's blocks. The next
/// tile's street starts at the middle, so a street that leaves elsewhere ends at the border between the two.
/// </summary>
public static class TileStreets
{
    /// <summary>
    /// A street this far off the middle, in metres, doesn't join the next tile's. The game's own tiles are within
    /// 1 m of it, and a town street is about 8 m wide.
    /// </summary>
    public const float MaxOffset = 4;

    /// <summary>Half of a town street, in metres. A wider run (a car park beside the street) only has to cover this much.</summary>
    private const float HalfStreet = 4;

    /// <summary>The narrowest run that can be a street, in metres. Less is a path or a stray block.</summary>
    private const int MinWidth = 4;

    /// <summary>The widest gap inside one street, in metres: between two wheel tracks, or broken asphalt.</summary>
    private const int MaxGap = 2;

    /// <summary>The widest strip, in metres, between the two carriageways of one street.</summary>
    private const int MaxMedian = 8;

    /// <summary>A gravel run beside asphalt is a street of its own when it is this wide, in metres, and in the middle.</summary>
    private const int MinGravelStreet = 6, MaxGravelStreet = 12;

    // Keyed by the object, not the path: each load of the game data makes new ones, so an edited tile is read again (#959).
    private static readonly ConditionalWeakTable<PrefabInfo, float?[]> Cache = new();

    /// <summary>
    /// Whether a street is known to be clearly off the middle of one of the edges that <paramref name="shape"/>
    /// opens. False when the blocks can't be read or an open edge shows no street.
    /// </summary>
    public static bool OffCentre(PrefabInfo tile, int shape)
    {
        var offsets = Offsets(tile);
        int exits = TownGenerator.ShapeExitsAt(shape, 0);
        for (int dir = 0; dir < 4; dir++)
            if ((exits & 1 << dir) != 0 && offsets[dir] > MaxOffset) return true;
        return false;
    }

    /// <summary>
    /// <see cref="Offset"/> at each edge (0 north, 1 east, 2 south, 3 west), with the tile turned as its shape's exits
    /// are listed: <see cref="TownGenerator.ShapeExitsAt"/> without turns.
    /// </summary>
    public static IReadOnlyList<float?> Offsets(PrefabInfo tile) =>
        Cache.GetValue(tile, static info =>
        {
            var view = PrefabTopViewReader.Read(Path.Combine(info.Folder, info.Name + ".tts"), info.YOffset)
                ?.Turned(TownGenerator.TileRotation(info, 0));
            return view is null ? new float?[4] : [Offset(view, 0), Offset(view, 1), Offset(view, 2), Offset(view, 3)];
        });

    /// <summary>
    /// How far, in metres, the street at edge <paramref name="dir"/> of a top view (row 0 north) is from the edge's
    /// middle: the median over lines 1-5 m in from the edge, of the street nearest the middle. Null if no street shows.
    /// </summary>
    public static float? Offset(PrefabTopView view, int dir)
    {
        int length = dir is 0 or 2 ? view.Width : view.Height, depth = dir is 0 or 2 ? view.Height : view.Width;
        var line = new RoadType[length];
        var found = new List<float>();
        for (int inset = 1; inset <= 5 && inset < depth; inset++)
        {
            for (int i = 0; i < length; i++)
            {
                var (col, row) = dir switch
                {
                    0 => (i, inset),
                    1 => (view.Width - 1 - inset, i),
                    2 => (i, view.Height - 1 - inset),
                    _ => (inset, i),
                };
                line[i] = PrefabTopViewReader.SurfaceOf(view.Pixels[row * view.Width + col]);
            }
            if (Nearest(line) is { } offset) found.Add(offset);
        }
        if (found.Count < 3) return null;
        found.Sort();
        return found[found.Count / 2];
    }

    private static float? Nearest(RoadType[] line)
    {
        float middle = line.Length / 2f;
        float? nearest = null;
        foreach (var surface in new[] { RoadType.Asphalt, RoadType.Gravel })
        {
            (int From, int To)? last = null;
            for (int i = 0; i < line.Length; i++)
            {
                if (line[i] != surface) continue;
                int from = i, to = i + 1;
                for (int next = to; next < line.Length && next - to <= MaxGap; next++)
                    if (line[next] == surface) to = next + 1;
                i = to;
                if (to - from < MinWidth) continue;
                // Gravel against asphalt is the verge of a paved street, unless it is a street in the middle itself.
                bool middleStreet = Math.Abs((from + to) / 2f - middle) <= 1 && to - from is >= MinGravelStreet and <= MaxGravelStreet;
                if (surface == RoadType.Gravel && !middleStreet && (from > 0 && line[from - 1] == RoadType.Asphalt
                    || to < line.Length && line[to] == RoadType.Asphalt)) continue;
                float half = Math.Min(HalfStreet, (to - from) / 2f);
                float offset = Math.Max(0, Math.Max(from + half - middle, middle - (to - half)));
                // Two alike carriageways, one on each side of the middle, are one street.
                if (last is { } l && from - l.To <= MaxMedian && Math.Abs(to - from - (l.To - l.From)) <= 2
                    && Math.Abs((l.From + to) / 2f - middle) <= 1) offset = 0;
                last = (from, to);
                if (nearest is null || offset < nearest) nearest = offset;
            }
        }
        return nearest;
    }
}
