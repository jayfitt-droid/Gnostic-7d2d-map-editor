using System.Globalization;
using System.Numerics;
using System.Text;

namespace MapEditor.Core.GameLink;

internal sealed class GameLinkFlightRequest(string world, float speed, IReadOnlyList<Vector3> points)
{
    internal const int MaximumPoints = 8192;
    internal const float MaximumHeight = 255f;
    private const int MaxBytes = 1 << 20;
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

    public string World { get; } = world;
    public float Speed { get; } = speed;
    public IReadOnlyList<Vector3> Points { get; } = points;

    public string Write(string directory, DateTimeOffset now)
    {
        if (!GameLinkOpenRequest.IsFolderName(World) || !ValidSpeed(Speed) ||
            Points.Count < 2 || Points.Count > MaximumPoints || !Points.All(ValidPoint))
            throw new ArgumentException("Invalid camera flight.");

        string id = GameLinkProtocol.CreateOperationId();
        Directory.CreateDirectory(directory);
        using var file = new FileStream(RequestPath(directory, id), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using var writer = new StreamWriter(file, Utf8, 4096, leaveOpen: true);
            writer.WriteLine(now.Add(Lifetime).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
            writer.WriteLine(World);
            writer.WriteLine(Speed.ToString("R", CultureInfo.InvariantCulture));
            foreach (var point in Points)
                writer.WriteLine(FormattableString.Invariant($"{point.X:R} {point.Y:R} {point.Z:R}"));
        }
        catch
        {
            file.Dispose();
            Delete(directory, id);
            throw;
        }
        return id;
    }

    public static string? Take(string directory, string id, DateTimeOffset now, out GameLinkFlightRequest? request)
    {
        request = null;
        if (!GameLinkProtocol.IsOperationId(id)) return "bad_request";
        try
        {
            using var file = new FileStream(RequestPath(directory, id), FileMode.Open, FileAccess.Read,
                FileShare.None, 4096, FileOptions.DeleteOnClose);
            if (file.Length > MaxBytes) return "bad_request";
            using var reader = new StreamReader(file, Utf8, detectEncodingFromByteOrderMarks: false);
            if (!long.TryParse(reader.ReadLine(), NumberStyles.None, CultureInfo.InvariantCulture, out long expiry))
                return "bad_request";
            if (expiry <= now.ToUnixTimeSeconds() || expiry > now.Add(Lifetime).ToUnixTimeSeconds())
                return "expired";
            string? world = reader.ReadLine();
            if (world is null || !GameLinkOpenRequest.IsFolderName(world) ||
                !TryFloat(reader.ReadLine(), out float speed) || !ValidSpeed(speed)) return "bad_request";

            var points = new List<Vector3>();
            while (reader.ReadLine() is { } line)
            {
                string[] fields = line.Split(' ');
                if (points.Count == MaximumPoints || fields.Length != 3 ||
                    !TryFloat(fields[0], out float x) || !TryFloat(fields[1], out float y) ||
                    !TryFloat(fields[2], out float z)) return "bad_request";
                var point = new Vector3(x, y, z);
                if (!ValidPoint(point)) return "bad_request";
                if (points.Count == 0 || points[points.Count - 1] != point) points.Add(point);
            }
            if (points.Count < 2) return "bad_request";
            request = new(world, speed, points);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return "bad_request";
        }
    }

    public static void Delete(string directory, string id)
    {
        try { File.Delete(RequestPath(directory, id)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
    }

    internal static string RequestPath(string directory, string id) => Path.Combine(directory, "flight-" + id + ".txt");

    private static bool TryFloat(string? text, out float value) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static bool ValidSpeed(float speed) => speed >= 2 && speed <= 60;

    private static bool ValidPoint(Vector3 p) =>
        GameLinkRebuildArea.IsValidPosition(p.X) && GameLinkRebuildArea.IsValidPosition(p.Z) &&
        p.Y >= 0 && p.Y <= MaximumHeight;
}
