using MapEditor.Core.IO;

namespace MapEditor.Core.Tests;

public sealed class WorldFolderTests
{
    [Theory]
    [InlineData("generatedworlds/island", true)]
    [InlineData("generatedworlds/./other/../island/", true)]
    [InlineData("GeneratedWorlds/IslandCopy", false)]
    [InlineData(null, false)]
    [InlineData("", false)]
    public void Same_folder_uses_full_paths_and_ignores_case(string? otherFolder, bool expected)
    {
        string folder = Path.GetFullPath("GeneratedWorlds/Island");
        Assert.Equal(expected, WorldFiles.SameFolder(folder, otherFolder));
    }

    [Theory]
    [InlineData("generatedworlds/island/Island.7dmap", true)]
    [InlineData("GeneratedWorlds/Island/maps/Island.7dmap", true)]
    [InlineData("GeneratedWorlds/Island", false)]
    [InlineData("GeneratedWorlds/Island/", false)]
    [InlineData("GeneratedWorlds/Island/maps/", true)]
    [InlineData("GeneratedWorlds/IslandCopy/Island.7dmap", false)]
    [InlineData("Documents/Island.7dmap", false)]
    public void A_path_is_inside_a_folder_only_below_it(string path, bool expected)
    {
        string folder = Path.GetFullPath("GeneratedWorlds/Island");
        Assert.Equal(expected, WorldFiles.IsInside(Path.GetFullPath(path), folder));
        Assert.Equal(expected, WorldFiles.IsInside(Path.GetFullPath(path), folder + Path.DirectorySeparatorChar));
        Assert.False(WorldFiles.IsInside(Path.GetFullPath(path), null));
    }
}
