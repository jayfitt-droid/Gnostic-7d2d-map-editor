using MapEditor.Core.Messages;

namespace MapEditor.Core.Tests;

public sealed class MessagesPanelVisibilityTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void PanelShowsOnlyWhenAWorldIsOpenAndMessagesAreOn(bool hasWorld, bool showMessages, bool expected) =>
        Assert.Equal(expected, MessagesPanelVisibility.IsShown(hasWorld, showMessages));
}
