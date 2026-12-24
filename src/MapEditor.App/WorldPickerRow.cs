using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using MapEditor.Core.IO;

namespace MapEditor.App;

internal class WorldPickerRow(string name, string folder, DateTime modified, string size) : ObservableObject
{
    public string Name { get; } = name;
    public string Folder { get; } = folder;
    public string Size { get; } = size;
    public string Date { get; } = BackupPickerText.Date(modified, CultureInfo.CurrentCulture);
    public string Time { get; } = BackupPickerText.Time(modified, CultureInfo.CurrentCulture);

    private static readonly string CacheFolder = CacheFolders.WorldThumbnails(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
    private static readonly HashSet<Task> FolderLoads = [];
    private BitmapSource? _thumbnail;

    public BitmapSource? Thumbnail
    {
        get => _thumbnail;
        private set => SetProperty(ref _thumbnail, value);
    }

    internal static async Task LoadThumbnailsAsync(IEnumerable<WorldPickerRow> rows, Dispatcher dispatcher, CancellationToken token)
    {
        var pending = rows.ToArray();
        bool folders = pending.Any(row => row is not RestoreRow);
        var load = Task.Run(async () =>
        {
            var render = new List<(WorldPickerRow Row, WorldThumbnail Source)>();
            foreach (var row in pending)
            {
                token.ThrowIfCancellationRequested();
                if (row.ThumbnailSource() is not { } source) continue;
                var ready = DecodeThumbnail(source.CurrentRecentPicture(DocumentController.RecentThumbnailsFolder))
                    ?? DecodeThumbnail(source.CachedPicture(CacheFolder));
                if (ready is null) render.Add((row, source));
                var thumbnail = ready ?? row.LoadBiomeThumbnail(token);
                if (thumbnail is not null)
                    await dispatcher.InvokeAsync(() =>
                    {
                        if (ready is not null || row.Thumbnail is null) row.Thumbnail = thumbnail;
                    }, DispatcherPriority.Background, token);
            }

            foreach (var (row, source) in render)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    byte[] pixels = source.RenderAndCache(CacheFolder, token);
                    for (int i = 0; i < pixels.Length; i += 4)
                        (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
                    int size = RecentThumbnail.Size;
                    var thumbnail = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4);
                    thumbnail.Freeze();
                    await dispatcher.InvokeAsync(() => row.Thumbnail = thumbnail, DispatcherPriority.Background, token);
                }
                catch (Exception e) when (IsThumbnailError(e)) { }
            }
        }, token);
        if (folders) FolderLoads.Add(load);
        try
        {
            await load;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested || dispatcher.HasShutdownStarted)
        {
            // The dialog or its UI thread closed before the remaining thumbnails could be applied.
        }
        finally
        {
            if (folders) FolderLoads.Remove(load);
        }
    }

    internal static async Task WaitForFolderThumbnailsAsync()
    {
        try { await Task.WhenAll(FolderLoads); }
        catch (OperationCanceledException) { }
    }

    protected virtual WorldThumbnail? ThumbnailSource() =>
        NormalizeFolder(Folder) is { } folder ? new WorldThumbnail(folder) : null;

    protected virtual BitmapImage? LoadBiomeThumbnail(CancellationToken cancel) =>
        NormalizeFolder(Folder) is { } folder ? DecodeThumbnail(Path.Combine(folder, WorldFiles.Biomes)) : null;

    private static BitmapImage? DecodeThumbnail(string? file)
    {
        if (file is null) return null;
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return DecodeThumbnail(stream);
        }
        catch (Exception e) when (IsThumbnailError(e))
        {
            return null;
        }
    }

    protected static BitmapImage DecodeThumbnail(Stream stream)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.StreamSource = stream;
        image.DecodePixelWidth = 96;
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.EndInit();
        image.Freeze();
        return image;
    }

    protected static bool IsThumbnailError(Exception e) => e is IOException or UnauthorizedAccessException or ArgumentException
        or NotSupportedException or FormatException or COMException or InvalidDataException;

    internal static string? NormalizeFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return null;
        try { return WorldFiles.NormalizeFolder(folder); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

}
