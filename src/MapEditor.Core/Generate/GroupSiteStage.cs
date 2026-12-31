using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Localization;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

/// <summary>
/// Finds sites for the POI groups of the Town sites stage. It tests every place on a 25 m lattice, in all four turns,
/// against sums over the map, and measures only the flattest places metre by metre.
/// </summary>
public static class GroupSiteStage
{
    /// <summary>A site that needs a deeper cut or fill than this, in metres, is not used.</summary>
    public const int MaxCutOrFill = 30;

    private const int Step = 25;

    /// <summary>Sites this close in roughness, in metres, count as equally flat, so another seed can pick another one.</summary>
    private const float SameFlatness = 0.5f;

    /// <summary>How far the median of the 25 m averages can be from the site's true median, in metres.</summary>
    private const int EstimateError = 2;
    private const int MostMeasured = 200;

    /// <summary>
    /// With towns allowed over borders, the share of the site a group's home biome can lack.
    /// </summary>
    private const double MostOutside = 0.5;

    public sealed record Result(List<GroupSite> Sites, List<string> Notes);

    /// <summary>The free 150 m cells towns and other groups leave round a group with these rules.</summary>
    internal static int GapCells(PoiGroupRules? rules) =>
        Math.Max(1, (int)Math.Ceiling((rules?.Distance ?? 0) / (double)TownSiteStage.Cell));

    /// <summary>
    /// Plans a site for each requested group that isn't in the world yet, without changing the world.
    /// <paramref name="towns"/> are the towns that stay, <paramref name="bridges"/> the Bridge tool's bridges.
    /// Features placed by hand stay free too: a group on their cells would take them out.
    /// </summary>
    public static Result Plan(World world, GeneratorData data, TownSiteOptions options, TerrainType[]? terrainPlan,
        IEnumerable<TownSite> towns, IReadOnlyList<PlacedBridge>? bridges = null, IReadOnlyList<HighwayRoad>? roads = null,
        IEnumerable<Feature>? features = null, CancellationToken cancel = default, IReadOnlyList<PlacedTunnel>? tunnels = null) =>
        Plan(world, data, options, terrainPlan, towns, bridges, roads, features?.Where(f => f.Drawn && f.ByHand), tunnels, null, cancel);

    internal static Result Plan(World world, GeneratorData data, TownSiteOptions options, TerrainType[]? terrainPlan,
        IEnumerable<TownSite> towns, IReadOnlyList<PlacedBridge>? bridges, IReadOnlyList<HighwayRoad>? roads,
        IEnumerable<Feature>? features, IReadOnlyList<PlacedTunnel>? tunnels, KeptRegion? kept, CancellationToken cancel)
    {
        var sites = new List<GroupSite>();
        var notes = new List<string>();
        var requests = options.Groups.Where(r => r.Count > 0).ToList();
        if (requests.Count == 0) return new(sites, notes);

        var wanted = new List<(PoiGroupRequest Request, PoiGroup Group, int Index)>();
        var found = PoiGroupRequest.FindAll(requests, [.. data.Groups.Select(g => g.File.Key)]);
        for (int i = 0; i < requests.Count; i++)
            if (found[i] < 0) notes.Add(GenerateSettingsText.GroupNotInstalled(requests[i].Name));
            else if (data.Groups[found[i]].Width == 0) notes.Add(GenerateSettingsText.GroupPiecesMissing(requests[i].Name));
            else wanted.Add((requests[i], data.Groups[found[i]], i));
        if (wanted.Count == 0) return new(sites, notes);

        var field = new Field(world, terrainPlan, cancel);
        var owners = new BridgeOwners(bridges ?? [], roads);
        var placer = new PoiGroupPlacer(world, data.Prefabs, data.StoredPrefabs, owners) { Kept = kept };
        var obstacles = Obstacles.In(world, data, towns, bridges, owners, features, tunnels, kept);
        int margin = (int)(world.Size * Math.Clamp(options.EdgeMargin, 0, 0.5f));
        var standing = TownOutput.Groups(world);

        // The largest first: they have the fewest places to go.
        foreach (var (request, group, index) in wanted.OrderByDescending(w => (long)w.Group.Width * w.Group.Depth).ThenBy(w => w.Index))
        {
            cancel.ThrowIfCancellationRequested();
            int made = standing.Count(g => PoiGroupRequest.Find(g.Stage!.Key, data.Groups) == group);
            if (made >= request.Count) continue;
            var places = new Places(field, group, GroupBiomes.Of(group, data.Mixer), options.CrossBorders, world, data.Biomes, margin, cancel);
            string? problem = places.Problem;
            for (; made < request.Count && problem is null; made++)
            {
                var taken = obstacles.Mask(field.Width, group.File.Rules);
                (var site, problem) = places.Flattest(taken, placer, request, SeedHash.Mix(options.Seed, index, made, 805), cancel);
                if (site is null) break;
                sites.Add(site);
                obstacles.Add(site, group);
            }
            if (problem is not null) notes.Add(GenerateSettingsText.GroupShortfall(request.Name, request.Count - made, request.Count, problem));
        }
        return new(sites, notes);
    }

