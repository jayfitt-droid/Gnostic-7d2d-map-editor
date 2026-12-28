using MapEditor.Core.Edit;

namespace MapEditor.Core.Ops;

/// <summary>
/// The concrete at one opening: a wall two blocks deep along the map grid, with a beam two blocks high. The opening is the
/// same in both rows, so it is wider than the road where the road isn't square to the wall.
/// </summary>
internal sealed record TunnelPortal(TunnelOpening Opening, int From, int To, int Beam)
{
    /// <summary>The width of the wall on each side of the opening, and the height of the beam, in blocks.</summary>
    internal const int Jamb = 2, BeamHeight = 2;

    /// <summary>
    /// The wall at an opening, or null when the road doesn't cross it. <see cref="From"/> to <see cref="To"/> are the cells
    /// that the road's clear width touches, on x or z.
    /// </summary>
    internal static TunnelPortal? At(TunnelField field, TunnelOpening opening, double half, double insideHeight)
    {
        var (px, pz, _) = field.Line.At(opening.Along);
        int middle = (int)Math.Floor(opening.AlongZ ? px : pz), search = (int)Math.Ceiling(2 * half) + 12;
        int from = int.MaxValue, to = int.MinValue;
        double highest = double.NegativeInfinity;
        for (int c = middle - search; c <= middle + search; c++)
            for (int k = 0; k < 2; k++)
            {
                var (x, z) = Cell(opening, k == 0 ? opening.OuterRow : opening.InnerRow, c);
                if (!field.TryGet(x, z, out var cell) || Math.Abs(cell.Along - opening.Along) > TunnelLayout.NearOpening(cell.Offset, half)) continue;
                if (TunnelLayout.Nearest(field.Line, cell) >= half - 1e-9) continue;
                from = Math.Min(from, c);
                to = Math.Max(to, c);
                highest = Math.Max(highest, cell.Floor);
            }
        return to < from ? null : new(opening, from, to, (int)Math.Ceiling(highest + insideHeight - 1e-6));
    }

    internal static (int X, int Z) Cell(TunnelOpening opening, int row, int across) => opening.AlongZ ? (across, row) : (row, across);

    /// <summary>The cells of the wall and those just behind it, with what each is.</summary>
    internal IEnumerable<(int X, int Z, TunnelPart Part)> Cells()
    {
        for (int c = From - Jamb; c <= To + Jamb; c++)
        {
            var part = c < From || c > To ? TunnelPart.Jamb : TunnelPart.Doorway;
            foreach (int row in new[] { Opening.OuterRow, Opening.InnerRow })
            {
                var (x, z) = Cell(Opening, row, c);
                yield return (x, z, part);
            }
            var (bx, bz) = Cell(Opening, Opening.InnerRow + Opening.Inward, c);
            yield return (bx, bz, TunnelPart.Backing);
        }
    }
}

/// <summary>What a cell of a tunnel is, seen from above.</summary>
internal enum TunnelPart : byte
{
    None,
    /// <summary>The bore and its shell of rock.</summary>
    Bore,
    /// <summary>In the portal's wall, under the beam.</summary>
    Doorway,
    /// <summary>In the portal's wall, beside the opening.</summary>
    Jamb,
    /// <summary>Behind the wall: more concrete closes the parts of the opening that are wider or higher than the bore.</summary>
    Backing,
}

/// <summary>The box of one piece, in grid metres: the cells it covers and its layers, from <see cref="Bottom"/> up to <see cref="Top"/>.</summary>
internal readonly record struct TunnelBox(GridRect Cells, int Bottom, int Top);

/// <summary>Where a tunnel's cells and boxes lie, without the blocks.</summary>
internal sealed class TunnelLayout
{
    /// <summary>How far past the road's edge the box reaches, in metres: the shell and what a slanted cell needs.</summary>
    internal const double Side = 3.5;

    /// <summary>Layers of blocks that aren't terrain at the bottom of each box, and from the bottom to the lowest road surface.</summary>
    internal const int BaseLayers = 3, Below = 5;

    /// <summary>How thick the rock round the bore is, in metres.</summary>
    internal const double Shell = 2;

    /// <summary>The arch is this part of the inside height lower at the road's edge than in the middle.</summary>
    internal const double Arch = 0.35;

    // Reaches past the outer edge of a portal's wall on a road at 45 degrees.
    private const double SearchSide = 12;

    private readonly Dictionary<(int Z, int X), (TunnelPart Part, sbyte Portal)[]> _tiles = [];

    internal TunnelLayout(PlacedTunnel tunnel)
    {
        Tunnel = tunnel;
        Half = tunnel.Width / 2.0;
        InsideHeight = tunnel.InsideHeight;
        Field = new(new TunnelLine(tunnel.Line), Half + SearchSide);
        foreach (var (x, z, cell) in Field.Cells())
            if (cell.Offset <= Half + Side && cell.Beyond <= 0 && !Outside(tunnel.Start, true, Half, x, z, cell)
                && !Outside(tunnel.End, false, Half, x, z, cell))
                Mark(x, z, TunnelPart.Bore, -1);
        Portals = [.. new[] { tunnel.Start, tunnel.End }.Select(o => TunnelPortal.At(Field, o, Half, InsideHeight)).OfType<TunnelPortal>()];
        for (int i = 0; i < Portals.Count; i++)
            foreach (var (x, z, part) in Portals[i].Cells())
                if (part != TunnelPart.Backing || At(x, z).Part is TunnelPart.None or TunnelPart.Bore) Mark(x, z, part, (sbyte)i);
        Boxes = [.. FindBoxes()];
    }

