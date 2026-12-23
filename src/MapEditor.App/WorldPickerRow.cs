using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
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
    public string Date { get; } = modified.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public string Time { get; } = modified.ToString("HH:mm", CultureInfo.InvariantCulture);

    private BitmapImage? _thumbnail;

    public BitmapImage? Thumbnail
    {
        get => _thumbnail;
        private set => SetProperty(ref _thumbnail, value);
    }

    internal static async Task LoadThumbnailsAsync(IEnumerable<WorldPickerRow> rows, Dispatcher dispatcher, CancellationToken token)
    {
        var pending = rows.ToArray();
        try
        {
            await Task.Run(async () =>
            {
                foreach (var row in pending)
                {
                    token.ThrowIfCancellationRequested();
                    var thumbnail = LoadThumbnail(row.Folder);
                    if (thumbnail is null) continue;
                    await dispatcher.InvokeAsync(() => row.Thumbnail = thumbnail, DispatcherPriority.Background, token);
                }
            }, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested || dispatcher.HasShutdownStarted)
        {
            // The dialog or its UI thread closed before the remaining thumbnails could be applied.
        }
    }

    private static BitmapImage? LoadThumbnail(string worldPath)
    {
        string? folder = NormalizeFolder(worldPath);
        if (folder is null) return null;

        string recent = Path.Combine(DocumentController.RecentThumbnailsFolder, RecentThumbnail.FileName(folder));
        return DecodeThumbnail(recent) ?? DecodeThumbnail(Path.Combine(folder, WorldFiles.Biomes));
    }

    private static BitmapImage? DecodeThumbnail(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = stream;
            image.DecodePixelWidth = 96;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or FormatException or COMException)
        {
            return null;
        }
    }

    internal static string? NormalizeFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return null;
        try { return WorldFiles.NormalizeFolder(folder); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

}
