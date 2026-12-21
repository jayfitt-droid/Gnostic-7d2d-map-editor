namespace GnosticGameLink;

/// <summary>Keeps enemies from hurting the player until disposal, for a camera flight (#777).</summary>
internal sealed class GameLinkPlayerProtection : IDisposable
{
    private readonly EntityPlayerLocal player;
    private readonly bool wasOn;
    private readonly bool hadBuff;
    private bool disposed;

    public GameLinkPlayerProtection(EntityPlayerLocal player)
    {
        this.player = player;
        wasOn = player.IsGodMode.Value;
        hadBuff = player.Buffs.HasBuff("god");
        // Only the flag: the game does not write it to the save, but it does write the god buff.
        if (!wasOn) player.IsGodMode.Value = true;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (wasOn || player == null) return;
        // A buff that was not there before means the player turned god mode on during the flight, so it stays.
        if (!hadBuff && player.Buffs.HasBuff("god")) return;
        player.IsGodMode.Value = false;
    }
}
