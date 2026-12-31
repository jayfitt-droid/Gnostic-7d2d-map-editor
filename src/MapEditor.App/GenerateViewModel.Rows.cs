using CommunityToolkit.Mvvm.ComponentModel;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;

namespace MapEditor.App;

public sealed class BiomeHeightRow(GenerateViewModel owner, int index) : ObservableObject
{
    private BiomeHeightBand Band
    {
        get => owner.Settings.BiomeBands.Bands[index];
        set { owner.Settings.BiomeBands.Bands[index] = value; owner.NoteEdit(); }
    }

    public string Name => Band.Name;
    public string HeightLabel => $"{Name} start height above sea level (m)";

    public bool Enabled
    {
        get => Band.Enabled;
        set { if (value == Enabled) return; Band = Band with { Enabled = value }; OnPropertyChanged(); }
    }

    public int Start
    {
        get => Band.Start;
        set
        {
            int start = Math.Max(0, value);
            if (start != Start) Band = Band with { Start = start };
            OnPropertyChanged();
        }
    }
}

/// <summary>A biome's row in the Generate panel: its own plains, hills and mountains weights, when ticked.</summary>
public sealed class BiomeWeightRow(GenerateViewModel owner, RwgBiome biome) : ObservableObject
{
    public RwgBiome Biome { get; } = biome;

    /// <summary>The game's name for the biome, e.g. "Pine Forest".</summary>
    public string Name => GameNames.Current.Biome(Biome switch
    {
        RwgBiome.Forest => "pine_forest",
        RwgBiome.BurntForest => "burnt_forest",
        RwgBiome.Desert => "desert",
        RwgBiome.Snow => "snow",
        _ => "wasteland",
    });

    private TerrainOptions Terrain => owner.Settings.Terrain;

    public bool Own
    {
        get => Terrain.BiomeWeights.ContainsKey(Biome);
        set
        {
            if (value == Own) return;
            if (value) Terrain.BiomeWeights[Biome] = Terrain.WeightsFor(Biome);
            else Terrain.BiomeWeights.Remove(Biome);
            Refresh();
            owner.NoteEdit();
        }
    }

    public int Plains
    {
        get => Terrain.WeightsFor(Biome).Plains;
        set => Set(Terrain.WeightsFor(Biome) with { Plains = Math.Clamp(value, 0, 99) });
    }

    public int Hills
    {
        get => Terrain.WeightsFor(Biome).Hills;
        set => Set(Terrain.WeightsFor(Biome) with { Hills = Math.Clamp(value, 0, 99) });
    }

    public int Mountains
    {
        get => Terrain.WeightsFor(Biome).Mountains;
        set => Set(Terrain.WeightsFor(Biome) with { Mountains = Math.Clamp(value, 0, 99) });
    }

    private void Set(TerrainWeights weights)
    {
        Terrain.BiomeWeights[Biome] = weights;
        Refresh();
        owner.NoteEdit();
    }

    public void Refresh() => OnPropertyChanged(string.Empty);
}

/// <summary>A township's row in the Generate panel's town table.</summary>
public sealed class TownRowViewModel(TownRow row) : ObservableObject
{
    public TownRow Row { get; } = row;

    public string Name => Row.Township;

    /// <summary>The township's friendly name, e.g. "Old West". The game has none, so the editor keeps its own list (<see cref="GameNames.TownshipNames"/>).</summary>
    public string DisplayName => GameNames.Township(Row.Township);

    /// <summary>What the game's own town types are, in plain words (from rwgmixer's biomes and flags); empty for others.</summary>
    public string Description => Row.Township switch
    {
        "oldwest" => "Desert ghost town. No trader, one street out",
        "forest_countrytown" => "Small village in the forest",
        "bforest_countrytown" => "Small village in the burnt forest",
        "bforest_town" => "Town in the burnt forest",
        "countrytown" => "Small village in desert or snow",
        "town" => "Town in desert or snow",
        "city" => "City in desert or snow",
        "wasteland_city" => "City in the wasteland",
        "citybig" => "The biggest city, in the wasteland",
        "roadside" => "Single roadside stop. No trader",
        _ => "",
    };

