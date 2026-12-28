using System.Net;
using System.Net.Sockets;
using System.Numerics;
using MapEditor.Core.GameLink;
using MapEditor.Core.Model;

namespace MapEditor.Core.Tests;

public sealed class GameLinkFlightTests : IDisposable
{
    private readonly string _directory = Path.Combine(AppContext.BaseDirectory, $"flight-{Guid.NewGuid():N}");
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void StraightPathUsesGameCoordinatesAndFourMetreSpacing()
    {
        var world = FlatWorld();
        var settings = new CameraPathSettings { Points = [new(64, 64), new(89, 64)], Speed = 5 };
        var path = GameLinkFlightPath.Build(world, settings);

        Assert.Equal(new Vector3(0, 60, 0), path.Points[0]);
        Assert.Equal(new Vector3(4, 60, 0), path.Points[1]);
        Assert.Equal(new Vector3(25, 60, 0), path.Points[^1]);
        Assert.Equal(25d, path.Length, 3);
        Assert.Equal(5d, path.Duration, 3);
    }

    [Fact]
    public void MapLineFollowsTheFlightInMapMetres()
    {
        var world = FlatWorld();
        var line = GameLinkFlightPath.MapLine(world, new() { Points = [new(24, 40), new(104, 40)] });

        Assert.True(line.Count > 2);
        Assert.Equal((new Vector2(24, 40), new Vector2(104, 40)), (line[0], line[^1]));
        Assert.Equal([new Vector2(20, 30)], GameLinkFlightPath.MapLine(world, new() { Points = [new(20, 30), new(20, 30)] }));
        Assert.Empty(GameLinkFlightPath.MapLine(world, new()));
    }

    [Fact]
    public void MapLineOfATooLongPathJoinsItsPoints()
    {
        var points = Enumerable.Range(0, 320).Select(i => new CameraPathPoint(i % 2 == 0 ? 0 : 127, 64)).ToList();
        var line = GameLinkFlightPath.MapLine(FlatWorld(), new() { Points = points });
        Assert.Equal(points.Select(p => new Vector2((float)p.X, (float)p.Y)), line);
    }

    [Fact]
    public void MapBoundsCoverTheCurveAndNotOnlyItsPoints()
    {
        // The curve swings out past the bend at (64, 64), to the east and the south.
        var bounds = GameLinkFlightPath.MapBounds(FlatWorld(), new() { Points = [new(34, 64), new(64, 64), new(64, 34)] });
        Assert.NotNull(bounds);
        var (min, max) = bounds.Value;
        Assert.Equal(new Vector2(34, 34), min);
        Assert.InRange(max.X, 64.1f, 70);
        Assert.InRange(max.Y, 64.1f, 70);
    }

    [Fact]
    public void MapBoundsOfOnePointAndOfNoPoints()
    {
        var point = new Vector2(20, 30);
        Assert.Equal((point, point), GameLinkFlightPath.MapBounds(FlatWorld(), new() { Points = [new(20, 30)] }));
        Assert.Null(GameLinkFlightPath.MapBounds(FlatWorld(), new()));
    }

    [Fact]
    public void MapBoundsOfATooLongPathCoverItsPoints()
    {
        var points = Enumerable.Range(0, 320).Select(i => new CameraPathPoint(i % 2 == 0 ? 0 : 127, i == 319 ? 90 : 64)).ToList();
        Assert.Equal((new Vector2(0, 64), new Vector2(127, 90)),
            GameLinkFlightPath.MapBounds(FlatWorld(), new() { Points = points }));
    }

    [Fact]
    public void CurvePassesThroughTheKnotsAndRoundsTheBend()
    {
        var path = GameLinkFlightPath.Build(FlatWorld(),
            new() { Points = [new(34, 64), new(64, 64), new(64, 34), new(64, 34)] });
        Assert.Contains(new Vector3(0, 60, 0), path.Points);
        Assert.Equal(new Vector3(0, 60, 30), path.Points[^1]);
        Assert.Contains(path.Points, p => p.X < -1 && p.Z < -0.1f);
        Assert.InRange(path.Length, 60, 65);
    }

    [Fact]
    public void SmoothedCameraClearsASpikeAndRespectsTheCeiling()
    {
        var world = FlatWorld();
        world.Height[64, 64] = 80 * 257;
        var settings = new CameraPathSettings { Points = [new(24, 64), new(104, 64)] };
        var path = GameLinkFlightPath.Build(world, settings);
        Assert.Equal(85f, Assert.Single(path.Points, p => Math.Abs(p.X) < 0.001f).Y, 2);
        Assert.InRange(Assert.Single(path.Points, p => Math.Abs(p.X - 4) < 0.001f).Y, 60.1f, 65f);

        settings.Height = 300;
        Assert.All(GameLinkFlightPath.Build(world, settings).Points, p => Assert.Equal(255f, p.Y));
    }

    [Fact]
    public void RequiresTwoDistinctPoints()
    {
        var settings = new CameraPathSettings { Points = [new(60, 60), new(60, 60)] };
        Assert.Empty(GameLinkFlightPath.Build(FlatWorld(), settings).Points);
    }

    [Fact]
    public void RefusesPathsAboveTheSampleLimit()
    {
        var settings = new CameraPathSettings
        {
            Points = Enumerable.Range(0, 320).Select(i => new CameraPathPoint(i % 2 == 0 ? 0 : 127, 64)).ToList(),
        };
        var flight = GameLinkFlightPath.Build(FlatWorld(), settings);
        Assert.True(flight.TooLong);
        Assert.Empty(flight.Points);
        Assert.True((int)Math.Ceiling(16384 * Math.Sqrt(2) / 4) + 1 <= GameLinkFlightRequest.MaximumPoints);
    }

