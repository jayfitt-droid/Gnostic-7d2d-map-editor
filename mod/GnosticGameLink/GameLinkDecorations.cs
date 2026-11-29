using MapEditor.Core.GameLink;
using Footprint = MapEditor.Core.GameLink.GameLinkRebuildArea.Footprint;

namespace GnosticGameLink;

/// <summary>
/// Makes the trees, rocks and other decorations of rebuilt chunks again from the current world files, as the game does
/// for a new save. The decorations of the other chunks stay as they are.
/// </summary>
internal static class GameLinkDecorations
{
    /// <summary>
    /// Removes the decorations in <paramref name="chunks"/> and has the game decorate each decoration block that holds
    /// them again, with the block's own seed. Only the new decorations in <paramref name="chunks"/> are kept. Call it
    /// before the chunks are generated again, as chunk generation places the decorations in the chunk.
    /// </summary>
    public static void Rebuild(World world, IEnumerable<(int X, int Z)> chunks, HashSetLong keys)
    {
        var decorations = DecoManager.Instance;
        string? problem = Problem(decorations);
        if (problem != null)
        {
            Log.Warning($"[Gnostic Game Link] The rebuild keeps the old trees and rocks: {problem}.");
            return;
        }

        // A block that the game has not decorated yet gets the decorations of the new world files when it is.
        var blocks = GameLinkRebuildArea.DecorationBlocks(chunks)
            .Where(block => Chunk(decorations, block) is { isDecorated: true })
            .ToList();
        if (blocks.Count == 0) return;

        // The occupied map cells that a decoration in these blocks can mark, and the blocks whose decorations can mark them.
        int reach = Reach();
        var bounds = new Footprint(-decorations.worldWidth / 2, -decorations.worldHeight / 2,
            decorations.worldWidth / 2, decorations.worldHeight / 2);
        var areas = blocks.Select(block => GameLinkRebuildArea.DecorationArea(block, reach, bounds)).ToArray();
        var near = GameLinkRebuildArea.DecorationBlocksNear(blocks, 2 * reach)
            .Select(block => Chunk(decorations, block))
            .OfType<DecoChunk>()
            .ToArray();

        // The occupied map of the current world files with no decorations, as the game makes it when the save loads.
        var empty = new DecoOccupiedMap(decorations.worldWidth, decorations.worldHeight);
        ThreadManager.RunCoroutineSync(decorations.chunkProvider.FillOccupiedMap(decorations.worldWidth,
            decorations.worldHeight, empty, decorations.overridePOIList));

        // Stop the model update as the game does when it unloads the world, so it does not show a removed decoration.
        if (decorations.updateCoroutine != null)
        {
            ThreadManager.StopCoroutine(decorations.updateCoroutine);
            decorations.updateCoroutine = null;
        }
        var changed = new HashSet<DecoChunk>(blocks.Select(block => Chunk(decorations, block)!));
        foreach (var chunk in decorations.decoChunks.Values)
        {
            if (chunk.models.Count == 0 && !changed.Contains(chunk)) continue;
            chunk.Destroy();
            chunk.models.Clear();
        }

        int removed = 0;
        foreach (var chunk in changed)
            lock (chunk)
                foreach (long key in chunk.decosPerSmallChunks.Keys.Where(keys.Contains).ToArray())
                {
                    removed += chunk.decosPerSmallChunks[key].Count;
                    chunk.decosPerSmallChunks.Remove(key);
                }
        Restore(decorations, empty.GetData(), areas, near);

        int added = 0;
        foreach (var block in blocks)
        {
            var chunk = Chunk(decorations, block)!;
            var generated = new DecoChunk(block.X, block.Z, block.X, block.Z);
            var random = Utils.RandomFromSeedOnPos(block.X, block.Z, world.Seed);
            decorations.decorateChunkRandom(generated, random);
            GameRandomManager.Instance.FreeGameRandom(random);
            lock (chunk)
                foreach (var pair in generated.decosPerSmallChunks)
                {
                    if (!keys.Contains(pair.Key)) continue;
                    foreach (var decoration in pair.Value) chunk.AddDecoObject(decoration);
                    added += pair.Value.Count;
                }
        }

        // The run above also marked the decorations that it made outside the rebuilt chunks, which are not kept.
        Restore(decorations, empty.GetData(), areas, near);
        decorations.bDirty = true;
        Log.Out($"[Gnostic Game Link] The rebuild made the trees and rocks again in {blocks.Count} decoration blocks: " +
            $"removed {removed}, added {added}.");
    }

    private static string? Problem(DecoManager decorations)
    {
        if (!decorations.IsEnabled) return "the world has no decorations";
        if (decorations.bFixedSize) return "the game does not decorate a world of a fixed size";
        if (decorations.occupiedMap == null) return "the game does not keep the decoration map in memory on this platform";
        if (decorations.chunkProvider?.GetBiomeProvider() == null || decorations.terrainGenerator == null)
            return "the game has no biomes or terrain to decorate";
        // The game adds the bluffs to the terrain heights each time it fills an occupied map.
        if (WorldBiomes.Instance.GetTotalBluffsCount() > 0) return "the biomes have bluffs";
        return null;
    }

    private static DecoChunk? Chunk(DecoManager decorations, (int X, int Z) block) =>
        decorations.decoChunks.TryGetValue(DecoChunk.MakeKey16(block.X, block.Z), out var chunk) ? chunk : null;

    /// <summary>The farthest that any decoration marks the occupied map from its position, in blocks.</summary>
    private static int Reach()
    {
        int reach = 1;
        foreach (var block in Block.list)
        {
            if (block == null || !block.IsDistantDecoration) continue;
            int size = block.isMultiBlock ? Math.Max(block.multiBlockPos.dim.x, block.multiBlockPos.dim.z) : 1;
            reach = Math.Max(reach, size + block.BigDecorationRadius);
        }
        return reach;
    }

    /// <summary>
    /// Sets <paramref name="areas"/> of the occupied map back to the map with no decorations, then marks the
    /// decorations of <paramref name="near"/> as the game does when it loads them.
    /// </summary>
    private static void Restore(DecoManager decorations, EnumDecoOccupied[] empty, Footprint[] areas, DecoChunk[] near)
    {
        var map = decorations.occupiedMap.GetData();
        int width = decorations.worldWidth, halfWidth = width / 2, halfHeight = decorations.worldHeight / 2;
        foreach (var area in areas)
            for (int z = area.MinZ; z < area.MaxZ; z++)
            {
                int offset = area.MinX + halfWidth + (z + halfHeight) * width;
                Array.Copy(empty, offset, map, offset, area.MaxX - area.MinX);
            }

        // Marking again a decoration that the areas do not hold changes nothing: the map has its marks since the load.
        foreach (var chunk in near)
            foreach (var list in chunk.decosPerSmallChunks.Values)
                foreach (var decoration in list)
                    if (decoration.state != DecoState.Dynamic && decoration.bv.Block is { } block)
                        decorations.TryAddToOccupiedMap(block, decoration.pos.x, decoration.pos.z, decoration.bv.rotation,
                            enableStopBigDecoCheck: false);
    }
}
