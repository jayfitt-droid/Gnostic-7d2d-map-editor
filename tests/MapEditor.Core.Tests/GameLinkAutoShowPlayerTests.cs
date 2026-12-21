using MapEditor.Core.GameLink;

namespace MapEditor.Core.Tests;

public sealed class GameLinkAutoShowPlayerTests
{
    private const string Folder = @"C:\worlds\Mine";
    private readonly GameLinkAutoShowPlayer _show = new();

    private static GameLinkStatus Status(GameLinkState state, string world = "Mine", string save = "Playtest", bool hosting = true) =>
        new(world, hosting, state, "1.5.0", null) { Save = save };

    private bool Record(GameLinkStatus? status, bool enabled = true) => _show.Record(Folder, status, enabled);

    private bool Ready(bool enabled = true) => Record(Status(GameLinkState.Ready), enabled);

    // Once per connection, so the editor never turns back on what the user turned off.
    [Fact]
    public void TurnsOnOnceWhenTheGameHasTheWorld()
    {
        Assert.False(Record(null));
        Assert.False(Record(Status(GameLinkState.Menu, "", "")));
        Assert.True(Ready());
        Assert.False(Ready());
    }

    [Theory]
    [InlineData(GameLinkState.Menu, "", "", true)]
    [InlineData(GameLinkState.Loading, "Mine", "", true)]
    [InlineData(GameLinkState.Loading, "Navezgane", "Playtest", true)]
    [InlineData(GameLinkState.Ready, "Navezgane", "Playtest", true)]
    [InlineData(GameLinkState.Remote, "Mine", "Playtest", false)]
    public void TheMenuALoadOrAnotherWorldEndsTheConnection(GameLinkState state, string world, string save, bool hosting)
    {
        Ready();
        Assert.False(Record(Status(state, world, save, hosting)));
        Assert.True(Ready());
    }

    // The game reports loading, with the save still open, until the player spawns again.
    [Fact]
    public void ATeleportOrADeathKeepsTheConnection()
    {
        Ready();
        Assert.False(Record(Status(GameLinkState.Loading)));
        Assert.False(Ready());
        Assert.False(Record(Status(GameLinkState.Dead)));
        Assert.False(Record(Status(GameLinkState.Loading)));
        Assert.False(Ready());
    }

    [Fact]
    public void OnlyTheLimitOfMissedRepliesInARowEndsTheConnection()
    {
        Ready();
        for (int i = 1; i < GameLinkMissedReplies.Limit; i++) Assert.False(Record(null));
        Assert.False(Ready());

        for (int i = 0; i < GameLinkMissedReplies.Limit; i++) Assert.False(Record(null));
        Assert.True(Ready());
    }

    [Fact]
    public void AnotherEditorWorldStartsAgain()
    {
        Ready();
        _show.Reset();

        Assert.True(Ready());
    }

    [Fact]
    public void TheSettingActsOnlyWhileItIsOn()
    {
        Assert.False(Ready(enabled: false));
        Assert.True(Ready());
        Assert.False(Ready(enabled: false));
        Assert.True(Ready());
    }
}
