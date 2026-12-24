using System.Windows;
using System.Windows.Media;
using MapEditor.Core.GameData;
using MapEditor.Core.IO;

namespace MapEditor.App;

/// <summary>Display values for the editor's World tab. The statistics themselves come from Core.</summary>
public sealed class WorldStatsViewModel
{
    public WorldStatsViewModel(WorldStatistics stats, GameNames names, BiomeTable biomes)
    {
        Name = stats.Name;
        Size = $"{stats.Size:N0} \u00D7 {stats.Size:N0} m";
        Height = $"{stats.MinHeightMetres:0.0} – {stats.MaxHeightMetres:0.0} m";
        LandPercent = stats.LandPercent;
        WaterPercent = stats.WaterPercent;
        Biomes = WorldStatsDisplay.BiomeRows(stats).Select(row =>
        {
            var biome = biomes.Biomes.FirstOrDefault(def => def.Name.Equals(row.Name, StringComparison.OrdinalIgnoreCase));
            uint color = biome is null ? 0x808080u : biome.DisplayColor;
            return new ShareRow(names.Biome(row.Name), row.LandPercent, color, row.Pois, biome?.ColorCodeLine);
        }).ToArray();
        BiomeCount = Biomes.Count(row => row.Percent > 0);
        BiomeStatus = BiomeCount > 0 ? "" : stats.LandPercent == 0 ? "No land" : "Biome data unavailable";
        Asphalt = $"{stats.AsphaltKm:0.###} km";
        Gravel = $"{stats.GravelKm:0.###} km";

        Placements =
        [
            new("POIs", $"{stats.Pois:N0}", Icons.PoiPin, new Thickness(0)),
            new("Street tiles", $"{stats.StreetTiles:N0}", Icons.StreetTiles, new Thickness(1, 0, 0, 0)),
            new("Towns", $"{stats.Towns:N0}", Icons.Town, new Thickness(1, 0, 0, 0)),
            new("Traders", $"{stats.Traders:N0}", Icons.Trader, new Thickness(1, 0, 0, 0)),
            new("Spawn points", $"{stats.SpawnPoints:N0}", Icons.Flag, new Thickness(1, 0, 0, 0)),
        ];
        PoisByTier = WorldStatsDisplay.TierBars(stats)
            .Select(bar => new TierColumn(bar.Tier is int tier ? $"Tier {tier}" : "Unknown", bar.Count,
                bar.HeightFraction * WorldStatsDisplay.TierBarMaxHeight))
            .ToArray();

        var files = new List<ValueRow> { new("Prefabs", $"{stats.Prefabs:N0}") };
        if (stats.Radiation is { } rad)
            files.Add(new("Radiation", $"{rad.Width:N0} \u00D7 {rad.Height:N0}, {rad.Marked:N0} px"));
        Files = files;
        ExtraFiles = stats.ExtraFiles.Count > 0 ? "Extra files\n" + string.Join(", ", stats.ExtraFiles) : "";
        Warnings = stats.Warnings;
    }

    public string Name { get; }
    public string Size { get; }
    public string Height { get; }
    public double LandPercent { get; }
    public double WaterPercent { get; }
    public GridLength LandWidth => new(LandPercent, GridUnitType.Star);
    public GridLength WaterWidth => new(WaterPercent, GridUnitType.Star);
    public GridLength SurfaceGap => new(LandPercent > 0 && WaterPercent > 0 ? 3 : 0);
    public IReadOnlyList<ShareRow> Biomes { get; }
    public string BiomeStatus { get; }
    public int BiomeCount { get; }
    public string Asphalt { get; }
    public string Gravel { get; }
    public IReadOnlyList<Feature> Placements { get; }
    public IReadOnlyList<TierColumn> PoisByTier { get; }
    public IReadOnlyList<ValueRow> Files { get; }
    public string ExtraFiles { get; }
    public IReadOnlyList<string> Warnings { get; }

    public sealed record ShareRow(string Label, double Percent, uint Color, int Pois, string? ColorCodeLine)
    {
        public string? Tooltip => ColorCodeLine is null ? null : $"{Label}\n{ColorCodeLine}";
    }

    public sealed record Feature(string Label, string Value, Geometry Icon, Thickness Divider);
    public sealed record TierColumn(string Label, int Count, double Height);
    public sealed record ValueRow(string Label, string Value);
}
