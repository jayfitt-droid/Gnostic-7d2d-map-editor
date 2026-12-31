using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using MapEditor.App.Map;
using MapEditor.Core.Edit;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Outskirts;

namespace MapEditor.App.Editing;

/// <summary>
/// The Generate panel's map tools: painting plains, hills or mountains onto 256 m tiles, and dragging the area a
/// stage regenerates. Painting changes the generator's settings, not the world, so it isn't on the undo history.
/// </summary>
public sealed class GenerateToolController
{
    private readonly MapView _map;
    private readonly MainViewModel _vm;
    private Point? _dragStart;
    private Rect? _drag;
    private IReadOnlyList<PoiBesideTown> _tooClose = [];

    public GenerateToolController(MapView map, MainViewModel vm)
    {
        _map = map;
        _vm = vm;
        _map.ToolInput += OnToolInput;
    }

    public World? World { get; set; }

    /// <summary>The generator stages for the open world and its settings, or null without them.</summary>
    public Func<World, GeneratorStages?>? Stages { get; set; }


    /// <summary>The Place features tool was clicked at this world position (metres east, north).</summary>
    public event EventHandler<(float X, float Z)>? FeatureClicked;

    public bool IsDragging => _dragStart is not null;

    private GenerateViewModel G => _vm.Generate;

    private void OnToolInput(object? sender, ToolInputEventArgs e)
    {
        if (World is not { } world || _vm.SelectedTool is not (EditorTool.GenerateArea or EditorTool.Features)) return;
        if (G.IsRunning && e.Phase == ToolPhase.Down) return;

        if (_vm.SelectedTool == EditorTool.Features)
        {
            if (e.Phase == ToolPhase.Down) FeatureClicked?.Invoke(this, ((float)e.MapPoint.X, (float)(world.Size - e.MapPoint.Y)));
            return;
        }

        switch (e.Phase)
        {
            case ToolPhase.Down:
                _dragStart = e.MapPoint;
                _drag = new Rect(e.MapPoint, e.MapPoint);
                break;
            case ToolPhase.Move when _dragStart is { } start:
                _drag = new Rect(start, e.MapPoint);
                break;
            // A dialog, a save or another window took the mouse: the area stays as it was.
            case ToolPhase.Up when e.CaptureLost:
                _dragStart = null;
                _drag = null;
                break;
            case ToolPhase.Up when _dragStart is { } start:
                var tiles = TilesUnder(world, new Rect(start, e.MapPoint));
                _dragStart = null;
                _drag = null;
                if (!tiles.IsEmpty)
                {
                    G.Area = tiles;
                    G.WholeMap = false;
                    _vm.Status = $"Area set: {G.AreaText}. Press Generate in the Generate panel.";
                }
                break;
        }
        Refresh();
    }

    /// <summary>The tile under a map point (map y from the north edge; tile z from the south).</summary>
    private static (int X, int Z) Tile(World world, Point map) =>
        ((int)Math.Floor(map.X / TerrainStage.TileSize), (int)Math.Floor((world.Size - map.Y) / TerrainStage.TileSize));

    /// <summary>Every tile the rectangle touches.</summary>
    private static GridRect TilesUnder(World world, Rect map)
    {
        int tiles = world.Size / TerrainStage.TileSize;
        var (x0, z1) = Tile(world, map.TopLeft);
        var (x1, z0) = Tile(world, new Point(map.Right - 0.01, map.Bottom - 0.01));
        return new GridRect(x0, z0, x1 + 1, z1 + 1).Clamp(tiles, tiles);
    }

    /// <summary>The map rectangle of a tile area.</summary>
    public static Rect MapRect(World world, GridRect tiles) =>
        new(tiles.X0 * TerrainStage.TileSize, world.Size - tiles.Z1 * TerrainStage.TileSize,
            (tiles.X1 - tiles.X0) * TerrainStage.TileSize, (tiles.Z1 - tiles.Z0) * TerrainStage.TileSize);

