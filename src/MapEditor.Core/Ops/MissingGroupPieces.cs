using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>An entry of the drop-down for a missing prefab. <see cref="Prefab"/> is null for the entry that changes nothing.</summary>
public sealed record MissingPieceChoice(PrefabInfo? Prefab)
{
    public static MissingPieceChoice Leave { get; } = new((PrefabInfo?)null);

    public string Name => Prefab?.Name ?? "Leave as it is";
    public string SizeText => Prefab is { Size: var size } ? $"{size.X} × {size.Z} m" : "";
    public string AccessibleName => Prefab is null ? Name : $"{Name}, {SizeText}";
    public override string ToString() => Name;
}

/// <summary>A row of the Replace missing prefabs dialog: a missing prefab and what the user picks for it.</summary>
public sealed class MissingPieceRow
{
    public MissingPieceRow(MissingPoi missing, IReadOnlyList<PrefabInfo> fitting)
    {
        Missing = missing;
        Choices = [MissingPieceChoice.Leave, .. fitting.Select(p => new MissingPieceChoice(p))];
        Selected = Choices.FirstOrDefault(c => c.Prefab is not null && ReferenceEquals(c.Prefab, missing.Replacement)) ?? MissingPieceChoice.Leave;
        string kind = missing.IsTrader ? "trader" : missing.Original switch
        {
            { IsPart: true } => "part",
            { } original when PoiCompatibility.IsStreetTile(original) => "street tile",
            _ => "POI",
        };
        Note = missing.Original is null ? "The size of this prefab is unknown."
            : fitting.Count == 0 ? $"No {kind} fits in its space."
            : missing.Replacement is null ? $"No similar {kind}. You can pick one that fits." : "";
    }

    public MissingPoi Missing { get; }
    public string Name => Missing.Name;
    public string CountText => Missing.CountText;
    public IReadOnlyList<MissingPieceChoice> Choices { get; }
    public MissingPieceChoice Selected { get; set; }
    public bool HasChoices => Choices.Count > 1;

    /// <summary>Why nothing is preselected or offered; empty if a similar prefab is.</summary>
    public string Note { get; }
    public string AccessibleName => $"Replace {Name}, count {CountText}, with" + (Note.Length == 0 ? "" : ". " + Note);
}

/// <summary>Fixes the pieces of a placed group that the game folder lacks, without ungrouping it (#859).</summary>
public static class MissingGroupPieces
{
    /// <summary>
    /// The missing prefabs among a group's <paramref name="members"/>. Each has the most similar prefab from
    /// <paramref name="available"/>, if any. Empty while there is no prefab library: then nothing is known to be missing.
    /// </summary>
    public static IReadOnlyList<MissingPoi> Find(PlacedPoiGroup group, IEnumerable<PrefabInstance> members, PrefabLibrary library,
        PrefabLibrary available, IEnumerable<StoredPrefabInfo>? stored) =>
        library.Count == 0 ? [] : PoiCompatibility.FindMissing(members, library, available, FactsFor(group, stored));

    /// <summary>The info card's warning, for example "4 of 5 pieces are not in the game folder."</summary>
    public static string CardWarning(int missing, int pieces) =>
        $"{missing:N0} of {pieces:N0} {(pieces == 1 ? "piece" : "pieces")} {(missing == 1 ? "is" : "are")} not in the game folder.";

    /// <summary>The dialog's rows, with every prefab that fits in the same space.</summary>
    public static IReadOnlyList<MissingPieceRow> Rows(IEnumerable<MissingPoi> missing, PrefabLibrary available) =>
        [.. missing.Select(poi => new MissingPieceRow(poi, Fitting(poi, available)))];

    /// <summary>
    /// The prefabs of the same kind that fit in the missing one's space: the most similar first, then by zoning, tier,
    /// size and name.
    /// </summary>
    internal static IReadOnlyList<PrefabInfo> Fitting(MissingPoi missing, PrefabLibrary available)
    {
        if (missing.Original is not { } original || PoiCompatibility.IsBridge(original)) return [];
        bool tile = !original.IsPart && PoiCompatibility.IsStreetTile(original);
        var zoning = new HashSet<string>(original.Zoning, StringComparer.OrdinalIgnoreCase);
        long area = (long)original.Size.X * original.Size.Z;
        return [.. available.All.Where(p => !p.IsInternal && !p.IsBridge && p.IsPart == original.IsPart && (!p.IsPart && p.IsStreetTile) == tile &&
                p.IsTrader == missing.IsTrader && PoiCompatibility.Fits(original, p) && (!tile || (long)p.Size.X * p.Size.Z == area))
            .OrderByDescending(p => ReferenceEquals(p, missing.Replacement))
            .ThenByDescending(p => zoning.SetEquals(p.Zoning))
            .ThenByDescending(p => p.HasDifficultyTier == original.HasDifficultyTier && p.DifficultyTier == original.DifficultyTier)
            .ThenBy(p => area - (long)p.Size.X * p.Size.Z)
            .ThenBy(p => Math.Abs((long)p.Size.Y - original.Size.Y))
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Removes the group's missing pieces and the loose parts that belong to them. The group keeps its level site. Returns
    /// the group's new record and the number of pieces removed, or null if there is nothing to remove or no piece would be left.
    /// </summary>
    public static (PlacedPoiGroup Group, int Count)? Remove(World world, PrefabLibrary library, PlacedPoiGroup group,
        IEnumerable<StoredPrefabInfo>? stored, EditSession session)
    {
        var members = world.Prefabs.Where(p => p.Group == group).ToArray();
        var missing = library.Count == 0 ? [] : members.Where(p => library.Find(p.Name) is null).ToHashSet();
        if (missing.Count == 0 || missing.Count == members.Length) return null;

        var facts = PoiCompatibility.Index(FactsFor(group, stored));
        var site = PlacedGroupSites.For(world, library, group, members);
        var emptied = missing.Select(p => PlacedGroupSites.Footprint(world, p, library)).ToArray();
        var gone = PoiCompatibility.TouchLeaving(world, library, [.. missing.Select(p => (p, facts.GetValueOrDefault(p.Name)))], session, facts);
        gone.UnionWith(missing);
        world.Prefabs.RemoveAll(gone.Contains);
        return (PlacedGroupSites.KeepSite(world, library, group, site, emptied), missing.Count);
    }

    /// <summary>
    /// Replaces the group's copies of each missing prefab that has a replacement. Other copies stay. Returns the group's new
    /// record and the number of pieces replaced, or null if there was nothing to replace.
    /// </summary>
    public static (PlacedPoiGroup Group, int Count)? Replace(World world, PrefabLibrary library, PlacedPoiGroup group,
        IReadOnlyList<MissingPoi> missing, IEnumerable<StoredPrefabInfo>? stored, EditSession session)
    {
        var (groups, count) = PoiCompatibility.Replace(world, library, missing, p => p.Group == group, session,
            PoiCompatibility.Index(FactsFor(group, stored)));
        return count == 0 ? null : (groups[group], count);
    }

    // The group's own facts are the ones its site was made with.
    private static IEnumerable<StoredPrefabInfo> FactsFor(PlacedPoiGroup group, IEnumerable<StoredPrefabInfo>? stored) =>
        (group.Facts?.Values ?? []).Concat(stored ?? []).Where(info => info is { Name: not null, Zoning: not null });
}
