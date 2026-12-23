using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using MapEditor.Core.GameData;
using MapEditor.Core.Ops;

namespace MapEditor.App.Map;

public sealed partial class PoiGroupRow(PoiGroup group, bool fromFile) : ObservableObject
{
    private static readonly SemaphoreSlim Workers = new(2);
    private Task? _thumbnailWork;
    private Task? _previewWork;
    private ImageSource?[] _turned = new ImageSource?[4];

    public PoiGroup Group { get; } = group;
    public bool FromFile { get; } = fromFile;
    public string Name => Group.File.Name;
    public string FileName => Group.File.FileName;
    public string Mod => Group.File.Mod;
    public string Size => $"{Group.Width}×{Group.Depth}";
    public string Details => $"{Group.File.Pieces.Count:N0} pieces · " + (Group.Traders.Count == 0 ? "No trader" : string.Join(", ", Group.Traders));
    public string Missing => Group.MissingCount == 0 ? "" : $"{Group.MissingCount:N0} {(Group.MissingCount == 1 ? "piece" : "pieces")} missing";
    public string MissingNames => Group.MissingCount == 0 ? "" : $"{(Group.HasTurnedOff ? "Missing, or turned off in Settings" : "Missing")}: {string.Join(", ", Group.MissingNames)}";

    [ObservableProperty] private ImageSource? _thumbnail;
    [ObservableProperty] private ImageSource? _preview;

    public ImageSource? Picture(int turn) => _turned[turn & 3];
    public Task LoadThumbnail() => _thumbnailWork ??= Load(false);
    public Task LoadPreview() => _previewWork ??= Load(true);

    private async Task Load(bool preview)
    {
        await Workers.WaitAsync();
        try
        {
            var pictures = await Task.Run(() =>
            {
                var picture = Group.Picture(PrefabDetailCache.Load, preview ? 1024 : 80);
                if (picture is null) return new ImageSource?[4];
                var result = new ImageSource?[4];
                for (int turn = 0; turn < (preview ? 4 : 1); turn++)
                    result[turn] = Bitmap(picture.Turned(turn));
                return result;
            });
            if (preview)
            {
                _turned = pictures;
                Preview = pictures[0];
            }
            else Thumbnail = pictures[0];
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { App.LogError(ex); }
        finally { Workers.Release(); }
    }

    private static BitmapSource Bitmap(PrefabTopView view)
    {
        var bitmap = BitmapSource.Create(view.Width, view.Height, 96, 96, PixelFormats.Pbgra32, null,
            view.Pixels, view.Width * 4);
        bitmap.Freeze();
        return bitmap;
    }
}
