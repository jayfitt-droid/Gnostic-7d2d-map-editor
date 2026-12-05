namespace MapEditor.Core.GameLink;

public readonly record struct GameLinkTrailPoint(double MapX, double MapY);

public sealed class GameLinkTrailSegment
{
    private readonly List<GameLinkTrailPoint> _points = [];

    internal GameLinkTrailSegment() => Points = _points.AsReadOnly();

    public IReadOnlyList<GameLinkTrailPoint> Points { get; }
    public GameLinkTrailPoint Min { get; private set; }
    public GameLinkTrailPoint Max { get; private set; }

    internal void Add(GameLinkTrailPoint point)
    {
        if (_points.Count == 0) Min = Max = point;
        else ExtendBounds(point);
        _points.Add(point);
    }

    internal void TrimStart(int count)
    {
        _points.RemoveRange(0, count);
        Min = Max = _points[0];
        foreach (var point in _points) ExtendBounds(point);
    }

    private void ExtendBounds(GameLinkTrailPoint point)
    {
        Min = new(Math.Min(Min.MapX, point.MapX), Math.Min(Min.MapY, point.MapY));
        Max = new(Math.Max(Max.MapX, point.MapX), Math.Max(Max.MapY, point.MapY));
    }
}

/// <summary>In-memory path for the current Game Link world and save.</summary>
public sealed class GameLinkTrail
{
    public const int PointLimit = 100_000;
    private const int TrimBatchSize = 1_024;
    private const double MinimumDistance = 2;
    private const double JumpDistance = 150;

    private readonly List<GameLinkTrailSegment> _segments = [];
    private string? _world;
    private string? _save;
    private bool _startSegment = true;

    public GameLinkTrail() => Segments = _segments.AsReadOnly();

    public IReadOnlyList<GameLinkTrailSegment> Segments { get; }
    public int PointCount { get; private set; }

    public bool Add(string world, string save, double mapX, double mapY)
    {
        if (!string.Equals(world, _world, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(save, _save, StringComparison.OrdinalIgnoreCase))
        {
            Clear();
            _world = world;
            _save = save;
        }

        if (!_startSegment)
        {
            var last = _segments[^1].Points[^1];
            double dx = mapX - last.MapX;
            double dy = mapY - last.MapY;
            double distanceSquared = dx * dx + dy * dy;
            if (distanceSquared < MinimumDistance * MinimumDistance) return false;
            _startSegment = distanceSquared > JumpDistance * JumpDistance;
        }

        if (_startSegment) _segments.Add(new GameLinkTrailSegment());
        _segments[^1].Add(new GameLinkTrailPoint(mapX, mapY));
        _startSegment = false;
        PointCount++;
        if (PointCount > PointLimit) TrimOldestPoints();
        return true;
    }

    public void Break() => _startSegment = true;

    public void Clear()
    {
        _segments.Clear();
        PointCount = 0;
        _world = _save = null;
        Break();
    }

    // Drop the oldest points in batches to avoid shifting the entire list on each poll at the cap.
    private void TrimOldestPoints()
    {
        int remaining = TrimBatchSize;
        int wholeSegments = 0;
        while (_segments[wholeSegments].Points.Count <= remaining)
        {
            remaining -= _segments[wholeSegments].Points.Count;
            wholeSegments++;
        }
        if (remaining > 0) _segments[wholeSegments].TrimStart(remaining);
        _segments.RemoveRange(0, wholeSegments);
        PointCount -= TrimBatchSize;
    }
}
