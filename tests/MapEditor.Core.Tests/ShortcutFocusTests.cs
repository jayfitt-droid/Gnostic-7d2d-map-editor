using MapEditor.Core.Shortcuts;

namespace MapEditor.Core.Tests;

public sealed class ShortcutFocusTests
{
    [Theory]
    [InlineData(ShortcutFocus.OpenMenu)]
    [InlineData(ShortcutFocus.MessagesPanel)]
    public void AnOpenMenuAndTheMessagesPanelKeepAllButTheWindowKeys(ShortcutFocus focus)
    {
        Assert.True(focus.Keeps(ShortcutKeyKind.Other));
        Assert.True(focus.Keeps(ShortcutKeyKind.ListKey));
        Assert.False(focus.Keeps(ShortcutKeyKind.Window));
    }

    [Fact]
    public void ASidePanelListKeepsOnlyTheKeysThatScrollItAndOpenARow()
    {
        Assert.True(ShortcutFocus.SidePanelList.Keeps(ShortcutKeyKind.ListKey));
        Assert.False(ShortcutFocus.SidePanelList.Keeps(ShortcutKeyKind.Other));
        Assert.False(ShortcutFocus.SidePanelList.Keeps(ShortcutKeyKind.Window));
    }

    [Fact]
    public void TheMapGetsEveryKeyElsewhere() =>
        Assert.All(Enum.GetValues<ShortcutKeyKind>(), key => Assert.False(ShortcutFocus.Map.Keeps(key)));
}
