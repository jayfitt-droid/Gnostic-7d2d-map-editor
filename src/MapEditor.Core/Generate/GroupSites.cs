using System.Text.Json.Serialization;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

/// <summary>
/// How many of one POI group the Town sites stage places. The name and mod are kept so the row can still be shown when
/// the mod isn't installed.
/// </summary>
public sealed record PoiGroupRequest(string Key, string Name, string Mod, int Count)
{
    public const int MaxCount = 20;

    /// <summary>Fixes the list from a save: no blank or repeated groups, and counts in range.</summary>
    internal static List<PoiGroupRequest> Normalize(List<PoiGroupRequest>? requests)
    {
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return [.. (requests ?? []).Where(r => r is not null && !string.IsNullOrWhiteSpace(r.Key) && known.Add(r.Key)).Select(r => r with
        {
            Name = string.IsNullOrWhiteSpace(r.Name) ? NameFromKey(r.Key) : r.Name,
            Mod = r.Mod ?? "",
            Count = Math.Clamp(r.Count, 0, MaxCount),
        })];
    }

    internal static string FileName(string key) => key.Split('|', 2)[0];

    private static bool IsSavedKey(string key) => key.EndsWith("|" + SavedPoiGroups.Source, StringComparison.OrdinalIgnoreCase);

    internal static string NameFromKey(string key) => PoiGroupFile.NameOf(FileName(key), IsSavedKey(key));

    /// <summary>
    /// The installed group a saved key means, or -1. A mod can change its name in an update, so the file name alone
    /// is enough when only one group has it.
    /// </summary>
    public static int Find(string key, IReadOnlyList<string> installed)
    {
        for (int i = 0; i < installed.Count; i++)
            if (installed[i].Equals(key, StringComparison.OrdinalIgnoreCase)) return i;
        if (IsSavedKey(key)) return -1;
        string file = FileName(key);
        int found = -1;
        for (int i = 0; i < installed.Count; i++)
        {
            if (IsSavedKey(installed[i]) || !FileName(installed[i]).Equals(file, StringComparison.OrdinalIgnoreCase)) continue;
            if (found >= 0) return -1;
            found = i;
        }
        return found;
    }

    /// <summary>
    /// The installed group each request means, or -1. A group belongs to the request that names it exactly, so an older
    /// name of the same mod can't ask for it twice.
    /// </summary>
    public static int[] FindAll(IReadOnlyList<PoiGroupRequest> requests, IReadOnlyList<string> installed)
    {
        var found = requests.Select(r => Find(r.Key, installed)).ToArray();
        var order = Enumerable.Range(0, found.Length).Where(i => found[i] >= 0)
            .OrderByDescending(i => installed[found[i]].Equals(requests[i].Key, StringComparison.OrdinalIgnoreCase)).ToArray();
        var claimed = new HashSet<int>();
        foreach (int i in order)
            if (!claimed.Add(found[i])) found[i] = -1;
        return found;
    }

    /// <summary>
    /// The rows of the POI groups list: every installed group with its count (0 for off), then the saved groups that
    /// aren't installed. <c>Installed</c> is the index of the group, or -1.
    /// </summary>
    public static List<(PoiGroupRequest Request, int Installed)> Rows(IReadOnlyList<PoiGroupRequest> saved, IReadOnlyList<PoiGroupFile> installed)
    {
        var keys = installed.Select(f => f.Key).ToArray();
        var found = FindAll(saved, keys);
        var rows = new List<(PoiGroupRequest, int)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < installed.Count; i++)
        {
            if (!seen.Add(keys[i])) continue;
            int request = Array.IndexOf(found, i);
            rows.Add((new(keys[i], installed[i].Name, installed[i].Mod, request < 0 ? 0 : saved[request].Count), i));
        }
        rows.AddRange(saved.Where((r, i) => found[i] < 0 && r.Count > 0).Select(r => (r, -1)));
        return rows;
    }

    /// <summary>
    /// The saved groups after the user edits a row. A group that is off is not kept.
    /// </summary>
    public static List<PoiGroupRequest> Save(IEnumerable<PoiGroupRequest> rows) => [.. rows.Where(r => r.Count > 0)];

    public static PoiGroup? Find(string key, IReadOnlyList<PoiGroup> groups) =>
        Find(key, groups.Select(g => g.File.Key).ToArray()) is >= 0 and var i ? groups[i] : null;
}

