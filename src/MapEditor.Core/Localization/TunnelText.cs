using MapEditor.Core.Messages;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Localization;

/// <summary>What the map and the map card say about a selected tunnel, and the texts for deleting one.</summary>
public static class TunnelText
{
    public static string Label(PlacedTunnel tunnel) => LocalizedText.Shared.Format("Tunnel_Label", tunnel.Length, tunnel.Width);

    /// <summary>The name of the edit in the history.</summary>
    public static string Delete => LocalizedText.Shared.Get("Tunnel_Delete");

    public static string DeleteCaption => LocalizedText.Shared.Get("Tunnel_DeleteCaption");

    public static string OpenCutting => LocalizedText.Shared.Get("Tunnel_OpenCutting");

    public static string SolidGround => LocalizedText.Shared.Get("Tunnel_SolidGround");

    /// <summary>The question before a tunnel is deleted. With a <paramref name="problem"/> it can only become solid ground.</summary>
    public static MessageBoxContent DeleteQuestion(TunnelOpenProblem? problem)
    {
        var text = LocalizedText.Shared;
        string solid = text.Get("Tunnel_SolidGroundHelp");
        return new(text.Get("Tunnel_DeleteQuestion"), text.Get("Tunnel_DeleteUndo"))
        {
            Box = problem is null ? "" : Blocked(problem),
            Body = problem is null ? text.Get("Tunnel_OpenCuttingHelp") + "\n" + solid : solid,
        };
    }

    /// <summary>Why a tunnel can't become an open cutting.</summary>
    public static string Blocked(TunnelOpenProblem problem)
    {
        var text = LocalizedText.Shared;
        return text.Format("Tunnel_Blocked", problem.Reason switch
        {
            TunnelOpenRefusal.Prefab => text.Format("Tunnel_BlockedByPrefab", problem.Prefab),
            TunnelOpenRefusal.PoiGroup => text.Get("Tunnel_BlockedByGroup"),
            TunnelOpenRefusal.Town => text.Get("Tunnel_BlockedByTown"),
            TunnelOpenRefusal.Bridge => text.Get("Tunnel_BlockedByBridge"),
            TunnelOpenRefusal.Road => text.Get("Tunnel_BlockedByRoad"),
            TunnelOpenRefusal.Tunnel => text.Get("Tunnel_BlockedByTunnel"),
            _ => text.Get("Tunnel_BlockedByWater"),
        });
    }

    /// <summary>The status note after a delete.</summary>
    public static string Deleted(bool open) => LocalizedText.Shared.Get(open ? "Tunnel_DeletedOpen" : "Tunnel_DeletedSolid");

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
            lines.AddRange(Reasons(range, "Tunnel_RangeGap"));
        }
        return string.Join('\n', lines);
    }

    /// <summary>The same on one line, for the Messages panel.</summary>
    public static string RangeMessage(RangeWithTunnels range)
    {
        var text = LocalizedText.Shared;
        return range.Gaps.Count == 0 ? text.Format("Tunnel_RangeMessage", Range(range))
            : text.Format("Tunnel_RangeMessageGaps", text.Plural("Tunnel_RangeCount", range.Tunnels.Count), text.Plural("Tunnel_RangeGaps", range.Gaps.Count),
                string.Join("; ", Reasons(range, "Tunnel_RangeMessageGap")));
    }

    private static IEnumerable<string> Reasons(RangeWithTunnels range, string format) =>
        range.Gaps.GroupBy(g => g).OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
            .Select(g => LocalizedText.Shared.Format(format, LocalizedText.Shared.Get("Tunnel_Gap" + g.Key), g.Count()));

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
                // The road's surface is a block above its height, so the room is a metre less.
                new(text.Format("Tunnel_InsideHeight", tunnel.InsideHeight - 1)),
            ],
            [new(text.Get(tunnel.Surface == RoadType.Gravel ? "Tunnel_Gravel" : "Tunnel_Asphalt")), separator, new(text.Format("Tunnel_Slope", outline.MaxSlope * 100))],
        ];
    }
}
