using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Ops;

namespace MapEditor.App;

public partial class NewWorldDialog : Window
{
    private readonly BiomeShareEditor _shares;

    public NewWorldDialog(BiomeTable biomes, NewWorldPreferences? preferences, IReadOnlyList<GeneratorPreset> presets, bool isModernTheme)
    {
        DialogAppearance.SetIsModernTheme(this, isModernTheme);
        InitializeComponent();
        DialogMonitorFit.Attach(this);
        var settings = (preferences ?? new NewWorldPreferences()).Normalize(biomes, presets);
        var sizes = NewWorldPreferences.Sizes.ToList();
        NameBox.Text = "My World";
        SizeBox.ItemsSource = sizes.Select(SizeLabel).ToList();
        SizeBox.SelectedIndex = sizes.IndexOf(settings.Size);
        SeaLevelBox.Text = settings.SeaLevel.ToString(CultureInfo.CurrentCulture);
        KeepGroundBox.IsChecked = settings.KeepGroundHeight;
        UpdateGroundHeightLabel();
        BaseHeightBox.Text = (settings.BaseHeight - GroundHeightReference).ToString(CultureInfo.CurrentCulture);
        KeepGroundBox.Checked += KeepGroundChanged;
        KeepGroundBox.Unchecked += KeepGroundChanged;
        SeedBox.Text = NewSeed().ToString(CultureInfo.InvariantCulture);
        PresetBox.ItemsSource = presets;
        PresetBox.SelectedItem = NewWorldPreferences.FindPreset(settings.PresetName, presets);

        var choices = AvailableBiomes(biomes).ToList();
        BiomeBox.ItemsSource = choices;
        BiomeBox.SelectedItem = choices.FirstOrDefault(b => b.Name == settings.BiomeName);

        _shares = new(choices.Select(b => new BiomeShare(b.Name, b.Color, settings.BiomeShares[b.Name])));
        SharesList.ItemsSource = _shares.Rows;
        BuildSharesBar();
        _shares.Changed += UpdateSharesBar;
        BlendBordersSlider.Value = settings.BiomeBlendWidth;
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

    internal static IEnumerable<BiomeDefinition> AvailableBiomes(BiomeTable biomes) =>
        biomes.Biomes.Where(b => !b.Name.Contains("underwater", StringComparison.OrdinalIgnoreCase));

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
        EdgesPanel.Visibility = shaped ? Visibility.Collapsed : Visibility.Visible;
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

    private bool KeepsGroundHeight => KeepGroundBox.IsChecked == true;
    private int GroundHeightReference => KeepsGroundHeight ? 0 : StampOp.DefaultWaterLevel;

    private void UpdateGroundHeightLabel() =>
        BaseHeightLabel.Text = KeepsGroundHeight ? "Ground height (m)" : "Ground height above sea level (m)";

    private void KeepGroundChanged(object sender, RoutedEventArgs e)
    {
        UpdateGroundHeightLabel();
        if (double.TryParse(BaseHeightBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out double height))
        {
            int change = KeepsGroundHeight ? StampOp.DefaultWaterLevel : -StampOp.DefaultWaterLevel;
            BaseHeightBox.Text = (height + change).ToString(CultureInfo.CurrentCulture);
        }
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        string name = NameBox.Text.Trim();
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            ShowError("Enter a name that can be used as a folder name.", NameBox);
            return;
        }
        if (!int.TryParse(SeedBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int seed))
        {
            ShowError("Enter a whole-number seed.", SeedBox);
            return;
        }
        if (!byte.TryParse(SeaLevelBox.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out byte seaLevel) ||
            seaLevel is < GeneratorSettings.MinSeaLevel or > GeneratorSettings.MaxSeaLevel)
        {
            ShowError("Enter a whole-number sea level from 10 to 150 m.", SeaLevelBox, inAdvanced: true);
            return;
        }
        int reference = GroundHeightReference;
        if (!TryNumber(BaseHeightBox, 2 - reference, 250 - reference, out double groundHeight))
        {
            ShowError($"Enter a ground height from {2 - reference} to {250 - reference} m.", BaseHeightBox, inAdvanced: true);
            return;
        }
        float baseHeight = (float)(groundHeight + reference);

        BiomePlan? plan = null;
        if (GeneratesBiomes)
        {
            if (_shares.Rows.All(s => s.Weight <= 0))
            {
                ShowError("Give at least one biome a share of the map.", SharesList, inAdvanced: true);
                return;
            }
            plan = new BiomePlan(((BiomeLayoutChoice)LayoutBox.SelectedItem).Kind,
                _shares.GetShares());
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
        Options = new NewWorldOptions(name, NewWorldPreferences.Sizes[SizeBox.SelectedIndex], baseHeight, NoiseAmplitude: 0, Seed: seed, Biome:
            (BiomeBox.SelectedItem as BiomeDefinition)?.Color ?? BiomeLayout.ForestColor,
            Edges: Edges.Select(b => (EdgeStyle)b.SelectedItem!).ToArray(), BiomePlan: plan, Shape: shape, BiomesByHeight: BiomesByHeight,
            SeaLevel: seaLevel, KeepGroundHeight: KeepsGroundHeight, BiomeBlendWidth: GeneratesBiomes ? (int)BlendBordersSlider.Value : 0);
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
            BiomeBlendWidth = (int)BlendBordersSlider.Value,
            BiomeShares = _shares.Rows.ToDictionary(s => s.Name, s => s.Weight),
            PresetName = Preset.Name,
            BaseHeight = Options.BaseHeight,
            SeaLevel = Options.SeaLevel,
            KeepGroundHeight = Options.KeepGroundHeight,
            Edges = Options.Edges!,
        };
        Generate = sender == PrimaryButton && ShapeKind != LandShapeKind.Drawn;
        DialogResult = true;
    }

