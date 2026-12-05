using MapEditor.Core.GameLink;

namespace MapEditor.Core.Tests;

public sealed class GameLinkShowFileTests
{
    private static GameLinkPin Request(string world) =>
        new(Guid.NewGuid(), -4.5f, 65f, 18.25f, 135f, world, "Test Save",
            new DateTimeOffset(2026, 11, 23, 12, 34, 56, TimeSpan.Zero), "");

    [Fact]
    public void ReplaceKeepsTheNewestRequestPerWorldIgnoringCase()
    {
        var other = Request("Other World");
        var newest = Request("test world");
        List<GameLinkPin> requests = [Request("Test World"), other];

        GameLinkShowFile.Replace(requests, newest);

        Assert.Equal([other, newest], requests);
    }

    [Fact]
    public void ReplaceDropsTheOldestRequestAfterSixteenWorlds()
    {
        var requests = Enumerable.Range(0, 16).Select(i => Request($"World {i}")).ToList();
        var newest = Request("World 16");
        var expected = requests.Skip(1).Append(newest).ToArray();

        GameLinkShowFile.Replace(requests, newest);

        Assert.Equal(expected, requests);
    }

    [Fact]
    public void TakeReturnsAndRemovesOnlyTheMatchingWorld()
    {
        var first = Request("First World");
        var second = Request("Second World");
        List<GameLinkPin> requests = [first, second];

        string key = GameLinkPinFile.WorldKey("SECOND WORLD");
        Assert.Same(second, GameLinkShowFile.Take(requests, key));
        Assert.Null(GameLinkShowFile.Take(requests, key));
        Assert.Same(first, Assert.Single(requests));
    }

    [Fact]
    public void ShowRequestsRoundTripThroughThePinLineFormat()
    {
        var request = Request("Test World");
        string line = GameLinkPinFile.WriteLine(request);
        using var reader = new StringReader(line);

        Assert.EndsWith("\t", line);
        var read = Assert.Single(GameLinkPinFile.Read(reader));
        Assert.Empty(read.Note);
        Assert.Equal(line, GameLinkPinFile.WriteLine(read));
    }
}
