using MapEditor.Core.GameLink;

namespace GnosticGameLink;

/// <summary>
/// Makes the trees, rocks and other decorations of rebuilt chunks again from the current world files, the way the game
/// does for a new save. The decorations of the other chunks stay as they are.
/// </summary>
internal static class GameLinkDecorations
{
    /// <summary>
    /// Has the game decorate each decoration block that holds one of <paramref name="chunks"/> again, with the block's
    /// own seed, and replaces the decorations in <paramref name="chunks"/> with the new ones. Call it before the chunks
    /// are generated again, as chunk generation places the decorations in the chunk. The new decorations and the new
    /// occupied map are made apart from the game's own; the game gets them in one step at the end. If that cannot be
    /// done, the old decorations stay and the game log gives the cause.
    /// </summary>
    public static void Rebuild(World world, IEnumerable<(int X, int Z)> chunks, HashSetLong keys)
    {
        var decorations = DecoManager.Instance;
        List<(DecoChunk Chunk, Dictionary<long, List<DecoObject>> Lists)> changed;
        DecoOccupiedMap map;
        int removed = 0, added = 0;
        try
        {
            string? problem = Problem(decorations);
            if (problem != null)
            {
                Log.Warning($"[Gnostic Game Link] The rebuild keeps the old trees and rocks: {problem}.");
                return;
            }

            // A block that the game has not decorated gets the decorations of the new world files when it is.
            var blocks = GameLinkRebuildArea.DecorationBlocks(chunks)
                .Select(block => decorations.decoChunks.TryGetValue(DecoChunk.MakeKey16(block.X, block.Z), out var chunk) ? chunk : null)
                .OfType<DecoChunk>()
                .Where(IsDecorated)
                .ToArray();
            if (blocks.Length == 0) return;
            var selected = new HashSet<DecoChunk>(blocks);

            // A second decoration manager with its own occupied map, so that the game's decoration method changes
            // nothing that the game's threads read.
            var builder = new DecoManager
            {
                world = world,
                worldWidth = decorations.worldWidth,
                worldHeight = decorations.worldHeight,
                worldWidthHalf = decorations.worldWidthHalf,
                worldHeightHalf = decorations.worldHeightHalf,
                chunkProvider = decorations.chunkProvider,
                terrainGenerator = decorations.terrainGenerator,
                resourceNoise = new PerlinNoise(world.Seed),
                occupiedMap = new DecoOccupiedMap(decorations.worldWidth, decorations.worldHeight),
            };

            // The occupied map that a load makes, without the decorations of the rebuilt chunks.
            Fill(decorations, builder.occupiedMap);
            Mark(builder, decorations, selected, keys, null);

            var made = new Dictionary<DecoChunk, List<KeyValuePair<long, List<DecoObject>>>>();
            foreach (var chunk in blocks)
            {
                var kept = new List<KeyValuePair<long, List<DecoObject>>>();
                made.Add(chunk, kept);
                var generated = new DecoChunk(chunk.decoChunkX, chunk.decoChunkZ, chunk.decoChunkX, chunk.decoChunkZ);
                var random = Utils.RandomFromSeedOnPos(chunk.decoChunkX, chunk.decoChunkZ, world.Seed);
                try
                {
                    builder.decorateChunkRandom(generated, random);
                }
                finally
                {
                    GameRandomManager.Instance.FreeGameRandom(random);
                }
                foreach (var pair in generated.decosPerSmallChunks)
                    if (keys.Contains(pair.Key))
                    {
                        kept.Add(pair);
                        added += pair.Value.Count;
                    }
            }

            // The run above also marked the decorations that it made outside the rebuilt chunks, which are not kept.
            Array.Clear(builder.occupiedMap.GetData(), 0, builder.occupiedMap.GetData().Length);
            Fill(decorations, builder.occupiedMap);
            Mark(builder, decorations, selected, keys, made.Values.SelectMany(lists => lists).Select(pair => pair.Value));
            map = builder.occupiedMap;

            // New lists for the selected blocks. The old lists are not changed, so a thread that reads them still
            // reads whole lists.
            changed = new List<(DecoChunk, Dictionary<long, List<DecoObject>>)>();
            foreach (var chunk in blocks)
                lock (chunk)
                {
                    var lists = new Dictionary<long, List<DecoObject>>(chunk.decosPerSmallChunks);
                    foreach (var pair in chunk.decosPerSmallChunks)
                        if (keys.Contains(pair.Key))
                        {
                            removed += pair.Value.Count;
                            lists.Remove(pair.Key);
                        }
                    foreach (var pair in made[chunk]) lists.Add(pair.Key, pair.Value);
                    changed.Add((chunk, lists));
                }

            // Stop the model update as the game does when it unloads the world, and remove the models of the blocks
            // that change, so it does not show a removed decoration. Unity destroys a root object only at the end of
            // the frame, so the next update makes a new one.
            if (decorations.updateCoroutine != null)
            {
                ThreadManager.StopCoroutine(decorations.updateCoroutine);
                decorations.updateCoroutine = null;
            }
            foreach (var chunk in decorations.decoChunks.Values)
            {
                if (chunk.models.Count == 0 && !selected.Contains(chunk)) continue;
                chunk.Destroy();
                chunk.models.Clear();
                chunk.rootObj = null;
            }
        }
        catch (Exception ex)
        {
            Log.Warning($"[Gnostic Game Link] The rebuild keeps the old trees and rocks: {ex.GetType().Name}: {ex.Message}");
            return;
        }

        // The game gets the new lists and map. A block that had saved decorations is decorated, so the game does not
        // decorate it a second time.
        foreach (var (chunk, lists) in changed)
            lock (chunk)
            {
                chunk.decosPerSmallChunks = lists;
                chunk.isDecorated = true;
            }
        decorations.occupiedMap = map;
        decorations.bDirty = true;
        Log.Out($"[Gnostic Game Link] The rebuild made the trees and rocks again in {changed.Count} decoration blocks: " +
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

    /// <summary>
    /// Whether the game decorated the block. The game marks only the blocks inside its own block range as decorated
    /// when it loads a save, but a block at the edge of a map whose size is not a multiple of 256 m can hold saved
    /// decorations too. Only the game's decoration makes generated decorations.
    /// </summary>
    private static bool IsDecorated(DecoChunk chunk)
    {
        lock (chunk)
            return chunk.isDecorated ||
                chunk.decosPerSmallChunks.Values.Any(list => list.Any(decoration => decoration.state != DecoState.Dynamic));
    }

    /// <summary>Fills an empty occupied map from the current world files, as the game does when it loads the world.</summary>
    private static void Fill(DecoManager decorations, DecoOccupiedMap map) =>
        ThreadManager.RunCoroutineSync(decorations.chunkProvider.FillOccupiedMap(decorations.worldWidth,
            decorations.worldHeight, map, decorations.overridePOIList));

    /// <summary>
    /// Marks the decorations of the whole map on <paramref name="builder"/>'s occupied map, as the game does when it
    /// loads them: all but those in the rebuilt chunks of the <paramref name="selected"/> blocks, then
    /// <paramref name="made"/>.
    /// </summary>
    private static void Mark(DecoManager builder, DecoManager decorations, HashSet<DecoChunk> selected, HashSetLong keys,
        IEnumerable<List<DecoObject>>? made)
    {
        foreach (var chunk in decorations.decoChunks.Values)
            lock (chunk)
                foreach (var pair in chunk.decosPerSmallChunks)
                    if (!selected.Contains(chunk) || !keys.Contains(pair.Key))
                        Mark(builder, pair.Value);
        if (made != null)
            foreach (var list in made)
                Mark(builder, list);
    }

    private static void Mark(DecoManager builder, List<DecoObject> list)
    {
        foreach (var decoration in list)
            if (decoration.state != DecoState.Dynamic && decoration.bv.Block is { } block)
                builder.TryAddToOccupiedMap(block, decoration.pos.x, decoration.pos.z, decoration.bv.rotation,
                    enableStopBigDecoCheck: false);
    }
}
