using System.Text;
using System.Text.RegularExpressions;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

/// <summary>
/// Reads the prefab files of a tunnel back and works out what the game makes of them, from the rules measured in the game and
/// not from the code that writes them.
/// </summary>
internal sealed class TunnelChecks
{
    internal const string Cube = "concreteShapes:cube", Keep = "terrainFillerAdaptive";

    /// <summary>A prefab as its three files hold it.</summary>
    internal sealed record Files(int SizeX, int SizeY, int SizeZ, uint[] Blocks, sbyte[] Density, string[] Names, Dictionary<string, string> Properties)
    {
        internal string NameAt(int i) => Names[Blocks[i] & 0xFFFF];
    }

    internal sealed record Placed(int X, int Y, int Z, Files Files);

    private readonly World _world;
    private readonly PlacedTunnel _tunnel;
    private readonly double _half;
    private readonly Dictionary<(int X, int Z), (Placed Piece, int Column)> _columns = [];

    internal TunnelChecks(World world, PlacedTunnel tunnel, string folder)
    {
        (_world, _tunnel, _half) = (world, tunnel, tunnel.Width / 2.0);
        Pieces = [.. tunnel.Prefabs.Select(p => new Placed(world.WorldToGrid(p.X), p.Y, world.WorldToGrid(p.Z), Read(folder, p.Name)))];
        foreach (var piece in Pieces)
            for (int z = 0; z < piece.Files.SizeZ; z++)
                for (int x = 0; x < piece.Files.SizeX; x++)
                    Assert.True(_columns.TryAdd((piece.X + x, piece.Z + z), (piece, x + z * piece.Files.SizeX * piece.Files.SizeY)), "Two boxes overlap.");
    }

    internal IReadOnlyList<Placed> Pieces { get; }

    // ---- files ----

    internal static Files Read(string folder, string name)
    {
        string path = Path.Combine(folder, name);
        using var tts = new BinaryReader(new MemoryStream(File.ReadAllBytes(path + ".tts")));
        Assert.Equal("tts\0", Encoding.ASCII.GetString(tts.ReadBytes(4)));
        Assert.Equal(19, tts.ReadInt32());
        int sx = tts.ReadInt16(), sy = tts.ReadInt16(), sz = tts.ReadInt16(), count = sx * sy * sz;
        var blocks = new uint[count];
        for (int i = 0; i < count; i++) blocks[i] = tts.ReadUInt32();
        var density = new sbyte[count];
        for (int i = 0; i < count; i++) density[i] = tts.ReadSByte();
        Assert.All(tts.ReadBytes(2 * count), b => Assert.Equal(0, b)); // Damage.
        for (int mask = 0; mask < 2; mask++)
        {
            // Paint, then water: one bit for each block, and no values.
            Assert.Equal((count + 7) / 8, tts.ReadInt32());
            Assert.All(tts.ReadBytes((count + 7) / 8), b => Assert.Equal(0, b));
        }
        Assert.Equal(0, tts.ReadInt16());
        Assert.Equal(0, tts.ReadInt16());
        Assert.Equal(tts.BaseStream.Length, tts.BaseStream.Position);

        using var nim = new BinaryReader(new MemoryStream(File.ReadAllBytes(path + ".blocks.nim")));
        Assert.Equal(1, nim.ReadInt32());
        var names = new string[nim.ReadInt32()];
        for (int i = 0; i < names.Length; i++)
        {
            Assert.Equal(i, nim.ReadInt32());
            names[i] = Encoding.UTF8.GetString(nim.ReadBytes(nim.ReadByte()));
        }
        Assert.Equal(nim.BaseStream.Length, nim.BaseStream.Position);

        var properties = Regex.Matches(File.ReadAllText(path + ".xml"), "<property name=\"([^\"]+)\" value=\"([^\"]*)\" />")
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
        Assert.Equal($"{sx}, {sy}, {sz}", properties["PrefabSize"]);
        Assert.Equal("-1", properties["YOffset"]);
        Assert.Equal("part,hideui", properties["Tags"]);
        return new(sx, sy, sz, blocks, density, names, properties);
    }