    /// <summary>
    /// Shows the planned towns on every tab and with every tool, until they are built, cleared or undone. Also shows
    /// the area to generate and the picked feature while the Generate panel is open or one of its tools is in use.
    /// </summary>
    public void Refresh()
    {
        if (!ReferenceEquals(_streetsOf, G.Planned)) StopPlanningStreets();
        if (World is null || _vm.SelectedTool != EditorTool.GenerateArea)
            _dragStart = null;
        if (_dragStart is null) _drag = null;
        // The world doesn't change while an area is dragged. While a stage runs, the last result stays until the edit is done.
        if (World is null || _dragStart is null && !World.IsHeld)
        {
            _tooClose = World is { } edited ? Stages?.Invoke(edited)?.PoisTooClose(G.Planned) ?? [] : [];
            G.SteepBanksWarning = GenerateSettingsText.PoisBesideTowns(_tooClose, G.Planned.Count);
        }
        if (World is not { } world)
        {
            _map.TerrainTiles = null;
            _map.TownPreviews = [];
            return;
        }
        bool show = _vm.ShowSidePanel && _vm.SidePanelTab == MainViewModel.GenerateTab
                    || _vm.SelectedTool is EditorTool.GenerateArea or EditorTool.Features;
        var previews = G.Planned.Select(t => TownPlanPreview.Create(world, _map, _vm.GeneratorPrefabs, t.Plan,
            t.Plan.Tiles.Where(tile => tile.District is not null), Rect.Empty) with
            {
                // Where an organic town's streets and POIs will go, until they are planned.
                Cells = [.. (t.Plan.Outskirts is null ? t.Site.Land ?? [] : []).Select(c => new Rect(c[0] * TownSiteStage.Cell, world.Size - (c[1] + 1) * TownSiteStage.Cell, TownSiteStage.Cell, TownSiteStage.Cell))],
            }).ToList();
        if (G.PlannedGroups.Count == 0)
        {
            _groupOutlines.Clear();
            _groupPictures.Clear();
        }
        else
            previews.Add(new TownPreview(Rect.Empty, [], [], [], [], []) { Groups = [.. G.PlannedGroups.Select(s => Preview(world, s))] });
        if (_tooClose.Count > 0)
            previews.Add(new TownPreview(Rect.Empty, [], [], [], [], [])
            {
                TooClose = [.. _tooClose.Select(p => new Rect(p.Cells.X0, world.Size - p.Cells.Z1, p.Cells.X1 - p.Cells.X0, p.Cells.Z1 - p.Cells.Z0))],
            });
        if (show)
        {
            Rect? area = !G.WholeMap && G.Area is { } a ? MapRect(world, a) : null;
            _map.TerrainTiles = new TerrainTileOverlay(area, _drag);
            // The picked feature (a whole long river) gets a box round each of its stamps.
            if (G.SelectedFeature is { } picked)
                foreach (var f in G.Settings.PlacedFeatures.Where(f => f == picked || picked.Chain != 0 && f.Chain == picked.Chain))
                {
                    var cells = f.Cells.Aggregate(GridRect.Empty, (r, c) => r.Union(new GridRect(c[0], c[1], c[0] + 1, c[1] + 1))).Scale(TownSiteStage.Cell);
                    previews.Add(new TownPreview(new Rect(cells.X0, world.Size - cells.Z1, cells.X1 - cells.X0, cells.Z1 - cells.Z0), [], [], [], [], []));
                }
        }
        else _map.TerrainTiles = null;
        _map.TownPreviews = previews;
    }

    private CancellationTokenSource? _planningStreets;
    private IReadOnlyList<PlannedTown>? _streetsOf; // the plan they are planned for

    /// <summary>
    /// Shows the planned towns, and plans the streets and POIs round the organic ones in the background. Each town's show
    /// as they are ready.
    /// </summary>
    public async Task ShowPlanAsync(GeneratorStages stages)
    {
        Refresh();
        StopPlanningStreets();
        var towns = G.Planned;
        using var request = new CancellationTokenSource();
        var cancel = request.Token;
        try
        {
            if (stages.DraftOutskirts(towns) is not { } draft) return;
            (_planningStreets, _streetsOf) = (request, towns);
            var planned = new Progress<(PlannedTown Town, OutskirtPlan Outskirts)>(p =>
            {
                if (cancel.IsCancellationRequested || !ReferenceEquals(towns, G.Planned)) return;
                G.ShowOutskirts(p.Town, p.Outskirts);
                Refresh();
            });
            await Task.Run(() => draft.Plan(planned, cancel), cancel);
        }
        catch (Exception) when (cancel.IsCancellationRequested) { }
        catch (Exception ex)
        {
            // The squares stay on the map, and Build plans the towns again.
            App.LogError(ex);
        }
        finally
        {
            if (ReferenceEquals(_planningStreets, request)) (_planningStreets, _streetsOf) = (null, null);
        }
    }

    /// <summary>Stops planning streets for the map, also before a build, which plans them itself.</summary>
    public void StopPlanningStreets()
    {
        _planningStreets?.Cancel();
        (_planningStreets, _streetsOf) = (null, null);
    }

    private readonly Dictionary<(PoiGroup Group, int Turn), Geometry> _groupOutlines = [];
    private readonly HashSet<PoiGroupRow> _groupPictures = [];

    private GroupPreview Preview(World world, GroupSite site)
    {
        // Pieces can be turned on or off after the plan, and then the group's size is no longer the saved one.
        var row = G.InstalledGroup(site.Key) is { Group.Width: > 0 } installed ? installed : null;
        var (width, depth) = row?.Group.Size(site.Turn) ?? (site.Width, site.Depth);
        int left = site.X - width / 2, bottom = site.Z - depth / 2;
        var rect = new Rect(left, world.Size - bottom - depth, width, depth);
        if (row is null) return new(rect, new RectangleGeometry(new Rect(0, 0, width, depth)), null);
        if (_groupPictures.Add(row)) _ = LoadPicture(row);
        return new(rect, Outline(row.Group, site.Turn), row.Picture(site.Turn));
    }

    private async Task LoadPicture(PoiGroupRow row)
    {
        await row.LoadPreview();
        if (row.Picture(0) is not null) Refresh();
    }

    private Geometry Outline(PoiGroup group, int turn)
    {
        if (_groupOutlines.TryGetValue((group, turn), out var known)) return known;
        var layout = group.Layout(turn);
        var shape = new GeometryGroup { FillRule = FillRule.Nonzero };
        foreach (var r in layout.Rectangles())
            shape.Children.Add(new RectangleGeometry(new Rect(r.X0, layout.Depth - r.Z1, r.X1 - r.X0, r.Z1 - r.Z0)));
        var outline = shape.GetOutlinedPathGeometry();
        outline.Freeze();
        return _groupOutlines[(group, turn)] = outline;
    }
}