    /// <summary>
    /// Why a planned site can't be used on the world as it is now, or null. <paramref name="bridges"/> can be down for the
    /// stage, so the ground they need is checked here and not through the placer.
    /// </summary>
    internal static string? Problem(World world, PoiGroupPlacer placer, GroupSite site, PoiGroup group, GeneratorData data,
        bool crossBorders, IReadOnlyList<PlacedBridge>? bridges, IReadOnlyList<PlacedTunnel>? tunnels = null, KeptRegion? kept = null)
    {
        var plan = placer.Plan(group, site.X, site.Z, site.Turn);
        var shape = new PlacedGroupSites.Site(plan.Bounds, group.Layout(site.Turn).Runs);
        if (TunnelBuffer.Overlaps(tunnels, shape, PrefabPlacer.StreetTileBlend)) return LocalizedText.Shared.Get("Tunnel_NearGroupSite");
        if (NearKept(kept, shape.Areas)) return "a Keep area is now too close to its site.";
        if (plan.Blocked is not null) return "something is in the way on its site.";
        if (plan.Replaced.Count > 0) return "a prefab now stands on its site.";
        if (plan.WetPercent > 0) return "its site now has water.";
        if (bridges?.Any(b => shape.Overlaps(BridgeTool.KeepClearArea(b, world.Size))) == true) return "a bridge is now too close to its site.";
        if (shape.Areas.Any(r => TownCells.HasRadiation(world, r))) return "its site now has radiation.";
        if (!InBiome(world, shape.Areas, GroupBiomes.Of(group, data.Mixer), data.Biomes, crossBorders)) return "its site is not in the right biome now.";
        return TooSteep(plan) ? $"its site now needs more than {MaxCutOrFill} m of cut or fill." : null;
    }

    /// <summary>Whether a group on these areas, with its blend, comes near the Keep areas or the tails of the roads cut there.</summary>
    internal static bool NearKept(KeptRegion? kept, IEnumerable<GridRect> areas) =>
        kept is not null && areas.Any(r => kept.Overlaps(TunnelBuffer.Expand(r, StandingGround.TailLength + PrefabPlacer.StreetTileBlend)));

    /// <summary>Whether the site is in the group's biomes, metre by metre; over a border, enough of it.</summary>
    private static bool InBiome(World world, IEnumerable<GridRect> areas, GroupBiomes home, BiomeTable biomes, bool crossBorders)
    {
        if (home.Tags is null || world.Biomes is not { } layer) return true;
        var allowed = AllowedBiomes(layer, home, biomes);
        int scale = Math.Max(1, world.Size / layer.Indices.Width);
        long all = 0, outside = 0;
        foreach (var r in areas)
            for (int z = r.Z0; z < r.Z1; z++)
                for (int x = r.X0; x < r.X1; x++, all++)
                    if (!IsAllowed(layer, allowed, x / scale, z / scale)) outside++;
        return outside <= (crossBorders && home.IsHome ? all * MostOutside : 0);
    }