    private void ShowError(string message, Control field, bool inAdvanced = false)
    {
        if (inAdvanced) AdvancedSection.IsExpanded = true;
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
        UpdateLayout();
        if (field == SharesList)
        {
            var firstRow = SharesList.ItemContainerGenerator.ContainerFromIndex(0) as ContentPresenter;
            field = firstRow?.ContentTemplate?.FindName("ShareSlider", firstRow) as Control ?? BiomeDefaultsButton;
        }
        field.Focus();
        field.BringIntoView();
        UIElementAutomationPeer.CreatePeerForElement(ErrorText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private bool GeneratesBiomes => BiomeModeBox.SelectedIndex == 1;
    private bool BiomesByHeight => BiomeModeBox.SelectedIndex == 2;

    private void BiomeMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (SharesPanel is null) return;
        BiomeBox.Visibility = BiomeModeBox.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
        LayoutBox.Visibility = BlendBordersRow.Visibility = SharesPanel.Visibility = GeneratesBiomes ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BiomeDefaults_Click(object sender, RoutedEventArgs e) => SetBiomeDefaults();

    private void SetBiomeDefaults()
    {
        LayoutBox.SelectedIndex = 0;
        _shares.ResetDefaults();
    }

    private void BuildSharesBar()
    {
        var converter = (IValueConverter)FindResource("RgbToBrush");
        for (int i = 0; i < _shares.Rows.Count; i++)
        {
            var segment = new Border();
            segment.SetBinding(Border.BackgroundProperty, new Binding(nameof(BiomeDefinition.DisplayColor))
            {
                Source = _shares.Rows[i].Biome,
                Converter = converter,
            });
            Grid.SetColumn(segment, i);
            SharesBar.ColumnDefinitions.Add(new ColumnDefinition());
            SharesBar.Children.Add(segment);
        }
        UpdateSharesBar();
    }

    private void UpdateSharesBar()
    {
        int last = _shares.Rows.ToList().FindLastIndex(row => row.Weight > 0);
        bool first = true;
        for (int i = 0; i < _shares.Rows.Count; i++)
        {
            int weight = _shares.Rows[i].Weight;
            SharesBar.ColumnDefinitions[i].Width = new GridLength(weight, GridUnitType.Star);
            var segment = (Border)SharesBar.Children[i];
            segment.Visibility = weight > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (weight <= 0) continue;
            double left = first ? 3 : 0, right = i == last ? 3 : 0;
            segment.CornerRadius = new CornerRadius(left, right, right, left);
            segment.Margin = new Thickness(first ? 0 : 2, 0, 0, 0);
            first = false;
        }
    }

    private static bool TryNumber(TextBox box, double min, double max, out double value) =>
        double.TryParse(box.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) && value >= min && value <= max;
}
