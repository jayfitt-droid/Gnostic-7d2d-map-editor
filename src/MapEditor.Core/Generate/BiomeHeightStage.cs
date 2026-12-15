using System.Collections;
using System.Text.Json.Serialization;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

public sealed record BiomeHeightBand(string Name, uint Color, int Start, bool Enabled = true);

public sealed class BiomeBandOptions
{
    public bool OnlyBandsThatAreOn { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ByHeight { get; set; }
    public List<BiomeHeightBand> Bands { get; set; } =
    [
        new("Desert", BiomeLayout.DesertColor, 0),
        new("Forest", BiomeLayout.ForestColor, 6),
        new("Burnt forest", BiomeLayout.BurntColor, 42),
        new("Wasteland", BiomeLayout.WastelandColor, 56, Enabled: false),
        new("Snow", BiomeLayout.SnowColor, 70),
    ];

    public BiomeBandOptions Clone() => new()
    {
        OnlyBandsThatAreOn = OnlyBandsThatAreOn, ByHeight = ByHeight, Bands = [.. Bands],
    };
}

public sealed record BiomeHeightResult(int CellsChanged, int TownsKept, long TownArea)
{
    public string TownSummary => $"Kept the biome under {TownsKept} town{(TownsKept == 1 ? "" : "s")} ({TownArea / 1_000_000.0:0.###} km²).";

    public string Summary => TownsKept > 0 ? $"Changed {CellsChanged:N0} biome cells. {TownSummary}" : $"Changed {CellsChanged:N0} biome cells.";
}

public static class BiomeHeightStage
{
    private const int TownMargin = 20;

    public static BiomeHeightResult Run(World world, BiomeBandOptions options, StampLibrary stamps, PrefabLibrary prefabs,
        IEnumerable<TownSite> sites, EditSession session, int terrainSeed, GridRect? region = null,
        BiomeMaskRecord? mask = null, IProgress<double>? progress = null, CancellationToken cancel = default,
        byte seaLevel = StampOp.DefaultWaterLevel, int blendWidth = 0)
    {
        cancel.ThrowIfCancellationRequested();
        var layer = world.Biomes ?? throw new InvalidOperationException("This world has no editable biome map. Paint biomes first.");
        var grid = layer.Indices;
        int cell = Math.Max(1, world.Size / grid.Width);
        var cells = CellsIn(grid, cell, region);
        var (protectedCells, towns, townArea) = ProtectTowns(world, prefabs, sites, grid, cell, cells);
        var bands = options.Bands.Where(band => options.OnlyBandsThatAreOn || band.Enabled)
            .OrderBy(band => band.Start).ThenBy(band => band.Enabled).ToArray();
        if (!bands.Any(band => band.Enabled))
        {
            progress?.Report(1);
            return new(0, towns, townArea);
        }

        bool blend = blendWidth >= cell;
        var before = blend ? (byte[])grid.Data.Clone() : null;
        double paintProgress = blend ? 0.8 : 1;
        var indices = bands.Select(band => layer.Palette.IndexOf(band.Color)).ToArray();
        var noise = new Noise(terrainSeed);
        var random = new Random(terrainSeed);
        float offsetX = random.NextSingle() * 256, offsetZ = random.NextSingle() * 256;
        var fillers = stamps.WithPrefix("filler_biome");
        var filler = fillers.Count == 0 ? null : stamps.Get(fillers[random.Next(fillers.Count)]);

        int changed = 0;
        int reportEvery = Math.Max(1, (cells.Z1 - cells.Z0) / 100);
        for (int z = cells.Z0; z < cells.Z1; z++)
        {
            cancel.ThrowIfCancellationRequested();
            if ((z - cells.Z0) % reportEvery == 0)
                progress?.Report(paintProgress * (z - cells.Z0) / (cells.Z1 - cells.Z0));
            for (int x = cells.X0; x < cells.X1; x++)
            {
                int at = x + z * grid.Width;
                if (protectedCells is not null && protectedCells[at]) continue;
                int mx = Centre(x), mz = Centre(z);
                float height = HeightAboveSea(x, z);
                if (height < 0)
                {
                    ProtectSkipped(at);
                    continue;
                }

                // Shift all the edges together, with less wander where the lowest bands meet the sea.
                float nx = mx / 360f + offsetX, nz = mz / 360f + offsetZ;
                float wander = noise.Fbm(nx, nz, octaves: 2) * 12;
                if (filler is not null)
                {
                    float u = Mirror(mx / 160f + offsetX) * (filler.Size - 1);
                    float v = Mirror(mz / 160f + offsetZ) * (filler.Size - 1);
                    wander += (filler.SampleAlpha(u, v) - 0.5f) * 6;
                }
                float edgeHeight = Math.Max(0, height + wander * Math.Min(1, height / 20));
                int band = bands.Length - 1;
                while (band > 0 && edgeHeight < bands[band].Start) band--;
                if (!bands[band].Enabled || (options.OnlyBandsThatAreOn && edgeHeight < bands[band].Start))
                {
                    ProtectSkipped(at);
                    continue;
                }

                // This cell belongs to a band now, even if it was already the right colour.
                mask?.Forget(at);
                int index = indices[band];
                if (index == grid[x, z]) continue;
                if (changed == 0) session.Touch(grid, cells, cell);
                if (index < 0)
                {
                    uint color = bands[band].Color;
                    if (LayerPaint.CantPaintBiome(world, color) is { } reason) throw new InvalidOperationException(reason);
                    index = layer.Palette.IndexOf(color);
                    if (index < 0)
                    {
                        index = layer.Palette.Count;
                        layer.Palette.Add(color);
                    }
                    indices[band] = index;
                }
                grid[x, z] = (byte)index;
                changed++;
            }
        }
        cancel.ThrowIfCancellationRequested();
        if (before is not null)
        {
            BiomeBlend.Apply(grid, (float)blendWidth / cell, 1, terrainSeed, session, cells, protectedCells, cell,
                progress is null ? null : new GeneratorStages.TerrainProgress(progress, paintProgress, 1 - paintProgress), cancel,
                // Cells outside the repainted region keep the last run's patches: they must not widen the band here.
                sourceAllowed: (x, z) => cells.Contains(x, z) && HeightAboveSea(x, z) >= 0);
            changed = TerrainBiomeStage.CountChanged(grid, before, cells);
        }
        progress?.Report(1);
        return new(changed, towns, townArea);

        int Centre(int coordinate) => Math.Min(world.Size - 1, coordinate * cell + cell / 2);

        float HeightAboveSea(int x, int z) => World.HeightToMetres(world.Height[Centre(x), Centre(z)]) - seaLevel;

        void ProtectSkipped(int at)
        {
            if (blend) (protectedCells ??= new BitArray(grid.Data.Length))[at] = true;
        }
    }