    /// <summary>For each colour of the biome map, whether the group can stand in its biome.</summary>
    private static bool[] AllowedBiomes(IndexedLayer layer, GroupBiomes home, BiomeTable biomes) => [.. layer.Palette.Select(colour =>
        home.Allows(biomes.FindByColor(colour) is { } def ? TownGenerator.BiomeTag(def.Name) : null))];

    /// <summary>Whether every biome under the area is allowed.</summary>
    private static bool OnlyIn(IndexedLayer layer, bool[] allowed, int scale, GridRect area)
    {
        for (int z = area.Z0 / scale; z <= (area.Z1 - 1) / scale; z++)
            for (int x = area.X0 / scale; x <= (area.X1 - 1) / scale; x++)
                if (!IsAllowed(layer, allowed, x, z)) return false;
        return true;
    }

    private static bool IsAllowed(IndexedLayer layer, bool[] allowed, int x, int z) =>
        !layer.Indices.Contains(x, z) || layer.Indices[x, z] is var index && index < allowed.Length && allowed[index];

    private static bool TooSteep(PoiGroupPlan plan) => plan.DeepestCut > MaxCutOrFill || plan.HighestFill > MaxCutOrFill;

    /// <summary>The group's pieces as they will stand on the site, for the trader caps and the towns' POI spacing.</summary>
    internal static IEnumerable<PrefabInstance> Members(World world, GroupSite site, PoiGroup group) =>
        group.Layout(site.Turn).Members.Select(m => new PrefabInstance
        {
            Name = m.Info.Name,
            Position = new Int3(world.GridToWorld(site.X - group.Size(site.Turn).Width / 2 + m.Bounds.X0), m.Piece.Position.Y,
                world.GridToWorld(site.Z - group.Size(site.Turn).Depth / 2 + m.Bounds.Z0)),
            Rotation = m.Rotation,
        });

    /// <summary>The areas of the group's real site, or its box when the group isn't installed.</summary>
    internal static IEnumerable<GridRect> Areas(GroupSite site, PoiGroup? group)
    {
        if (group is null || group.Width == 0) return [site.Bounds];
        var (width, depth) = group.Size(site.Turn);
        int left = site.X - width / 2, bottom = site.Z - depth / 2;
        return group.Layout(site.Turn).Runs.Select(r => new GridRect(r.X0 + left, r.Z + bottom, r.X1 + left, r.Z + bottom + 1));
    }

    /// <summary>What is on the map and must stay free of groups.</summary>
    private sealed class Obstacles
    {
        /// <summary>Prefabs and bridges, kept clear by a distance in metres.</summary>
        private readonly List<GridRect> _loose = [];

        /// <summary>The 150 m cells of towns and groups, with the free cells their own rules ask for.</summary>
        private readonly List<(HashSet<(int Cx, int Cz)> Cells, int Gap)> _cells = [];

        internal static Obstacles In(World world, GeneratorData data, IEnumerable<TownSite> towns, IReadOnlyList<PlacedBridge>? bridges, BridgeOwners owners,
            IEnumerable<Feature>? features, IReadOnlyList<PlacedTunnel>? tunnels, KeptRegion? kept)
        {
            var result = new Obstacles();
            var tiles = new List<GridRect>();
            foreach (var p in world.Prefabs)
            {
                if (p.Group is not null) continue;
                var r = PlacedGroupSites.Footprint(world, p, data.Prefabs).Clamp(world.Size, world.Size);
                if (r.IsEmpty) continue;
                bool tile = data.Prefabs.Find(p.Name)?.IsStreetTile ?? p.Name.StartsWith("rwg_tile_", StringComparison.OrdinalIgnoreCase);
                (tile ? tiles : result._loose).Add(r);
            }
            result._cells.Add((TownCells.Touched(tiles), 1));
            result._cells.Add((towns.SelectMany(t => t.AllCells).ToHashSet(), 1));
            result._cells.Add((TownCells.Touched(PlacedGroupSites.Read(world, data.Prefabs).Areas), 1));
            // A bridge can come back with another ramp, so the longest one stays free too.
            result._loose.AddRange((bridges ?? []).Select(b => BridgeTool.KeepClearArea(b, world.Size)));
            result._loose.AddRange(owners.Areas(world, data.Prefabs));
            result._loose.AddRange(TunnelBuffer.AreasOf(tunnels));
            // With the tails of the roads that are cut at the edge.
            if (kept is not null)
                result._loose.AddRange(kept.Squares(new GridRect(0, 0, world.Size, world.Size)).Select(r => TunnelBuffer.Expand(r, StandingGround.TailLength)));
            result._loose.AddRange((features ?? []).SelectMany(f => f.Cells)
                .Select(c => new GridRect(c[0], c[1], c[0] + 1, c[1] + 1).Scale(TownSiteStage.Cell)));
            return result;
        }