    public int Count
    {
        get => Row.Count;
        set { Row.Count = Math.Clamp(value, 0, 999); Changed(); }
    }

    public int MinTiles
    {
        get => Row.MinTiles;
        set { Row.MinTiles = Math.Clamp(value, 1, 400); Changed(); OnPropertyChanged(nameof(SizeText)); }
    }

    public int MaxTiles
    {
        get => Row.MaxTiles;
        set { Row.MaxTiles = Math.Clamp(value, 1, 400); Changed(); OnPropertyChanged(nameof(SizeText)); }
    }

    /// <summary>The size range in metres, roughly: a town of n tiles is about the square root of n tiles across.</summary>
    public string SizeText
    {
        get
        {
            static int Across(int tiles) => (int)(Math.Round(Math.Sqrt(tiles) * TownSiteStage.Cell / 50) * 50);
            return Across(Row.MinTiles) == Across(Row.MaxTiles) ? $"{Across(Row.MinTiles)} m" : $"{Across(Row.MinTiles)}–{Across(Row.MaxTiles)} m";
        }
    }

    /// <summary>The fewest street tiles to any other town.</summary>
    public int Distance
    {
        get => Row.Distance;
        set { Row.Distance = Math.Clamp(value, 1, 50); Changed(); }
    }

    /// <summary>The biomes it may start in, comma separated; empty for rwgmixer's list.</summary>
    public string Biomes
    {
        get => Row.Biomes is null ? "" : string.Join(", ", Row.Biomes);
        set
        {
            var list = value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(b => b.ToLowerInvariant()).Where(b => TownSiteStage.BiomeTags.Contains(b)).Distinct().ToList();
            Row.Biomes = list.Count == 0 ? null : list;
            Changed();
        }
    }

    /// <summary>The user changed this row (not raised by <see cref="Refresh"/>).</summary>
    public event EventHandler? Edited;

    private void Changed([System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        OnPropertyChanged(name);
        Edited?.Invoke(this, EventArgs.Empty);
    }

    public void Refresh() => OnPropertyChanged(string.Empty);
}


/// <summary>A feature kind's row in the Generate panel: how many, and its size range (rwgmixer's scale).</summary>
public sealed class FeatureRowViewModel(FeatureRow row, (int Few, int Default, int Many) game) : ObservableObject
{
    public FeatureRow Row { get; } = row;

    public static string NameOf(FeatureKind kind) => kind switch
    {
        FeatureKind.River => "River",
        FeatureKind.Canyon => "Canyon",
        FeatureKind.Crater => "Crater",
        _ => "Lake",
    };

    public string Name => NameOf(Row.Kind) + "s";

    /// <summary>The game's Few and Many, beside the count.</summary>
    public (int Few, int Default, int Many) GameCounts { get; } = game;
    public string GameNote => GameCounts == default ? "" : $"few {GameCounts.Few}, many {GameCounts.Many}";

    public int Count
    {
        get => Row.Count;
        set { Row.Count = Math.Clamp(value, 0, 999); Changed(); }
    }

    public float ScaleMin
    {
        get => Row.ScaleMin;
        set { Row.ScaleMin = Math.Clamp(value, 0.1f, 10); Changed(); }
    }

    public float ScaleMax
    {
        get => Row.ScaleMax;
        set { Row.ScaleMax = Math.Clamp(value, 0.1f, 10); Changed(); }
    }

    /// <summary>The user changed this row (not raised by <see cref="Refresh"/>).</summary>
    public event EventHandler? Edited;

    private void Changed([System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        OnPropertyChanged(name);
        Edited?.Invoke(this, EventArgs.Empty);
    }

    public void Refresh() => OnPropertyChanged(string.Empty);
}
