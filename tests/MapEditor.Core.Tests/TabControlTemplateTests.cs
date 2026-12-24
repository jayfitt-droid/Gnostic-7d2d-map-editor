using System.Xml.Linq;

namespace MapEditor.Core.Tests;

public sealed class TabControlTemplateTests
{
    // WPF's UI Automation peer reaches the selected tab's content only through the part with this name (#668).
    [Fact]
    public void SelectedContentPresenterHasThePartName()
    {
        var window = LoadMainWindow();
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var templates = window.Descendants()
            .Where(e => e.Name.LocalName == "ControlTemplate"
                && (string?)e.Attribute("TargetType") is "TabControl" or "{x:Type TabControl}")
            .ToList();

        Assert.NotEmpty(templates);
        foreach (var template in templates)
        {
            var presenter = Assert.Single(template.Descendants(), e => e.Name.LocalName == "ContentPresenter"
                && (string?)e.Attribute("ContentSource") == "SelectedContent");
            Assert.Equal("PART_SelectedContentHost", (string?)presenter.Attribute(xaml + "Name"));
        }
    }

    [Fact]
    public void FlatSideTabsUseOneRowOfEqualCellsAndKeepTheirAccessKeys()
    {
        var window = LoadMainWindow();
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var sideTabs = Assert.Single(window.Descendants(),
            e => e.Name.LocalName == "TabControl" && (string?)e.Attribute(xaml + "Name") == "SideTabs");
        Assert.Equal("{StaticResource FlatSideTabs}", (string?)sideTabs.Attribute("Style"));

        var flatStyle = Assert.Single(window.Descendants(), e => (string?)e.Attribute(xaml + "Key") == "FlatSideTabs");
        var tabStrip = Assert.Single(flatStyle.Descendants(), e => (string?)e.Attribute("IsItemsHost") == "True");
        Assert.Equal("UniformGrid", tabStrip.Name.LocalName);
        Assert.Equal("1", (string?)tabStrip.Attribute("Rows"));
        Assert.Equal(
            ["_Prefabs", "P_laced", "_Issues", "Wo_rld", "_Generate", "_History"],
            sideTabs.Elements().Where(e => e.Name.LocalName == "TabItem").Select(e => (string?)e.Attribute("Header")));
    }

    private static XDocument LoadMainWindow()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "MapEditor.slnx")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        return XDocument.Load(Path.Combine(directory.FullName, "src", "MapEditor.App", "MainWindow.xaml"));
    }
}
