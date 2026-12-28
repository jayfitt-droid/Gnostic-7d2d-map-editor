using System.Numerics;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using MapEditor.App.Map;
using MapEditor.Core.GameLink;
using MapEditor.Core.Model;

namespace MapEditor.App.Editing;

/// <summary>A camera path in the panel's picker. A renamed path gives a new choice, so the picker shows the new name.</summary>
public sealed record CameraPathChoice(CameraPathSettings Path, string Name)
{
    public override string ToString() => Name;
}

/// <summary>Edits the project's camera paths without changing the world or its undo history.</summary>
public sealed partial class CameraPathToolController : ObservableObject
{
    private readonly MapView _map;
    private readonly MainViewModel _vm;
    private readonly Func<CameraPathList> _paths;
    private readonly Action _changed;
    private readonly Action _updatePlay;
    private readonly Action<Rect> _showArea;
    private const double LineGrabPixels = 6;
    private int? _selected;
    // The other paths with their lines. Null after a change: a drag must not build them again on each move.
    private (CameraPathSettings[] Paths, IReadOnlyList<Vector2>[] Lines, Point[][] MapLines)? _others;
    private CameraPathChoice[] _choices = [];
    private bool _choicesChanging;
    // The last click selected a path, so the second click of a double-click must not add a point to it.
    private bool _clickedPath;
    private Point? _press;
    private Point? _dragPoint;

    public CameraPathToolController(MapView map, MainViewModel vm, Func<CameraPathList> paths,
        Action changed, Action updatePlay, Action<Rect> showArea)
    {
        _map = map;
        _vm = vm;
        _paths = paths;
        _changed = changed;
        _updatePlay = updatePlay;
        _showArea = showArea;
        _choices = CurrentChoices();
        map.ToolInput += OnToolInput;
    }

    private CameraPathSettings Settings => _paths().Current;

    private bool Active => _vm.IsCameraPathTool && _vm.IsWorldMode && _map.Renderer is not null;
    public bool CanEdit => Active && !_vm.IsBusy;

    public GameLinkFlightPath? Flight { get; private set; }

