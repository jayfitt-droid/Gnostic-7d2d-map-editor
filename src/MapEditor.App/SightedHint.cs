using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace MapEditor.App;

/// <summary>
/// A hint drawn over an empty box. Screen readers skip it: the box has the same text as its help text, and would
/// otherwise be followed by the hint again.
/// </summary>
public sealed class SightedHint : TextBlock
{
    protected override AutomationPeer? OnCreateAutomationPeer() => null;
}