    // A biome cell belongs to the region when its centre is inside it.
    internal static GridRect CellsIn(Grid<byte> grid, int cell, GridRect? region)
    {
        int Edge(int metres) => (metres + cell - 1 - cell / 2) / cell;
        return region is { } r
            ? new GridRect(Edge(r.X0), Edge(r.Z0), Edge(r.X1), Edge(r.Z1)).Clamp(grid.Width, grid.Height)
            : new GridRect(0, 0, grid.Width, grid.Height);
    }

    // Adjacent copies of the stamp meet at the same alpha, even when its opposite edges differ.
    private static float Mirror(float position) => 1 - MathF.Abs(position % 2 - 1);

    internal static (BitArray? Cells, int Towns, long Area) ProtectTowns(World world, PrefabLibrary prefabs,
        IEnumerable<TownSite> sites, Grid<byte> grid, int cell, GridRect cells)
    {
        var built = sites.Where(site => site.Built).Select(site => site.AllCells.Distinct().ToArray()).ToArray();
        var builtCells = built.SelectMany(cells => cells).ToHashSet();
        var footprints = world.Prefabs.Select(prefab => TownGroups.StreetTileFootprint(world, prefab, prefabs.Find(prefab.Name)))
            .OfType<GridRect>();
        var towns = TownGroups.Group(footprints);
        if (built.Length == 0 && towns.Count == 0) return (null, 0, 0);

        var mask = new BitArray(grid.Data.Length);
        int covered = 0, count = 0;
        foreach (var site in built)
        {
            bool overlaps = false;
            foreach (var (x, z) in site)
                overlaps |= Hold(new GridRect(x, z, x + 1, z + 1).Scale(TownSiteStage.Cell));
            if (overlaps) count++;
        }
        foreach (var town in towns)
        {
            bool overlaps = false;
            foreach (var tile in town)
                overlaps |= Hold(new GridRect(tile.X0 - TownMargin, tile.Z0 - TownMargin, tile.X1 + TownMargin, tile.Z1 + TownMargin));
            if (overlaps && !town.Any(tile => builtCells.Contains(((tile.X0 + tile.X1) / 2 / TownSiteStage.Cell,
                    (tile.Z0 + tile.Z1) / 2 / TownSiteStage.Cell)))) count++;
        }
        return (mask, count, (long)covered * cell * cell);

        bool Hold(GridRect rect)
        {
            rect = rect.Clamp(world.Size, world.Size);
            if (rect.IsEmpty) return false;
            var footprint = new GridRect(rect.X0 / cell, rect.Z0 / cell, (rect.X1 + cell - 1) / cell, (rect.Z1 + cell - 1) / cell);
            var overlap = new GridRect(Math.Max(cells.X0, footprint.X0), Math.Max(cells.Z0, footprint.Z0),
                Math.Min(cells.X1, footprint.X1), Math.Min(cells.Z1, footprint.Z1));
            if (overlap.IsEmpty) return false;
            for (int z = overlap.Z0; z < overlap.Z1; z++)
                for (int x = overlap.X0; x < overlap.X1; x++)
                {
                    int i = x + z * grid.Width;
                    if (mask[i]) continue;
                    mask[i] = true;
                    covered++;
                }
            return true;
        }
    }
}