/// <summary>
/// Where a planned POI group goes: the centre as <see cref="PoiGroupPlacer"/> takes it, its turn, and the size of its
/// turned box, so the site is known without the mod.
/// </summary>
public sealed record GroupSite(string Key, string Name, int X, int Z, int Turn, int Width, int Depth)
{
    [JsonIgnore] public GridRect Bounds => new(X - Width / 2, Z - Depth / 2, X - Width / 2 + Width, Z - Depth / 2 + Depth);

    internal static List<GroupSite> Normalize(List<GroupSite>? sites, int size) =>
        [.. (sites ?? []).Where(s => s is not null && !string.IsNullOrWhiteSpace(s.Key) && s.Width > 0 && s.Depth > 0
                && s.Width <= size && s.Depth <= size && (uint)s.X <= (uint)size && (uint)s.Z <= (uint)size
                && s.Bounds == s.Bounds.Clamp(size, size))
            .Select(s => s with { Turn = s.Turn & 3, Name = string.IsNullOrWhiteSpace(s.Name) ? PoiGroupRequest.NameFromKey(s.Key) : s.Name })];
}

/// <summary>What the Town sites stage has planned and built: towns and POI groups.</summary>
public static class TownOutput
{
    public static bool HasPlanned(GeneratorSettings settings) => settings.GroupSites.Count > 0 || settings.Sites.Any(s => !s.Built);

    public static bool HasBuilt(GeneratorSettings settings, World world) => settings.Sites.Any(s => s.Built) || HasGroups(world);

    public static bool HasGroups(World world) => world.Prefabs.Any(p => p.Group?.Stage is not null);

    /// <summary>The groups the stage placed that still belong to it, wherever they stand now.</summary>
    public static List<PlacedPoiGroup> Groups(World world) =>
        [.. world.Prefabs.Select(p => p.Group).OfType<PlacedPoiGroup>().Where(g => g.Stage is not null).Distinct()];

    /// <summary>The stage's groups whose site reaches into <paramref name="region"/>; all of them for null.</summary>
    public static List<PlacedPoiGroup> GroupsUnder(World world, PrefabLibrary library, GridRect? region)
    {
        if (region is not { } area) return Groups(world);
        return [.. world.Prefabs.Where(p => p.Group?.Stage is not null).GroupBy(p => p.Group!)
            .Where(g => PlacedGroupSites.For(world, library, g).Overlaps(area)).Select(g => g.Key)];
    }

    /// <summary>
    /// Takes the groups out as the user's own delete does: the old ground and water come back, and prefabs on their
    /// pieces go. Call it while the roads, POIs and bridges of the later stages still stand.
    /// </summary>
    internal static int TakeDownGroups(World world, PrefabLibrary library, IReadOnlyCollection<PlacedPoiGroup> groups, EditSession session,
        List<PlacedBridge>? bridges, GeneratorSettings settings, KeptRegion? region = null, List<PlacedTunnel>? tunnels = null)
    {
        if (groups.Count == 0) return 0;
        var leaving = groups.ToHashSet();
        new PrefabGroup(world, library, world.Prefabs.Where(p => p.Group is { } g && leaving.Contains(g)), [],
            bridges: new BridgeOwners(bridges ?? [], settings.PlacedRoads), wilderness: settings.PlacedWilderness, tunnels: tunnels).Delete(session, region);
        return leaving.Count;
    }

    /// <summary>
    /// Takes the stage's groups out after new ground was put under everything, so there is no old ground to put back.
    /// Their sites become planned sites again, as built towns' do.
    /// </summary>
    internal static int ForgetGroups(World world, PrefabLibrary library, GeneratorSettings settings, EditSession session)
    {
        var groups = world.Prefabs.Where(p => p.Group?.Stage is not null).GroupBy(p => p.Group!).ToList();
        if (groups.Count == 0) return 0;
        foreach (var group in groups)
        {
            var b = PlacedGroupSites.For(world, library, group).Bounds;
            int width = b.X1 - b.X0, depth = b.Z1 - b.Z0;
            settings.GroupSites.Add(new(group.Key.Stage!.Key, group.Key.Name, b.X0 + width / 2, b.Z0 + depth / 2,
                group.Key.Stage.Turn, width, depth));
        }
        var gone = groups.SelectMany(g => g).ToHashSet();
        gone.UnionWith(PlacedGroupSites.CaptureRiders(world, library, world.Prefabs, gone).Keys);
        session.TouchList(world.Prefabs, p => p.Clone(), new GridRect(0, 0, world.Size, world.Size));
        world.Prefabs.RemoveAll(gone.Contains);
        return groups.Count;
    }
}
