using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using MapEditor.App.Map;
using MapEditor.Core.GameLink;
using MapEditor.Core.Model;

namespace MapEditor.App.Editing;

/// <summary>Edits the project's camera path without changing the world or its undo history.</summary>
public sealed partial class CameraPathToolController : ObservableObject
{
    private readonly MapView _map;
    private readonly MainViewModel _vm;
    private readonly Func<CameraPathSettings> _settings;
    private readonly Action _changed;
    private readonly Action _updatePlay;
    private int? _selected;
    private Point? _press;
    private Point? _dragPoint;

    public CameraPathToolController(MapView map, MainViewModel vm, Func<CameraPathSettings> settings,
        Action changed, Action updatePlay)
    {
        _map = map;
        _vm = vm;
        _settings = settings;
        _changed = changed;
        _updatePlay = updatePlay;
        map.ToolInput += OnToolInput;
    }

    private bool Active => _vm.IsCameraPathTool && _vm.IsWorldMode && _map.Renderer is not null;
    private bool CanEdit => Active && !_vm.IsBusy;

    public GameLinkFlightPath? Flight { get; private set; }

    [ObservableProperty] private string _measurement = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanPlay))] private string? _playReason = "Add at least two distinct points.";

    public bool CanPlay => PlayReason is null;
    public bool CanClear => CanEdit && _settings().Points.Count > 0;

    public int Height
    {
        get => _settings().Height;
        set
        {
            if (!CanEdit || value == Height || value is < 5 or > 300) return;
            _settings().Height = value;
            OnPropertyChanged(nameof(Height));
            Changed();
        }
    }

    public int Speed
    {
        get => _settings().Speed;
        set
        {
            if (!CanEdit || value == Speed || value is < 2 or > 60) return;
            _settings().Speed = value;
            OnPropertyChanged(nameof(Speed));
            Changed();
        }
    }

    public void ResetSelection()
    {
        _selected = null;
        _press = _dragPoint = null;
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
        _settings().Points.Clear();
        _selected = null;
        _press = _dragPoint = null;
        Changed();
    }

    private bool Remove(int index)
    {
        _settings().Points.RemoveAt(index);
        _selected = null;
        Changed();
        return true;
    }

    private int? Hit(Point point)
    {
        var screen = _map.MapToScreen(point);
        var points = _settings().Points;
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

    private void OnToolInput(object? sender, ToolInputEventArgs e)
    {
        if (!Active || _map.Renderer?.World is not { } world) return;
        Point point = e.MapPoint;
        switch (e.Phase)
        {
            case ToolPhase.Down when CanEdit && new Rect(0, 0, world.Size, world.Size).Contains(point):
                _press = point;
                _selected = Hit(point);
                Refresh();
                break;
            case ToolPhase.Move when CanEdit && _press is not null && _selected is not null && e.DragThresholdPassed:
                _dragPoint = Clamp(point, world);
                Refresh();
                break;
            case ToolPhase.Up when _press is { } start:
                _press = _dragPoint = null;
                if (CanEdit && !e.CaptureLost)
                {
                    var points = _settings().Points;
                    if (_selected is { } index && e.DragThresholdPassed)
                    {
                        var end = Clamp(point, world);
                        points[index] = new(end.X, end.Y);
                        Changed();
                        return;
                    }
                    if (_selected is null && !e.DragThresholdPassed)
                    {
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
        Flight = null;
        _map.CameraPath = null;
        if (Active && _map.Renderer?.World is { } world)
        {
            var settings = _settings();
            if (_dragPoint is { } point && _selected is { } index)
            {
                settings = settings.Clone();
                settings.Points[index] = new(point.X, point.Y);
            }
            var flight = GameLinkFlightPath.Build(world, settings);
            Flight = flight;
            var points = settings.Points.Select(p => new Point(p.X, p.Y)).ToArray();
            var curve = flight.Points.Select(p => new Point(world.Size / 2 + p.X, world.Size - (world.Size / 2 + p.Z))).ToArray();
            _map.CameraPath = new(curve, points, _selected);
            Measurement = flight.TooLong
                ? "Path is too long."
                : $"{flight.Length:N0} m  /  {FormatDuration(flight.Duration)}";
        }
        // The distance and time are on the map card (#776).
        _vm.CameraPathFacts = Flight is { Points.Count: > 0 } or { TooLong: true } ? Measurement : "";
        OnPropertyChanged(nameof(CanClear));
        _updatePlay();
    }

    private static string FormatDuration(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Round(seconds));
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time:mm\\:ss}" : $"{time:m\\:ss}";
    }

    public bool HasPress => _press is not null;
}
