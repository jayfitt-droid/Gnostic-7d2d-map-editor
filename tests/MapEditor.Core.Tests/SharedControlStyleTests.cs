using System.Xml.Linq;

namespace MapEditor.Core.Tests;

public sealed class SharedControlStyleTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    [Fact]
    public void AllSlidersExceptZoomUseCompactSlider()
    {
        var documents = LoadAppXaml();
        var sliders = documents.SelectMany(doc => doc.Descendants(Wpf + "Slider")).ToList();
        var zoom = Assert.Single(sliders, slider => (string?)slider.Attribute(Xaml + "Name") == "ZoomSlider");
        Assert.NotEqual("{StaticResource CompactSlider}", (string?)zoom.Attribute("Style"));
        Assert.All(sliders.Where(slider => slider != zoom),
            slider => Assert.Equal("{StaticResource CompactSlider}", (string?)slider.Attribute("Style")));

        var resources = documents.Single(doc => doc.Root?.Name == Wpf + "Application").Descendants();
        Assert.Single(resources, element => element.Name == Wpf + "Style" && (string?)element.Attribute(Xaml + "Key") == "CompactSlider");
        Assert.Single(resources, element => element.Name == Wpf + "Style" && (string?)element.Attribute(Xaml + "Key") == "RerollLink");
    }

    [Fact]
    public void SeedActionsUseLinksAndStageActionsUseButtons()
    {
        var buttons = LoadAppXaml().SelectMany(doc => doc.Descendants(Wpf + "Button")).ToList();
        const string link = "{StaticResource RerollLink}";
        string[] seedHandlers =
        [
            "BiomeReroll_Click", "CoastReroll_Click", "GenerateNewWorldSeed_Click", "MountainRangeReroll_Click",
            "RerollLandBox_Click", "Reroll_Click", "TownReroll_Click", "TraderRandom_Click",
        ];
        Assert.Equal(seedHandlers, buttons.Where(button => (string?)button.Attribute("Style") == link)
            .Select(button => (string?)button.Attribute("Click")).Order(StringComparer.Ordinal));

        var stageButtons = buttons.Where(button => (string?)button.Attribute("Content") == "Re-roll"
            && (string?)button.Attribute("ContentTemplate") == "{StaticResource GenerateActionLabel}").ToList();
        Assert.Equal(6, stageButtons.Count);
        Assert.DoesNotContain(stageButtons, button => (string?)button.Attribute("Style") == link);
    }

    [Fact]
    public void SidebarListsShareOneRowStyle()
    {
        string[] shared = ["{StaticResource SidebarRow}", "{StaticResource SidebarListItem}"];
        var lists = LoadAppXaml().SelectMany(doc => doc.Descendants(Wpf + "ListBox"))
            .Where(list => (string?)list.Attribute("Style") == "{StaticResource SidebarList}").ToList();

        Assert.NotEmpty(lists);
        Assert.All(lists, list => Assert.Contains((string?)list.Attribute("ItemContainerStyle")
            ?? (string?)list.Element(Wpf + "ListBox.ItemContainerStyle")?.Element(Wpf + "Style")?.Attribute("BasedOn"), shared));
    }

    private static List<XDocument> LoadAppXaml()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "MapEditor.slnx")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        var app = Path.Combine(directory.FullName, "src", "MapEditor.App");
        return Directory.EnumerateFiles(app, "*.xaml", SearchOption.AllDirectories).Select(path => XDocument.Load(path)).ToList();
    }
}
