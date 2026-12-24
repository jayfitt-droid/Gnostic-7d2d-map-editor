using System.Globalization;
using System.Xml.Linq;
using MapEditor.Core.Ops;
using MapEditor.Core.Rendering;

namespace MapEditor.Core.GameData;

/// <summary>A biome and the exact colour that identifies it in biomes.png.</summary>
public sealed record BiomeDefinition(string Name, uint Color)
{
    /// <summary>The colour the map shows for this biome. Only for display: <see cref="Color"/> stays the identity.</summary>
    public uint DisplayColor => MapRenderer.BiomeDisplayColor(this);

    /// <summary>The tooltip line that gives the biome's colour code.</summary>
    public string ColorCodeLine => $"biomes.xml colour: #{Color:X6}";

    /// <summary>The friendly name, then the colour code on a second line.</summary>
    public string Tooltip => $"{GameNames.Current.Biome(Name)}\n{ColorCodeLine}";
}

/// <summary>Biome names and map colours, read from the game's Data/Config/biomes.xml.</summary>
public sealed class BiomeTable
{
    /// <summary>Vanilla colours, used when no game install is configured.</summary>
    public static readonly BiomeTable Vanilla = new(
    [
        new("pine_forest", 0x004000),
        new("burnt_forest", 0xBA00FF),
        new("desert", 0xFFE477),
        new("snow", 0xFFFFFF),
        new("wasteland", 0xFFA800),
        new("underwater", 0x001234),
    ]);

    public BiomeTable(IReadOnlyList<BiomeDefinition> biomes) => Biomes = biomes;

    public IReadOnlyList<BiomeDefinition> Biomes { get; }

    public BiomeDefinition? FindByColor(uint rgb) => Biomes.FirstOrDefault(b => b.Color == rgb);

    /// <summary>The biome for one of RWG's own tags (forest, burntforest), or null if the table does not have it.</summary>
    public BiomeDefinition? FindByTag(string tag) => Biomes.FirstOrDefault(b => TownGenerator.BiomeTag(b.Name) == tag);

    public static BiomeTable Load(string biomesXmlPath)
    {
        var list = new List<BiomeDefinition>();
        foreach (var e in XDocument.Load(biomesXmlPath).Descendants("biome"))
        {
            string name = (string?)e.Attribute("name") ?? "";
            string color = ((string?)e.Attribute("biomemapcolor") ?? "").TrimStart('#');
            if (name.Length == 0 || color.Length != 6) continue;
            if (uint.TryParse(color, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
                list.Add(new BiomeDefinition(name, rgb));
        }
        return new BiomeTable(list);
    }

    public static BiomeTable Load(GameInstall install) => Load(Path.Combine(install.ConfigDir, "biomes.xml"));
}
