using MapEditor.Core.Tips;

namespace MapEditor.Core.Tests;

public sealed class WhatsNewTests
{
    [Theory]
    [InlineData(0, true, StartupDialog.WhatsNew)]
    [InlineData(0, false, StartupDialog.WhatsNew)]
    [InlineData(WhatsNew.Edition, true, StartupDialog.QuickTip)]
    [InlineData(WhatsNew.Edition, false, StartupDialog.None)]
    [InlineData(WhatsNew.Edition + 1, true, StartupDialog.QuickTip)]
    [InlineData(WhatsNew.Edition + 1, false, StartupDialog.None)]
    public void NewCardsShowOnceAndBeforeTheQuickTip(int editionSeen, bool showTips, StartupDialog expected)
    {
        Assert.Equal(expected, WhatsNew.AtStart(editionSeen, showTips));
    }

    [Theory]
    [InlineData(0, WhatsNew.Edition)]
    [InlineData(WhatsNew.Edition, WhatsNew.Edition)]
    [InlineData(WhatsNew.Edition + 1, WhatsNew.Edition + 1)]
    public void MarkingAsSeenNeverLowersTheEdition(int editionSeen, int expected)
    {
        Assert.Equal(expected, WhatsNew.MarkSeen(editionSeen));
    }

    [Fact]
    public void EveryCardHasAUniqueTitleAndPictureAndCleanText()
    {
        Assert.NotEmpty(WhatsNew.Cards);
        Assert.Equal(WhatsNew.Cards.Count, WhatsNew.Cards.Select(card => card.Title).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(WhatsNew.Cards.Count, WhatsNew.Cards.Select(card => card.Picture).Distinct().Count());
        foreach (var card in WhatsNew.Cards)
        {
            Assert.False(string.IsNullOrWhiteSpace(card.Title));
            var parts = StartupTips.Parse(card.Body).ToArray();
            Assert.DoesNotContain(parts, part => part.Kind == TipPartKind.Key);
            string body = StartupTips.PlainText(parts);
            Assert.InRange(body.Length, 1, 130);
            Assert.DoesNotMatch(@"[{}*]", body);
        }
    }

    [Fact]
    public void OnlyTheBackupCardOpensBackUpWorld()
    {
        var card = Assert.Single(WhatsNew.Cards, card => card.Link != WhatsNewLink.None);
        Assert.Equal(WhatsNewPicture.WorldBackup, card.Picture);
        Assert.Equal(WhatsNewLink.BackUpWorld, card.Link);
    }
}
