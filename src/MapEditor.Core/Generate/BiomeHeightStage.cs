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

public sealed record BiomeHeightResult(int CellsChanged, int TownsKept, long TownArea, int TownsChanged = 0)
{
    public string? TownSummary => TownsChanged switch
    {
        1 => "1 town now stands on a different biome.",
        > 1 => $"{TownsChanged:N0} towns now stand on a different biome.",
        _ when TownsKept > 0 => $"Kept the biome under {TownsKept} town{(TownsKept == 1 ? "" : "s")} ({TownArea / 1_000_000.0:0.###} km²).",
        _ => null,
    };

    public string Summary => $"Changed {CellsChanged:N0} biome cells." + (TownSummary is { } towns ? $" {towns}" : "");
}

public static class BiomeHeightStage
{
    private const int TownMargin = 20;

    public static BiomeHeightResult Run(World world, BiomeBandOptions options, StampLibrary stamps, PrefabLibrary prefabs,
        IEnumerable<TownSite> sites, EditSession session, int terrainSeed, GridRect? region = null,
        BiomeMaskRecord? mask = null, IProgress<double>? progress = null, CancellationToken cancel = default,
        byte seaLevel = StampOp.DefaultWaterLevel, int blendWidth = 0, bool protectTowns = true) =>
        Run(world, options, stamps, prefabs, sites, session, terrainSeed, null, region, mask, progress, cancel, seaLevel, blendWidth, protectTowns);

    // kept: the Keep areas with what stands in them. Their cells stay, with their entries in the mask.
    internal static BiomeHeightResult Run(World world, BiomeBandOptions options, StampLibrary stamps, PrefabLibrary prefabs,
        IEnumerable<TownSite> sites, EditSession session, int terrainSeed, KeptRegion? kept, GridRect? region,
        BiomeMaskRecord? mask, IProgress<double>? progress, CancellationToken cancel, byte seaLevel, int blendWidth, bool protectTowns)
    {
        cancel.ThrowIfCancellationRequested();
        var layer = world.Biomes ?? throw new EditRefusedException("This world has no editable biome map. Paint biomes first.");
        var grid = layer.Indices;
        int cell = Math.Max(1, world.Size / grid.Width);
        var cells = CellsIn(grid, cell, region);
        var (protectedCells, towns, townArea) = protectTowns ? ProtectTowns(world, prefabs, sites, grid, cell, cells) : default;
        if (kept is not null) protectedCells = kept.WithBiomeCells(protectedCells, grid);
        var bands = options.Bands.Where(band => options.OnlyBandsThatAreOn || band.Enabled)
            .OrderBy(band => band.Start).ThenBy(band => band.Enabled).ToArray();
        if (!bands.Any(band => band.Enabled))
        {
            progress?.Report(1);
            return new(0, towns, townArea);
        }

        var townBiomes = protectTowns ? [] : CaptureTownBiomes(world, prefabs, sites, layer, cell, cancel);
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
                    if (LayerPaint.CantPaintBiome(world, color) is { } reason) throw new EditRefusedException(reason);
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
        return new(changed, towns, townArea, CountChangedTowns(layer, townBiomes, cancel));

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
        BitArray? mask = null;
        int covered = 0, count = 0;
        foreach (var (ground, margin, duplicate) in TownGround(world, prefabs, sites))
        {
            bool overlaps = false;
            foreach (var rect in ground)
                overlaps |= Hold(new GridRect(rect.X0 - margin, rect.Z0 - margin, rect.X1 + margin, rect.Z1 + margin));
            if (overlaps && !duplicate) count++;
        }
        return (mask, count, (long)covered * cell * cell);

        bool Hold(GridRect rect)
        {
            var footprint = BiomeCells(rect, world.Size, cell);
            var overlap = new GridRect(Math.Max(cells.X0, footprint.X0), Math.Max(cells.Z0, footprint.Z0),
                Math.Min(cells.X1, footprint.X1), Math.Min(cells.Z1, footprint.Z1));
            if (overlap.IsEmpty) return false;
            mask ??= new BitArray(grid.Data.Length);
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

    private static IEnumerable<(IEnumerable<GridRect> Ground, int Margin, bool Duplicate)> TownGround(
        World world, PrefabLibrary prefabs, IEnumerable<TownSite> sites)
    {
        var built = sites.Where(site => site.Built).Select(site => site.AllCells.Distinct().ToArray()).ToArray();
        var builtCells = built.SelectMany(cells => cells).ToHashSet();
        foreach (var site in built)
            yield return (site.Select(p => new GridRect(p.Cx, p.Cz, p.Cx + 1, p.Cz + 1).Scale(TownSiteStage.Cell)), 0, false);

        var footprints = world.Prefabs.Select(prefab => TownGroups.StreetTileFootprint(world, prefab, prefabs.Find(prefab.Name)))
            .OfType<GridRect>();
        foreach (var town in TownGroups.Group(footprints))
        {
            bool duplicate = town.Any(tile => builtCells.Contains(((tile.X0 + tile.X1) / 2 / TownSiteStage.Cell,
                (tile.Z0 + tile.Z1) / 2 / TownSiteStage.Cell)));
            yield return (town, TownMargin, duplicate);
        }
    }

    private static GridRect BiomeCells(GridRect rect, int worldSize, int cell)
    {
        rect = rect.Clamp(worldSize, worldSize);
        return rect.IsEmpty ? GridRect.Empty
            : new(rect.X0 / cell, rect.Z0 / cell, (rect.X1 + cell - 1) / cell, (rect.Z1 + cell - 1) / cell);
    }

    internal sealed record TownBiome(int[] Cells, uint Color);

    internal static List<TownBiome> CaptureTownBiomes(World world, PrefabLibrary prefabs, IEnumerable<TownSite> sites,
        IndexedLayer layer, int cell, CancellationToken cancel)
    {
        List<TownBiome> result = [];
        var grid = layer.Indices;
        foreach (var (ground, _, duplicate) in TownGround(world, prefabs, sites))
        {
            cancel.ThrowIfCancellationRequested();
            if (duplicate) continue;
            var indices = new HashSet<int>();
            foreach (var rect in ground)
            {
                var cells = BiomeCells(rect, world.Size, cell).Clamp(grid.Width, grid.Height);
                for (int z = cells.Z0; z < cells.Z1; z++)
                    for (int x = cells.X0; x < cells.X1; x++)
                        indices.Add(x + z * grid.Width);
            }
            if (indices.Count == 0) continue;
            var colors = CountColors(layer, indices);
            uint color = colors.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key).First().Key;
            result.Add(new([.. indices], color));
        }
        return result;
    }

    internal static int CountChangedTowns(IndexedLayer layer, List<TownBiome> towns, CancellationToken cancel)
    {
        int changed = 0;
        foreach (var town in towns)
        {
            cancel.ThrowIfCancellationRequested();
            var colors = CountColors(layer, town.Cells);
            if (colors.GetValueOrDefault(town.Color) < colors.Values.Max()) changed++;
        }
        return changed;
    }

    private static Dictionary<uint, int> CountColors(IndexedLayer layer, IEnumerable<int> cells)
    {
        var colors = new Dictionary<uint, int>();
        foreach (int i in cells)
        {
            uint color = layer.Palette[layer.Indices.Data[i]];
            colors[color] = colors.GetValueOrDefault(color) + 1;
        }
        return colors;
    }
}
