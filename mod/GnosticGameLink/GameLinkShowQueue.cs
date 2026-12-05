using System.Text;
using MapEditor.Core.GameLink;

namespace GnosticGameLink;

/// <summary>Keeps the latest show request for each world across game sessions.</summary>
internal static class GameLinkShowQueue
{
    private static readonly object Gate = new();
    private static readonly string Folder = Path.GetDirectoryName(GameLinkProtocol.SessionTokenPath)!;
    private static readonly string QueuePath = Path.Combine(Folder, "show.tsv");
    private static readonly Encoding Utf8 = new UTF8Encoding(false);

    internal static bool TryAdd(GameLinkPin request)
    {
        if (!GameLinkPinFile.IsValid(request) || request.Note.Length != 0) return false;
        try
        {
            lock (Gate)
            {
                var requests = Read();
                GameLinkShowFile.Replace(requests, request);
                Rewrite(requests);
                return true;
            }
        }
        catch (Exception ex)
        {
            Log.Warning($"[Gnostic Game Link] Could not save a show request: {ex}");
            return false;
        }
    }

    internal static string Handle(GameLinkRequest request)
    {
        try
        {
            lock (Gate)
            {
                var requests = Read();
                var show = GameLinkShowFile.Take(requests, request.WorldKey!);
                string reply = GameLinkReply.Show(show);
                if (show is not null) Rewrite(requests);
                return reply;
            }
        }
        catch (Exception ex)
        {
            Log.Warning($"[Gnostic Game Link] Could not process the show queue: {ex}");
            return GameLinkReply.Error("failed", "Could not process the show queue.");
        }
    }

    private static List<GameLinkPin> Read()
    {
        try
        {
            using var reader = File.OpenText(QueuePath);
            return GameLinkPinFile.Read(reader).Where(pin => pin.Note.Length == 0).ToList();
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return [];
        }
    }

    private static void Rewrite(List<GameLinkPin> requests)
    {
        Directory.CreateDirectory(Folder);
        string tempPath = QueuePath + ".tmp";
        using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            using (var writer = new StreamWriter(stream, Utf8, 4096, leaveOpen: true))
                foreach (var request in requests)
                    writer.WriteLine(GameLinkPinFile.WriteLine(request));
            stream.Flush(flushToDisk: true);
        }
        if (File.Exists(QueuePath)) File.Replace(tempPath, QueuePath, null);
        else File.Move(tempPath, QueuePath);
    }
}
