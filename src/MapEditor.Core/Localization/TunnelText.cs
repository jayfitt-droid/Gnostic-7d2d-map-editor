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