    // ---- the game's height rules ----

    /// <summary>
    /// The heightmap after the game has written every prefab's bottom terrain layers into it. In a random world 3.x sets the
    /// ground up or down. 2.6 only raises it.
    /// </summary>
    internal static ushort[] HeightsInGame(World world, IEnumerable<Placed> pieces, bool game26)
    {
        var heights = (ushort[])world.Height.Data.Clone();
        foreach (var p in pieces)
        {
            var f = p.Files;
            for (int z = 0; z < f.SizeZ; z++)
                for (int x = 0; x < f.SizeX; x++)
                {
                    int cell = p.X + x + (p.Z + z) * world.Size;
                    for (int y = 0; y < f.SizeY; y++)
                    {
                        int i = x + (y + z * f.SizeY) * f.SizeX;
                        bool terrain = f.NameAt(i).StartsWith("terr", StringComparison.Ordinal);
                        // It stops at the first block above ground level (YOffset -1) that isn't terrain.
                        if (y > 1 && !terrain) break;
                        if (!terrain) continue;
                        int height = (int)Math.Floor((p.Y + y - (game26 ? 1 : 0) - f.Density[i] / 128.0 - 1) / 0.0038910506);
                        if (height <= 0 || f.NameAt(i) == Keep && height > heights[cell]) continue;
                        if (!game26 || height > heights[cell]) heights[cell] = (ushort)Math.Min(height, ushort.MaxValue);
                    }
                }
        }
        return heights;
    }

    // ---- the world in the game ----

    /// <summary>The block and density at a place, in grid cells: the prefab's, or the ground's where it has none or keeps it.</summary>
    private (string Name, double Density) At(int x, int y, int z)
    {
        if (_columns.TryGetValue((x, z), out var column) && y >= column.Piece.Y && y < column.Piece.Y + column.Piece.Files.SizeY)
        {
            int i = column.Column + (y - column.Piece.Y) * column.Piece.Files.SizeX;
            if (column.Piece.Files.NameAt(i) is var name and not Keep) return (name, name == Cube && column.Piece.Files.Density[i] == 0 ? 1 : column.Piece.Files.Density[i]);
        }
        double height = _world.Height[x, z] / 257.0 + 0.5;
        int top = (int)Math.Floor(height);
        double share = height - top;
        return y < top ? ("terrStone", -128) : y == top ? ("terrStone", Math.Min(-1, -128 * share))
            : ("air", y == top + 1 ? Math.Max(1, 127 * (1 - share)) : 127);
    }

    private bool IsKept(int x, int y, int z) => _columns.TryGetValue((x, z), out var c) && y >= c.Piece.Y && y < c.Piece.Y + c.Piece.Files.SizeY
        && c.Piece.Files.NameAt(c.Column + (y - c.Piece.Y) * c.Piece.Files.SizeX) == Keep;

