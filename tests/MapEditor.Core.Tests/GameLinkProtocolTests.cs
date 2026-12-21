using System.Text;
using MapEditor.Core.GameLink;

namespace MapEditor.Core.Tests;

public class GameLinkProtocolTests
{
    private const string SessionToken = "0123456789abcdef0123456789abcdef";
    private const string Prefix = "GNOSTICLINK 2 " + SessionToken + " ";
    private const string WorldKey = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Fact]
    public void PoisRequiresAnExactOperationId()
    {
        const string id = "0123456789abcdef";
        string line = Prefix + $"POIS {id}\n";
        Assert.True(line.Length <= GameLinkProtocol.MaxRequestBytes);
        Assert.Equal(GameLinkParseResult.Ok, Read(line, out var request));
        Assert.Equal(GameLinkRequestKind.Pois, request.Kind);
        Assert.Equal(id, request.OperationId);
        Assert.Equal(GameLinkParseResult.BadRequest, Read(Prefix + "POIS ../0123456789abc\n", out _));
        Assert.Equal(GameLinkParseResult.BadRequest, Read(Prefix + "POIS 0123456789ABCDEF\n", out _));
        Assert.Equal(GameLinkParseResult.BadRequest, Read(Prefix + $"POIS {id} extra\n", out _));
    }

    [Fact]
    public void FlightRequiresAnExactOperationId()
    {
        const string id = "0123456789abcdef";
        Assert.Equal(GameLinkParseResult.Ok, Read(Prefix + $"FLY {id}\n", out var request));
        Assert.Equal(GameLinkRequestKind.Fly, request.Kind);
        Assert.Equal(id, request.OperationId);
        Assert.Equal(GameLinkParseResult.BadRequest, Read(Prefix + "FLY ../0123456789abc\n", out _));
        Assert.Equal(GameLinkParseResult.BadRequest, Read(Prefix + $"FLY {id} extra\n", out _));
    }

    [Fact]
    public void ShowParsesTheWorldKey()
    {
        Assert.Equal(GameLinkParseResult.Ok, Read(Prefix + $"SHOW {WorldKey}\n", out var request));
        Assert.Equal(GameLinkRequestKind.Show, request.Kind);
        Assert.Equal(WorldKey, request.WorldKey);
    }

    [Theory]
    [InlineData("SHOW")]
    [InlineData("SHOW a")]
    [InlineData("SHOW A123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData("SHOW  " + WorldKey)]
    [InlineData("SHOW " + WorldKey + " extra")]
    public void ShowRejectsMalformedRequests(string command) =>
        Assert.Equal(GameLinkParseResult.BadRequest, Read(Prefix + command + "\n", out _));

    [Theory]
    [InlineData(Prefix + "STATUS\n", "Ok")]
    [InlineData("GNOSTICLINK 2 STATUS\n", "InvalidToken")]
    [InlineData("GNOSTICLINK 2 1123456789abcdef0123456789abcdef STATUS\n", "InvalidToken")]
    [InlineData("GNOSTICLINK 3 STATUS\n", "InvalidToken")]
    [InlineData("WRONG 2 missing \tINVALID\n", "InvalidToken")]
    [InlineData("GNOSTICLINK 2  " + SessionToken + " STATUS\n", "InvalidToken")]
    [InlineData("GNOSTICLINK 2 STATUS", "InvalidToken")]
    [InlineData("GNOSTICLINK 3 " + SessionToken + " STATUS\n", "UnsupportedProtocol")]
    public void ChecksTheSessionTokenBeforeTheRestOfTheRequest(string line, string expected) =>
        Assert.Equal(expected, Read(line, out _).ToString());

    [Theory]
    [InlineData(Prefix + "LEAVE\n", "Ok")]
    [InlineData(Prefix + "OPEN 0123456789abcdef\n", "Ok")]
    [InlineData(Prefix + "OPEN ../0123456789abc\n", "BadRequest")]
    [InlineData(Prefix + "OPEN 0123456789abcdeg\n", "BadRequest")]
    [InlineData("GNOSTICLINK 2 1123456789abcdef0123456789abcdef OPEN invalid\n", "InvalidToken")]
    public void ParsesMenuRequests(string line, string expected) =>
        Assert.Equal(expected, Read(line, out _).ToString());

    [Fact]
    public void OpenRejectsAnOverlongRequest()
    {
        string line = Prefix + "OPEN " + new string('0', GameLinkProtocol.MaxRequestBytes) + "\n";
        Assert.Equal(GameLinkParseResult.BadRequest, Read(line, out _));
    }

    [Fact]
    public void RebuildRequiresATokenAndAnExactOperationId()
    {
        const string id = "0123456789abcdef";
        Assert.Equal(GameLinkParseResult.Ok, Read(Prefix + "REBUILD " + id + "\n", out var request));
        Assert.Equal("Rebuild", request.Kind.ToString());
        Assert.Equal(id, request.OperationId);
        Assert.Equal(GameLinkParseResult.BadRequest, Read(Prefix + "REBUILD ../0123456789abc\n", out _));
        Assert.Equal(GameLinkParseResult.BadRequest,
            Read(Prefix + "REBUILD " + new string('0', GameLinkProtocol.MaxRequestBytes) + "\n", out _));
        Assert.Equal(GameLinkParseResult.InvalidToken,
            Read("GNOSTICLINK 2 1123456789abcdef0123456789abcdef REBUILD invalid\n", out _));
    }

    [Theory]
    [InlineData("REBUILD 0123456789abcdef", 3, false)]
    [InlineData("REBUILD 0123456789abcdef 1", 1, false)]
    [InlineData("REBUILD 0123456789abcdef 3", 3, false)]
    [InlineData("REBUILD 0123456789abcdef 10", 10, false)]
    [InlineData("FLY 0123456789abcdef", 3, false)]
    [InlineData("FLY 0123456789abcdef PROTECT", 3, true)]
    public void ReadsTheOptionalArguments(string command, int keep, bool protect)
    {
        Assert.Equal(GameLinkParseResult.Ok, Read(Prefix + command + "\n", out var request));
        Assert.Equal("0123456789abcdef", request.OperationId);
        Assert.Equal((keep, protect), (request.BackupsToKeep, request.ProtectPlayer));
    }

    [Theory]
    [InlineData("REBUILD 0123456789abcdef 0")]
    [InlineData("REBUILD 0123456789abcdef 11")]
    [InlineData("REBUILD 0123456789abcdef -1")]
    [InlineData("REBUILD 0123456789abcdef +1")]
    [InlineData("REBUILD 0123456789abcdef 01")]
    [InlineData("REBUILD 0123456789abcdef 3.0")]
    [InlineData("REBUILD 0123456789abcdef 99999999999")]
    [InlineData("REBUILD 0123456789abcdef all")]
    [InlineData("REBUILD 0123456789abcdef ")]
    [InlineData("REBUILD 0123456789abcdef  3")]
    [InlineData("REBUILD 0123456789abcdef 3 3")]
    [InlineData("REBUILD 0123456789abcdef PROTECT")]
    [InlineData("FLY 0123456789abcdef protect")]
    [InlineData("FLY 0123456789abcdef 3")]
    [InlineData("FLY 0123456789abcdef ")]
    [InlineData("FLY 0123456789abcdef PROTECT PROTECT")]
    [InlineData("OPEN 0123456789abcdef 3")]
    [InlineData("OPEN 0123456789abcdef PROTECT")]
    [InlineData("POIS 0123456789abcdef 3")]
    [InlineData("POIS 0123456789abcdef PROTECT")]
    public void RefusesAWrongOptionalArgument(string command)
    {
        Assert.Equal(GameLinkParseResult.BadRequest, Read(Prefix + command + "\n", out var request));
        Assert.Null(request.OperationId);
    }

    [Theory]
    [InlineData("PINS", "Pins")]
    [InlineData("PINSACK 0123456789abcdef0123456789abcdef", "PinsAck")]
    public void PinsRequestsAreSupported(string command, string kind)
    {
        Assert.Equal(GameLinkParseResult.Ok, Read(Prefix + command + "\n", out var request));
        Assert.Equal(kind, request.Kind.ToString());
    }

    [Fact]
    public void PinsRequestFieldsAreParsed()
    {
        string key = new('a', 64);
        const string id = "0123456789abcdef0123456789abcdef";
        Assert.Equal(GameLinkParseResult.Ok, Read(Prefix + "PINS\n", out var all));
        Assert.Null(all.WorldKey);
        Assert.Equal(GameLinkParseResult.Ok, Read(Prefix + $"PINS {key}\r\n", out var world));
        Assert.Equal(key, world.WorldKey);
        Assert.Equal(Guid.Empty, world.PinId);
        string page = Prefix + $"PINS {key} {id}\r\n";
        Assert.True(page.Length <= GameLinkProtocol.MaxRequestBytes);
        Assert.Equal(GameLinkParseResult.Ok, Read(page, out var next));
        Assert.Equal(key, next.WorldKey);
        Assert.Equal(Guid.ParseExact(id, "N"), next.PinId);
        Assert.Equal(GameLinkParseResult.BadRequest, Read(Prefix + $"PINS {key} -1\n", out _));
        Assert.Equal(GameLinkParseResult.BadRequest, Read(Prefix + $"PINS {key} {id} extra\n", out _));
        Assert.Equal(GameLinkParseResult.Ok, Read(Prefix + $"PINSACK {id}\n", out var ack));
        Assert.Equal(Guid.ParseExact(id, "N"), ack.PinId);
    }

    [Theory]
    [InlineData("PINS ")]
    [InlineData("PINS a")]
    [InlineData("PINSACK")]
    [InlineData("PINSACK -1")]
    [InlineData("PINSACK 00000000000000000000000000000000")]
    [InlineData("PINSACK 0123456789ABCDEF0123456789ABCDEF")]
    [InlineData("PINSACK 01234567-89ab-cdef-0123-456789abcdef")]
    [InlineData("PINSACK 0123456789abcdef0123456789abcdef extra")]
    public void PinsRejectMalformedRequestsAfterCheckingTheToken(string command)
    {
        Assert.Equal(GameLinkParseResult.BadRequest, Read(Prefix + command + "\n", out _));
        Assert.Equal(GameLinkParseResult.InvalidToken,
            Read("GNOSTICLINK 3 1123456789abcdef0123456789abcdef " + command + "\n", out _));
    }

    [Fact]
    public void ANewSessionRejectsTheLastSessionsToken()
    {
        string previous = GameLinkProtocol.CreateSessionToken();
        string current = GameLinkProtocol.CreateSessionToken();
        Assert.True(GameLinkProtocol.IsSessionToken(previous));
        Assert.True(GameLinkProtocol.IsSessionToken(current));
        using var stream = new MemoryStream(Encoding.ASCII.GetBytes($"GNOSTICLINK 2 {previous} STATUS\n"));
        Assert.Equal(GameLinkParseResult.InvalidToken, GameLinkProtocol.ReadRequest(stream, current, out _));
    }

    [Fact]
    public void PictureFitsTheRequestLimitWithSixMaximumLengthCoordinates()
    {
        const string line = Prefix + "PICTURE -2147483648 -2147483648 -2147483648 -2147483648 -2147483648 -2147483648\r\n";
        Assert.True(line.Length <= GameLinkProtocol.MaxRequestBytes);
        Assert.Equal(GameLinkParseResult.Ok, Read(line, out _));
    }

    [Fact]
    public void PictureParsesCameraAndLookInXyzOrder()
    {
        Assert.Equal(GameLinkParseResult.Ok, Read(Prefix + "PICTURE -10 +90 -20 30 40 50\n", out var request));
        Assert.Equal(GameLinkRequestKind.Picture, request.Kind);
        Assert.Equal((-10, 90, -20, 30, 40, 50), (request.X, request.Y, request.Z, request.LookX, request.LookY, request.LookZ));
    }

    [Theory]
    [InlineData("1 2 3 4 5")]
    [InlineData("1 2 3 4 5 6 ")]
    [InlineData("1 2 3 4 5 6 extra")]
    [InlineData("1 2 3 4  5 6")]
    [InlineData("1 2 3 4 5.1 6")]
    [InlineData("1 2 3 4 5 2147483648")]
    [InlineData("1 2 3 4 5 picture.png")]
    public void PictureRejectsAnythingExceptSixIntegers(string arguments) =>
        Assert.Equal(GameLinkParseResult.BadRequest, Read(Prefix + $"PICTURE {arguments}\n", out _));

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void StatusAcceptsEitherLineEnding(string ending)
    {
        Assert.Equal(GameLinkParseResult.Ok, Read(Prefix + "STATUS" + ending, out var request));
        Assert.Equal(GameLinkRequestKind.Status, request.Kind);
    }

    [Theory]
    [InlineData("n", "n")]
    [InlineData("ne", "ne")]
    [InlineData("e", "e")]
    [InlineData("se", "se")]
    [InlineData("s", "s")]
    [InlineData("sw", "sw")]
    [InlineData("w", "w")]
    [InlineData("nw", "nw")]
    [InlineData("-", null)]
    public void TeleportParsesIntegerCoordinatesAndAllowlistedFacing(string token, string? facing)
    {
        Assert.Equal(GameLinkParseResult.Ok,
            Read(Prefix + $"TELEPORT -2147483648 +2147483647 {token}\n", out var request));
        Assert.Equal(GameLinkRequestKind.Teleport, request.Kind);
        Assert.Equal(int.MinValue, request.X);
        Assert.Equal(int.MaxValue, request.Z);
        Assert.Equal(facing, request.Facing);
        Assert.Null(request.PrefabName);
    }

    [Theory]
    [InlineData("Farm_16-west")]
    [InlineData("a")]
    public void WaypointKeepsTheExactPrefabName(string name)
    {
        Assert.Equal(GameLinkParseResult.Ok, Read(Prefix + $"WAYPOINT 70 -300 {name}\n", out var request));
        Assert.Equal(GameLinkRequestKind.Waypoint, request.Kind);
        Assert.Equal(70, request.X);
        Assert.Equal(-300, request.Z);
        Assert.Equal(name, request.PrefabName);
    }

    [Fact]
    public void WaypointNameLimitIs64Characters()
    {
        string name = new('a', 64);
        Assert.Equal(GameLinkParseResult.Ok, Read(Prefix + $"WAYPOINT 0 0 {name}\n", out _));
        Assert.Equal(GameLinkParseResult.BadRequest, Read(Prefix + $"WAYPOINT 0 0 {name}a\n", out _));
    }

    [Theory]
    [InlineData("GNOSTICLINK 1 " + SessionToken + " STATUS\n")]
    [InlineData("GNOSTICLINK 200 " + SessionToken + " TELEPORT 0 0 -\n")]
    public void OtherVersionsAreUnsupported(string line)
    {
        Assert.Equal(GameLinkParseResult.UnsupportedProtocol, Read(line, out _));
    }

    [Theory]
    [InlineData(Prefix + "STATUS")]
    [InlineData(Prefix + "STATUS\r")]
    [InlineData(Prefix + "STATUS \n")]
    [InlineData("GNOSTICLINK  " + SessionToken + " STATUS\n")]
    [InlineData("GNOSTICLINK\t2  " + SessionToken + " STATUS\n")]
    [InlineData("gnosticlink 2 " + SessionToken + " STATUS\n")]
    [InlineData("GNOSTICLINK x " + SessionToken + " STATUS\n")]
    [InlineData(Prefix + "EXEC teleport 1 2 n\n")]
    [InlineData(Prefix + "TELEPORT 1 2\n")]
    [InlineData(Prefix + "TELEPORT 1 2 n admin\n")]
    [InlineData(Prefix + "TELEPORT 1 2 n;admin\n")]
    [InlineData(Prefix + "TELEPORT 1 2 north\n")]
    [InlineData(Prefix + "TELEPORT 1 2 N\n")]
    [InlineData(Prefix + "TELEPORT 1.5 2 n\n")]
    [InlineData(Prefix + "TELEPORT 1\0 2 n\n")]
    [InlineData(Prefix + "TELEPORT 2147483648 2 n\n")]
    [InlineData(Prefix + "TELEPORT 1 -2147483649 n\n")]
    [InlineData(Prefix + "WAYPOINT 1 2 \n")]
    [InlineData(Prefix + "WAYPOINT 1 2 farm/16\n")]
    [InlineData(Prefix + "WAYPOINT 1 2 farm.16\n")]
    [InlineData(Prefix + "WAYPOINT 1 2 café\n")]
    [InlineData("\uFEFF" + Prefix + "STATUS\n")]
    public void RejectsNonProtocolRequests(string line)
    {
        Assert.Equal(GameLinkParseResult.BadRequest, Read(line, out _));
    }

    [Theory]
    [InlineData(160, true)]
    [InlineData(161, false)]
    public void ReadsAtMost160BytesIncludingTerminator(int length, bool accepted)
    {
        const string start = Prefix + "TELEPORT ";
        const string end = " 0 -\n";
        string line = start + new string('0', length - start.Length - end.Length) + end;
        Assert.Equal(length, line.Length);
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(line));
        Assert.Equal(accepted ? GameLinkParseResult.Ok : GameLinkParseResult.BadRequest,
            GameLinkProtocol.ReadRequest(stream, SessionToken, out _));
        Assert.Equal(160, stream.Position);
    }

    [Fact]
    public void ReadsOneRequestEvenIfMoreLinesArriveTogether()
    {
        Assert.Equal(GameLinkParseResult.Ok,
            Read(Prefix + "STATUS\n" + Prefix + "TELEPORT 1 2 n\n", out var request));
        Assert.Equal(GameLinkRequestKind.Status, request.Kind);
    }

    private static GameLinkParseResult Read(string line, out GameLinkRequest request)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(line));
        return GameLinkProtocol.ReadRequest(stream, SessionToken, out request);
    }
}
