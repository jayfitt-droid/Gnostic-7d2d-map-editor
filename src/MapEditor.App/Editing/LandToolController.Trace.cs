using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using MapEditor.App.Map;
using MapEditor.Core.Messages;
using MapEditor.Core.Ops;
using LandTrace = MapEditor.Core.Ops.LandTrace;

namespace MapEditor.App.Editing;

public sealed partial class LandToolController
{
    private readonly ConditionalWeakTable<byte[], Task<(TracePixels Pixels, TraceKind Kind)>> _traceCache = new();
    private PictureTraceSession? _pictureTrace;
    private Task _pictureTraceWorker = Task.CompletedTask;
    private int _traceRequests;
    private bool _traceClick;

    private sealed class PictureTraceSession(LandGuide placement)
    {
        public LandGuide Placement { get; } = placement;
        public List<(double X, double Y)> Flips { get; } = [];
        public TracePixels? Pixels { get; set; }
        public uint? SeaColour { get; set; }
        public LandMask? Mask { get; set; }
        public bool Applying { get; set; }
        public bool SeaLevelSuggested { get; set; }
    }

    public IReadOnlyDictionary<TraceKind, string> TraceKinds { get; } = new Dictionary<TraceKind, string>
    {
        [TraceKind.Transparency] = "Transparent areas",
        [TraceKind.Brightness] = "Brightness",
        [TraceKind.Outline] = "Outline drawing",
        [TraceKind.Colour] = "Sea colour",
        [TraceKind.Photo] = "Photo of a drawing",
        [TraceKind.Heightmap] = "Heightmap",
    };

