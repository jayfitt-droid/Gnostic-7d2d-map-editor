using MapEditor.Core.Tips;

namespace MapEditor.Core.Tests;

public sealed class StartupTipsTests
{
    [Fact]
    public void ParsesKeysIncludingBracketsAndBoldText()
    {
        var parts = StartupTips.Parse("Press {[} or {]} for the **Brush**.").ToArray();

        Assert.Equal<TipPart>(
        [
            new(TipPartKind.Text, "Press "),
            new(TipPartKind.Key, "["),
            new(TipPartKind.Text, " or "),
            new(TipPartKind.Key, "]"),
            new(TipPartKind.Text, " for the "),
            new(TipPartKind.Bold, "Brush"),
            new(TipPartKind.Text, "."),
        ], parts);
        Assert.Equal("Press [ or ] for the Brush.", StartupTips.PlainText(parts));
    }

    [Theory]
    [InlineData("Plain text.")]
    [InlineData("Press {Enter")]
    [InlineData("Use **Brush")]
    public void PreservesPlainTextAndUnclosedMarkup(string body)
    {
        Assert.Equal(new TipPart(TipPartKind.Text, body), Assert.Single(StartupTips.Parse(body)));
    }

    [Fact]
    public void PlainTextPreservesTheShortcutAndPunctuation()
    {
        var parts = StartupTips.Parse("Press {Ctrl}+{F} to search, or use **Prefabs**.");

        Assert.Equal("Press Ctrl+F to search, or use Prefabs.", StartupTips.PlainText(parts));
        Assert.Empty(StartupTips.Parse(""));
    }

    [Fact]
    public void TipsAdvanceInOrderAndWrapToTheFirst()
    {
        int index = 0;
        foreach (var expected in StartupTips.All)
        {
            var (tip, next) = StartupTips.Choose(index);
            Assert.Equal(expected, tip);
            index = next;
        }
        Assert.Equal(0, index);
    }

    [Theory]
    [InlineData(int.MinValue)]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    public void InvalidIndexesStartOver(int index)
    {
        Assert.Equal(StartupTips.Choose(0), StartupTips.Choose(index));
        Assert.Equal(StartupTips.Choose(0), StartupTips.Choose(StartupTips.All.Count));
    }

    [Fact]
    public void EveryTipHasAUniqueTitleAndCleanPlainText()
    {
        Assert.Equal(23, StartupTips.All.Count);
        var titles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tip in StartupTips.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(tip.Title));
            Assert.True(titles.Add(tip.Title), tip.Title);
            string body = StartupTips.PlainText(StartupTips.Parse(tip.Body));
            Assert.InRange(body.Length, 1, 130);
            Assert.DoesNotMatch(@"[{}*]", body);
        }
    }
}
