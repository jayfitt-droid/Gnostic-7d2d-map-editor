using System.Numerics;
using System.Text.Json.Serialization;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.GameLink;

/// <summary>A project's camera paths and the selected one (#680). There is always at least one path.</summary>
public sealed class CameraPathList
{
    public const int MaxNameLength = 40;

    public List<CameraPathSettings> Paths { get; set; } = [new() { Name = "Path 1" }];

    /// <summary>The index of the selected path. A new selection is not an edit: it is saved with the next save.</summary>
    public int Selected { get; set; }

    [JsonIgnore] public CameraPathSettings Current => Paths[Selected];
    [JsonIgnore] public bool CanDelete => Paths.Count > 1;

    /// <summary>Adds an empty path with the default height and speed, and selects it.</summary>
    public CameraPathSettings Add()
    {
        var path = new CameraPathSettings { Name = NextName() };
        Paths.Add(path);
        Selected = Paths.Count - 1;
        return path;
    }

    /// <summary>Selects a path. Returns false if it is already selected or is not in the list.</summary>
    public bool Select(CameraPathSettings path)
    {
        int index = Paths.IndexOf(path);
        if (index < 0 || index == Selected) return false;
        Selected = index;
        return true;
    }

    /// <summary>Why the path can't have this name, or null.</summary>
    public string? NameError(string name, CameraPathSettings path)
    {
        name = name.Trim();
        if (name.Length == 0) return "Enter a name.";
        if (name.Length > MaxNameLength) return $"Use {MaxNameLength} characters or fewer.";
        return Paths.Any(p => p != path && SameName(p.Name, name)) ? "Another camera path has this name." : null;
    }

    /// <summary>Renames a path. Returns false if nothing changed.</summary>
    public bool Rename(CameraPathSettings path, string name)
    {
        if (!Paths.Contains(path) || NameError(name, path) is not null || path.Name == name.Trim()) return false;
        path.Name = name.Trim();
        return true;
    }

    /// <summary>
    /// Deletes a path, but never the last one. After the selected path, the next one is selected, or the one before it
    /// at the end of the list.
    /// </summary>
    public bool Delete(CameraPathSettings path)
    {
        int index = Paths.IndexOf(path);
        if (index < 0 || !CanDelete) return false;
        Paths.RemoveAt(index);
        if (index < Selected || Selected == Paths.Count) Selected--;
        return true;
    }

    /// <summary>The index of the line nearest to a point, or null if none is within reach. A line of one point is a dot.</summary>
    public static int? NearestLine(IReadOnlyList<IReadOnlyList<Vector2>> lines, Vector2 at, float reach)
    {
        int? nearest = null;
        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.Count == 0) continue;
            float distance = line.Count == 1 ? Vector2.Distance(line[0], at) : Geometry.DistanceTo(line, at);
            // On a tie, the later line is drawn on top.
            if (distance > reach) continue;
            reach = distance;
            nearest = i;
        }
        return nearest;
    }

    public CameraPathList Clone() => new() { Paths = [.. Paths.Select(p => p.Clone())], Selected = Selected };

    internal void Normalize(int size)
    {
        Paths ??= [];
        Paths.RemoveAll(p => p is null);
        if (Paths.Count == 0) Paths.Add(new());
        foreach (var path in Paths)
        {
            if (string.IsNullOrWhiteSpace(path.Name)) path.Name = NextName();
            path.Normalize(size);
        }
        Selected = Math.Clamp(Selected, 0, Paths.Count - 1);
    }

    /// <summary>The lowest "Path N" that no path has.</summary>
    private string NextName()
    {
        for (int i = 1; ; i++)
            if (!Paths.Any(p => SameName(p.Name, $"Path {i}"))) return $"Path {i}";
    }

    private static bool SameName(string? a, string b) => string.Equals(a?.Trim(), b, StringComparison.OrdinalIgnoreCase);
}
