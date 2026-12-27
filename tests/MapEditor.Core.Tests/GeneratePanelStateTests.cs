using System.Text.RegularExpressions;
using System.Xml.Linq;
using MapEditor.Core.Generate;

namespace MapEditor.Core.Tests;

/// <summary>The Generate panel starts again for each world it shows (#990, #991).</summary>
public sealed class GeneratePanelStateTests
{
    [Fact]
    public void A_newly_shown_world_starts_on_stage_1_with_no_preset_and_no_plans()
    {
        var state = new GeneratePanelState();

        Assert.Equal(1, state.OpenStage);
        Assert.Null(state.SelectedPreset);
        Assert.Null(state.SelectedTownPreset);
        Assert.True(state.WholeMap);
        Assert.Null(state.Area);
        Assert.False(state.ShowTownSpacing);
        Assert.Equal(FeatureKind.Lake, state.PlaceKind);
        Assert.Null(state.SelectedFeature);
        Assert.Empty(state.Planned);
        Assert.Empty(state.PlannedGroups);
        Assert.Null(state.PlannedRoads);
        Assert.Equal(default, state.RoadPlanWarning);
        Assert.False(state.IsNamingPreset || state.IsNamingTownPreset);
    }

    [Theory]
    [InlineData("Load")]
    [InlineData("Clear")]
    public void Another_world_or_none_replaces_the_state_and_names_what_code_listens_to(string method)
    {
        string source = PanelSource();
        string body = Regex.Match(source, $@"void {method}\([^)]*\)\s*\{{.*?\n    \}}", RegexOptions.Singleline).Value;
        Assert.Contains("_state = new()", body);
        Assert.Contains("NotifyStateReplaced();", body);
        string notify = Regex.Match(source, @"void NotifyStateReplaced\(\)\s*\{.*?\n    \}", RegexOptions.Singleline).Value;
        foreach (string name in (string[])["OpenStage", "HasPlan", "PlannedRoads"])
            Assert.Contains($"nameof({name})", notify);
    }

    [Fact]
    public void The_panel_keeps_only_app_values_and_derived_ones_outside_the_state()
    {
        // A value of one world belongs in GeneratePanelState, or the next world keeps it.
        string[] outside = ["_hasWorld", "_isRunning", "_progress", "_isCancellable", "_editorBusy", "_isBatchRunning",
            "_townRequestCount", "_townRequestArea"];
        var fields = Regex.Matches(PanelSource(), @"\[ObservableProperty\]\s*(?:\[[^\]]*\]\s*)*private [^;=]*?(_\w+)\s*[;=]")
            .Select(m => m.Groups[1].Value);
        Assert.Equal(outside.Order(), fields.Order());
    }

    [Theory]
    [InlineData("PresetBox", "SelectedPreset", "PresetHint", "PresetUse_Click")]
    [InlineData("TownPresetBox", "SelectedTownPreset", "TownPresetHint", "TownPresetUse_Click")]
    public void Preset_boxes_show_the_state_and_a_hint_when_empty(string name, string selected, string hint, string use)
    {
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var window = XDocument.Load(Path.Combine(AppFolder(), "MainWindow.xaml"));
        var box = Assert.Single(window.Descendants(), e => (string?)e.Attribute(xaml + "Name") == name);
        Assert.Equal($"{{Binding Generate.{selected}}}", (string?)box.Attribute("SelectedItem"));
        Assert.Contains(box.ElementsAfterSelf(), e => (string?)e.Attribute("Text") == $"{{Binding Generate.{hint}}}");
        var button = Assert.Single(window.Descendants(), e => (string?)e.Attribute("Click") == use);
        Assert.Equal($"{{Binding Generate.Has{selected}}}", (string?)button.Attribute("IsEnabled"));
    }

    private static string PanelSource() => string.Join("\n", Directory.GetFiles(AppFolder(), "GenerateViewModel*.cs")
        .Select(File.ReadAllText)).ReplaceLineEndings("\n");

    private static string AppFolder()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "MapEditor.slnx")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, "src", "MapEditor.App");
    }
}
