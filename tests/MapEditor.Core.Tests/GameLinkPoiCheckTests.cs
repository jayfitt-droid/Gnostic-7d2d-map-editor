using System.Net;
using System.Net.Sockets;
using System.Text;
using MapEditor.Core.GameLink;
using MapEditor.Core.IO;

namespace MapEditor.Core.Tests;

public sealed class GameLinkPoiCheckTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("game-link-pois-").FullName;
    private const string Id = "0123456789abcdef";

    [Fact]
    public void ComparesExportedGroundAndBoxHeightsWithTheGame()
    {
        string path = Path.Combine(_directory, "prefabs.xml");
        File.WriteAllText(path, """
            <prefabs>
              <decoration name="Ground" position="-10,70,-20" rotation="2" y_is_groundlevel="true"/>
              <decoration name="box" position="10,62,20" rotation="1"/>
              <decoration name="lower" position="5,70,6" y_is_groundlevel="true"/>
              <decoration name="rotation" position="1,60,2" rotation="3"/>
              <decoration name="moved" position="2,60,3"/>
              <decoration name="missing" position="8,60,9"/>
            </prefabs>
            """);
        GameLinkPoi[] game =
        [
            Poi("ground", -10, 62, -20, 2, -8),
            Poi("box", 10, 62, 20, 1, -8),
            Poi("lower", 5, 63, 6, offset: -4),
            Poi("rotation", 1, 60, 2, 1),
            Poi("moved", 2, 61, 4),
            Poi("extra", -8, 60, -9),
        ];

        var issues = GameLinkPoiCheck.Compare(WorldXml.ReadPrefabs(path), game, 100);
        Assert.Collection(issues,
            issue =>
            {
                Assert.Equal("Other height", issue.Kind);
                Assert.Equal("lower is 3 m lower in the game.", issue.Message);
                Assert.Equal(("lower", "-3 m", "Height"), (issue.Subject, issue.Value, issue.ValueName));
                Assert.Equal((55, 56), (issue.X, issue.Z));
            },
            issue =>
            {
                Assert.Equal("Moved", issue.Kind);
                Assert.Equal(("rotation", "0 m", "Moved"), (issue.Subject, issue.Value, issue.ValueName));
            },
            issue =>
            {
                Assert.Equal("Moved", issue.Kind);
                Assert.Equal(("moved", "1 m", "Moved"), (issue.Subject, issue.Value, issue.ValueName));
                Assert.Equal((52, 54), (issue.X, issue.Z));
            },
            issue =>
            {
                Assert.Equal("Missing in game", issue.Kind);
                Assert.Equal((58, 59), (issue.X, issue.Z));
            },
            issue =>
            {
                Assert.Equal("Not in prefabs.xml", issue.Kind);
                Assert.Equal((42, 41), (issue.X, issue.Z));
            });
    }

    [Fact]
    public void RepeatedNamesMatchNearestFirstEvenIfTheClosestExportComesLater()
    {
        string path = Path.Combine(_directory, "prefabs.xml");
        File.WriteAllText(path, """
            <prefabs>
              <decoration name="house" position="0,60,0"/>
              <decoration name="house" position="4,60,0"/>
              <decoration name="house" position="20,60,0"/>
            </prefabs>
            """);
        var issues = GameLinkPoiCheck.Compare(WorldXml.ReadPrefabs(path),
            [Poi("house", 5, 60, 0), Poi("HOUSE", -9, 60, 0)], 100);

        Assert.Collection(issues,
            issue => Assert.Equal((41, 50), (issue.X, issue.Z)),
            issue => Assert.Equal((55, 50), (issue.X, issue.Z)),
            issue => Assert.Equal("Missing in game", issue.Kind));
    }

    [Fact]
    public void ReplyFileRoundTripsTheWholeBoundingBoxAndOffset()
    {
        string path = GameLinkPoiFile.PathFor(_directory, Id);
        GameLinkPoi[] expected = [Poi("my prefab", -4, 51, -6, 3, -9), Poi("second", 6, 80, 10)];
        GameLinkPoiFile.Write(path, GameLinkPoiFile.Format(expected));
        Assert.Equal(expected, GameLinkPoiFile.Read(path, expected.Length));
        Assert.Throws<InvalidDataException>(() => GameLinkPoiFile.Read(path, 1));
        Assert.Throws<InvalidDataException>(() => GameLinkPoiFile.Read(path, 3));
        Assert.Throws<ArgumentException>(() => GameLinkPoiFile.PathFor(_directory, "../prefabs.xml"));
    }

    [Theory]
    [InlineData("1.4.9", false)]
    [InlineData("1.5.0", true)]
    [InlineData("2.0.0", true)]
    [InlineData("unknown", false)]
    public void ChecksTheMinimumModVersion(string version, bool supported) =>
        Assert.Equal(supported, GameLinkClient.SupportsPoiCheck(version));

    [Theory]
    [InlineData("valid", GameLinkError.None)]
    [InlineData("bad_version", GameLinkError.InvalidReply)]
    [InlineData("bad_row", GameLinkError.InvalidReply)]
    [InlineData("missing", GameLinkError.InvalidReply)]
    [InlineData("bad_request", GameLinkError.UnsupportedProtocol)]
    public async Task ClientReadsAndRemovesTheReplyFile(string scenario, GameLinkError expected)
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        const string token = "0123456789abcdef0123456789abcdef";
        string tokenPath = Path.Combine(_directory, "session-token");
        File.WriteAllText(tokenPath, token);
        int port = ((IPEndPoint)server.LocalEndpoint).Port;
        var client = new GameLinkClient(port, TimeSpan.FromSeconds(5), tokenPath);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var result = client.GetPoisAsync();
        using var connection = await server.AcceptTcpClientAsync(deadline.Token);
        using var stream = connection.GetStream();
        using var reader = new StreamReader(stream);
        string line = Assert.IsType<string>(await reader.ReadLineAsync(deadline.Token));
        string prefix = $"GNOSTICLINK 2 {token} POIS ";
        Assert.StartsWith(prefix, line);
        string path = GameLinkPoiFile.PathFor(_directory, line[prefix.Length..]);
        var poi = Poi("example", 8, 75, -6, 1, -2);
        if (scenario == "valid") GameLinkPoiFile.Write(path, GameLinkPoiFile.Format([poi]));
        else if (scenario == "bad_version") File.WriteAllText(path, "GNOSTIC-POIS\t2\n");
        else if (scenario == "bad_row") File.WriteAllText(path, "GNOSTIC-POIS\t1\nexample\t1\t2\t3\t4\t5\t6\t7\t8\n");
        string reply = scenario == "bad_request" ? """{"ok":false,"error":"bad_request"}""" : """{"ok":true,"count":1}""";
        await stream.WriteAsync(Encoding.UTF8.GetBytes(reply + "\n"), deadline.Token);

        var (error, pois) = await result;
        Assert.Equal(expected, error);
        if (error == GameLinkError.None) Assert.Equal(poi, Assert.Single(pois));
        else Assert.Empty(pois);
        Assert.False(File.Exists(path));
    }

    private static GameLinkPoi Poi(string name, int x, int y, int z, int rotation = 0, int offset = 0) =>
        new(name, x, y, z, rotation, 10, 12, 20, offset);

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
