namespace MapEditor.Core.Generate;

/// <summary>
/// Numbers the roads, POIs and organic towns that a stage or the Town tool builds, one after the other (#1006). Everything that builds
/// one asks for it, so none is left out of the order: get it from <see cref="StandingGround.CountFrom"/> after the take-down.
/// </summary>
/// <param name="first">The next number, or 0 in a project that needs no order.</param>
internal sealed class BuildCounter(int first)
{
    private int _next = first;

    /// <summary>For what is built where nothing needs an order.</summary>
    internal static BuildCounter None => new(0);

    internal int Next() => _next == 0 ? 0 : _next++;
}
