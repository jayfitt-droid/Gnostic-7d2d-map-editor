using System.Numerics;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Outskirts;

/// <summary>A place where a street can start: an open exit of the town, or the side of a road that leaves it.</summary>
/// <param name="Exit">Whether it is one of the town's own exits.</param>
internal sealed record StreetStart(int Node, Vector2 Dir, bool Exit);

/// <summary>The ground round a town that its outskirts may use, and where its streets start.</summary>
internal sealed class OutskirtSite
{
    /// <summary>Metres per cell of the height samples.</summary>
    private const int Cell = 4;

    /// <summary>How close a street may come to a street tile, in metres.</summary>
    public const float TileGap = 14;

    private readonly World _world;
    private readonly float[] _height;
    private readonly int _width, _depth;
    private readonly GridRect _area;
    private readonly List<GridRect> _tiles, _core;

    /// <summary>The bridges and their ramps, with the room that streets and lots leave round them.</summary>
    private readonly List<GridRect> _bridges;

    private readonly Noise _noise;
    private readonly float _reach;
    private readonly bool[] _open;

    public World World => _world;
    public GridRect Area => _area;
    public Vector2 Centre { get; }
    public OutskirtOptions Options { get; }

    /// <summary>Stops the planning, for a preview nobody waits for any more.</summary>
    public CancellationToken Cancel { get; init; }

    public StreetGraph Graph { get; }
    public List<StreetStart> Starts { get; } = [];

    private readonly Dictionary<int, float> _exitRadius = [];

    public float WidestExit => _exitRadius.Count == 0 ? 0 : _exitRadius.Values.Max();

    /// <summary>Half the width of the town street that leaves at a node, or null for a node that isn't an exit.</summary>
    public float? ExitRadius(int node) => _exitRadius.TryGetValue(node, out float radius) ? radius : null;

    /// <summary>The town's street tiles without its gateways: the outskirts go round these.</summary>
    public IReadOnlyList<GridRect> Core => _core;
    public IReadOnlyList<GridRect> Tiles => _tiles;

    public OutskirtSite(World world, HighwayStage.Town town, PrefabLibrary library, IReadOnlyList<RoadPath> roads,
        Func<HighwayStage.Exit, float> exitRadius, OutskirtOptions options)
    {
        _world = world;
        Options = options;
        const int blend = PrefabPlacer.PoiBlend;
        _bridges = [.. options.BridgeAreas.Select(r => Round(r, blend)), .. options.Tunnels.Buffer.Select(r => Round(r, blend)),
            .. options.Ramps.SelectMany(r => r.Raised).Select(r => Round(r.Rect,
            (int)MathF.Ceiling(BridgeRamp.Clearance(r.Rise, OutskirtPlanner.MainRadius, RoadPath.BlendFor(RoadType.Asphalt)))))];
        // A street is led to another over ground that isn't looked at else.
        Graph = new() { Barred = (a, b) => _bridges.Count > 0 && Geometry.Resample([a, b], 2).Any(p => _bridges.Any(r => r.Contains((int)p.X, (int)p.Y))) };
        _reach = options.Reach;
        _tiles = [.. town.Tiles.Select(t => t.Rect)];
        _core = [.. town.Tiles.Where(t => !t.Gateway).Select(t => t.Rect)];
        if (_core.Count == 0) _core = _tiles;
        var bounds = _core.Aggregate(GridRect.Empty, (r, t) => r.Union(t));
        Centre = new Vector2((bounds.X0 + bounds.X1) / 2f, (bounds.Z0 + bounds.Z1) / 2f);
        int margin = (int)(_reach * 1.25f) + 120;
        _area = new GridRect(bounds.X0 - margin, bounds.Z0 - margin, bounds.X1 + margin, bounds.Z1 + margin).Clamp(world.Size, world.Size);
        _noise = new Noise(options.Seed ^ 0x3c6ef372);
        _width = (_area.X1 - _area.X0) / Cell;
        _depth = (_area.Z1 - _area.Z0) / Cell;
        _height = SmoothedGround();
        _open = OpenGround(library);

        // Roads that are there already: streets branch off them, and join them.
        var beside = new List<(int Node, Vector2 Dir)>();
        foreach (var road in roads)
        {
            var inside = new List<Vector2>();
            foreach (var p in Geometry.Resample(road.Points, StreetGraph.Step))
                if (InReach(p)) inside.Add(p);
                else if (inside.Count > 0) AddRoad();
            AddRoad();

            void AddRoad()
            {
                if (inside.Count >= 3)
                {
                    // From the town outwards, so side streets start near it.
                    if (CoreDistance(inside[0]) > CoreDistance(inside[^1])) inside.Reverse();
                    var nodes = Graph.AddExisting(inside);
                    float along = 0, next = 70;
                    int side = 1;
                    for (int i = 1; i < nodes.Count - 1; i++)
                    {
                        along += Vector2.Distance(inside[i - 1], inside[i]);
                        if (along < next || TileDistance(inside[i]) < 35) continue;
                        var dir = Vector2.Normalize(inside[i + 1] - inside[i - 1]);
                        beside.Add((nodes[i], new Vector2(-dir.Y, dir.X) * side));
                        side = -side;
                        next = along + 95;
                    }
                }
                inside = [];
            }
        }

        foreach (var exit in town.Exits)
        {
            var at = exit.Point;
            if (Graph.Nearest(at, 20) is not null) continue; // a road leaves here already
            // Straight out of the tile first, so the street meets the tile's own street squarely.
            int node = Graph.AddNode(at, root: true);
            _exitRadius[node] = exitRadius(exit);
            var dir = HighwayStage.Outward(exit.Dir);
            for (int i = 1; i <= 3 && at + dir * i * StreetGraph.Step is var p && !IsWet(p) && IsOpen((int)p.X, (int)p.Y); i++)
            {
                int next = Graph.AddNode(at + dir * i * StreetGraph.Step);
                Graph.Connect(node, next);
                node = next;
            }
            Starts.Add(new StreetStart(node, dir, Exit: true));
        }
        foreach (var (node, dir) in beside) Starts.Add(new StreetStart(node, dir, Exit: false));
    }