    /// <summary>Whether a point is in the smooth ground, or in a block of concrete.</summary>
    private bool IsSolid(double x, double y, double z)
    {
        if (At((int)Math.Floor(x), (int)Math.Floor(y), (int)Math.Floor(z)).Name == Cube) return true;
        x -= 0.5; y -= 0.5; z -= 0.5;
        int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y), z0 = (int)Math.Floor(z);
        double sum = 0;
        for (int k = 0; k < 8; k++)
        {
            int dx = k & 1, dy = k >> 1 & 1, dz = k >> 2;
            double weight = (dx == 1 ? x - x0 : 1 - x + x0) * (dy == 1 ? y - y0 : 1 - y + y0) * (dz == 1 ? z - z0 : 1 - z + z0);
            if (weight > 0) sum += weight * At(x0 + dx, y0 + dy, z0 + dz).Density;
        }
        return sum < 0;
    }

    /// <summary>The road's place at each <paramref name="step"/> metres, from before one opening to past the other.</summary>
    private IEnumerable<(double X, double Z, double Floor, double DirX, double DirZ)> Drive(double step, double past)
    {
        double along = 0;
        for (int i = 1; i < _tunnel.Line.Count; i++)
        {
            var (a, b) = (_tunnel.Line[i - 1], _tunnel.Line[i]);
            double dx = (double)b.X - a.X, dz = (double)b.Z - a.Z, length = Math.Sqrt(dx * dx + dz * dz);
            for (double s = Math.Ceiling(along / step) * step - along; s < length; s += step)
                if (along + s > _tunnel.Start.Along - past && along + s < _tunnel.End.Along + past)
                    yield return (a.X + dx * s / length, a.Z + dz * s / length, a.Floor + ((double)b.Floor - a.Floor) * s / length, dx / length, dz / length);
            along += length;
        }
    }

    /// <summary>Moves a body 3 m wide and high along the road, in the middle and near both sides. It must never touch anything.</summary>
    internal void AssertDrivable()
    {
        double side = Math.Max(0, _half - 2);
        foreach (var p in Drive(0.5, past: 12))
            foreach (double lane in new[] { -side, 0, side }.Distinct())
                for (double across = -1.5; across <= 1.5; across += 0.5)
                    // The ground's surface is a block above its height. The rock meets the floor in a small rounding.
                    for (double up = 0.35; up <= Math.Min(3.35, 0.65 * _tunnel.InsideHeight); up += 0.5)
                    {
                        double x = p.X + (lane + across) * p.DirZ, z = p.Z - (lane + across) * p.DirX;
                        Assert.False(IsSolid(x, p.Floor + 1 + up, z), FormattableString.Invariant($"Blocked at {x:0.0}, {z:0.0}, {up:0.0} m above the road, {lane + across:0.0} m from the middle."));
                    }
    }

    /// <summary>The floor has the road's surface and its height everywhere, so there is no gap or step between pieces.</summary>
    internal void AssertFloorIsSmooth()
    {
        string surface = _tunnel.Surface == RoadType.Gravel ? "terrGravel" : "terrAsphalt";
        foreach (var p in Drive(0.5, past: 0))
            for (double across = -_half; across <= _half; across += 0.5)
            {
                int x = (int)Math.Floor(p.X + across * p.DirZ), z = (int)Math.Floor(p.Z - across * p.DirX);
                // On a slanted road one side is still in front of the portal's wall.
                if (new[] { _tunnel.Start, _tunnel.End }.Any(o => ((o.AlongZ ? z : x) - o.OuterRow) * o.Inward < 0)) continue;
                // The rock meets the floor in a small rounding.
                if (Math.Abs((x + 0.5 - p.X) * p.DirZ - (z + 0.5 - p.Z) * p.DirX) > _half - 1) continue;
                // The road's height at the middle of the cell.
                double floor = p.Floor + Grade(p) * ((x + 0.5 - p.X) * p.DirX + (z + 0.5 - p.Z) * p.DirZ);
                int y = (int)Math.Floor(floor + 0.5);
                // A height right between two blocks can go either way.
                if (Math.Abs(floor + 0.5 - Math.Round(floor + 0.5)) < 0.05) y = At(x, y, z).Density < 0 ? y : y - 1;
                var (name, under) = At(x, y, z);
                var (above, over) = At(x, y + 1, z);
                Assert.Equal((surface, "air"), (name, above));
                double height = y + 0.5 + under / (under - over);
                Assert.InRange(height - (floor + 1), -0.08, 0.08);
            }
    }

    /// <summary>A body 3 m wide and 3 m high gets through along the middle of the road.</summary>
    internal void AssertMiddleFitsThreeMetres()
    {
        foreach (var p in Drive(0.5, past: 0))
            for (double across = -1.5; across <= 1.5; across += 0.25)
                foreach (double up in new[] { 0.35, 1, 2, 2.5, 3 })
                    Assert.False(IsSolid(p.X + across * p.DirZ, p.Floor + 1 + up, p.Z - across * p.DirX),
                        FormattableString.Invariant($"Blocked at {p.X:0.0}, {p.Z:0.0}, {up:0.0} m above the road, {across:0.0} m from the middle."));
    }

    /// <summary>No block that keeps the ground lies within 2 m of the bore's air, so the rock is that thick all round.</summary>
    internal void AssertShellIsThick()
    {
        foreach (var ((x, z), (piece, first)) in _columns)
        {
            // The wall in front of the mountain has no rock.
            if (new[] { _tunnel.Start, _tunnel.End }.Any(o => ((o.AlongZ ? z : x) - o.At) * o.Inward < 4 && Math.Abs((o.AlongZ ? z : x) - o.At) < 6)) continue;
            for (int y = 3; y < piece.Files.SizeY; y++)
            {
                if (piece.Files.NameAt(first + y * piece.Files.SizeX) != "air") continue;
                for (int dz = -2; dz <= 2; dz++)
                    for (int dx = -2; dx <= 2; dx++)
                        for (int dy = 0; dy <= 2; dy++)
                            if (dx * dx + dy * dy + dz * dz <= 4 && _columns.ContainsKey((x + dx, z + dz)))
                                Assert.False(IsKept(x + dx, piece.Y + y + dy, z + dz), $"Thin rock at {x + dx}, {piece.Y + y + dy}, {z + dz}.");
            }
        }
    }

    private double Grade((double X, double Z, double Floor, double DirX, double DirZ) p) => GradeOf?.Invoke(p.X, p.Z) ?? 0;

    /// <summary>The road's rise per metre, for a sloping road.</summary>
    internal Func<double, double, double>? GradeOf { get; init; }

    /// <summary>
    /// No concrete stands above the road within its clear width: nothing up to the beam in the wall, and nothing under the arch
    /// in the row behind it.
    /// </summary>
    internal void AssertClearWidth()
    {
        foreach (var p in Drive(0.25, past: 6))
            for (double across = -_half + 0.01; across < _half; across += 0.24)
            {
                int x = (int)Math.Floor(p.X + across * p.DirZ), z = (int)Math.Floor(p.Z - across * p.DirX);
                bool behind = Openings.Any(o => IsBehindWall(o, x, z));
                double top = p.Floor + (behind ? _tunnel.InsideHeight * (1 - 0.35 * across * across / _half / _half) : _tunnel.InsideHeight - 1);
                for (int y = (int)Math.Floor(p.Floor + 0.5) + 1; y <= top - (behind ? 0.1 : 0); y++)
                    Assert.NotEqual(Cube, At(x, y, z).Name);
            }
    }

    private TunnelOpening[] Openings => [_tunnel.Start, _tunnel.End];

    private static bool IsBehindWall(TunnelOpening o, int x, int z) => (o.AlongZ ? z : x) == o.InnerRow + o.Inward;

    /// <summary>
    /// What lies behind each opening, seen from the front: concrete with an arched hole, and no rock but for an edge at the hole
    /// that is at most two blocks wide. The concrete goes down to the road's bed and up behind the beam.
    /// </summary>
    internal void AssertConcreteBehindOpenings()
    {
        foreach (var o in Openings)
        {
            (int X, int Z) Cell(int row, int c) => o.AlongZ ? (c, row) : (row, c);
            var start = Drive(0.05, past: 1).MinBy(p => Math.Abs((o.AlongZ ? p.Z : p.X) - o.At));
            int middle = (int)Math.Floor(o.AlongZ ? start.X : start.Z), from = middle, to = middle, behind = o.InnerRow + o.Inward;
            while (HighestCube(Cell(o.OuterRow, from - 1)) is not null) from--;
            while (HighestCube(Cell(o.OuterRow, to + 1)) is not null) to++;
            int top = HighestCube(Cell(o.OuterRow, middle))!.Value, air = 0;
            for (int y = (int)Math.Floor(start.Floor + 0.5) + 2; y < top - 1; y++)
            {
                string[] names = [.. Enumerable.Range(from, to - from + 1).Select(c => Cell(behind, c)).Select(c => At(c.X, y, c.Z).Name)];
                int first = Array.IndexOf(names, "air"), last = Array.LastIndexOf(names, "air");
                if (first < 0)
                {
                    // Over the hole.
                    Assert.True(names[2..^2].Count(n => n != Cube) <= 2, $"Rock over the arch at height {y}.");
                    continue;
                }
                air += last - first + 1;
                Assert.All(names[first..last], n => Assert.Equal("air", n));
                Assert.True(names[..first].Reverse().Skip(2).Concat(names[(last + 1)..].Skip(2)).All(n => n == Cube), $"Rock beside the hole at height {y}: {string.Join(' ', names)}.");
            }
            Assert.True(air > 0);
            foreach (int c in new[] { from, to }) Assert.Equal((Cube, Cube), (At(Cell(behind, c).X, top, Cell(behind, c).Z).Name, At(Cell(behind, c).X, top - 1, Cell(behind, c).Z).Name));
        }
    }

    /// <summary>
    /// From inside, the air is closed in by the pieces' own blocks and never by ground they keep: the shell has no holes,
    /// whatever the mountain is like. The only ways out are the openings.
    /// </summary>
    internal void AssertClosed()
    {
        var middle = Drive(0.5, past: 0).ElementAt((int)_tunnel.Length);
        var first = ((int)Math.Floor(middle.X), (int)Math.Floor(middle.Floor + 0.5) + 3, (int)Math.Floor(middle.Z));
        var seen = new HashSet<(int X, int Y, int Z)> { first };
        var queue = new Queue<(int X, int Y, int Z)>(seen);
        int openings = 0;
        var exits = new HashSet<TunnelOpening>();
        while (queue.TryDequeue(out var c))
        {
            Assert.Equal("air", At(c.X, c.Y, c.Z).Name);
            foreach (var (dx, dy, dz) in new[] { (1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1) })
            {
                var n = (X: c.X + dx, Y: c.Y + dy, Z: c.Z + dz);
                if (seen.Contains(n)) continue;
                var exit = new[] { _tunnel.Start, _tunnel.End }.Where(o => (o.AlongZ ? c.Z : c.X) == o.OuterRow && (o.AlongZ ? dz : dx) == -o.Inward);
                if (exit.Any())
                {
                    exits.Add(exit.First());
                    openings++;
                    continue;
                }
                Assert.False(IsKept(n.X, n.Y, n.Z) || !_columns.ContainsKey((n.X, n.Z)), $"The shell has a hole at {n}.");
                if (At(n.X, n.Y, n.Z).Name == "air") queue.Enqueue(n);
                seen.Add(n);
            }
        }
        Assert.Equal(2, exits.Count);
        Assert.True(openings > 20);
    }

    /// <summary>
    /// Each portal is a wall of cubes, two blocks deep on the grid, with a beam two blocks high above the road's highest point.
    /// The wall beside the opening is solid down to the base, and there is ground on the beam.
    /// </summary>
    internal void AssertPortals()
    {
        // The concrete behind the wall has its own check.
        var walls = _columns.Keys.Where(c => HighestCube(c) is not null && !Openings.Any(o => IsBehindWall(o, c.X, c.Z))).ToHashSet();
        foreach (var o in new[] { _tunnel.Start, _tunnel.End })
        {
            (int X, int Z) Cell(int row, int c) => o.AlongZ ? (c, row) : (row, c);
            var start = Drive(0.05, past: 1).MinBy(p => Math.Abs((o.AlongZ ? p.Z : p.X) - o.At));
            int middle = (int)Math.Floor(o.AlongZ ? start.X : start.Z), from = middle, to = middle;
            while (walls.Contains(Cell(o.OuterRow, from - 1))) from--;
            while (walls.Contains(Cell(o.OuterRow, to + 1))) to++;
            int top = HighestCube(Cell(o.OuterRow, middle))!.Value, beam = top - 1;
            for (int c = from; c <= to; c++)
            {
                bool jamb = c < from + 2 || c > to - 2;
                foreach (int row in new[] { o.OuterRow, o.InnerRow })
                {
                    var (x, z) = Cell(row, c);
                    Assert.True(walls.Remove((x, z)));
                    Assert.Equal(top, HighestCube((x, z)));
                    Assert.Equal(Cube, At(x, beam, z).Name);
                    Assert.Equal(jamb ? Cube : "air", At(x, beam - 1, z).Name);
                    for (int y = _columns[(x, z)].Piece.Y; jamb && y < beam; y++) Assert.NotEqual("air", At(x, y, z).Name);
                    if (row == o.InnerRow) Assert.NotEqual("air", At(x, top + 1, z).Name);
                }
                Assert.DoesNotContain(Cell(o.OuterRow - o.Inward, c), walls);
            }
            Assert.True(to - from + 1 >= _tunnel.Width + 4);
            // The highest road surface between the jambs, where the road's own cells reach.
            double highest = Drive(0.25, past: 2 * _tunnel.Width).Where(p => Enumerable.Range(0, 41)
                .Select(i => (i / 20.0 - 1) * (_half - 0.01))
                .Any(a => (int)Math.Floor(o.AlongZ ? p.Z - a * p.DirX : p.X + a * p.DirZ) is var row && (row == o.OuterRow || row == o.InnerRow))).Max(p => p.Floor);
            Assert.InRange(beam - highest, _tunnel.InsideHeight - 0.05, _tunnel.InsideHeight + 1.2);
        }
        Assert.Empty(walls);
    }

    /// <summary>
    /// The lowest stability of a block in the game's rule: 15 on a column that is solid down to the bedrock, and one less for each
    /// step sideways or down from there. A block with 0 falls.
    /// </summary>
    internal int LowestStability()
    {
        var cells = _columns.Keys.ToArray();
        int x0 = cells.Min(c => c.X) - 2, x1 = cells.Max(c => c.X) + 3, z0 = cells.Min(c => c.Z) - 2, z1 = cells.Max(c => c.Z) + 3;
        int y0 = Pieces.Min(p => p.Y), y1 = Pieces.Max(p => p.Y + p.Files.SizeY) + 2;
        var queue = new Queue<(int X, int Y, int Z)>();
        var values = new Dictionary<(int X, int Y, int Z), int>();
        for (int z = z0; z < z1; z++)
            for (int x = x0; x < x1; x++)
            {
                bool standing = true;
                for (int y = y0; y < y1; y++)
                {
                    if (At(x, y, z).Name == "air") standing = false;
                    else if (!standing) values[(x, y, z)] = 0;
                    else
                    {
                        values[(x, y, z)] = 15;
                        queue.Enqueue((x, y, z));
                    }
                }
            }
        while (queue.TryDequeue(out var c))
            foreach (var (dx, dy, dz) in new[] { (0, 1, 0), (1, 0, 0), (-1, 0, 0), (0, 0, 1), (0, 0, -1), (0, -1, 0) })
            {
                var n = (c.X + dx, c.Y + dy, c.Z + dz);
                int value = values[c] - (dy == 1 ? 0 : 1);
                if (!values.TryGetValue(n, out int now) || value <= now) continue;
                values[n] = value;
                queue.Enqueue(n);
            }
        return values.Values.Min();
    }

    /// <summary>The highest cube of a column above the three layers at the bottom.</summary>
    private int? HighestCube((int X, int Z) column)
    {
        if (!_columns.TryGetValue(column, out var place)) return null;
        var (piece, first) = place;
        for (int y = piece.Files.SizeY - 1; y > 2; y--)
            if (piece.Files.NameAt(first + y * piece.Files.SizeX) == Cube) return piece.Y + y;
        return null;
    }

    /// <summary>The bottom of every column: three layers that aren't terrain, under the ground.</summary>
    internal void AssertBases()
    {
        foreach (var ((x, z), (piece, first)) in _columns)
        {
            for (int y = 0; y < 3; y++) Assert.Equal(Cube, piece.Files.NameAt(first + y * piece.Files.SizeX));
            Assert.True(Math.Floor(_world.Height[x, z] / 257.0 + 0.5) >= piece.Y + 3, $"The base shows at {x}, {z}.");
        }
    }
}
