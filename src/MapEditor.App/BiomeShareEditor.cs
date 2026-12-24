using CommunityToolkit.Mvvm.ComponentModel;
using MapEditor.Core.GameData;
using MapEditor.Core.Ops;

namespace MapEditor.App;

/// <summary>The share sliders and their percentages, shared by New World and Terrain.</summary>
internal sealed class BiomeShareEditor
{
    public BiomeShareEditor(IEnumerable<BiomeShare> shares)
    {
        Rows = shares.Select(share => new BiomeShareRow(share)).ToArray();
        UpdatePercents();
        foreach (var row in Rows)
            row.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(BiomeShareRow.Weight)) return;
                UpdatePercents();
                Changed?.Invoke();
            };
    }

    public IReadOnlyList<BiomeShareRow> Rows { get; }
    public event Action? Changed;

    public List<BiomeShare> GetShares() => Rows.Select(row => new BiomeShare(row.Name, row.Color, row.Weight)).ToList();

    public void ResetDefaults()
    {
        foreach (var row in Rows) row.Weight = BiomeLayout.DefaultWeight(row.Color);
    }

    private void UpdatePercents()
    {
        int total = Rows.Sum(row => row.Weight);
        foreach (var row in Rows)
            row.PercentText = total == 0 ? "0%" : $"{100.0 * row.Weight / total:0}%";
    }
}

public sealed class BiomeShareRow(BiomeShare share) : ObservableObject
{
    public string Name => share.Name;
    public uint Color => share.Color;
    /// <summary>The biome for the dot and its tooltip.</summary>
    public BiomeDefinition Biome { get; } = new(share.Name, share.Color);

    private int _weight = share.Weight;
    public int Weight
    {
        get => _weight;
        set => SetProperty(ref _weight, value);
    }

    private string _percentText = "";
    public string PercentText
    {
        get => _percentText;
        internal set => SetProperty(ref _percentText, value);
    }
}
