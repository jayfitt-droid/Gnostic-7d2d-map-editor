using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.IO;

public readonly record struct HeightmapImportResult(int TownsTakenDown, int SpawnsRemoved, int GroupsTakenDown = 0, int TunnelsTakenDown = 0);

/// <summary>Heightmap import/export for use with other tools (World Machine, Gaea, image editors).</summary>
public static class HeightmapFile
{
    private const int ProgressRows = 256;

    /// <summary>
    /// Writes the heightmap. ".raw" uses the game's dtm format (uint16 = metres * 257, rows from the south);
    /// ".png" writes a north-up 16-bit greyscale image with the same values.
    /// </summary>
    public static void Export(Grid<ushort> height, string path, IProgress<double>? progress = null)
    {
        if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            Png.WriteRows(path, height.Width, height.Height, PngPixelFormat.Gray16, (y, row) =>
            {
                if (y % ProgressRows == 0) progress?.Report((double)y / height.Height);
                var src = height.Row(height.Height - 1 - y);
                for (int x = 0; x < src.Length; x++)
                {
                    row[x * 2] = (byte)src[x];
                    row[x * 2 + 1] = (byte)(src[x] >> 8);
                }
            });
            progress?.Report(1);
        }
        else
        {
            HeightRaw.Write(path, height);
        }
    }

    /// <summary>
    /// Reads a heightmap of exactly <paramref name="size"/> square. 16-bit PNGs and .raw files use the game's
    /// units (metres * 257); 8-bit PNGs are read as 1 metre per step; 1-, 2- and 4-bit greyscale is first scaled to 0-255. PNG heights use grey or red and ignore alpha.
    /// </summary>
    public static Grid<ushort> Import(string path, int size, IProgress<double>? progress = null)
    {
        Grid<ushort> grid;
        if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            var info = Png.ReadInfo(path);
            if (info.Width != size || info.Height != size)
                throw new InvalidDataException($"The image is {info.Width}x{info.Height}; this world needs {size}x{size}.");
            grid = new Grid<ushort>(size, size);
            if (info.BitDepth == 16)
            {
                Png.ReadRows(path, PngPixelFormat.Gray16, null, (y, row) =>
                {
                    if (y % ProgressRows == 0) progress?.Report((double)y / size);
                    var dst = grid.Row(size - 1 - y);
                    for (int x = 0; x < size; x++) dst[x] = (ushort)(row[x * 2] | row[x * 2 + 1] << 8);
                });
            }
            else
            {
                Png.ReadRows(path, PngPixelFormat.Rgba8, null, (y, row) =>
                {
                    if (y % ProgressRows == 0) progress?.Report((double)y / size);
                    var dst = grid.Row(size - 1 - y);
                    for (int x = 0; x < size; x++) dst[x] = (ushort)(row[x * 4] * 257);
                });
            }
            progress?.Report(1);
        }
        else
        {
            grid = HeightRaw.Read(path);
            if (grid.Width != size)
                throw new InvalidDataException($"The heightmap is {grid.Width}x{grid.Height}; this world needs {size}x{size}.");
        }
        return grid;
    }

    /// <summary>Applies the heightmap as one background edit. Returns null if the edit fails and rolls back.</summary>
    public static async Task<HeightmapImportResult?> ApplyImportedAsync(EditRunner edits, World world,
        Grid<ushort> imported, GeneratorSettings? generator, PrefabLibrary library, List<PlacedBridge>? bridges = null,
        Action<EditSession>? prepare = null, List<PlacedTunnel>? tunnels = null)
    {
        HeightmapImportResult result = default;
        bool ok = await edits.RunInBackgroundAsync(world, "Import Heightmap", session =>
        {
            result = ApplyImported(world, imported, generator, library, session, bridges, tunnels);
        }, prepare: session =>
        {
            if (generator is not null) GeneratorEditState.Touch(session, generator, trackCompletion: true);
            prepare?.Invoke(session);
        });
        return ok ? result : null;
    }

    /// <summary>
    /// Replaces the ground and updates the affected Generate stages and spawns in the same edit. Highways, wilderness
    /// POIs and <paramref name="bridges"/> stay, but their ground records no longer put back the old heights (#725).
    /// Tunnels go: they only fit the mountain they were built in.
    /// </summary>
    public static HeightmapImportResult ApplyImported(World world, Grid<ushort> imported, GeneratorSettings? generator,
        PrefabLibrary library, EditSession session, List<PlacedBridge>? bridges = null, List<PlacedTunnel>? tunnels = null)
    {
        if (imported.Width != world.Size || imported.Height != world.Size)
            throw new ArgumentException("The heightmap must match the world size.", nameof(imported));

        var fullWorld = new GridRect(0, 0, world.Size, world.Size);
        int tunnelsDown = TunnelTakeDown.RemoveAll(world, tunnels, session);
        // Older bridges need the original records to find the ends of their ramps.
        if (bridges is { Count: > 0 })
            BridgeTool.RememberRampLengths(world, library, bridges, session);
        session.Touch(world.Height, fullWorld);
        imported.Data.CopyTo(world.Height.Data, 0);
        // Pin the records to the imported heights before taking towns down. A standing ramp takes over paint only.
        GroundRecord.ForgetPlacedHeights(world, generator, bridges, session, fullWorld);
        if (generator is not null)
        {
            GeneratorEditState.Touch(session, generator, trackCompletion: true);
            if (GeneratorPlan.IsComplete(generator, GeneratorStage.Features))
            {
                generator.Done.Remove(GeneratorStage.Features);
                generator.RanEmpty.Remove(GeneratorStage.Features);
            }
            GeneratorStages.ClearRoadPlan(generator, session);
            FeatureStage.Forget(world, generator.PlacedFeatures, session);
        }

        return UpdateTownsAndSpawns(world, generator, library, session, bridges) with { TunnelsTakenDown = tunnelsDown };
    }

    private static HeightmapImportResult UpdateTownsAndSpawns(World world, GeneratorSettings? generator,
        PrefabLibrary library, EditSession session, List<PlacedBridge>? bridges)
    {
        int towns = 0, spawns = 0, groups = 0;
        if (generator is not null)
        {
            if (generator.Sites.Any(s => s.Built))
            {
                session.TouchList(generator.Sites, s => s.Clone(), GridRect.Empty);
                towns = TownSiteStage.TakeDown(world, library, generator.Sites.AsEnumerable().Reverse(), area: null, session,
                    leaving: null, standing: bridges, imported: true);
            }
            groups = TownOutput.ForgetGroups(world, library, generator, session);
            generator.Done.Remove(GeneratorStage.TownSites);
            generator.RanEmpty.Remove(GeneratorStage.TownSites);

            spawns = SpawnStage.TakeDown(world, generator.PlacedSpawns, session);
            generator.Done.Remove(GeneratorStage.Spawns);
            generator.RanEmpty.Remove(GeneratorStage.Spawns);
        }

        if (world.Spawns.Count > 0)
        {
            session.TouchList(world.Spawns, s => s.Clone(), GridRect.Empty);
            foreach (var spawn in world.Spawns)
            {
                int x = world.WorldToGrid((int)MathF.Floor(spawn.X));
                int z = world.WorldToGrid((int)MathF.Floor(spawn.Z));
                spawn.Y = SpawnHelper.StandingHeight(world, x, z);
            }
        }

        return new(towns, spawns, groups);
    }
}
