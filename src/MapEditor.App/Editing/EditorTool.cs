using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace MapEditor.App;

public enum EditorTool
{
    Select,
    Raise,
    Lower,
    Flatten,
    Smooth,
    Noise,
    Stamp,
    Biome,
    Radiation,
    Water,
    Road,
    /// <summary>Draws a bridge: click the start, click the end; the pieces, footings and ramps are built as one edit.</summary>
    Bridge,
    Prefab,
    Trader,
    Spawn,
    Town,
    /// <summary>The Generate panel's tool: drags the area a stage regenerates.</summary>
    GenerateArea,
    /// <summary>The Generate panel's tool: places lakes, rivers, canyons and craters by hand and picks them.</summary>
    Features,
    /// <summary>Selects and edits a group of items on the map.</summary>
    MultiSelect,
    /// <summary>Measures distance and height on the map.</summary>
    Ruler,
    Erode,
    MountainRange,
    /// <summary>Edits planned roads from the Highways stage.</summary>
    RoadPlan,
    CameraPath,
    /// <summary>The Generate panel's tool: draws and changes the Keep areas, as rectangles or outlines.</summary>
    KeepArea,
}

/// <summary>
/// A tool as shown on the ribbon: its icon, keyboard shortcut and a hint for its tooltip and the tool panel.
/// </summary>
public sealed partial class ToolItem(EditorTool tool, string label, string shortcut, Geometry icon, string hint) : ObservableObject
{
    public EditorTool Tool { get; } = tool;
    public string Label { get; } = label;
    public string Shortcut { get; } = shortcut;
    public Geometry Icon { get; } = icon;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ToolTip))]
    private string _hint = hint;

    /// <summary>The name under the tool's icon in the Modern theme's toolbar.</summary>
    public string ShortLabel => Tool switch
    {
        EditorTool.Biome => "Biome",
        EditorTool.Radiation => "Radiation",
        EditorTool.Water => "Water",
        EditorTool.Prefab => "Prefabs",
        EditorTool.Spawn => "Spawns",
        EditorTool.MultiSelect => "Multi",
        EditorTool.CameraPath => "Camera",
        EditorTool.MountainRange => "Mountain",
        _ => Label,
    };

    public string Display => $"{Label}  ({Shortcut})";

    public string ToolTip => $"{Label} ({Shortcut})\n{Hint}";
}