    [Fact]
    public void FlightRequestRoundTripsOnce()
    {
        Vector3[] points = [new(-7.25f, 60, 2), new(-6, 61.25f, 4.5f)];
        string id = new GameLinkFlightRequest("Test World", 15.5f, points).Write(_directory, Now);
        string path = GameLinkFlightRequest.RequestPath(_directory, id);
        Assert.Equal("-6 61.25 4.5", File.ReadAllLines(path)[^1]);
        Assert.Null(GameLinkFlightRequest.Take(_directory, id, Now.AddSeconds(1), out var received));
        Assert.Equal("Test World", received!.World);
        Assert.Equal(15.5f, received.Speed);
        Assert.Equal(points, received.Points);
        Assert.False(File.Exists(path));
        Assert.Equal("bad_request", GameLinkFlightRequest.Take(_directory, id, Now.AddSeconds(1), out _));
    }

    [Fact]
    public void ExpiredAndMalformedFilesAreConsumed()
    {
        string id = new GameLinkFlightRequest("Test World", 15, [new(0, 60, 0), new(2, 62, 2)]).Write(_directory, Now);
        string path = GameLinkFlightRequest.RequestPath(_directory, id);
        Assert.Equal("expired", GameLinkFlightRequest.Take(_directory, id, Now.AddMinutes(2), out var expired));
        Assert.Null(expired);
        Assert.False(File.Exists(path));
        id = new GameLinkFlightRequest("Test World", 15, [new(0, 60, 0), new(2, 62, 2)]).Write(_directory, Now);
        path = GameLinkFlightRequest.RequestPath(_directory, id);
        File.AppendAllText(path, "0 NaN 4\n");
        Assert.Equal("bad_request", GameLinkFlightRequest.Take(_directory, id, Now, out _));
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData("1.4.0", false, "")]
    [InlineData("1.4.0", true, "")]
    [InlineData("1.5.0", true, "")]
    [InlineData("1.6.0", false, "")]
    [InlineData("1.6.0", true, " PROTECT")]
    public async Task ClientSendsOnlyTheIdAndCleansUpWhenTheGameRejectsTheFlight(string mod, bool protect, string argument)
    {
        const string token = "0123456789abcdef0123456789abcdef";
        Directory.CreateDirectory(_directory);
        string tokenPath = Path.Combine(_directory, "session-token");
        File.WriteAllText(tokenPath, token);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var client = new GameLinkClient(((IPEndPoint)listener.LocalEndpoint).Port, TimeSpan.FromSeconds(5), tokenPath);
        var status = new GameLinkStatus("Test World", true, GameLinkState.Ready, mod, null);
        var path = GameLinkFlightPath.Build(FlatWorld(), new() { Points = [new(60, 60), new(60, 64)] });
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        Task<GameLinkReply> flight = client.FlyAsync(status, 15, path, protect, deadline.Token);
        using var socket = await listener.AcceptTcpClientAsync(deadline.Token);
        using var stream = socket.GetStream();
        using var reader = new StreamReader(stream);
        string? line = await reader.ReadLineAsync(deadline.Token);
        string requestFile = Assert.Single(Directory.GetFiles(_directory, "flight-*.txt"));
        string id = Path.GetFileNameWithoutExtension(requestFile)["flight-".Length..];
        Assert.Equal($"GNOSTICLINK 2 {token} FLY {id}{argument}", line);
        await stream.WriteAsync("{\"ok\":false,\"error\":\"busy\"}\n"u8.ToArray(), deadline.Token);
        Assert.Equal(GameLinkError.Busy, (await flight).Error);
        Assert.False(File.Exists(requestFile));
    }

    [Theory]
    [InlineData("1.2.0")]
    [InlineData("1.3.1")]
    public async Task OlderModsKeepOtherCommandsAndFlightReturnsBeforeWritingOrConnecting(string version)
    {
        Assert.True(GameLinkClient.IsSupportedMod(version));
        Assert.False(GameLinkClient.SupportsFlight(version));
        Assert.True(GameLinkClient.SupportsFlight("1.4.0"));
        var client = new GameLinkClient(1, TimeSpan.FromSeconds(1), Path.Combine(_directory, "session-token"));
        var status = new GameLinkStatus("Test World", true, GameLinkState.Ready, version, null);
        var path = GameLinkFlightPath.Build(FlatWorld(), new() { Points = [new(60, 60), new(60, 64)] });
        var reply = await client.FlyAsync(status, 15, path, true, TestContext.Current.CancellationToken);
        Assert.Equal(GameLinkError.UnsupportedProtocol, reply.Error);
        Assert.False(Directory.Exists(_directory));
    }

    [Fact]
    public void TheFlightStatusNeverCallsAnOlderModsFlightProtected()
    {
        Assert.Equal("", GameLinkClient.FlightProtectionNote(false, "1.4.0", 3));
        Assert.Equal("", GameLinkClient.FlightProtectionNote(false, "1.6.0", 3));
        Assert.Equal(" Enemies cannot hurt the player during the flight.",
            GameLinkClient.FlightProtectionNote(true, "1.6.0", 3));
        Assert.Equal(" The player is NOT protected: install GnosticGameLink-1.6.0.zip.",
            GameLinkClient.FlightProtectionNote(true, "1.5.0", 3));
        Assert.Equal(" The player is NOT protected: install GnosticGameLink-1.6.0-game2.zip.",
            GameLinkClient.FlightProtectionNote(true, "1.4.0", 2));
    }

    private static World FlatWorld()
    {
        var world = new World { Name = "Test World", Size = 128, Height = new Grid<ushort>(128, 128) };
        for (int z = 0; z < world.Size; z++)
        for (int x = 0; x < world.Size; x++)
            world.Height[x, z] = 20 * 257;
        return world;
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