        internal void Add(GroupSite site, PoiGroup group) =>
            _cells.Add((TownCells.Touched(Areas(site, group)), GapCells(group.File.Rules)));

        /// <summary>The 25 m cells a group with these rules can't use.</summary>
        internal byte[] Mask(int width, PoiGroupRules? rules)
        {
            var mask = new byte[width * width];
            // The band round the site is levelled as well, so it never reaches a prefab.
            int clear = Math.Max(rules?.Distance ?? 0, PrefabPlacer.StreetTileBlend);
            foreach (var r in _loose) Fill(r.X0 - clear, r.Z0 - clear, r.X1 + clear, r.Z1 + clear);
            foreach (var (cells, gap) in _cells)
            {
                int free = Math.Max(gap, GapCells(rules));
                foreach (var (cx, cz) in cells)
                    Fill((cx - free) * TownSiteStage.Cell, (cz - free) * TownSiteStage.Cell,
                        (cx + free + 1) * TownSiteStage.Cell, (cz + free + 1) * TownSiteStage.Cell);
            }
            return mask;

            void Fill(int x0, int z0, int x1, int z1)
            {
                int left = Math.Max(0, x0 / Step), right = Math.Min(width, (x1 + Step - 1) / Step);
                if (left >= right) return;
                for (int z = Math.Max(0, z0 / Step); z < Math.Min(width, (z1 + Step - 1) / Step); z++)
                    mask.AsSpan(z * width + left, right - left).Fill(1);
            }
        }
    }

    /// <summary>The ground in 25 m cells: average, lowest and highest height, and the cells no group can stand on.</summary>
    private sealed class Field
    {
        internal int Width { get; }
        internal float[] Mean { get; }
        internal float[] Low { get; }
        internal float[] High { get; }
        internal byte[] Unusable { get; }
        internal double[] Sum { get; }
        internal double[] Squares { get; }

