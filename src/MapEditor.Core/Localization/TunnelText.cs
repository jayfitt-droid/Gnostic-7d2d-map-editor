using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Localization;

/// <summary>What the map and the map card say about a selected tunnel, and the texts for deleting one.</summary>
public static class TunnelText
{
    public static string Label(PlacedTunnel tunnel) => LocalizedText.Shared.Format("Tunnel_Label", tunnel.Length, tunnel.Width);

    /// <summary>The name of the edit in the history.</summary>
    public static string Delete => LocalizedText.Shared.Get("Tunnel_Delete");

    public static string Deleted => LocalizedText.Shared.Get("Tunnel_DeletedSolid");

    /// <summary>The status note for the tunnels a stage or an import took down. Starts with a space; empty for none.</summary>
    public static string TakenDown(int count) => count == 0 ? "" : " " + LocalizedText.Shared.Plural("Tunnel_TakenDown", count);

    /// <summary>What the Mountain range panel says about the roads through the range: the tunnels, and why the other places keep their gap.</summary>
    public static string Range(RangeWithTunnels range)
    {
        var text = LocalizedText.Shared;
        if (range.Tunnels.Count == 0 && range.Gaps.Count == 0) return text.Get("Tunnel_RangeTooLow");
        List<string> lines = [text.Plural("Tunnel_RangeCount", range.Tunnels.Count)];
        if (range.Gaps.Count > 0)
        {
            lines.Add(text.Plural("Tunnel_RangeGaps", range.Gaps.Count));
            lines.AddRange(range.Gaps.GroupBy(g => g).OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
                .Select(g => text.Format("Tunnel_RangeGap", text.Get("Tunnel_Gap" + g.Key), g.Count())));
        }
        return string.Join('\n', lines);
    }

    /// <summary>The status note after Build.</summary>
    public static string RangeBuilt(int tunnels) => LocalizedText.Shared.Plural("Tunnel_RangeBuilt", tunnels);

    public static IReadOnlyList<IReadOnlyList<FactRun>> Facts(TunnelOutline outline)
    {
        var (text, tunnel) = (LocalizedText.Shared, outline.Tunnel);
        FactRun separator = new(ToolCardText.Separator);
        return
        [
            [
                new(text.Format("Tunnel_Length", tunnel.Length), Strong: true), separator, new(text.Format("Tunnel_Width", tunnel.Width)), separator,
                new(text.Format("Tunnel_InsideHeight", tunnel.InsideHeight)),
            ],
            [new(text.Get(tunnel.Surface == RoadType.Gravel ? "Tunnel_Gravel" : "Tunnel_Asphalt")), separator, new(text.Format("Tunnel_Slope", outline.MaxSlope * 100))],
        ];
    }
}
