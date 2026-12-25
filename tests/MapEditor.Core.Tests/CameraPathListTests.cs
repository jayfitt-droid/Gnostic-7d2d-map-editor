using System.Numerics;
using MapEditor.Core.GameLink;

namespace MapEditor.Core.Tests;

public sealed class CameraPathListTests
{
    [Fact]
    public void New_list_has_one_empty_path()
    {
        var list = new CameraPathList();
        var path = Assert.Single(list.Paths);
        Assert.Equal(("Path 1", 40, 15, 0), (path.Name, path.Height, path.Speed, path.Points.Count));
        Assert.False(list.CanDelete);
        Assert.False(list.Delete(path));
        Assert.Same(path, list.Current);
    }

    [Fact]
    public void Add_uses_the_lowest_free_name_and_selects_the_path()
    {
        var list = new CameraPathList();
        list.Current.Height = 90;
        var second = list.Add();
        list.Add();
        Assert.True(list.Rename(second, "Harbour"));
        list.Paths[2].Name = "PATH 3";

        var added = list.Add();
        Assert.Equal(("Path 2", 40, 15), (added.Name, added.Height, added.Speed));
        Assert.Same(added, list.Current);
        Assert.Equal("Path 4", list.Add().Name);
    }

    [Fact]
    public void Names_are_trimmed_and_checked()
    {
        var list = new CameraPathList();
        var first = list.Current;
        var second = list.Add();
        Assert.NotNull(list.NameError("  ", second));
        Assert.NotNull(list.NameError(" path 1 ", second));
        Assert.NotNull(list.NameError(new string('a', 41), second));
        Assert.Null(list.NameError($" {new string('a', 40)} ", second));
        Assert.False(list.Rename(second, "PATH 1"));
        Assert.False(list.Rename(second, " Path 2 "));

        Assert.True(list.Rename(second, " Town: by/night? "));
        Assert.Equal("Town: by/night?", second.Name);
        Assert.True(list.Rename(first, "path 1"));
        Assert.False(list.Rename(new(), "Other"));
    }

    [Theory]
    [InlineData(0, 0, 0)] // the next path takes its place
    [InlineData(1, 1, 1)]
    [InlineData(2, 2, 1)] // the last one: the path before it
    [InlineData(1, 0, 0)] // another path: the selection stays
    [InlineData(2, 0, 1)]
    [InlineData(0, 2, 0)]
    public void Delete_keeps_a_valid_selection(int selected, int deleted, int expected)
    {
        var list = new CameraPathList();
        list.Add();
        list.Add();
        list.Selected = selected;
        var current = list.Current;
        Assert.True(list.Delete(list.Paths[deleted]));
        Assert.Equal((2, expected), (list.Paths.Count, list.Selected));
        if (selected != deleted) Assert.Same(current, list.Current);
    }

    [Fact]
    public void Select_ignores_the_current_path_and_unknown_paths()
    {
        var list = new CameraPathList();
        var first = list.Current;
        var second = list.Add();
        Assert.False(list.Select(second));
        Assert.False(list.Select(new()));
        Assert.True(list.Select(first));
        Assert.Same(first, list.Current);
    }

    [Fact]
    public void Nearest_line_measures_to_segments_and_dots()
    {
        IReadOnlyList<Vector2>[] lines = [[new(0, 0), new(100, 0)], [], [new(50, 20)]];
        Assert.Equal(0, CameraPathList.NearestLine(lines, new(50, 5), 6));
        Assert.Equal(2, CameraPathList.NearestLine(lines, new(50, 15), 6));
        Assert.Equal(2, CameraPathList.NearestLine(lines, new(50, 11), 30));
        Assert.Null(CameraPathList.NearestLine(lines, new(50, 10), 6));
        Assert.Null(CameraPathList.NearestLine(lines, new(110, 0), 6));
    }
}
