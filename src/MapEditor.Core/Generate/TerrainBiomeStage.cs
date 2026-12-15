using System.Collections;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

/// <summary>Paints a layout into the world's existing biome layer.</summary>
internal static class TerrainBiomeStage
{
    public static BiomePlan PlanFor(BiomeLayoutSettings layout, TerrainBiomeMode mode, LandShapeKind shape)
    {
        var pattern = mode == TerrainBiomeMode.PerIsland ? BiomeLayoutKind.PerIsland : layout.Layout;
        if (pattern == BiomeLayoutKind.PerIsland && (shape != LandShapeKind.Archipelago || mode == TerrainBiomeMode.AllBiomes))
            pattern = BiomeLayoutKind.CenterForest;
        return new(pattern, layout.Shares);
    }

    public static int Paint(World world, EditSession session, BiomePlan? plan, uint? oneBiome, int seed,
        StampLibrary stamps, LandField? land, BitArray? protectedCells = null, BiomeMaskRecord? mask = null,
        IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();
        if (plan is not null && plan.Shares.All(share => share.Weight <= 0))
            throw new InvalidOperationException("Give at least one biome a share of the map.");
        var layer = world.Biomes ?? throw new InvalidOperationException("This world has no biome map. Paint biomes first.");
        var grid = layer.Indices;
        var fresh = plan is null ? null : NewWorldGenerator.GenerateBiomes(world.Size, plan, stamps, seed, land);
        IReadOnlyList<uint> colours = fresh?.Palette ?? [oneBiome ?? throw new ArgumentNullException(nameof(oneBiome))];
        var mapped = colours.Select(colour => layer.Palette.IndexOf(colour)).ToArray();
        int cell = Math.Max(1, world.Size / grid.Width);
        int changed = 0;
        int reportEvery = Math.Max(1, grid.Height / 100);
        for (int z = 0; z < grid.Height; z++)
        {
            cancel.ThrowIfCancellationRequested();
            if (z % reportEvery == 0) progress?.Report((double)z / grid.Height);
            // Opened worlds can use a different biome-map resolution. Sample at each cell's centre.
            int fromZ = fresh is null ? 0 : (int)((2L * z + 1) * fresh.Indices.Height / (2L * grid.Height));
            for (int x = 0; x < grid.Width; x++)
            {
                int i = x + z * grid.Width;
                if (protectedCells is not null && protectedCells[i]) continue;
                mask?.Forget(i);
                int from = fresh is null ? 0 : fresh.Indices[
                    (int)((2L * x + 1) * fresh.Indices.Width / (2L * grid.Width)), fromZ];
                int to = mapped[from];
                if (to == grid.Data[i]) continue;
                if (changed == 0) session.Touch(grid, new GridRect(0, 0, grid.Width, grid.Height), cell);
                if (to < 0)
                {
                    uint colour = colours[from];
                    to = layer.Palette.IndexOf(colour);
                    if (to < 0)
                    {
                        if (LayerPaint.CantPaintBiome(world, colour) is { } reason) throw new InvalidOperationException(reason);
                        to = layer.Palette.Count;
                        layer.Palette.Add(colour);
                    }
                    mapped[from] = to;
                }
                grid.Data[i] = (byte)to;
                changed++;
            }
        }
        cancel.ThrowIfCancellationRequested();
        progress?.Report(1);
        return changed;
    }

    internal static int CountChanged(Grid<byte> grid, byte[] before, GridRect cells)
    {
        int changed = 0;
        for (int z = cells.Z0; z < cells.Z1; z++)
            for (int x = cells.X0; x < cells.X1; x++)
            {
                int i = x + z * grid.Width;
                if (before[i] != grid.Data[i]) changed++;
            }
        return changed;
    }
}
