using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.App.Map;

public enum ToolPhase
{
    Down,
    Move,
    Up,
}

/// <summary>A tool press/drag/release at <see cref="MapPoint"/> (metres from the north-west corner).</summary>
public sealed class ToolInputEventArgs(ToolPhase phase, Point mapPoint, ModifierKeys modifiers, int clickCount = 1) : EventArgs
{
    public ToolPhase Phase { get; } = phase;
    public Point MapPoint { get; } = mapPoint;
    public ModifierKeys Modifiers { get; } = modifiers;

    /// <summary>Whether the pointer has reached the system drag distance from the press.</summary>
    public bool DragThresholdPassed { get; init; }

    /// <summary>2 for the second press of a double-click.</summary>
    public int ClickCount { get; } = clickCount;

    /// <summary>The drag ended because the map lost the mouse capture.</summary>
    public bool CaptureLost { get; init; }
}

/// <summary>The Multi-select tool's box and selected items, in map coordinates.</summary>
public sealed record MultiSelectionOverlay(Rect? Box,
    IReadOnlyList<(Rect Bounds, int Front)> Prefabs, IReadOnlyList<(Point Centre, float Rotation)> Spawns, IReadOnlyList<Rect>? Replaced = null);

/// <summary>A Land mode outline in map coordinates.</summary>
public sealed record LandTrace(List<Point> Points, bool CutsWater, bool Closed = true);

/// <summary>The saved drawing's outlines in map coordinates.</summary>
public sealed record LandOutline(IReadOnlyList<(Rect Bounds, bool CutsWater)> Boxes, IReadOnlyList<LandTrace> Strokes);

/// <summary>The guide image and its placement in map coordinates.</summary>
public sealed record LandPicturePreview(ImageSource Image, Rect Bounds, double Opacity, bool Selected);

/// <summary>A world-aligned mask clipped to the guide picture's rectangle.</summary>
public sealed record LandPictureTracePreview(ImageSource Image, Rect PictureBounds);

/// <summary>The drawn coast and outlines in Land mode, in map coordinates.</summary>
public sealed record LandPreview(ImageSource? Coast, IReadOnlyList<(Rect Bounds, bool CutsWater)> Boxes, int? Selected)
{
    public LandTrace? Trace { get; init; }
    public BrushCursor? Brush { get; init; }
    public LandPicturePreview? Picture { get; init; }
    public LandPictureTracePreview? PictureTrace { get; init; }

    /// <summary>The corners and side midpoints used for both drawing and picking resize handles.</summary>
    internal static Point[] ResizeHandles(Rect box, bool cornersOnly = false) => cornersOnly
        ? [box.TopLeft, box.TopRight, box.BottomLeft, box.BottomRight]
        :
    [
        box.TopLeft, box.TopRight, box.BottomLeft, box.BottomRight,
        new(box.Left + box.Width / 2, box.Top), new(box.Left + box.Width / 2, box.Bottom),
        new(box.Left, box.Top + box.Height / 2), new(box.Right, box.Top + box.Height / 2),
    ];
}

/// <summary>A road being drawn: its points in map coordinates and its full width in metres.</summary>
public sealed record RoadPreview(IReadOnlyList<Point> MapPoints, double WidthMetres, bool Asphalt);

/// <summary>The ruler's points in map coordinates and the measurements between them.</summary>
public sealed record RulerOverlay(IReadOnlyList<Point> MapPoints, RulerMeasurement Measurement, bool LastLegIsLive);

/// <summary>How a <see cref="BridgePreview"/> is drawn: being aimed, planned (Enter builds it), selected, or being dragged.</summary>
public enum BridgePreviewKind
{
    Aiming,
    Planned,
    Selected,
    Dragging,
}

/// <summary>
/// A bridge about to be built or being edited: its deck in map coordinates, its pieces, a label (length, deck height and
/// ramps) and the ramps it would get (#43).
/// </summary>
public sealed record BridgePreview(Rect MapRect, bool AlongZ, int Pieces, string Label, BridgePreviewKind Kind)
{
    public IReadOnlyList<RampPreview> Ramps { get; init; } = [];
}

