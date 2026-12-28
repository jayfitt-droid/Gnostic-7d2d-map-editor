using System.Security.Cryptography;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>One prefab of a tunnel: its name, the corner of its box (x and z in grid metres, y in blocks) and its content.</summary>
public sealed record TunnelPiece(string Name, int X, int Y, int Z, PrefabFile File);

/// <summary>
/// Makes a tunnel's prefabs from its record. The same record gives the same files and names on every PC: nothing here reads
/// the world or uses more than basic arithmetic and square roots.
/// <para>
/// Each box has three layers of concrete at the bottom. When the game loads a world, it writes a prefab's bottom terrain layers
/// into the heightmap and stops at the first block that isn't terrain. Without the concrete it would cut the mountain away.
/// Above it are stone, the road and the bore in a shell of stone. The rest is terrainFillerAdaptive, which leaves the ground
/// as it is. Slopes and curves are smooth through the blocks' density.
/// </para>
/// </summary>
public static class TunnelShape
{
    /// <summary>The start of every piece's name. A hash of the content follows, so a changed tunnel gets new names.</summary>
    public const string NamePrefix = TunnelPrefabs.NamePrefix;

    /// <summary>The bottom of a box lies this far above the ground level the game keeps for it.</summary>
    public const int YOffset = -1;

    private const int HashLength = 16;
    private const int Air = 0, Concrete = 1, Stone = 2, Keep = 3, Road = 4;
    private const sbyte Full = -128, Empty = 127;

    // The ground's surface dips to meet a concrete block instead of running into it.
    private const sbyte BesideConcrete = -64;

    public static IReadOnlyList<TunnelPiece> Pieces(PlacedTunnel tunnel)
    {
        var layout = new TunnelLayout(tunnel);
        string[] names = ["air", "concreteShapes:cube", "terrStone", "terrainFillerAdaptive",
            tunnel.Surface == RoadType.Gravel ? "terrGravel" : "terrAsphalt"];
        return [.. layout.Boxes.Select(box =>
        {
            var file = Fill(layout, box, names);
            return new TunnelPiece(NameOf(file), box.Cells.X0, box.Bottom, box.Cells.Z0, file);
        })];
    }

    /// <summary>
    /// Whether this version writes a tunnel the way it stands in the world: the same names at the same places. A later version
    /// can write the shape differently, and then the pieces must be replaced.
    /// </summary>
    public static bool IsCurrent(PlacedTunnel tunnel, int worldSize) => IsCurrent(tunnel, Pieces(tunnel), worldSize);

    /// <summary>As above, with the <paramref name="pieces"/> already made.</summary>
    public static bool IsCurrent(PlacedTunnel tunnel, IReadOnlyList<TunnelPiece> pieces, int worldSize) =>
        pieces.Select(p => (p.Name, X: p.X - worldSize / 2, p.Y, Z: p.Z - worldSize / 2)).ToHashSet()
            .SetEquals(tunnel.Prefabs.Select(p => (p.Name, p.X, p.Y, p.Z)));

    /// <summary>Writes the files of <paramref name="pieces"/>. Pieces with the same content share their files.</summary>
    public static void Write(IEnumerable<TunnelPiece> pieces, string folder)
    {
        foreach (var piece in pieces.DistinctBy(p => p.Name)) piece.File.Write(folder, piece.Name);
    }

