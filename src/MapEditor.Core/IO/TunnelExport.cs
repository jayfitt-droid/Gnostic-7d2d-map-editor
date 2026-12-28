using System.Xml;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.IO;

/// <summary>
/// The prefab files of a project's tunnels. The project keeps only the tunnels' records. The library gets the pieces from them,
/// and an export writes the files to LocalPrefabs, where the game looks for them.
/// </summary>
public static class TunnelExport
{
    /// <summary>
    /// Makes the pieces of <paramref name="tunnels"/> known to the library, with or without their files. Call it whenever the
    /// library or the list of tunnels can have changed. Only tunnels with a piece that isn't known yet take any work.
    /// </summary>
    /// <param name="readFolder">Also look for files of tunnel pieces in the world that belong to no record.</param>
    public static void AddPieces(PrefabLibrary library, World world, IReadOnlyList<PlacedTunnel> tunnels, bool readFolder = false)
    {
        if (ReferenceEquals(library, PrefabLibrary.Empty)) return;
        if (readFolder) library.ReadTunnelPieces(world.Prefabs.Select(p => p.Name));
        foreach (var tunnel in tunnels)
        {
            if (!HasUnknown(tunnel)) continue;
            library.ReadTunnelPieces(tunnel.Prefabs.Select(p => p.Name));
            if (!HasUnknown(tunnel)) continue;
            // Another version of the editor can have built the tunnel, with other names for the same boxes.
            var pieces = TunnelShape.Pieces(tunnel);
            var byName = pieces.DistinctBy(p => p.Name).ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
            var byCorner = pieces.ToDictionary(p => (world.GridToWorld(p.X), world.GridToWorld(p.Z)));
            library.AddTunnelPieces(tunnel.Prefabs.Where(p => TunnelPrefabs.IsPiece(p.Name))
                .Select(p => (p.Name, Piece: byName.GetValueOrDefault(p.Name) ?? byCorner.GetValueOrDefault((p.X, p.Z))))
                .Where(p => p.Piece is not null).Select(p => InfoOf(p.Piece!, p.Name, library.TunnelFolder ?? "")));
        }

        bool HasUnknown(PlacedTunnel tunnel) => tunnel.Prefabs.Any(p => library.Find(p.Name) is null);
    }

    /// <summary>What the library would read from the piece's file.</summary>
    private static PrefabInfo InfoOf(TunnelPiece piece, string name, string folder)
    {
        using var reader = XmlReader.Create(new MemoryStream(piece.File.Xml()));
        return PrefabLibrary.Read(reader, name, folder)!;
    }

    /// <summary>
    /// Replaces the pieces of tunnels that this version of the editor builds differently, as one edit. Returns how many tunnels
    /// got new pieces, or null if the edit failed. A piece that is gone from the world stays away.
    /// </summary>
    public static int? Renew(World world, List<PlacedTunnel> tunnels, EditRunner edits)
    {
        if (tunnels.Count == 0) return 0;
        var outdated = new List<(int Index, IReadOnlyList<TunnelPiece> Pieces)>();
        for (int i = 0; i < tunnels.Count; i++)
        {
            var pieces = TunnelShape.Pieces(tunnels[i]);
            if (!TunnelShape.IsCurrent(tunnels[i], pieces, world.Size) && PlacedPrefab.FindMatches(world.Prefabs, tunnels[i].Prefabs).Any())
                outdated.Add((i, pieces));
        }
        if (outdated.Count == 0) return 0;
        return edits.Run(world, "Update tunnels", session =>
        {
            session.TouchList(tunnels, t => t.Clone(), GridRect.Empty);
            foreach (var (index, pieces) in outdated) Replace(world, tunnels[index], pieces, session);
        }) ? outdated.Count : null;
    }

    private static void Replace(World world, PlacedTunnel tunnel, IReadOnlyList<TunnelPiece> pieces, EditSession session)
    {
        var standing = PlacedPrefab.FindMatches(world.Prefabs, tunnel.Prefabs).ToArray();
        var found = standing.Select(s => s.Record).ToHashSet();
        // Both versions cut the tunnel on the same grid.
        var gone = tunnel.Prefabs.Where(p => !found.Contains(p)).Select(p => Tile(p.X, p.Z)).ToHashSet();
        var made = TunnelTool.InstancesOf(world, pieces);
        var area = pieces.Aggregate(GridRect.Empty, (all, p) => all.Union(new(p.X, p.Z, p.X + p.File.Size.X, p.Z + p.File.Size.Z)));
        session.TouchList(world.Prefabs, p => p.Clone(), area.Clamp(world.Size, world.Size));
        var old = standing.Select(s => s.Prefab).ToHashSet();
        world.Prefabs.RemoveAll(old.Contains);
        world.Prefabs.AddRange(made.Where(p => !gone.Contains(Tile(p.Position.X, p.Position.Z))));
        tunnel.Prefabs = [.. made.Select(PlacedPrefab.Of)];

        (int X, int Z) Tile(int x, int z) => (world.WorldToGrid(x) >> 5, world.WorldToGrid(z) >> 5);
    }

    /// <summary>
    /// Writes the files of all <paramref name="tunnels"/> to the tunnel folder in <paramref name="localPrefabsDir"/>. Files with
    /// the right content stay, damaged ones are replaced, and none are deleted. Call it before the world folder is changed.
    /// </summary>
    public static void WriteFiles(IReadOnlyList<PlacedTunnel> tunnels, string localPrefabsDir)
    {
        if (tunnels.Count == 0) return;
        string folder = TunnelPrefabs.FolderIn(localPrefabsDir);
        try
        {
            TunnelShape.Write(tunnels.SelectMany(TunnelShape.Pieces), folder);
        }
        catch (Exception ex) when (FileErrors.IsWriteError(ex))
        {
            throw new IOException($"Couldn't write the tunnel files to '{folder}'. The world folder was not changed. {ex.Message}", ex);
        }
    }

    /// <summary>What to tell the user after an export of a world with tunnels, or null when it has none.</summary>
    public static string? ShareNote(IReadOnlyList<PlacedTunnel> tunnels, string localPrefabsDir) => tunnels.Count == 0 ? null
        : $"The tunnel files are in {TunnelPrefabs.FolderIn(localPrefabsDir)}. To share the world, use World > Package Maps..., because the world folder alone isn't enough.";

    /// <summary>What <see cref="Renew"/> did, or null when it changed nothing.</summary>
    public static string? RenewedNote(int tunnels) => tunnels == 0 ? null
        : $"Updated {(tunnels == 1 ? "1 tunnel" : $"{tunnels:N0} tunnels")} to how this version of the editor builds them.";
}