        internal Field(World world, TerrainType[]? terrainPlan, CancellationToken cancel)
        {
            int width = Width = world.Size / Step, tiles = world.Size / TerrainStage.TileSize;
            if (terrainPlan is not null && terrainPlan.Length != tiles * tiles) terrainPlan = null;
            Mean = new float[width * width];
            Low = new float[Mean.Length];
            High = new float[Mean.Length];
            Unusable = new byte[Mean.Length];
            var squares = new double[Mean.Length];
            Parallel.For(0, width, new ParallelOptions { CancellationToken = cancel }, cz =>
            {
                for (int cx = 0; cx < width; cx++)
                {
                    int i = cz * width + cx;
                    int x0 = cx * Step, z0 = cz * Step;
                    int low = ushort.MaxValue, high = 0;
                    long sum = 0;
                    double square = 0;
                    bool wet = false;
                    for (int z = z0; z < z0 + Step; z++)
                    {
                        var heights = world.Height.Row(z).Slice(x0, Step);
                        foreach (ushort h in heights)
                        {
                            low = Math.Min(low, h);
                            high = Math.Max(high, h);
                            sum += h;
                            square += (double)h * h;
                        }
                        if (wet || world.Water is not { } water) continue;
                        var levels = water.Row(z).Slice(x0, Step);
                        for (int x = 0; x < Step && !wet; x++) wet = levels[x] > 0 && WetGround.IsWet(heights[x], levels[x]);
                    }
                    const double unit = 257;
                    Mean[i] = (float)(sum / unit / (Step * Step));
                    squares[i] = square / (unit * unit) / (Step * Step);
                    Low[i] = (float)(low / unit);
                    High[i] = (float)(high / unit);
                    if (wet || TownCells.HasRadiation(world, new(x0, z0, x0 + Step, z0 + Step)) || Mountain(x0, z0)) Unusable[i] = 1;
                }
            });
            Sum = Prefix(width, i => Mean[i]);
            Squares = Prefix(width, i => squares[i]);

            // As for towns: the terrain stage's mountain tiles, or a slope test of the 150 m cell where there is no plan.
            bool Mountain(int x0, int z0)
            {
                if (terrainPlan is null)
                {
                    int half = TownSiteStage.Cell / 2;
                    return TownCells.Steep(world, Math.Min(x0 / TownSiteStage.Cell * TownSiteStage.Cell + half, world.Size - 1),
                        Math.Min(z0 / TownSiteStage.Cell * TownSiteStage.Cell + half, world.Size - 1));
                }
                for (int tz = z0 / TerrainStage.TileSize; tz <= (z0 + Step - 1) / TerrainStage.TileSize; tz++)
                    for (int tx = x0 / TerrainStage.TileSize; tx <= (x0 + Step - 1) / TerrainStage.TileSize; tx++)
                        if (tx < tiles && tz < tiles && terrainPlan[tz * tiles + tx] == TerrainType.Mountains) return true;
                return false;
            }
        }
    }

    /// <summary>Sums from the south-west corner, one row and column larger than the field.</summary>
    private static double[] Prefix(int width, Func<int, double> value)
    {
        int stride = width + 1;
        var sums = new double[stride * stride];
        for (int z = 0; z < width; z++)
        {
            double row = 0;
            for (int x = 0; x < width; x++)
            {
                row += value(z * width + x);
                sums[(z + 1) * stride + x + 1] = sums[z * stride + x + 1] + row;
            }
        }
        return sums;
    }

    private static double Total(double[] sums, int stride, List<GridRect> shape, int x, int z)
    {
        double total = 0;
        foreach (var r in shape)
            total += sums[(z + r.Z1) * stride + x + r.X1] - sums[(z + r.Z0) * stride + x + r.X1]
                - sums[(z + r.Z1) * stride + x + r.X0] + sums[(z + r.Z0) * stride + x + r.X0];
        return total;
    }

    /// <summary>One turn of a group on the lattice: all cells it reaches into, and the cells it covers whole.</summary>
    private sealed class Shape
    {
        internal List<GridRect> Outer { get; }
        internal List<GridRect> Inner { get; }
        internal int InnerCells { get; }
        internal int OuterCells { get; }

        internal Shape(PoiGroupLayout layout)
        {
            int width = (layout.Width + Step - 1) / Step, depth = (layout.Depth + Step - 1) / Step;
            var covered = new int[width * depth];
            foreach (var run in layout.Runs)
                for (int x = run.X0 / Step; x <= (run.X1 - 1) / Step; x++)
                    covered[run.Z / Step * width + x] += Math.Min(run.X1, (x + 1) * Step) - Math.Max(run.X0, x * Step);
            Outer = Rectangles(width, depth, i => covered[i] > 0);
            Inner = Rectangles(width, depth, i => covered[i] == Step * Step);
            if (Inner.Count == 0) Inner = Outer;
            OuterCells = Outer.Sum(r => (r.X1 - r.X0) * (r.Z1 - r.Z0));
            InnerCells = Inner.Sum(r => (r.X1 - r.X0) * (r.Z1 - r.Z0));
        }

