using System.Globalization;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Validate;

/// <summary>
/// Checks the project's tunnels against the world: edits made after a tunnel was built can uncover it, block its openings or put
/// something in its place. There is at most one issue of each kind for a tunnel.
/// </summary>
internal static class TunnelChecks
{
    /// <summary>The ground in front of an opening may be this far off the road, in metres.</summary>
    internal const double Tolerance = 0.5;

    /// <summary>A step this big at an opening is an error, not a warning, in metres.</summary>
    internal const double Severe = 2;

    /// <summary>How many rows of ground in front of the wall count.</summary>
    private const int FrontRows = 2;

    /// <summary>The prefabs of the world that are pieces of <paramref name="tunnels"/>, with the tunnel each belongs to.</summary>
    internal static Dictionary<PrefabInstance, PlacedTunnel> PiecesOf(World world, IReadOnlyList<PlacedTunnel> tunnels)
    {
        var owners = new Dictionary<PrefabInstance, PlacedTunnel>(ReferenceEqualityComparer.Instance);
        if (tunnels.Count == 0) return owners;
        var byRecord = new Dictionary<PlacedPrefab, PlacedTunnel>(ReferenceEqualityComparer.Instance);
        foreach (var tunnel in tunnels)
            foreach (var record in tunnel.Prefabs) byRecord[record] = tunnel;
        foreach (var (record, prefab) in PlacedPrefab.FindMatches(world.Prefabs, byRecord.Keys)) owners[prefab] = byRecord[record];
        return owners;
    }

    internal static IEnumerable<ValidationIssue> Find(World world, PrefabLibrary library, IReadOnlyList<PlacedTunnel> tunnels,
        IReadOnlyDictionary<PrefabInstance, PlacedTunnel> pieces)
    {
        if (tunnels.Count == 0) return [];
        var issues = new List<ValidationIssue>();
        TunnelLayout[] layouts = [.. tunnels.Select(t => new TunnelLayout(t))];
        // Without a library the sizes aren't known.
        var others = library.Count == 0 ? [] : world.Prefabs.Where(p => !pieces.ContainsKey(p))
            .Select(p => (Name: TunnelPrefabs.IsPiece(p.Name) ? "a piece of another tunnel" : p.Name, Cells: PrefabPlacer.Footprint(world, p, library))).ToArray();
        for (int i = 0; i < layouts.Length; i++)
        {
            var layout = layouts[i];
            var tunnel = layout.Tunnel;
            var (mx, mz, _) = layout.Field.Line.At((tunnel.Start.Along + (double)tunnel.End.Along) / 2);
            var middle = (X: (int)Math.Floor(mx), Z: (int)Math.Floor(mz));
            string label = string.Create(CultureInfo.InvariantCulture, $"Tunnel at ({world.GridToWorld(middle.X)}, {world.GridToWorld(middle.Z)})");

            void Add(string check, string text, (int X, int Z) at, string? value = null, string? valueName = null, string? part = null,
                IssueSeverity severity = IssueSeverity.Warning) =>
                issues.Add(new(severity, $"{label}: {text}", Math.Clamp(at.X, 0, world.Size - 1), Math.Clamp(at.Z, 0, world.Size - 1),
                    Check: check, Subject: part is null ? label : $"{label}, {part}", Value: value, ValueName: valueName));

            int gone = tunnel.Prefabs.Count - pieces.Values.Count(t => ReferenceEquals(t, tunnel));
            if (gone > 0)
                Add("Missing tunnel pieces", $"{gone} of its {tunnel.Prefabs.Count} pieces are gone from the world. The road ends at solid ground there.",
                    middle, $"{gone} of {tunnel.Prefabs.Count}", "Missing");

            if (layout.Boxes.Any(b => b.Cells.Clamp(world.Size, world.Size) != b.Cells))
                Add("Tunnel bounds", "it is partly outside the world.", middle, severity: IssueSeverity.Error);

            Ground(world, layout, Add);
            Openings(world, layout, Add);
            if (Overlap(layouts, i, others) is var (name, count, cell) && count > 0)
                Add("Tunnel overlaps", $"it overlaps {name}{(count > 1 ? $" and {count - 1} more" : "")}. One of them will be damaged.", cell, name, "Overlaps");
        }
        return issues;
    }

    private delegate void AddIssue(string check, string text, (int X, int Z) at, string? value = null, string? valueName = null,
        string? part = null, IssueSeverity severity = IssueSeverity.Warning);

    private static string M(double v) => v.ToString("0.0", CultureInfo.InvariantCulture);