    internal PlacedTunnel Tunnel { get; }
    internal double Half { get; }
    internal double InsideHeight { get; }
    internal TunnelField Field { get; }
    internal IReadOnlyList<TunnelPortal> Portals { get; }

    /// <summary>One box for each tile of the 32 m grid the tunnel touches, so boxes never overlap.</summary>
    internal IReadOnlyList<TunnelBox> Boxes { get; }

    /// <summary>
    /// How close to an opening, along the road, its plane decides which side a cell beside the road is on. Farther away the
    /// distance along the road does, because a bent road can cross the plane again.
    /// </summary>
    internal static double NearOpening(double offset, double half) => NearReach(Math.Min(offset, half + Side));

    /// <summary>The same for the tunnel's own cells, up to <paramref name="offset"/> from the middle.</summary>
    internal static double NearReach(double offset) => 2 * offset + 6;

    /// <summary>Whether a cell lies on the road's side of an opening.</summary>
    internal static bool Outside(TunnelOpening opening, bool start, double half, int x, int z, TunnelCell cell)
    {
        if (Math.Abs(cell.Along - opening.Along) > NearOpening(cell.Offset, half))
            return start ? cell.Along < opening.Along : cell.Along > opening.Along;
        int at = opening.AlongZ ? z : x;
        return opening.Inward > 0 ? at < opening.At : at >= opening.At;
    }

    internal (TunnelPart Part, TunnelPortal? Portal) At(int x, int z)
    {
        const int tile = TunnelField.Tile;
        if (!_tiles.TryGetValue((Tile(z), Tile(x)), out var cells)) return default;
        var (part, portal) = cells[(x & (tile - 1)) + (z & (tile - 1)) * tile];
        return (part, portal < 0 || part == TunnelPart.None ? null : Portals[portal]);
    }

    /// <summary>Whether the ground must stay at a cell: over the bore and behind the portals' walls. The outer row stands in front of the mountain.</summary>
    internal bool KeepsGround(int x, int z)
    {
        var (part, portal) = At(x, z);
        return part is TunnelPart.Bore or TunnelPart.Backing || portal is not null && (portal.Opening.AlongZ ? z : x) == portal.Opening.InnerRow;
    }

    /// <summary>
    /// The road's height at a cell, and how far the cell's middle and its nearest corner are from the middle of the road. A cell
    /// of the wall that is out of the road's reach gets the height at the opening.
    /// </summary>
    internal (double Floor, double Offset, double Nearest) Road(int x, int z, TunnelPortal? portal)
    {
        if (Field.TryGet(x, z, out var cell)) return (cell.Floor, cell.Offset, Nearest(Field.Line, cell));
        return (portal is null ? 0 : Field.Line.At(portal.Opening.Along).Floor, Half + SearchSide, Half + SearchSide);
    }

    /// <summary>How close a square cell comes to the middle of the road.</summary>
    internal static double Nearest(TunnelLine line, TunnelCell cell)
    {
        var (dx, dz) = line.Direction(cell.Segment);
        return cell.Offset - 0.5 * (Math.Abs(dx) + Math.Abs(dz));
    }

    /// <summary>The block whose top is the ground, for a height in the heightmap's metres.</summary>
    internal static int SurfaceBlock(double height) => (int)Math.Floor(height + 0.5);

    private static int Tile(int cell) => cell >> 5;

    private void Mark(int x, int z, TunnelPart part, sbyte portal)
    {
        const int tile = TunnelField.Tile;
        if (!_tiles.TryGetValue((Tile(z), Tile(x)), out var cells)) _tiles[(Tile(z), Tile(x))] = cells = new (TunnelPart, sbyte)[tile * tile];
        cells[(x & (tile - 1)) + (z & (tile - 1)) * tile] = (part, portal);
    }

    private IEnumerable<TunnelBox> FindBoxes()
    {
        const int tile = TunnelField.Tile;
        foreach (var (key, cells) in _tiles.OrderBy(t => t.Key))
        {
            var rect = GridRect.Empty;
            int lowest = int.MaxValue, top = int.MinValue;
            for (int i = 0; i < cells.Length; i++)
            {
                var (part, index) = cells[i];
                if (part == TunnelPart.None) continue;
                int x = key.X * tile + i % tile, z = key.Z * tile + i / tile;
                var portal = index < 0 ? null : Portals[index];
                double floor = Road(x, z, portal).Floor;
                rect = rect.Union(new(x, z, x + 1, z + 1));
                lowest = Math.Min(lowest, SurfaceBlock(floor));
                top = Math.Max(top, (int)Math.Floor(floor + InsideHeight + Shell) + 1);
                if (portal is not null) top = Math.Max(top, portal.Beam + TunnelPortal.BeamHeight + 1);
            }
            if (!rect.IsEmpty) yield return new(rect, lowest - Below, top);
        }
    }
}