    [ObservableProperty] private string _measurement = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanPlay))] private string? _playReason = "Add at least two distinct points.";

    public bool CanPlay => PlayReason is null;
    public bool CanClear => CanEdit && Settings.Points.Count > 0;
    public bool CanDeletePath => CanEdit && _paths().CanDelete;

    public IReadOnlyList<CameraPathChoice> Choices => _choices;

    public CameraPathChoice? SelectedChoice
    {
        get => _choicesChanging ? null : _choices.FirstOrDefault(c => c.Path == Settings);
        set
        {
            // The picker sends null while its items change.
            if (value is not null && Select(value.Path)) ShowOnMap();
        }
    }

    public int Height
    {
        get => Settings.Height;
        set
        {
            if (!CanEdit || value == Height || value is < 5 or > 300) return;
            Settings.Height = value;
            OnPropertyChanged(nameof(Height));
            Changed();
        }
    }

    public int Speed
    {
        get => Settings.Speed;
        set
        {
            if (!CanEdit || value == Speed || value is < 2 or > 60) return;
            Settings.Speed = value;
            OnPropertyChanged(nameof(Speed));
            Changed();
        }
    }

    /// <summary>Selects another path. This is not an edit: the project keeps its saved state.</summary>
    /// <returns>False if the path was already selected, or can't be selected now.</returns>
    public bool Select(CameraPathSettings path)
    {
        if (!CanEdit || !_paths().Select(path)) return false;
        ResetSelection();
        return true;
    }

    /// <summary>Moves the map to show the whole selected path. A path with no points leaves the view alone.</summary>
    public void ShowOnMap()
    {
        if (CanEdit && _map.Renderer?.World is { } world && GameLinkFlightPath.MapBounds(world, Settings) is var (min, max))
            _showArea(new Rect(new Point(min.X, min.Y), new Point(max.X, max.Y)));
    }

    public void AddPath()
    {
        if (!CanEdit) return;
        _paths().Add();
        _changed();
        ResetSelection();
    }

    public void RenamePath(CameraPathSettings path, string name)
    {
        if (!CanEdit || !_paths().Rename(path, name)) return;
        _changed();
        // The route is the same, so a flight that is about to start carries on.
        UpdateChoices();
    }

    public void DeletePath(CameraPathSettings path)
    {
        if (!CanEdit || !_paths().Delete(path)) return;
        _changed();
        ResetSelection();
    }

    private CameraPathChoice[] CurrentChoices() => [.. _paths().Paths.Select(p => new CameraPathChoice(p, p.Name))];

    private void UpdateChoices()
    {
        var choices = CurrentChoices();
        // New items while the picker is choosing one would disturb it.
        if (!choices.SequenceEqual(_choices))
        {
            _choices = choices;
            // The picker reads the selection back while it takes its new items. If it gets one then, its closed box stays blank.
            _choicesChanging = true;
            OnPropertyChanged(nameof(Choices));
            _choicesChanging = false;
        }
        OnPropertyChanged(nameof(SelectedChoice));
    }

    public void ResetSelection()
    {
        _selected = null;
        _press = _dragPoint = null;
        UpdateChoices();
        OnPropertyChanged(nameof(Height));
        OnPropertyChanged(nameof(Speed));
        Refresh();
    }

    public bool Cancel()
    {
        if (_press is null && _selected is null) return false;
        ResetSelection();
        return true;
    }

    public bool RemoveAt(Point point) => CanEdit && Hit(point) is { } index && Remove(index);

    public bool DeleteSelected() => CanEdit && !HasPress && _selected is { } index && Remove(index);

    public void Clear()
    {
        if (!CanClear) return;
        Settings.Points.Clear();
        _selected = null;
        _press = _dragPoint = null;
        Changed();
    }

    private bool Remove(int index)
    {
        Settings.Points.RemoveAt(index);
        _selected = null;
        Changed();
        return true;
    }

    private int? Hit(Point point)
    {
        var screen = _map.MapToScreen(point);
        var points = Settings.Points;
        double nearest = 9 * 9;
        int? hit = null;
        for (int i = 0; i < points.Count; i++)
        {
            double distance = (_map.MapToScreen(new Point(points[i].X, points[i].Y)) - screen).LengthSquared;
            if (distance > nearest) continue;
            nearest = distance;
            hit = i;
        }
        return hit;
    }

    private CameraPathSettings? OtherPathAt(Point point) =>
        _others is { } others && CameraPathList.NearestLine(others.Lines, new((float)point.X, (float)point.Y),
            (float)(LineGrabPixels / _map.Scale)) is { } index ? others.Paths[index] : null;

    private void OnToolInput(object? sender, ToolInputEventArgs e)
    {
        if (!Active || _map.Renderer?.World is not { } world) return;
        Point point = e.MapPoint;
        switch (e.Phase)
        {
            case ToolPhase.Down when CanEdit && new Rect(0, 0, world.Size, world.Size).Contains(point):
                if (_clickedPath && e.ClickCount > 1) break;
                _clickedPath = false;
                _press = point;
                _selected = Hit(point);
                Show();
                break;
            case ToolPhase.Move when CanEdit && _press is not null && _selected is not null && e.DragThresholdPassed:
                _dragPoint = Clamp(point, world);
                Show();
                break;
            case ToolPhase.Up when _press is { } start:
                _press = _dragPoint = null;
                if (CanEdit && !e.CaptureLost)
                {
                    var points = Settings.Points;
                    if (_selected is { } index && e.DragThresholdPassed)
                    {
                        var end = Clamp(point, world);
                        points[index] = new(end.X, end.Y);
                        Changed();
                        return;
                    }
                    if (_selected is null && !e.DragThresholdPassed)
                    {
                        if (OtherPathAt(start) is { } other)
                        {
                            Select(other);
                            _clickedPath = true;
                            return;
                        }
                        var end = Clamp(start, world);
                        points.Add(new(end.X, end.Y));
                        _selected = points.Count - 1;
                        Changed();
                        return;
                    }
                }
                Refresh();
                break;
        }
    }

    private static Point Clamp(Point point, World world) =>
        new(Math.Clamp(point.X, 0, world.Size - 1), Math.Clamp(point.Y, 1, world.Size - 1));

    private void Changed()
    {
        _changed();
        Refresh();
    }

    public void Refresh()
    {
        _others = null;
        Show();
    }

    private void Show()
    {
        Flight = null;
        _map.CameraPath = null;
        if (Active && _map.Renderer?.World is { } world)
        {
            var settings = Settings;
            if (_dragPoint is { } point && _selected is { } index)
            {
                settings = settings.Clone();
                settings.Points[index] = new(point.X, point.Y);
            }
            var flight = GameLinkFlightPath.Build(world, settings);
            Flight = flight;
            var points = settings.Points.Select(p => new Point(p.X, p.Y)).ToArray();
            var others = _others ??= OtherLines(world);
            _map.CameraPath = new(MapPoints(flight.MapPoints(world)), points, _selected, others.MapLines);
            Measurement = flight.TooLong
                ? "Path is too long."
                : $"{flight.Length:N0} m  /  {FormatDuration(flight.Duration)}";
        }
        // The distance and time are on the map card (#776).
        _vm.CameraPathFacts = Flight is { Points.Count: > 0 } or { TooLong: true } ? Measurement : "";
        OnPropertyChanged(nameof(CanClear));
        OnPropertyChanged(nameof(CanDeletePath));
        _updatePlay();
    }

    private (CameraPathSettings[], IReadOnlyList<Vector2>[], Point[][]) OtherLines(World world)
    {
        var current = Settings;
        CameraPathSettings[] paths = [.. _paths().Paths.Where(p => p != current)];
        IReadOnlyList<Vector2>[] lines = [.. paths.Select(p => GameLinkFlightPath.MapLine(world, p))];
        return (paths, lines, [.. lines.Select(MapPoints)]);
    }

    private static Point[] MapPoints(IReadOnlyList<Vector2> line) => [.. line.Select(p => new Point(p.X, p.Y))];

    private static string FormatDuration(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Round(seconds));
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time:mm\\:ss}" : $"{time:m\\:ss}";
    }

    public bool HasPress => _press is not null;
}
