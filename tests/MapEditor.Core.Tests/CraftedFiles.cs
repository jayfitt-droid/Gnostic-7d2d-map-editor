using System.IO.Compression;
using System.Text.Json.Nodes;
using MapEditor.Core.IO;
using MapEditor.Core.Model;

namespace MapEditor.Core.Tests;

/// <summary>A small flat world and hand-edited projects, for the tests of damaged files and unusual cases.</summary>
internal static class CraftedFiles
{
    /// <summary>The size of <see cref="MakeWorld"/>'s world, in metres.</summary>
    public const int Size = 64;

    /// <summary>A flat world at <paramref name="metres"/>, with a level file so that it can be written.</summary>
    public static World MakeWorld(float metres = 40)
    {
        var world = new World { Name = "C", Size = Size, Height = new Grid<ushort>(Size, Size) };
        Array.Fill(world.Height.Data, World.MetresToHeight(metres));
        world.ExtraFiles[WorldFiles.Level] = [1, 2, 3];
        return world;
    }

    /// <summary>Saves <see cref="MakeWorld"/> as a valid project in <paramref name="dir"/>, then edits its project.json as someone crafting a file might.</summary>
    public static string CraftedProject(string dir, Action<JsonObject> edit)
    {
        string path = Path.Combine(dir, "p" + ProjectStore.Extension);
        ProjectStore.Save(MakeWorld(), path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
        var entry = zip.GetEntry("project.json")!;
        JsonObject json;
        using (var s = entry.Open()) json = JsonNode.Parse(s)!.AsObject();
        edit(json);
        entry.Delete();
        using (var w = new StreamWriter(zip.CreateEntry("project.json").Open())) w.Write(json.ToJsonString());
        return path;
    }
}