    /// <summary>The ground must cover the rock over the bore, the portals' beams, and the concrete at the bottom of the pieces.</summary>
    private static void Ground(World world, TunnelLayout layout, AddIssue add)
    {
        double above = 0, beside = 0;
        (int X, int Z) aboveAt = default, besideAt = default;
        foreach (var box in layout.Boxes)
        {
            var cells = box.Cells.Clamp(world.Size, world.Size);
            for (int z = cells.Z0; z < cells.Z1; z++)
                for (int x = cells.X0; x < cells.X1; x++)
                {
                    double height = World.HeightToMetres(world.Height[x, z]);
                    // The top block of the ground is the one that holds the height plus half a metre.
                    double low = box.Bottom + TunnelLayout.BaseLayers - 0.5 - height;
                    if (low > beside) (beside, besideAt) = (low, (x, z));
                    if (!layout.KeepsGround(x, z)) continue;
                    var (_, portal) = layout.At(x, z);
                    double needed = portal is not null ? portal.Beam + TunnelPortal.BeamHeight - 0.5
                        : layout.Road(x, z, null).Floor + layout.InsideHeight + TunnelLayout.Shell;
                    if (needed - height > above) (above, aboveAt) = (needed - height, (x, z));
                }
        }
        // The heightmap's steps are smaller than this.
        const double noise = 0.05;
        if (above > noise)
            add("Ground at tunnels", $"the ground above it is up to {M(above)} m too low, so the tunnel shows. Raise the ground.", aboveAt,
                $"{M(above)} m", "Too low by", "above");
        if (beside > noise)
            add("Ground at tunnels", $"the ground beside it is up to {M(beside)} m too low, so the concrete under the tunnel shows. Raise the ground.", besideAt,
                $"{M(beside)} m", "Too low by", "beside");
    }

    /// <summary>The ground just in front of each opening must be level with the road, over the road's width.</summary>
    private static void Openings(World world, TunnelLayout layout, AddIssue add)
    {
        double worst = 0;
        (int X, int Z) worstAt = default;
        TunnelOpening worstOpening = default;
        foreach (var opening in new[] { layout.Tunnel.Start, layout.Tunnel.End })
        {
            var (px, pz, _) = layout.Field.Line.At(opening.Along);
            int middle = (int)Math.Floor(opening.AlongZ ? px : pz), search = (int)Math.Ceiling(2 * layout.Half) + 12;
            for (int row = 1; row <= FrontRows; row++)
                for (int c = middle - search; c <= middle + search; c++)
                {
                    var (x, z) = TunnelPortal.Cell(opening, opening.OuterRow - row * opening.Inward, c);
                    if ((uint)x >= (uint)world.Size || (uint)z >= (uint)world.Size || !layout.Field.TryGet(x, z, out var cell)
                        || cell.Offset > layout.Half || cell.Beyond > 0
                        || Math.Abs(cell.Along - opening.Along) > TunnelLayout.NearOpening(cell.Offset, layout.Half)) continue;
                    double step = World.HeightToMetres(world.Height[x, z]) - cell.Floor;
                    if (Math.Abs(step) > Math.Abs(worst)) (worst, worstAt, worstOpening) = (step, (x, z), opening);
                }
        }
        if (Math.Abs(worst) <= Tolerance) return;
        // Inward 1 is an opening on the tunnel's south or west side.
        string side = worstOpening.AlongZ ? (worstOpening.Inward > 0 ? "south" : "north") : (worstOpening.Inward > 0 ? "west" : "east");
        add("Ground at tunnel openings", $"the ground in front of the {side} opening is up to {M(Math.Abs(worst))} m {(worst > 0 ? "above" : "below")} the road. Flatten it.",
            worstAt, $"{M(Math.Abs(worst))} m", "Step", $"{side} opening", Math.Abs(worst) >= Severe ? IssueSeverity.Error : IssueSeverity.Warning);
    }

    /// <summary>What else stands on the cells of the tunnel's pieces, at any height, and how many things do. A pair of tunnels counts once.</summary>
    private static (string Name, int Count, (int X, int Z) At) Overlap(TunnelLayout[] layouts, int index, (string Name, GridRect Cells)[] prefabs)
    {
        string? first = null;
        int count = 0;
        (int X, int Z) at = default;
        for (int i = index + 1; i < layouts.Length; i++)
            foreach (var box in layouts[i].Boxes)
                if (Hits("another tunnel", box.Cells)) break;
        foreach (var (name, cells) in prefabs) Hits(name, cells);
        return (first ?? "", count, at);

        bool Hits(string name, GridRect cells)
        {
            foreach (var box in layouts[index].Boxes)
            {
                var b = box.Cells;
                if (!GroupGroundEdit.Overlaps(b, cells)) continue;
                count++;
                if (first is null) (first, at) = (name, ((Math.Max(b.X0, cells.X0) + Math.Min(b.X1, cells.X1)) / 2, (Math.Max(b.Z0, cells.Z0) + Math.Min(b.Z1, cells.Z1)) / 2));
                return true;
            }
            return false;
        }
    }
}
