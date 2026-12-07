using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Ops;

namespace MapEditor.App;

public partial class NewWorldDialog : Window
{
    private readonly List<ShareRow> _shares;

    public NewWorldDialog(BiomeTable biomes, NewWorldPreferences? preferences, IReadOnlyList<GeneratorPreset> presets)
    {
        InitializeComponent();
        var settings = (preferences ?? new NewWorldPreferences()).Normalize(biomes, presets);
        var sizes = NewWorldPreferences.Sizes.ToList();
        NameBox.Text = "My World";
        SizeBox.ItemsSource = sizes.Select(SizeLabel).ToList();
        SizeBox.SelectedIndex = sizes.IndexOf(settings.Size);
        BaseHeightBox.Text = settings.BaseHeight.ToString(CultureInfo.CurrentCulture);
        SeedBox.Text = NewSeed().ToString(CultureInfo.InvariantCulture);
        PresetBox.ItemsSource = presets;
        PresetBox.SelectedItem = NewWorldPreferences.FindPreset(settings.PresetName, presets);

        var choices = AvailableBiomes(biomes).ToList();
        BiomeBox.ItemsSource = choices;
        BiomeBox.SelectedItem = choices.FirstOrDefault(b => b.Name == settings.BiomeName);

        _shares = choices.Select(b => new ShareRow(b.Name, b.Color, settings.BiomeShares[b.Name])).ToList();
        foreach (var row in _shares)
            row.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ShareRow.Weight)) UpdatePercents();
            };
        SharesList.ItemsSource = _shares;
        UpdatePercents();
        BiomeModeBox.SelectedIndex = settings.BiomesByHeight ? 2 : settings.GeneratesBiomes ? 1 : 0;

        var edges = Edges;
        for (int i = 0; i < edges.Length; i++)
        {
            edges[i].ItemsSource = Enum.GetValues<EdgeStyle>();
            edges[i].SelectedItem = settings.Edges[i];
        }

        PeninsulaEdgeBox.ItemsSource = Enum.GetValues<MapEdge>();
        PeninsulaEdgeBox.SelectedItem = settings.PeninsulaEdge;
        LandSlider.Value = settings.LandPercent;
        RoughSlider.Value = settings.Roughness;
        IslandsSlider.Value = settings.Islands;
        ShapeBox.ItemsSource = LandShapeChoice.All;
        ShapeBox.SelectedItem = LandShapeChoice.All.First(choice => choice.Kind == settings.Shape);
        LayoutBox.SelectedItem = BiomeLayoutChoice.For(settings.Shape).First(choice => choice.Kind == settings.Layout);
        // The action buttons have no access keys: WPF fires one without Alt when a button has the focus (#389).
        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    internal static string SizeLabel(int size) => $"{size} ({size / 1024.0:0.#}k)";

    internal static NewWorldOptions DefaultOptions(BiomeTable biomes, LandShapeKind kind)
    {
        int seed = NewSeed();
        return new("My World", 6144, BaseHeight: 35, NoiseAmplitude: 0, Seed: seed,
            Biome: DefaultBiome(AvailableBiomes(biomes))?.Color ?? 0x004000,
            Edges: [EdgeStyle.Land, EdgeStyle.Land, EdgeStyle.Land, EdgeStyle.Land],
            BiomePlan: new BiomePlan(BiomeLayoutChoice.For(kind)[0].Kind, BiomeLayout.DefaultShares(biomes)),
            Shape: new LandShape
            {
                Kind = kind,
                Seed = GeneratorSettings.LandSeed(seed),
                Drawing = kind == LandShapeKind.Drawn ? new LandDrawing() : null,
            });
    }

    private static IEnumerable<BiomeDefinition> AvailableBiomes(BiomeTable biomes) =>
        biomes.Biomes.Where(b => !b.Name.Contains("underwater", StringComparison.OrdinalIgnoreCase));

    private static BiomeDefinition? DefaultBiome(IEnumerable<BiomeDefinition> choices) =>
        choices.FirstOrDefault(b => b.Name.Contains("forest") && !b.Name.Contains("burnt")) ?? choices.FirstOrDefault();

    private LandShapeKind ShapeKind => (ShapeBox.SelectedItem as LandShapeChoice)?.Kind ?? LandShapeKind.Edges;

    private void Shape_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (PrimaryButton is null) return;
        bool shaped = ShapeKind != LandShapeKind.Edges;
        bool drawn = ShapeKind == LandShapeKind.Drawn;
        ShapePanel.Visibility = shaped && !drawn ? Visibility.Visible : Visibility.Collapsed;
        PrimaryButton.Content = drawn ? "Start drawing land" : "Create & Generate";
        BlankButton.Visibility = drawn ? Visibility.Collapsed : Visibility.Visible;
        // A shape decides the edges itself.
        EdgesGrid.Visibility = EdgesLabel.Visibility = shaped ? Visibility.Collapsed : Visibility.Visible;
        IslandsRow.Visibility = ShapeKind == LandShapeKind.Archipelago ? Visibility.Visible : Visibility.Collapsed;
        PeninsulaRow.Visibility = ShapeKind == LandShapeKind.Peninsula ? Visibility.Visible : Visibility.Collapsed;
        // One biome per island is offered for an archipelago only; keep the pick if it's still in the list.
        var kind = (LayoutBox.SelectedItem as BiomeLayoutChoice)?.Kind;
        var layouts = BiomeLayoutChoice.For(ShapeKind);
        LayoutBox.ItemsSource = layouts;
        LayoutBox.SelectedItem = layouts.FirstOrDefault(l => l.Kind == kind) ?? layouts[0];
    }

    internal NewWorldOptions Options { get; private set; } = null!;
    internal NewWorldPreferences Preferences { get; private set; } = null!;
    internal GeneratorPreset Preset => (GeneratorPreset)PresetBox.SelectedItem;
    internal bool Generate { get; private set; }

    private ComboBox[] Edges => [EdgeN, EdgeE, EdgeS, EdgeW];

    private static int NewSeed() => Random.Shared.Next(1, 100000);

    private void Reroll_Click(object sender, RoutedEventArgs e)
    {
        int seed;
        do { seed = NewSeed(); }
        while (int.TryParse(SeedBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int current) && seed == current);
        SeedBox.Text = seed.ToString(CultureInfo.InvariantCulture);
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        string name = NameBox.Text.Trim();
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            ErrorText.Text = "Enter a name that can be used as a folder name.";
            return;
        }
        if (!TryNumber(BaseHeightBox, 2, 250, out double baseHeight) ||
            !int.TryParse(SeedBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int seed))
        {
            ErrorText.Text = "Check the numbers: a ground height of 2-250 and a whole-number seed.";
            return;
        }

        BiomePlan? plan = null;
        if (GeneratesBiomes)
        {
            if (_shares.All(s => s.Weight <= 0))
            {
                ErrorText.Text = "Give at least one biome a share of the map.";
                return;
            }
            plan = new BiomePlan(((BiomeLayoutChoice)LayoutBox.SelectedItem).Kind,
                _shares.Select(s => new BiomeShare(s.Name, s.Color, s.Weight)).ToList());
        }

        // The coast's seed comes from the world seed, as each stage's does.
        var shape = new LandShape
        {
            Kind = ShapeKind,
            Seed = GeneratorSettings.LandSeed(seed),
            LandPercent = (int)LandSlider.Value,
            Roughness = (int)RoughSlider.Value,
            Islands = (int)IslandsSlider.Value,
            PeninsulaEdge = (MapEdge)PeninsulaEdgeBox.SelectedItem!,
            Drawing = ShapeKind == LandShapeKind.Drawn ? new LandDrawing() : null,
        };

        // Flat ground: the Generate panel's terrain stage raises it.
        Options = new NewWorldOptions(name, NewWorldPreferences.Sizes[SizeBox.SelectedIndex], (float)baseHeight, NoiseAmplitude: 0, Seed: seed, Biome:
            (BiomeBox.SelectedItem as BiomeDefinition)?.Color ?? BiomeLayout.ForestColor,
            Edges: Edges.Select(b => (EdgeStyle)b.SelectedItem!).ToArray(), BiomePlan: plan, Shape: shape, BiomesByHeight: BiomesByHeight);
        Preferences = new NewWorldPreferences
        {
            Size = Options.Size,
            Shape = shape.Kind,
            LandPercent = shape.LandPercent,
            Roughness = shape.Roughness,
            Islands = shape.Islands,
            PeninsulaEdge = shape.PeninsulaEdge,
            GeneratesBiomes = GeneratesBiomes,
            BiomesByHeight = BiomesByHeight,
            BiomeName = (BiomeBox.SelectedItem as BiomeDefinition)?.Name,
            Layout = ((BiomeLayoutChoice)LayoutBox.SelectedItem).Kind,
            BiomeShares = _shares.ToDictionary(s => s.Name, s => s.Weight),
            PresetName = Preset.Name,
            BaseHeight = Options.BaseHeight,
            Edges = Options.Edges!,
        };
        Generate = sender == PrimaryButton && ShapeKind != LandShapeKind.Drawn;
        DialogResult = true;
    }

    private bool GeneratesBiomes => BiomeModeBox.SelectedIndex == 1;
    private bool BiomesByHeight => BiomeModeBox.SelectedIndex == 2;

    private void BiomeMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (SharesPanel is null) return;
        BiomeBox.Visibility = BiomeModeBox.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
        LayoutBox.Visibility = SharesPanel.Visibility = GeneratesBiomes ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BiomeDefaults_Click(object sender, RoutedEventArgs e) => SetBiomeDefaults();

    private void SetBiomeDefaults()
    {
        LayoutBox.SelectedIndex = 0;
        foreach (var row in _shares) row.Weight = BiomeLayout.DefaultWeight(row.Color);
        UpdatePercents();
    }

    /// <summary>Shows each biome's weight as a percentage of them all.</summary>
    private void UpdatePercents()
    {
        int total = _shares.Sum(s => s.Weight);
        foreach (var row in _shares) row.PercentText = total == 0 ? "0%" : $"{100.0 * row.Weight / total:0}%";
    }
    /// <summary>One biome's slider in the generated layout.</summary>
    private sealed class ShareRow(string name, uint color, int weight) : ObservableObject
    {
        public string Name { get; } = name;
        public uint Color { get; } = color;

        private int _weight = weight;

        public int Weight
        {
            get => _weight;
            set => SetProperty(ref _weight, value);
        }

        private string _percentText = "";

        public string PercentText
        {
            get => _percentText;
            set => SetProperty(ref _percentText, value);
        }
    }

    private static bool TryNumber(TextBox box, double min, double max, out double value) =>
        double.TryParse(box.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) && value >= min && value <= max;
}
