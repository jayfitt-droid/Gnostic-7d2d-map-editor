using System.Windows;
using System.Windows.Media;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.App.Map;

internal static class TownPlanPreview
{
    internal static TownPreview Create(World world, MapView map, PrefabLibrary library, TownPlan plan,
        IEnumerable<TownTile> tiles, Rect selection)
    {
        var tilePreviews = tiles.Select(t =>
        {
            var cells = t.Cells;
            var rect = new Rect(cells.X0, world.Size - cells.Z1, cells.X1 - cells.X0, cells.Z1 - cells.Z0);
            var district = t.District!;
            var (r, g, b) = district.PreviewColour;
            return new TownTilePreview(rect, Color.FromRgb(r, g, b), district.Name, t.Exits);
        }).ToList();
        var pois = new List<Rect>();
        var traders = new List<Rect>();
        foreach (var p in plan.Prefabs.Concat(plan.Outskirts?.Lots.Select(l => l.Poi) ?? []))
        {
            if (library.Find(p.Name) is not { IsStreetTile: false, IsPart: false } info) continue;
            var (sx, sz) = info.Footprint(p.Rotation);
            (info.IsTrader ? traders : pois).Add(map.FootprintMapRect(p.Position.X, p.Position.Z, sx, sz));
        }
        var streets = plan.Outskirts is not { } outskirts ? []
            : outskirts.MainStreets.Select(s => s.Points).Concat(outskirts.Streets.Select(s => s.Line))
                .Select(line => (IReadOnlyList<Point>)line.Select(p => new Point(p.X, world.Size - p.Y)).ToList()).ToList();
        return new TownPreview(selection, tilePreviews, pois, traders, [], []) { Streets = streets };
    }
}
