using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using MapEditor.App.Map;
using MapEditor.Core.Messages;
using MapEditor.Core.Ops;

namespace MapEditor.App.Editing;

public sealed partial class LandToolController
{
    // Decodes by picture bytes, shared while they run so a picture is never decoded twice at once.
    private readonly ConditionalWeakTable<byte[], Task<BitmapSource>> _pictureCache = new();
    // Changes only when Land mode starts or ends, so a decode that finishes late can tell.
    private int _landSession;
    private LandGuide? _guide;
    private BitmapSource? _picture;
    private PictureDrag? _pictureDrag;

    private sealed record PictureDrag(Point Start, Rect Bounds, Point? Handle);

    public event Action<LandGuide?>? PictureChanged;

    public bool PictureTool { get => Tool == LandTool.Picture; set { if (value) Tool = LandTool.Picture; } }
    public bool HasPicture => _guide is not null;
    public bool IsImportingPicture { get; private set; }

    public int PictureOpacity
    {
        get => _guide?.Opacity ?? 50;
        set
        {
            if (_guide is not { } guide || guide.Opacity == value) return;
            guide.Opacity = value;
            OnPropertyChanged();
            CommitPictureChange();
        }
    }

    public bool PictureVisible
    {
        get => _guide?.Visible ?? false;
        set
        {
            if (_guide is not { } guide || guide.Visible == value) return;
            guide.Visible = value;
            OnPropertyChanged();
            CommitPictureChange();
        }
    }

    /// <summary>Reads and decodes the picture off the UI thread. False when Land mode ended first.</summary>
    public async Task<bool> ImportPicture(string path)
    {
        int session = _landSession;
        IsImportingPicture = true;
        try
        {
            var guide = await Task.Run(() => LandGuide.FromFile(path));
            var bitmap = await DecodePicture(guide);
            if (session != _landSession) return false;
            guide.FitToMap(_size);
            SetPicture(guide, bitmap);
            // Don't cancel a stroke the user started while the picture was loading.
            if (!IsDraggingOrTracing) Tool = LandTool.Picture;
            CommitPictureChange();
            return true;
        }
        finally
        {
            IsImportingPicture = false;
        }
    }

    public void RemovePicture()
    {
        SetPicture(null, null);
        CommitPictureChange();
    }

    public void FitPicture()
    {
        if (_guide is not { } guide) return;
        _pictureDrag = null;
        guide.FitToMap(_size);
        CommitPictureChange();
    }

    /// <summary>True for the errors a picture that can't be decoded throws.</summary>
    public static bool IsDecodeError(Exception ex) => ex is FileFormatException or NotSupportedException
        or ArgumentException or IOException or OutOfMemoryException or System.Runtime.InteropServices.COMException;

    private async void LoadPicture(LandGuide? guide)
    {
        if (guide is null || _pictureCache.TryGetValue(guide.Image, out var cached) && cached.IsCompletedSuccessfully)
        {
            SetPicture(guide, guide is null ? null : await DecodePicture(guide));
            return;
        }

        // A large picture can take seconds to decode, so Land mode opens first and the picture follows.
        SetPicture(guide, null);
        int session = _landSession;
        try
        {
            var bitmap = await DecodePicture(guide);
            if (session != _landSession || _guide != guide) return;
            _picture = bitmap;
            ShowPicture();
        }
        catch (Exception ex) when (IsDecodeError(ex))
        {
            if (session != _landSession || _guide != guide) return;
            // The project keeps the picture; importing a new one replaces it.
            SetPicture(null, null);
            if (PictureTool) ShowPictureStatus();
            vm.Report("Could not show the guide picture. Import a picture to replace it.", MessageKind.Warning);
        }
    }

    private void SetPicture(LandGuide? guide, BitmapSource? bitmap)
    {
        CancelPictureTrace();
        _pictureDrag = null;
        _guide = guide;
        _picture = bitmap;
        OnPropertyChanged(nameof(HasPicture));
        OnPropertyChanged(nameof(Card));
        OnPropertyChanged(nameof(PictureOpacity));
        OnPropertyChanged(nameof(PictureVisible));
        ShowPicture();
    }