    private static string NameOf(PrefabFile file)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(file.Tts());
        hash.AppendData(file.BlockNames());
        hash.AppendData(file.Xml());
        return NamePrefix + Convert.ToHexStringLower(hash.GetHashAndReset())[..HashLength];
    }

    private static PrefabFile Fill(TunnelLayout layout, TunnelBox box, string[] names)
    {
        var cells = box.Cells;
        var file = new PrefabFile(new Int3(cells.X1 - cells.X0, box.Top - box.Bottom, cells.Z1 - cells.Z0), YOffset, names);
        for (int z = cells.Z0; z < cells.Z1; z++)
            for (int x = cells.X0; x < cells.X1; x++)
            {
                var (part, portal) = layout.At(x, z);
                var road = part == TunnelPart.None ? default : layout.Road(x, z, portal);
                // The outer row of the portal's wall lies in front of the mountain.
                bool outer = portal is not null && (portal.Opening.AlongZ ? z : x) == portal.Opening.OuterRow;
                for (int k = 0; k < file.Size.Y; k++)
                {
                    var (type, density) = k < TunnelLayout.BaseLayers ? (Concrete, (sbyte)0)
                        : part == TunnelPart.None ? (Keep, (sbyte)0)
                        : Block(layout, part, portal, outer, road, box.Bottom + k);
                    file.Set(x - cells.X0, k, z - cells.Z0, type, density);
                }
            }
        return file;
    }

    private static (int Type, sbyte Density) Block(TunnelLayout layout, TunnelPart part, TunnelPortal? portal, bool outer,
        (double Floor, double Offset, double Nearest) road, int y)
    {
        var (floor, offset, nearest) = road;
        double half = layout.Half;
        int surface = TunnelLayout.SurfaceBlock(floor);
        double share = floor + 0.5 - surface; // How much of the surface block the ground fills, as in the game's own ground.
        // Behind the wall, what lies beside the road is concrete from the ground to the top of the beam.
        bool beside = part == TunnelPart.Backing && nearest >= half - 1e-9 && y < portal!.Beam + TunnelPortal.BeamHeight;
        if (y >= surface - 1 && (beside || part == TunnelPart.Jamb && y < portal!.Beam))
            return (Concrete, y == surface - 1 ? BesideConcrete : Empty);
        if (y <= surface)
        {
            bool paved = y == surface && (offset < half + 1 || part == TunnelPart.Doorway);
            return (paved ? Road : Stone, y == surface ? Density(-128 * share, Full, -1) : Full);
        }

        if (part is TunnelPart.Doorway or TunnelPart.Jamb)
        {
            if (y < portal!.Beam) return (Air, y == surface + 1 ? OverRoad() : Empty);
            if (y < portal.Beam + TunnelPortal.BeamHeight) return (Concrete, Empty);
            if (outer) return (Keep, 0);
        }

        // How deep in the rock the block is: beside the road, or above the arch.
        double across = offset / half, roof = Roof(across);
        // Above the arch the concrete behind the wall is full blocks too, in steps of 1 m. A block whose middle, on its side
        // nearest to the road, is in the bore stays smooth rock, and so does one that the road's edge cuts through.
        if (part == TunnelPart.Backing && y < portal!.Beam + TunnelPortal.BeamHeight && y >= Roof(Math.Clamp(nearest / half, 0, 1))) return (Concrete, Empty);
        double rock = Math.Max(offset - half, y - roof);
        if (rock < 0) return (Air, Math.Min(Density(-127 * rock, 1, Empty), y == surface + 1 ? OverRoad() : Empty));
        if (rock <= TunnelLayout.Shell || IsShell()) return (Stone, Density(-128 * rock, Full, -1));
        return (Keep, (sbyte)0);

        double Roof(double across) => floor + layout.InsideHeight * (1 - TunnelLayout.Arch * across * across);

        // The arch is steep at the sides of a narrow, high bore, so the nearest part of the bore can lie to the side.
        bool IsShell()
        {
            const int steps = 8;
            for (int i = 0; i <= steps; i++)
            {
                double aside = TunnelLayout.Shell * i / steps, place = Math.Max(0, offset - aside) / half;
                if (place > 1) continue;
                double top = Roof(place);
                if (y - Math.Sqrt(TunnelLayout.Shell * TunnelLayout.Shell - aside * aside) <= top) return true;
            }
            return false;
        }

        sbyte OverRoad() => Density(127 * (1 - share), 1, Empty);
    }

    private static sbyte Density(double value, sbyte low, sbyte high) => (sbyte)Math.Clamp(value, low, high);
}