    /// <summary>
    /// The metres the outskirts may use: inside their land, free of radiation, and clear of the bridges and prefabs round the
    /// town, whose ground they leave alone.
    /// </summary>
    private bool[] OpenGround(PrefabLibrary library)
    {
        int width = _area.X1 - _area.X0;
        var open = new bool[width * (_area.Z1 - _area.Z0)];
        if (Options.Land.Count == 0) Array.Fill(open, true);
        else foreach (var r in Options.Land.Concat(_tiles)) Set(r, true);
        if (_world.Radiation is { } radiation)
        {
            int s = Math.Max(1, _world.Size / radiation.Width);
            for (int z = _area.Z0; z < _area.Z1; z++)
                for (int x = _area.X0; x < _area.X1; x++)
                    if (radiation.Contains(x / s, z / s) && radiation[x / s, z / s] > 0) open[x - _area.X0 + (z - _area.Z0) * width] = false;
        }
        const int blend = PrefabPlacer.PoiBlend;
        foreach (var p in _world.Prefabs)
        {
            if (library.Find(p.Name) is { IsPart: true }) continue;
            var f = PrefabPlacer.Footprint(_world, p, library);
            if (!_tiles.Any(t => f.X0 < t.X1 && f.X1 > t.X0 && f.Z0 < t.Z1 && f.Z1 > t.Z0)) Set(Round(f, blend), false);
        }
        foreach (var r in PlacedGroupSites.Read(_world, library).Areas.Select(r => Round(r, blend)).Concat(_bridges)) Set(r, false);
        return open;

        void Set(GridRect r, bool value)
        {
            for (int z = Math.Max(r.Z0, _area.Z0); z < Math.Min(r.Z1, _area.Z1); z++)
                if (Math.Min(r.X1, _area.X1) - Math.Max(r.X0, _area.X0) is > 0 and var n) Array.Fill(open, value, Math.Max(r.X0, _area.X0) - _area.X0 + (z - _area.Z0) * width, n);
        }
    }

    private static GridRect Round(GridRect r, int by) => new(r.X0 - by, r.Z0 - by, r.X1 + by, r.Z1 + by);

    /// <summary>Whether the outskirts may use a metre of ground.</summary>
    public bool IsOpen(int x, int z) => _area.Contains(x, z) && _open[x - _area.X0 + (z - _area.Z0) * (_area.X1 - _area.X0)];