        private static List<GridRect> Rectangles(int width, int depth, Func<int, bool> has) => PoiGroupLayout.Merge(
            PoiGroup.ReadRuns([.. Enumerable.Range(0, width * depth).Select(i => has(i) ? (byte)1 : (byte)0)], width, depth));
    }

    /// <summary>All places for one group on usable ground, with how rough each is.</summary>
    private sealed class Places
    {
        private readonly record struct Place(int Turn, int X, int Z, float Roughness, float Low, float High, bool Crosses);

        private readonly Field _field;
        private readonly PoiGroup _group;
        private readonly string _full;
        private readonly Func<GroupSite, bool> _inBiome;
        private readonly Shape[] _shapes;
        private readonly List<Place> _places = [];

        /// <summary>Why there is no place even on an empty map, or null.</summary>
        internal string? Problem { get; }

        internal Places(Field field, PoiGroup group, GroupBiomes home, bool crossBorders, World world, BiomeTable biomes, int margin, CancellationToken cancel)
        {
            _field = field;
            _group = group;
            _full = GenerateSettingsText.NoFreeSite(home, canCross: home.IsHome && !crossBorders);
            _inBiome = site => InBiome(world, Areas(site, group), home, biomes, crossBorders);
            _shapes = [.. Enumerable.Range(0, 4).Select(turn => new Shape(group.Layout(turn)))];
            var sums = Prefix(field.Width, i => field.Unusable[i]);
            var outside = home.Tags is not null && world.Biomes is { } layer ? Outside(field, home, world, layer, biomes) : null;
            var outsideSums = outside is null ? null : Prefix(field.Width, i => outside[i]);
            double mostOutside = crossBorders && home.IsHome ? MostOutside : 0;
            var found = new List<Place>[4];
            bool fits = false;
            var extremes = new Dictionary<(int, int), (float[] Low, float[] High)>();
            foreach (var (w, d) in _shapes.SelectMany(s => s.Inner).Select(r => (r.X1 - r.X0, r.Z1 - r.Z0)).Distinct())
                extremes[(w, d)] = ([], []);
            Parallel.ForEach(extremes.Keys.ToArray(), new ParallelOptions { CancellationToken = cancel }, size =>
            {
                var low = Slide(field.Low, field.Width, size.Item1, size.Item2, MathF.Min);
                var high = Slide(field.High, field.Width, size.Item1, size.Item2, MathF.Max);
                lock (found) extremes[size] = (low, high);
            });
            Parallel.For(0, 4, new ParallelOptions { CancellationToken = cancel }, turn =>
            {
                var list = found[turn] = [];
                var (width, depth) = group.Size(turn);
                var shape = _shapes[turn];
                int stride = field.Width + 1, first = (margin + Step - 1) / Step;
                int far = Math.Min(world.Size - margin, field.Width * Step);
                int lastX = Last(far - width, (width + Step - 1) / Step), lastZ = Last(far - depth, (depth + Step - 1) / Step);
                if (first <= lastX && first <= lastZ) Volatile.Write(ref fits, true);
                for (int z = first; z <= lastZ; z++)
                {
                    cancel.ThrowIfCancellationRequested();
                    for (int x = first; x <= lastX; x++)
                    {
                        if (Total(sums, stride, shape.Outer, x, z) > 0.5) continue;
                        double strange = outsideSums is null ? 0 : Total(outsideSums, stride, shape.Outer, x, z);
                        if (strange > shape.OuterCells * mostOutside + 0.5) continue;
                        double mean = Total(field.Sum, stride, shape.Inner, x, z) / shape.InnerCells;
                        double square = Total(field.Squares, stride, shape.Inner, x, z) / shape.InnerCells;
                        float low = float.MaxValue, high = 0;
                        foreach (var r in shape.Inner)
                        {
                            var (lows, highs) = extremes[(r.X1 - r.X0, r.Z1 - r.Z0)];
                            int i = (z + r.Z0) * field.Width + x + r.X0;
                            low = Math.Min(low, lows[i]);
                            high = Math.Max(high, highs[i]);
                        }
                        list.Add(new(turn, x, z, (float)Math.Sqrt(Math.Max(0, square - mean * mean)), low, high, strange > 0.5));
                    }
                }

                // Every 25 m cell the site reaches into must be on the field.
                int Last(int metres, int cells) => metres < 0 ? -1 : Math.Min(metres / Step, field.Width - cells);
            });
            foreach (var list in found) _places.AddRange(list);
            if (_places.Count > 0) return;
            Problem = !fits ? "it is too big for the map inside the edge margin."
                : outside is not null
                    ? GenerateSettingsText.NoLandInBiomes(home.Tags!, canCross: home.IsHome && !crossBorders)
                    : "no land without water, mountains and radiation is big enough.";
        }