    private async Task<BitmapSource> DecodePicture(LandGuide guide)
    {
        var decode = _pictureCache.GetValue(guide.Image, bytes => Task.Run(() => Decode(bytes, guide.PixelWidth, guide.PixelHeight)));
        try
        {
            return await decode;
        }
        catch
        {
            // Let a later Edit land try again.
            _pictureCache.Remove(guide.Image);
            throw;
        }
    }

    private static BitmapSource Decode(byte[] bytes, int pixelWidth, int pixelHeight, int maxSide = 4096)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.StreamSource = stream;
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        int longSide = Math.Max(pixelWidth, pixelHeight);
        if (longSide > maxSide)
        {
            double scale = (double)maxSide / longSide;
            bitmap.DecodePixelWidth = Math.Max(1, (int)Math.Round(pixelWidth * scale));
            bitmap.DecodePixelHeight = Math.Max(1, (int)Math.Round(pixelHeight * scale));
        }
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    private void CommitPictureChange()
    {
        ShowPicture();
        PictureChanged?.Invoke(_guide);
        if (PictureTool) ShowPictureStatus();
    }

    private void ShowPictureStatus() => vm.Status = _guide switch
    {
        null => "Import a picture in the Land panel first.",
        { Visible: false } => "Select Show picture in the Land panel to move or resize it.",
        _ => "Drag the picture to move it, or drag a corner to resize it.",
    };

    private void ShowPicture(Rect? bounds = null)
    {
        if (map.LandPreview is not { } preview) return;
        map.LandPreview = preview with
        {
            Picture = _guide is { Visible: true } guide && _picture is { } picture
                ? new(picture, bounds ?? PictureRect(guide), guide.Opacity / 100.0, PictureTool && !IsTracing)
                : null,
        };
    }

    private Rect PictureRect(LandGuide guide) => new(guide.X0, _size - guide.Z0 - guide.Height, guide.Width, guide.Height);

    private Cursor? PictureCursor(Point position)
    {
        if (map.LandPreview?.Picture is not { } picture) return null;
        var rect = picture.Bounds;
        if (HitHandle(position, rect, cornersOnly: true) is { } handle) return ResizeHandles.CursorFor(rect, handle);
        return rect.Contains(position) ? Cursors.SizeAll : null;
    }

    private void PictureInput(ToolInputEventArgs e)
    {
        if (_guide is not { } guide || map.LandPreview?.Picture is not { } picture) return;
        if (e.Phase == ToolPhase.Down)
        {
            var handle = HitHandle(e.MapPoint, picture.Bounds, cornersOnly: true);
            if (handle is not null || picture.Bounds.Contains(e.MapPoint))
            {
                _pictureDrag = new(e.MapPoint, picture.Bounds, handle);
                map.Cursor = PictureCursor(e.MapPoint);
            }
            return;
        }
        if (_pictureDrag is not { } drag) return;
        if (e.Phase == ToolPhase.Move)
        {
            if (e.DragThresholdPassed) ShowPicture(DragPicture(drag, e.MapPoint));
            return;
        }

        _pictureDrag = null;
        var bounds = e.DragThresholdPassed ? DragPicture(drag, e.MapPoint) : drag.Bounds;
        if (bounds != drag.Bounds)
        {
            guide.X0 = bounds.Left;
            guide.Z0 = _size - bounds.Bottom;
            guide.Width = bounds.Width;
            CommitPictureChange();
        }
        else ShowPicture();
        UpdateCursor(e.MapPoint);
    }

    private static Rect DragPicture(PictureDrag drag, Point position)
    {
        var delta = position - drag.Start;
        var rect = drag.Bounds;
        if (drag.Handle is not { } handle)
        {
            rect.Offset(delta);
            return rect;
        }

        var anchor = new Point(handle.X == rect.Left ? rect.Right : rect.Left,
            handle.Y == rect.Top ? rect.Bottom : rect.Top);
        // Project the pointer onto the diagonal to resize uniformly around the opposite corner.
        var diagonal = handle - anchor;
        double minScale = Math.Min(1, 1 / Math.Max(rect.Width, rect.Height));
        double scale = Math.Max(minScale, 1 + Vector.Multiply(delta, diagonal) / diagonal.LengthSquared);
        return new Rect(anchor, anchor + diagonal * scale);
    }
}
