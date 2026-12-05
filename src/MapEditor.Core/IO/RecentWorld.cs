using System.Globalization;

namespace MapEditor.Core.IO;

/// <summary>Display information for a recent project or world folder.</summary>
public sealed record RecentWorld(string Path, string Name, int? Size = null, DateTime? LastWriteTime = null)
{
    public string TypeText => IsProject(Path) ? "Project" : "World folder";
    public string SizeText => FormatSize(CultureInfo.CurrentCulture);
    public string DateText => FormatDate(CultureInfo.CurrentCulture);
    public string Details => FormatDetails(CultureInfo.CurrentCulture);

    public string FormatDetails(CultureInfo culture)
    {
        var parts = new List<string>(3) { TypeText };
        if (Size.HasValue) parts.Add(FormatSize(culture));
        if (LastWriteTime.HasValue) parts.Add(FormatDate(culture));
        return string.Join(", ", parts);
    }

    private string FormatSize(CultureInfo culture) => Size is int size ? size.ToString(culture) + " m" : "";

    private string FormatDate(CultureInfo culture) => LastWriteTime?.ToString("d", culture) ?? "";

    public static bool IsProject(string path) => path.EndsWith(ProjectStore.Extension, StringComparison.OrdinalIgnoreCase);

    public static RecentWorld FromPath(string path)
    {
        string name = IsProject(path)
            ? System.IO.Path.GetFileNameWithoutExtension(path)
            : System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(path));
        return new(path, string.IsNullOrEmpty(name) ? path : name);
    }

    public RecentWorld ReadMetadata()
    {
        bool project = IsProject(Path);
        DateTime? date = TryRead<DateTime>(() =>
        {
            FileSystemInfo info = project ? new FileInfo(Path) : new DirectoryInfo(Path);
            return info.Exists ? info.LastWriteTime : null;
        });
        int? size = TryRead<int>(() => project
            ? ProjectStore.ReadSize(Path)
            : HeightRaw.ReadSize(System.IO.Path.Combine(Path, WorldFiles.Height)));
        return this with { Size = size, LastWriteTime = date };
    }

    private static T? TryRead<T>(Func<T?> read) where T : struct
    {
        try { return read(); }
        catch (Exception ex) when (FileErrors.IsBadInput(ex) || ex is System.Security.SecurityException) { return null; }
    }
}