        /// <summary>The 25 m cells with a biome the group can't stand in.</summary>
        private static byte[] Outside(Field field, GroupBiomes home, World world, IndexedLayer layer, BiomeTable biomes)
        {
            int scale = Math.Max(1, world.Size / layer.Indices.Width);
            var allowed = AllowedBiomes(layer, home, biomes);
            var outside = new byte[field.Unusable.Length];
            for (int cz = 0; cz < field.Width; cz++)
                for (int cx = 0; cx < field.Width; cx++)
                    if (!OnlyIn(layer, allowed, scale, new GridRect(cx, cz, cx + 1, cz + 1).Scale(Step))) outside[cz * field.Width + cx] = 1;
            return outside;
        }

        /// <summary>The lowest or highest value in the box that starts at each cell.</summary>
        private static float[] Slide(float[] values, int width, int boxWidth, int boxDepth, Func<float, float, float> pick)
        {
            var rows = new float[values.Length];
            var result = new float[values.Length];
            var line = new float[width];
            var reached = new float[width];
            for (int z = 0; z < width; z++)
            {
                Array.Copy(values, z * width, line, 0, width);
                Along(line, boxWidth);
                Array.Copy(reached, 0, rows, z * width, width);
            }
            for (int x = 0; x < width; x++)
            {
                for (int z = 0; z < width; z++) line[z] = rows[z * width + x];
                Along(line, boxDepth);
                for (int z = 0; z < width; z++) result[z * width + x] = reached[z];
            }
            return result;

            // Runs from both ends of blocks as long as the box: any box is the end of one block and the start of the next.
            void Along(float[] line, int box)
            {
                var toEnd = (float[])line.Clone();
                var fromStart = (float[])line.Clone();
                for (int i = 1; i < width; i++)
                    if (i % box != 0) fromStart[i] = pick(fromStart[i - 1], line[i]);
                for (int i = width - 2; i >= 0; i--)
                    if ((i + 1) % box != 0) toEnd[i] = pick(toEnd[i + 1], line[i]);
                for (int i = 0; i < width; i++) reached[i] = pick(toEnd[i], fromStart[Math.Min(width - 1, i + box - 1)]);
            }
        }