/// <summary>A ramp in a bridge preview: the road it would pave, in map coordinates, and whether it needs a look (steep, or stopped short).</summary>
public sealed record RampPreview(Rect MapRect, bool Warning);

/// <summary>Where the road tool would put its next point for the mouse, and whether that is on a road's end.</summary>
public sealed record RoadSnap(Point MapPoint, bool OnEnd);

/// <summary>
/// Outline shown under the mouse: a circle (brushes) or a rotated square (stamps), with the stamp seen from above
/// inside it when <see cref="Picture"/> is set.
/// </summary>
public sealed record BrushCursor(double SizeMetres, bool Square = false, double RotationDegrees = 0, ImageSource? Picture = null);

/// <summary>
/// A prefab about to be placed or moved: its footprint in map coordinates, the way its front faces
/// (0 north, 1 west, 2 south, 3 east; -1 unknown), whether it has warnings, the lot it snaps into, and the prefab
/// and its turn, so the ghost can show the prefab from above. <see cref="Replaces"/> are the POIs it covers, which
/// placing it there replaces, and <see cref="Copies"/> the same POI elsewhere in the town.
/// </summary>
public sealed record PrefabGhost(Rect MapRect, int Front, bool Warning, Rect? Lot = null, bool LotFits = true,
    PrefabInfo? Info = null, int Rotation = 0)
{
    public ImageSource? Picture { get; init; }
    public IReadOnlyList<Rect> Replaces { get; init; } = [];
    public IReadOnlyList<PrefabInstance> Copies { get; init; } = [];
}

/// <summary>A planned town tile: its cell in map coordinates, its district's preview colour and its street exits (bit 0 north, then clockwise).</summary>
public sealed record TownTilePreview(Rect MapRect, Color Colour, string DistrictName, int Exits);

/// <summary>
/// The Town tool's selection and, once planned, the town it would build: tiles, POIs and traders, the prefabs it
/// replaces, and the link roads (all in map coordinates). While dragging, <see cref="Drag"/> is the rectangle
/// under the mouse and <see cref="Cells"/> the whole 150 m cells it snaps to; <see cref="TooSmall"/> when it
/// holds none. <see cref="OffRoads"/> are link roads the user turned off, and <see cref="Handles"/> shows the
/// box's resize handles.
/// </summary>
public sealed record TownPreview(
    Rect Selection,
    IReadOnlyList<TownTilePreview> Tiles,
    IReadOnlyList<Rect> Pois,
    IReadOnlyList<Rect> Traders,
    IReadOnlyList<Rect> Removed,
    IReadOnlyList<IReadOnlyList<Point>> Roads)
{
    public Rect? Drag { get; init; }
    public IReadOnlyList<Rect> Cells { get; init; } = [];
    public bool TooSmall { get; init; }
    public IReadOnlyList<IReadOnlyList<Point>> OffRoads { get; init; } = [];
    public bool Handles { get; init; }

    /// <summary>The streets round an organic town's tiles.</summary>
    public IReadOnlyList<IReadOnlyList<Point>> Streets { get; init; } = [];

    /// <summary>The POIs that stay too close to a planned town, at another height (<see cref="PoisBesideTown"/>).</summary>
    public IReadOnlyList<Rect> TooClose { get; init; } = [];

    /// <summary>Planned POI groups, drawn in their real shape.</summary>
    public IReadOnlyList<GroupPreview> Groups { get; init; } = [];
}

/// <summary>
/// A planned POI group: its box in map coordinates, the outline of its site from the box's north-west corner in metres, and
/// the group seen from above once that picture is ready.
/// </summary>
public sealed record GroupPreview(Rect MapRect, Geometry Outline, ImageSource? Picture);

/// <summary>
/// The Generate panel's area to generate, or the one being dragged, in map coordinates.
/// </summary>
public sealed record TerrainTileOverlay(Rect? Area, Rect? Drag);