    public bool IsTracing => _pictureTrace is not null;
    public bool CanUseLandTools => !IsTracing;
    public bool CanChangeTrace => _pictureTrace is { Pixels: not null, Applying: false };
    public bool CanApplyTrace => CanChangeTrace && (_pictureTrace?.Mask is not null || !_pictureTraceWorker.IsCompleted);
    public bool CanPickSeaColour => TraceKindChoice == TraceKind.Colour;
    public bool ShowsSeaLevel => TraceKindChoice == TraceKind.Heightmap;
    public bool ShowsTraceTolerance => !ShowsSeaLevel;
    public bool HasSmallTraceIslands => SmallTraceIslands > 0;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanPickSeaColour), nameof(ShowsSeaLevel), nameof(ShowsTraceTolerance))]
    private TraceKind _traceKindChoice;
    [ObservableProperty] private int _traceTolerance = 50;
    [ObservableProperty] private int _traceSeaLevel = 50;
    [ObservableProperty] private bool _traceKeepInlandLakes;
    [ObservableProperty] private int _traceCleanUp = 30;
    [ObservableProperty] private int _traceSmooth = 20;
    [ObservableProperty] private bool _traceInvert;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Instruction))] private bool _pickSeaColour;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSmallTraceIslands), nameof(SmallTraceIslandsText))]
    private int _smallTraceIslands;

    public string SmallTraceIslandsText => SmallTraceIslands == 1
        ? "1 island is smaller than about 360 × 360 m and will be removed. Draw it larger or join it to other land."
        : $"{SmallTraceIslands} islands are smaller than about 360 × 360 m and will be removed. Draw them larger or join them to other land.";

    partial void OnTraceKindChoiceChanged(TraceKind value)
    {
        PickSeaColour = false;
        if (value == TraceKind.Heightmap && _pictureTrace is { Pixels: { } pixels, SeaLevelSuggested: false } session)
        {
            session.SeaLevelSuggested = true;
            int seaLevel = LandTrace.SuggestSeaLevel(pixels);
            if (TraceSeaLevel != seaLevel)
            {
                TraceSeaLevel = seaLevel;
                return;
            }
        }
        QueuePictureTrace();
    }

    partial void OnTraceToleranceChanged(int value) => QueuePictureTrace();
    partial void OnTraceSeaLevelChanged(int value) => QueuePictureTrace();
    partial void OnTraceKeepInlandLakesChanged(bool value) => QueuePictureTrace();
    partial void OnTraceCleanUpChanged(int value) => QueuePictureTrace();
    partial void OnTraceSmoothChanged(int value) => QueuePictureTrace();
    partial void OnTraceInvertChanged(bool value) => QueuePictureTrace();

    /// <summary>Opens a trace session and picks the initial picture classification.</summary>
    public async Task StartTrace()
    {
        if (_guide is not { } guide || _history is null || IsDraggingOrTracing || IsImportingPicture || vm.IsBusy) return;
        PictureVisible = true;
        SelectedIndex = -1;
        ClearTrace();
        var session = new PictureTraceSession(guide.Clone());
        _pictureTrace = session;
        TraceTolerance = 50;
        TraceSeaLevel = 50;
        TraceKeepInlandLakes = false;
        TraceCleanUp = 30;
        TraceSmooth = 20;
        TraceInvert = false;
        PickSeaColour = false;
        OnTraceSessionChanged();
        vm.Status = "Reading the picture for tracing...";
        try
        {
            var (pixels, kind) = await _traceCache.GetValue(guide.Image, bytes => Task.Run(() =>
            {
                var source = Decode(bytes, guide.PixelWidth, guide.PixelHeight, maxSide: 2048);
                var bitmap = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
                int stride = bitmap.PixelWidth * 4;
                var bgra = new byte[stride * bitmap.PixelHeight];
                bitmap.CopyPixels(bgra, stride, 0);
                var data = new TracePixels(bitmap.PixelWidth, bitmap.PixelHeight, bgra);
                return (data, LandTrace.Guess(data));
            }));
            if (_pictureTrace != session) return;
            TraceKindChoice = kind;
            session.Pixels = pixels;
            vm.Status = "Adjust the trace, then click Apply trace.";
            QueuePictureTrace();
        }
        catch (Exception ex) when (IsDecodeError(ex))
        {
            _traceCache.Remove(guide.Image);
            if (_pictureTrace != session) return;
            CancelPictureTrace();
            vm.Report("Could not read the guide picture for tracing.", MessageKind.Warning);
        }
    }

    private void QueuePictureTrace()
    {
        if (_pictureTrace?.Pixels is null) return;
        _traceRequests++;
        if (_pictureTraceWorker.IsCompleted) _pictureTraceWorker = RenderPictureTraceAsync();
        OnTraceAvailabilityChanged();
    }

    private async Task RenderPictureTraceAsync()
    {
        while (_pictureTrace is { Pixels: { } pixels } session)
        {
            int request = _traceRequests, size = _size;
            var options = new TraceOptions
            {
                Kind = TraceKindChoice, Tolerance = TraceTolerance, CleanUp = TraceCleanUp, Smooth = TraceSmooth,
                SeaLevel = TraceSeaLevel, KeepInlandLakes = TraceKeepInlandLakes,
                Invert = TraceInvert, SeaColour = session.SeaColour, Flips = session.Flips.ToArray(),
            };
            try
            {
                var (mask, image, small) = await Task.Run(() =>
                {
                    var land = LandTrace.Run(pixels, options);
                    var mask = LandTrace.ToMask(land, pixels.Width, pixels.Height, session.Placement, size, 0,
                        options.CleanUp, options.Smooth, options.Flips);
                    return (mask, TraceImage(mask), LandTrace.SmallIslands(mask, size));
                });
                if (request != _traceRequests || _pictureTrace != session) continue;
                session.Mask = mask;
                SmallTraceIslands = small;
                if (map.LandPreview is { } preview)
                    map.LandPreview = preview with { PictureTrace = new(image, PictureRect(session.Placement)) };
            }
            catch (Exception ex)
            {
                App.LogError(ex);
                if (request != _traceRequests || _pictureTrace != session) continue;
                session.Mask = null;
                SmallTraceIslands = 0;
                if (map.LandPreview is { } preview) map.LandPreview = preview with { PictureTrace = null };
                vm.Report("Could not preview the picture trace.", MessageKind.Warning);
            }
            break;
        }
        // The task must finish before notifying CanApplyTrace, which also checks for pending work.
        _ = map.Dispatcher.BeginInvoke(OnTraceAvailabilityChanged);
    }

    private static BitmapSource TraceImage(LandMask mask)
    {
        var cells = mask.Decode()!;
        int width = mask.Width;
        var colours = new uint[cells.Length];
        for (int y = 0; y < width; y++)
            for (int x = 0; x < width; x++)
                colours[x + y * width] = cells[x + (width - 1 - y) * width] switch
                {
                    1 => 0x805fc253, -1 => 0x803260ca, _ => 0,
                };
        var bitmap = BitmapSource.Create(width, width, 96, 96, PixelFormats.Bgra32, null, colours, width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    private void PictureTraceInput(ToolInputEventArgs e)
    {
        if (!CanChangeTrace || _pictureTrace is not { Pixels: { } pixels } session) return;
        var rect = PictureRect(session.Placement);
        if (e.Phase == ToolPhase.Down) _traceClick = rect.Contains(e.MapPoint);
        if (e.Phase != ToolPhase.Up) return;
        bool click = _traceClick && !e.CaptureLost && !e.DragThresholdPassed && rect.Contains(e.MapPoint);
        _traceClick = false;
        if (!click) return;
        int x = Math.Min(pixels.Width - 1, (int)((e.MapPoint.X - rect.Left) / rect.Width * pixels.Width));
        int y = Math.Min(pixels.Height - 1, (int)((e.MapPoint.Y - rect.Top) / rect.Height * pixels.Height));
        if (CanPickSeaColour && PickSeaColour)
        {
            session.SeaColour = LandTrace.ColourAt(pixels, x, y);
            PickSeaColour = false;
        }
        else session.Flips.Add(((e.MapPoint.X - rect.Left) / rect.Width, (e.MapPoint.Y - rect.Top) / rect.Height));
        QueuePictureTrace();
    }

    public event EventHandler? PictureTraced;

    /// <summary>Waits for the current settings, then adds the trace as one draft edit.</summary>
    public async Task ApplyPictureTrace()
    {
        if (vm.IsBusy || !CanApplyTrace || _pictureTrace is not { } session || _history is not { } history) return;
        session.Applying = true;
        OnTraceAvailabilityChanged();
        await _pictureTraceWorker;
        if (_pictureTrace != session) return;
        if (session.Mask is not { } mask)
        {
            session.Applying = false;
            OnTraceAvailabilityChanged();
            return;
        }
        history.AddMask(mask);
        ClosePictureTrace();
        Tool = LandTool.Brush;
        DrawingChanged(-1);
        vm.Status = "Traced the picture. Fix the coast with Brush and Erase.";
        PictureTraced?.Invoke(this, EventArgs.Empty);
    }

    public void CancelPictureTrace()
    {
        if (!IsTracing) return;
        ClosePictureTrace();
        if (PictureTool) ShowPictureStatus();
        else vm.Status = "Draw the land, then click Build World.";
    }

    private void ClosePictureTrace()
    {
        if (!IsTracing) return;
        _pictureTrace = null;
        _traceRequests++;
        _traceClick = false;
        SmallTraceIslands = 0;
        if (map.LandPreview is { } preview) map.LandPreview = preview with { PictureTrace = null };
        OnTraceSessionChanged();
    }

    private void OnTraceAvailabilityChanged()
    {
        OnPropertyChanged(nameof(CanChangeTrace));
        OnPropertyChanged(nameof(CanApplyTrace));
    }

    private void OnTraceSessionChanged()
    {
        OnPropertyChanged(nameof(IsTracing));
        OnPropertyChanged(nameof(CanUseLandTools));
        OnPropertyChanged(nameof(PanelTitle));
        OnPropertyChanged(nameof(Instruction));
        OnTraceAvailabilityChanged();
        ShowPicture();
        UpdateBrushCursor();
        map.Cursor = null;
        CommandManager.InvalidateRequerySuggested();
    }
}