        /// <summary>The flattest place clear of <paramref name="taken"/>, or why there is none.</summary>
        internal (GroupSite? Site, string? Problem) Flattest(byte[] taken, PoiGroupPlacer placer, PoiGroupRequest request, int seed,
            CancellationToken cancel)
        {
            var sums = Prefix(_field.Width, i => taken[i]);
            var free = _places.AsParallel().AsOrdered().WithCancellation(cancel)
                .Where(p => Total(sums, _field.Width + 1, _shapes[p.Turn].Outer, p.X, p.Z) < 0.5).ToArray();
            if (free.Length == 0) return (null, _full);

            // Land too low for the group's deepest piece must not use up the measured places.
            long lowest = _group.Layout(0).Members.Min(m => (long)m.Piece.Position.Y);
            long need = PoiGroupPlacer.LowestPiece + _group.Ground - lowest;
            int all = free.Length;
            free = [.. free.Where(p => Math.Round(p.High) >= need)];
            if (free.Length == 0) return (null, Reason(PoiGroupPlacer.TooLow));

            // The level lies between the lowest and highest ground, so half the difference is always cut or filled.
            var order = free.Where(p => p.High - p.Low <= 2 * MaxCutOrFill + 1)
                .Select(p => (Place: p, Class: (int)(p.Roughness / SameFlatness), Turn: SeedHash.Mix(seed, p.Turn, p.X, p.Z)))
                .OrderBy(p => p.Class).ThenBy(p => p.Turn).ThenBy(p => p.Place.Z).ThenBy(p => p.Place.X).ThenBy(p => p.Place.Turn)
                .Select(p => p.Place).ToArray();
            int measured = 0;
            bool gaveUp = false;
            bool steep = order.Length < free.Length;
            bool crossing = false, strange = false;
            string? height = free.Length < all ? PoiGroupPlacer.TooLow : null;
            // A site across a border only when no whole one is level enough. Each kind has its own number of places to measure.
            foreach (var batch in order.Where(p => !p.Crosses).Chunk(256).Concat(order.Where(p => p.Crosses).Chunk(256)))
            {
                if (batch[0].Crosses && !crossing)
                {
                    crossing = true;
                    measured = 0;
                }
                if (measured >= MostMeasured) continue;
                cancel.ThrowIfCancellationRequested();
                bool[] usable = new bool[batch.Length], low = new bool[batch.Length];
                Parallel.For(0, batch.Length, i => usable[i] = MaybeLevel(batch[i], need, out low[i]));
                for (int i = 0; i < batch.Length && measured < MostMeasured; i++)
                {
                    if (!usable[i])
                    {
                        if (low[i]) height = PoiGroupPlacer.TooLow;
                        else steep = true;
                        continue;
                    }
                    cancel.ThrowIfCancellationRequested();
                    var p = batch[i];
                    var (width, depth) = _group.Size(p.Turn);
                    int x = p.X * Step + width / 2, z = p.Z * Step + depth / 2;
                    var plan = placer.Plan(_group, x, z, p.Turn);
                    measured++;
                    if (plan.Blocked is null && plan.Replaced.Count == 0 && plan.WetPercent == 0 && !TooSteep(plan))
                    {
                        var site = new GroupSite(request.Key, request.Name, x, z, p.Turn, width, depth);
                        // The search counts whole 25 m cells, so a site across a border can lack a little too much.
                        if (!p.Crosses || _inBiome(site)) return (site, null);
                        strange = true;
                        continue;
                    }
                    if (plan.Blocked is { } blocked) height = blocked;
                    else steep = true;
                }
                gaveUp |= measured >= MostMeasured;
            }
            if (strange && !steep && height is null) return (null, _full);
            // Only the height of the group's lowest or highest piece can block a free site.
            if (!steep && height is not null) return (null, Reason(height));
            return (null, $"{(!gaveUp ? "every free site needs" : "the flattest free sites need")} more than {MaxCutOrFill} m of cut or fill.");
        }

        private static string Reason(string sentence) => char.ToLowerInvariant(sentence[0]) + sentence[1..];

        /// <summary>Whether the site can be level enough, and as high as <paramref name="need"/>, by its 25 m averages.</summary>
        private bool MaybeLevel(Place p, long need, out bool tooLow)
        {
            tooLow = false;
            if (p.High - p.Low <= MaxCutOrFill && p.Low >= need) return true;
            var heights = new float[_shapes[p.Turn].InnerCells];
            int n = 0;
            foreach (var r in _shapes[p.Turn].Inner)
                for (int z = r.Z0; z < r.Z1; z++, n += r.X1 - r.X0)
                    Array.Copy(_field.Mean, (p.Z + z) * _field.Width + p.X + r.X0, heights, n, r.X1 - r.X0);
            Array.Sort(heights);
            float level = heights[heights.Length / 2];
            tooLow = level + EstimateError < need;
            return !tooLow && Math.Max(p.High - level, level - p.Low) <= MaxCutOrFill + EstimateError;
        }
    }
}
