using System.Runtime.CompilerServices;
using MapEditor.Core.Generate;

namespace MapEditor.Core.Tests;

internal static class KeptGuardSwitch
{
    /// <summary>Every edit that a test runs with Keep areas is checked, also in a Release build.</summary>
    [ModuleInitializer]
    internal static void TurnOn() => KeptGuard.On = true;
}