    /// <summary>The ground every 4 m, averaged over 20 m so a street isn't put off by small bumps.</summary>
    private float[] SmoothedGround()
    {
        var raw = new float[_width * _depth];
        Parallel.For(0, _depth, z =>
        {
            for (int x = 0; x < _width; x++)
                raw[x + z * _width] = World.HeightToMetres(_world.Height[_area.X0 + x * Cell + Cell / 2, _area.Z0 + z * Cell + Cell / 2]);
        });
        var result = new float[raw.Length];
        Parallel.For(0, _depth, z =>
        {
            for (int x = 0; x < _width; x++)
            {
                float sum = 0;
                int n = 0;
                for (int dz = Math.Max(0, z - 2); dz <= Math.Min(_depth - 1, z + 2); dz++)
                    for (int dx = Math.Max(0, x - 2); dx <= Math.Min(_width - 1, x + 2); dx++, n++) sum += raw[dx + dz * _width];
                result[x + z * _width] = sum / n;
            }
        });
        return result;
    }

    public float HeightAt(Vector2 p)
    {
        float x = Math.Clamp((p.X - _area.X0) / Cell - 0.5f, 0, _width - 1.001f), z = Math.Clamp((p.Y - _area.Z0) / Cell - 0.5f, 0, _depth - 1.001f);
        int xi = (int)x, zi = (int)z;
        float fx = x - xi, fz = z - zi;
        int i = xi + zi * _width;
        return (_height[i] * (1 - fx) + _height[i + 1] * fx) * (1 - fz) + (_height[i + _width] * (1 - fx) + _height[i + _width + 1] * fx) * fz;
    }

    /// <summary>How the ground climbs, in metres per metre, pointing uphill.</summary>
    public Vector2 Slope(Vector2 p) => new(
        (HeightAt(p + new Vector2(10, 0)) - HeightAt(p - new Vector2(10, 0))) / 20,
        (HeightAt(p + new Vector2(0, 10)) - HeightAt(p - new Vector2(0, 10))) / 20);

    public float CoreDistance(Vector2 p) => Nearest(_core, p);
    public float TileDistance(Vector2 p) => Nearest(_tiles, p);

    private static float Nearest(List<GridRect> rects, Vector2 p)
    {
        float best = float.MaxValue;
        foreach (var r in rects) best = MathF.Min(best, Geometry.Distance(r, p));
        return best;
    }

    /// <summary>How far out a place is: 0 at the core's edge, 1 at the outskirts' own ragged edge.</summary>
    public float Outness(Vector2 p)
    {
        var d = p - Centre;
        float angle = MathF.Atan2(d.Y, d.X);
        float edge = _reach * (1 + 0.28f * _noise.Fbm(MathF.Cos(angle) * 1.3f + 7, MathF.Sin(angle) * 1.3f + 7, 3));
        return CoreDistance(p) / edge;
    }

    private bool InReach(Vector2 p) => p.X > _area.X0 + 30 && p.Y > _area.Z0 + 30 && p.X < _area.X1 - 30 && p.Y < _area.Z1 - 30 && Outness(p) <= 1;

    /// <summary>Whether a street may run here: within the outskirts, on open ground, off the town's tiles and dry.</summary>
    public bool Allows(Vector2 p) => InReach(p) && IsOpen((int)p.X, (int)p.Y) && TileDistance(p) >= TileGap && !IsWet(p);

    private bool IsWet(Vector2 p) => WetGround.At(_world, (int)p.X, (int)p.Y);

    /// <summary>
    /// The way a street at <paramref name="p"/> can go: <paramref name="dir"/>, or the nearest turn from it that keeps the
    /// climb within the limit, so streets swing along a hillside that is too steep to climb. Null when every way is too
    /// steep or not allowed.
    /// </summary>
    public Vector2? Steer(Vector2 p, Vector2 dir, float mostDegrees = 70, float ahead = 24)
    {
        float here = HeightAt(p);
        for (float turn = 0; turn <= mostDegrees; turn += 7)
            foreach (int side in Prefer(p, dir))
            {
                var d = Geometry.Turn(dir, Geometry.Radians(turn) * side);
                var q = p + d * ahead;
                if (MathF.Abs(HeightAt(q) - here) > Options.SteepestGround * ahead) continue;
                if (!Allows(p + d * StreetGraph.Step)) continue;
                return d;
            }
        return null;
    }

    // Turn towards the contour first, so a street doesn't zigzag on a slope.
    private int[] Prefer(Vector2 p, Vector2 dir)
    {
        var slope = Slope(p);
        var contour = new Vector2(-slope.Y, slope.X);
        if (Vector2.Dot(contour, dir) < 0) contour = -contour;
        return dir.X * contour.Y - dir.Y * contour.X >= 0 ? [1, -1] : [-1, 1];
    }
}
