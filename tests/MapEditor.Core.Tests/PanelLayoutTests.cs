using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace MapEditor.Core.Tests;

/// <summary>Parts of the main window that must stay as they are (#868).</summary>
public sealed class PanelLayoutTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XDocument Window = LoadMainWindow();

    [Fact]
    public void Mountain_range_has_the_same_footer_buttons_as_Town()
    {
        var town = Buttons("TownBuild_Click", "TownCancel_Click");
        var range = Buttons("MountainRangeBuild_Click", "MountainRangeCancel_Click");
        foreach (string attribute in (string[])["Style", "AutomationProperties.Name", "Padding", "Grid.Column"])
            Assert.Equal(town.Select(b => (string?)b.Attribute(attribute)), range.Select(b => (string?)b.Attribute(attribute)));
        Assert.Equal(["{Binding CanBuildMountainRange}", "{Binding CanCancelMountainRange}"], range.Select(b => (string?)b.Attribute("IsEnabled")));
    }

    [Fact]
    public void Mountain_range_warning_shares_Towns_style_and_docks_above_Build()
    {
        var build = Button("MountainRangeBuild_Click");
        var footer = build.Ancestors().First(e => (string?)e.Attribute("Style") == "{StaticResource ToolPanelFooter}");
        var warning = Assert.Single(footer.ElementsAfterSelf(),
            e => (string?)e.Attribute(Xaml + "Name") == "MountainRangeRoadWarningBox");
        var town = Assert.Single(footer.ElementsAfterSelf(), e => (string?)e.Attribute(Xaml + "Name") == "TownWarningBox");
        Assert.All(new[] { town, warning }, box =>
        {
            Assert.Equal("Bottom", (string?)box.Attribute("DockPanel.Dock"));
            Assert.Contains(box.Elements(box.Name.Namespace + "Border.Style").Elements(),
                e => (string?)e.Attribute("BasedOn") == "{StaticResource ToolPanelWarning}");
        });
        var text = Assert.Single(warning.Descendants(), e => (string?)e.Attribute(Xaml + "Name") == "MountainRangeRoadWarningText");
        Assert.Equal("{Binding MountainRangeRoadWarning}", (string?)text.Attribute("Text"));
        Assert.Equal("Polite", (string?)text.Attribute("AutomationProperties.LiveSetting"));
    }

    /// <summary>The choice between a gap and a tunnel is with the other road setting, and only there when a road goes through (#584).</summary>
    [Fact]
    public void Mountain_range_offers_a_gap_or_a_tunnel_for_roads()
    {
        var choice = Assert.Single(Window.Descendants(), e => (string?)e.Attribute("AutomationProperties.Name") == "Where a road goes through");
        Assert.Equal(["Keep a gap", "Make a tunnel"], choice.Elements().Select(e => (string?)e.Attribute("Content")));
        Assert.Contains(choice.Ancestors(), e => ((string?)e.Attribute("Visibility"))?.Contains("HasMountainRangeRoadChoice") == true);
        var section = choice.Ancestors().First(e => (string?)e.Attribute("Style") == "{StaticResource ToolPanelSection}");
        Assert.Contains(section.Descendants(), e => ((string?)e.Attribute("Value"))?.Contains("MountainRangeRoadSideSlope") == true);
        var note = Assert.Single(section.Descendants(), e => (string?)e.Attribute(Xaml + "Name") == "MountainRangeTunnelNoteText");
        Assert.Equal("Polite", (string?)note.Attribute("AutomationProperties.LiveSetting"));
    }

    [Fact]
    public void Brush_settings_are_one_section_in_a_fixed_order()
    {
        var edge = Assert.Single(Window.Descendants(), e => (string?)e.Attribute("AutomationProperties.Name") == "Brush edge");
        var section = edge.Ancestors().First(e => (string?)e.Attribute("Style") == "{StaticResource ToolPanelSection}");
        string[] parts = ["{StaticResource ToolPanelSize}", "Brush strength", "{StaticResource ToolPanelShape}", "Brush edge"];
        Assert.Equal(parts, section.Descendants()
            .Select(e => (string?)e.Attribute("ContentTemplate") ?? (string?)e.Attribute("AutomationProperties.Name"))
            .Where(part => parts.Contains(part)));
    }

    [Fact]
    public void Info_card_keeps_its_actions_and_their_names()
    {
        (string Click, string Name)[] actions =
        [
            ("PrefabCardClose_Click", "Deselect"), ("CardFavourite_Click", "Favourite"),
            ("PrefabTurnLeft_Click", "Turn left  (Q)"), ("PrefabTurnRight_Click", "Turn right  (E)"),
            ("PrefabRaise_Click", "Raise  (PgUp)"), ("PrefabLower_Click", "Lower  (PgDn)"),
            ("PrefabReplace_Click", "{Binding ReplaceLabel}"), ("PrefabDelete_Click", "Delete  (Del)"),
            ("Ungroup_Click", "Ungroup"), ("PrefabCardBack_Click", "Back to the map prefab"),
        ];
        foreach (var (click, name) in actions)
            Assert.Equal(name, (string?)Button(click).Attribute("AutomationProperties.Name"));
        Assert.Equal("ReplacePrefabTarget", (string?)Button("PrefabReplace_Click").Attribute(Xaml + "Name"));
        // Replace and Delete don't scroll away.
        Assert.DoesNotContain(Button("PrefabReplace_Click").Ancestors(), e => e.Name.LocalName == "ScrollViewer");
        Assert.DoesNotContain(Button("PrefabDelete_Click").Ancestors(), e => e.Name.LocalName == "ScrollViewer");
    }

    [Fact]
    public void Pins_and_Game_Link_start_at_the_same_left_edge()
    {
        var pins = Heading("Pins");
        var link = Heading("Game Link");
        string[] icon = ["Style", "Width", "Height", "Margin"];
        Assert.Equal(icon.Select(a => (string?)Icon(link).Attribute(a)), icon.Select(a => (string?)Icon(pins).Attribute(a)));

        // Pins' frame has no left padding, so its heading has the padding of Game Link's section as a margin.
        var section = Assert.Single(Window.Descendants(), e => (string?)e.Attribute(Xaml + "Key") == "SidebarSection");
        Assert.Equal(Lefts(section, "Padding"), Lefts(pins, "Margin"));
    }

    [Fact]
    public void Generate_buttons_are_off_while_the_editor_is_busy()
    {
        // In a list's rows the DataContext is the item, so those read the view model from the list.
        var busyAware = BusyAwareProperties().SelectMany(name => new[] { $"{{Binding Generate.{name}}}",
            $"{{Binding DataContext.Generate.{name}, RelativeSource={{RelativeSource AncestorType=ListBox}}}}" }).ToHashSet();
        // These don't change the world or its settings. The items in a "..." menu are checked on their own.
        string[] stayOn = ["GenerateCancel_Click", "UserManual_Click", "MoreStageActions_Click"];
        var panel = Assert.Single(Window.Descendants(), e => (string?)e.Attribute(Xaml + "Name") == "GeneratePanel");
        var actions = panel.Descendants()
            .Where(e => e.Name.LocalName is "Button" or "MenuItem" && !stayOn.Contains((string?)e.Attribute("Click"))).ToList();
        Assert.NotEmpty(actions);
        Assert.Empty(actions
            .Where(e => !e.AncestorsAndSelf().Any(a => (string?)a.Attribute("IsEnabled") is { } enabled && busyAware.Contains(enabled)))
            .Select(e => (string?)e.Attribute("Click") ?? e.ToString()));
    }

    [Fact]
    public void Generate_tells_its_buttons_when_the_editor_gets_busy()
    {
        string source = GenerateSource();
        Assert.Matches(@"bool CanEdit => [^;]*!EditorBusy\b", source);
        foreach (string field in (string[])["_editorBusy", "_isRunning", "_hasWorld"])
        {
            // The attributes directly above the field.
            string attributes = Regex.Match(source, @"((?:\[[^\]]*\]\s*)+)private bool " + field + ";").Groups[1].Value;
            Assert.All(BusyAwareProperties(), name => Assert.Contains($"nameof({name})", attributes));
        }
    }

    [Fact]
    public void Side_panel_text_is_12_or_larger()
    {
        string[] styles = ["SidebarSecondary", "SidebarHero", "PrefabSectionExpander", "SettingsLinkButton",
            "FlatSideTab", "FlatSideTabs", "ModernActivityItem", "ModernSideTabs"];
        var parts = styles.Select(Style)
            .Append(Assert.Single(Window.Descendants(), e => (string?)e.Attribute(Xaml + "Name") == "SideTabs"))
            .Append(XDocument.Load(Path.Combine(AppFolder(), "WorldStatsPanel.xaml")).Root!);
        var sizes = parts.SelectMany(part => part.DescendantsAndSelf()).SelectMany(FontSizes).ToList();
        Assert.NotEmpty(sizes);
        Assert.DoesNotContain(sizes, size => size < 12);
    }

    [Fact]
    public void Flat_side_tab_sets_no_font_size_for_its_content()
    {
        // A size on the tab reaches everything in the open tab, not only the tab's label (#899).
        Assert.DoesNotContain(Style("FlatSideTab").Elements(), e => ((string?)e.Attribute("Property"))?.EndsWith("FontSize") == true);
    }

    [Fact]
    public void Sidebar_borders_are_outside_data_templates()
    {
        // Their theme trigger reads IsModernTheme from the main view model. In a data template the DataContext is the item (#839).
        var uses = Window.Descendants().Where(UsesSidebarBorder).ToList();
        Assert.NotEmpty(uses);
        Assert.Empty(uses
            .Where(e => e.Ancestors().Any(a => a.Name.LocalName.EndsWith("DataTemplate")))
            .Select(e => $"line {((IXmlLineInfo)e).LineNumber}"));
    }

    [Fact]
    public void Group_preview_is_in_a_sidebar_border()
    {
        var preview = Assert.Single(Window.Descendants(), e => (string?)e.Attribute("AutomationProperties.Name") == "Selected group preview");
        var border = preview.Parent!;
        Assert.Equal("Border", border.Name.LocalName);
        Assert.Contains(border.Elements().Where(e => e.Name.LocalName == "Border.Style").Elements().Append(border), UsesSidebarBorder);
    }

    /// <summary>An element with the SidebarSection or SidebarFrame style, or a style based on one of them.</summary>
    private static bool UsesSidebarBorder(XElement element) =>
        ((string?)element.Attribute("Style") ?? (string?)element.Attribute("BasedOn"))
            is "{StaticResource SidebarSection}" or "{StaticResource SidebarFrame}";

    private static XElement Style(string key) =>
        Assert.Single(Window.Descendants(), e => (string?)e.Attribute(Xaml + "Key") == key);

    /// <summary>The font sizes that an element sets as numbers, as an attribute or as a setter.</summary>
    private static IEnumerable<double> FontSizes(XElement element) => element.Attributes()
        .Where(a => a.Name.LocalName is "FontSize" or "TextElement.FontSize"
            || a.Name.LocalName == "Value" && (string?)element.Attribute("Property") is ("FontSize" or "TextElement.FontSize"))
        .Select(a => double.TryParse(a.Value, System.Globalization.CultureInfo.InvariantCulture, out double size) ? size : double.NaN)
        .Where(size => !double.IsNaN(size));

    /// <summary>CanEdit and the Generate panel's properties that build on it.</summary>
    private static List<string> BusyAwareProperties() =>
        ["CanEdit", .. Regex.Matches(GenerateSource(), @"public bool (\w+) => CanEdit &&").Select(m => m.Groups[1].Value)];

    private static string GenerateSource() => string.Join("\n",
        Directory.GetFiles(AppFolder(), "GenerateViewModel*.cs").Select(File.ReadAllText));

    private static XElement[] Buttons(params string[] clicks) => clicks.Select(Button).ToArray();

    private static XElement Button(string click) =>
        Assert.Single(Window.Descendants(), e => e.Name.LocalName == "Button" && (string?)e.Attribute("Click") == click);

    private static XElement Heading(string text) =>
        Assert.Single(Window.Descendants(), e => e.Name.LocalName == "TextBlock" && (string?)e.Attribute("Text") == text).Parent!;

    private static XElement Icon(XElement heading) => Assert.Single(heading.Elements(), e => e.Name.LocalName == "Path");

    /// <summary>The left part of a thickness, in Flat and then in Modern.</summary>
    private static List<string> Lefts(XElement element, string property) => element.Descendants()
        .Where(e => e.Name.LocalName == "Setter" && (string?)e.Attribute("Property") == property)
        .Select(e => ((string)e.Attribute("Value")!).Split(',')[0]).ToList();

    private static XDocument LoadMainWindow() =>
        XDocument.Load(Path.Combine(AppFolder(), "MainWindow.xaml"), LoadOptions.SetLineInfo);

    private static string AppFolder()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "MapEditor.slnx")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, "src", "MapEditor.App");
    }
}
