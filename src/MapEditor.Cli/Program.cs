using System.Diagnostics;
using MapEditor.Core.Edit;
using MapEditor.Core.Generate;
using MapEditor.Core.GameData;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Rendering;
using MapEditor.Core.Validate;

// --help or -h anywhere prints the usage and does nothing else (#337).
if (args.Any(a => a is "--help" or "-h")) return Help(args[0]);
// A folder or file named like an option is a mistake, such as "new --seed 5" with the folder left out (#337).
if (PathArguments(args).FirstOrDefault(a => a.StartsWith("--")) is { } option)
    return BadArguments($"'{option}' is an option, not a folder or file name. Put the folder or file name first.");

try
{
    return args switch
    {
        ["info", var world] => Info(world, null),
        ["info", var world, "--game", var game] => Info(world, game),
        ["roundtrip", var world, var output, .. var rest] => RoundTrip(world, output, overwrite: rest.Contains("--overwrite")),
        ["installs"] => Installs(),
        ["installs", "--game", var game] => Installs(game),
        ["render", var world, var output, .. var rest] => Render(world, output, rest.Length > 0 ? int.Parse(rest[0]) : -1),
        ["export", var project, var output, .. var rest] => Export(project, output, rest),
        ["validate", var source, .. var rest] => Validate(source, rest),
        ["compare", var a, var b] => Compare(a, b, null),
        ["compare", var a, var b, "--game", var game] => Compare(a, b, game),
        ["topview", var output, .. var names] when names.Length > 0 => TopView(output, names),
        ["new", var output, .. var rest] => New(output, rest),
        ["generate", var project, .. var rest] => Generate(project, rest),
        _ => Usage(),
    };
}
// A damaged or unexpected file, or a bad number on the command line: a message and exit code 2, not a stack trace (#20).
catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException
    or System.Xml.XmlException or FormatException or OverflowException)
{
    return BadArguments(ex.Message);
}

static int Usage()
{
    Console.Error.WriteLine(UsageText());
    return 2;
}

/// <summary>
/// Prints the usage of the command named by <paramref name="command"/> to standard output, or all of it when
/// <paramref name="command"/> names no command.
/// </summary>
static int Help(string command)
{
    static string? CommandOf(string line) => line.StartsWith("mapeditor-cli ") ? line.Split(' ')[1] : null;
    var lines = UsageText().ReplaceLineEndings("\n").Split('\n');
    var block = lines.SkipWhile(l => CommandOf(l) != command).TakeWhile((l, i) => i == 0 || CommandOf(l) is null).ToList();
    Console.WriteLine(block.Count > 0 ? string.Join(Environment.NewLine, block) : UsageText());
    return 0;
}

/// <summary>The arguments of <paramref name="args"/> that must name a folder or file: the words after the command.</summary>
static IEnumerable<string> PathArguments(string[] args) => args.Length == 0 ? [] : args.Skip(1).Take(args[0] switch
{
    "info" or "validate" or "topview" or "new" or "generate" => 1,
    "roundtrip" or "render" or "export" or "compare" => 2,
    _ => 0,
});

static string UsageText() => """
        Add --help or -h to a command to see only its usage.
        mapeditor-cli info <worldFolder> [--game <gameFolder>]
            Print world statistics. Read biome names and prefab data from the selected game folder
            or the first detected install.
        mapeditor-cli roundtrip <worldFolder> <outFolder> [--overwrite]
            Load a world, write it back out, re-load the output and compare every layer.
        mapeditor-cli installs [--game <gameFolder>]
            Show the version and user data of a selected install or the detected Steam installs.
        mapeditor-cli render <worldFolder> <out.png> [level]
            Render the editor's map view (default: 2 levels below the top) to a PNG.
        mapeditor-cli export <project.7dmap> <outFolder> [--overwrite] [--game <gameFolder>]
            Write a project as a game world folder.
            Use the selected game install or the first detected Steam install for prefabs and main.ttw.
            The prefab files of the project's tunnels go to the game's LocalPrefabs folder.
        mapeditor-cli validate <worldFolder|project.7dmap> [--bridges-only] [--game <gameFolder>]
            List problems: spawns, traders, prefab overlaps, water and bounds, and every bridge (found from the
            prefabs alone): deck ends against the ground, roads reaching them, ramp grades, ground along the deck,
            pillar footings and clearance. Prints a summary line, a table of the bridges, then one line per issue.
            --bridges-only             Print only the bridge issues.
            --game <gameFolder>        The 7 Days to Die folder to read prefabs from (default: the first Steam install found).
            Exit code: 0 no errors, 1 errors found, 2 bad input.
        mapeditor-cli compare <worldFolder|project.7dmap> <worldFolder|project.7dmap> [--game <gameFolder>]
            Compare every layer, prefab and spawn of two worlds.
            Ignore the world ID in main.ttw.
            Use the selected game folder or the first detected Steam install to compare prefab heights.
        mapeditor-cli topview <out.png> <prefab>[:rotation] [...]
            Draw prefabs from above, as the map's prefab detail shows them, side by side (4 px per block).
        mapeditor-cli new <outFolder> [size] [edges] [options]
            Create a blank world. size = 1024 to 16384, a multiple of 512 (default 4096).
            edges = 4 letters for N,E,S,W: L land, W water, N none (default LLLL).
            --sea-level <m>            Sea level in whole metres, 10-150 (default: 30).
            --keep-ground              Keep ground heights when the sea level changes.
            --seed <n>                 World seed; the same seed gives the same coast (default: random).
            --shape <kind>             edges (default), island, archipelago (several islands) or peninsula. A shape puts
                                       ocean on its edges, so it replaces the edges letters.
            --land <10-80>             Share of the map that is land, in percent (default 45).
            --roughness <0-100>        How ragged the coast is (default 50).
            --islands <2-12>           Number of islands for the Several islands shape (default 6).
            --edge <side>              north, east, south or west: the edge a peninsula joins (default south).
            --biome <name>             Paint the whole map one biome, by its biomes.xml name (default pine_forest).
            --biomes <layout>          centerforest, centerwasteland, circle, circle2, line, perisland or by-height.
                                       With by-height, Terrain paints bands after it shapes the ground.
            --blend-borders <0-256>    With a generated layout: mix nearby biomes this far from borders, in metres
                                       (default 0 for sharp borders).
            --weight <name>=<0-50>     With a generated layout: a biome's share, against the others (default: the game's;
                                       pine_forest 13, burnt_forest 18, desert 22, snow 23, wasteland 24).
                                       Repeat for each biome to change; 0 leaves a biome out.
            --generate                 Run the Generate stages after making the world, as the Generate panel
                                       does: terrain, towns, features, highways, wilderness, spawns.
            --stages <list>            With --generate: run the stages up to the last one named, comma-separated,
                                       such as terrain,towns (default: all). Each stage needs the ones before it.
            --preset <name>            With --generate: a built-in preset (default "Game defaults").
                                       --preset list shows them.
            --bridges                  With --generate: join islands with bridges, as "Bridge islands" does. On by
                                       default, as in the app; needed for --bridge-max and --shortcut-bridges.
            --bridge-max <20-4000>     With --bridges: the longest bridge, in metres (default 1500).
            --shortcut-bridges         With --bridges: also bridge islands that are many bridges apart by road.
            --project <file.7dmap>     Also save a project, with the Generate settings, to carry on in the app.
        mapeditor-cli generate <project.7dmap> --stages <list> [options]
            Run Generate stages on a saved project using its settings.
            The highways stage builds the saved road plan if there is one. Terrain, towns and
            features clear the plan when they run first.
            --stages <list>            Run exactly these stages, in Generate order. Use comma-separated names:
                                       terrain, towns, features, highways, wilderness, spawns, or all.
            --sea-level <m>            Sea level in whole metres, 10-150 (default: keep the saved level).
            --keep-ground              Keep ground heights when the sea level changes.
            --seed <n>                 Set the seed when running a single stage (default: keep the saved seed).
                                       With highways, lay new highways and drop the saved road plan.
            --out <file.7dmap>         Save to this file (default: replace the input project).
            --export <worldFolder>     Export the game world after saving. The folder must be empty or new.
        """;

static int New(string output, string[] args)
{
    int seed = Environment.TickCount;
    NewArguments? parsed;
    try
    {
        parsed = ParseNewArguments(args, seed);
    }
    catch (ArgumentException ex)
    {
        return BadArguments(ex.Message);
    }
    if (parsed is null) return 0;

    var install = FirstGameInstall();
    if (parsed.Generate && install is null) return MissingGenerationInstall("--generate");
    // The game's own biomes.xml, so mod biomes can be named too.
    var biomes = install is null ? BiomeTable.Vanilla : BiomeTable.Load(install);
    uint color;
    BiomePlan? plan;
    try
    {
        (color, plan) = ChooseNewBiomes(parsed, biomes);
    }
    catch (ArgumentException ex)
    {
        return BadArguments(ex.Message);
    }

    var stamps = install is null ? StampLibrary.Empty : StampLibrary.Load(install);
    var template = LevelFile.LoadTemplate(install, out var templateSource);

    var styles = parsed.Edges.ToUpperInvariant().Select(c => c switch { 'W' => EdgeStyle.Water, 'N' => EdgeStyle.None, _ => EdgeStyle.Land }).ToArray();
    // The coast's seed comes from the world seed, as in the New World dialog.
    parsed.Shape.Seed = GeneratorSettings.LandSeed(parsed.Seed);
    var sw = Stopwatch.StartNew();
    var options = BuildNewWorldOptions(output, parsed, styles, color, plan);
    var world = NewWorldGenerator.Create(options, stamps, template);
    var settings = BuildNewGeneratorSettings(parsed, options, styles, color, plan);
    PrefabLibrary? prefabs = null;
    if (parsed.Generate)
    {
        Console.WriteLine($"Made the {parsed.Size}x{parsed.Size} world in {sw.Elapsed.TotalSeconds:0.0} s. Loading prefabs...");
        var data = LoadGenerationData(install!, parsed.Size, stamps, biomes);
        prefabs = data.Prefabs;
        ApplyNewPresetAndBridges(parsed, settings, data.Mixer);
        GeneratorStage? running = null;
        GeneratorRunner.Run(world, settings, data, parsed.Stages ?? GeneratorRunner.Order,
            new SyncProgress<(GeneratorStage Stage, double Done)>(p =>
            {
                if (p.Stage == running) return;
                running = p.Stage;
                Console.Write($"  {GeneratorRunner.Name(p.Stage),-10} ");
            }),
            r => Console.WriteLine($"{r.Time.TotalSeconds,5:0.0} s  {r.Summary}"));
    }
    var preparation = PrepareWorldWrite(world, install);
    if (preparation.Outcome != ExportPreparation.Status.Ready) return 1;
    WorldWriter.Write(world, output, new WorldWriteOptions
    {
        Prefabs = prefabs, Install = install, LevelTemplate = preparation.Template,
    });
    if (parsed.Project is not null)
        ProjectStore.Save(world, parsed.Project, new ProjectStore.ProjectSettings { ExportFolder = Path.GetFullPath(output), Generator = settings });
    if (preparation.SpawnMessage is { } spawnMessage) Console.WriteLine(spawnMessage);
    PrintNewSummary(parsed, biomes, color, plan, world, templateSource, sw);
    return 0;
}

/// <summary>Reads options in command-line order. Returns null after printing the preset list.</summary>
static NewArguments? ParseNewArguments(string[] args, int seed)
{
    var parsed = new NewArguments(seed);
    int positional = 0;
    for (int i = 0; i < args.Length; i++)
    {
        string arg = args[i];
        if (!arg.StartsWith("--"))
        {
            switch (positional++)
            {
                case 0: parsed.Size = Number(arg, "size", NewWorldGenerator.MinSize, NewWorldGenerator.MaxSize); break;
                case 1: parsed.Edges = arg; break;
                default: throw new ArgumentException($"Unexpected argument '{arg}'.");
            }
            continue;
        }
        switch (arg)
        {
            case "--generate": parsed.Generate = true; continue;
            case "--keep-ground": parsed.KeepGround = true; continue;
            case "--bridges": parsed.Bridges = true; continue;
            case "--shortcut-bridges": parsed.ShortcutBridges = true; continue;
        }
        if (i + 1 >= args.Length) throw new ArgumentException($"{arg} needs a value.");
        string value = args[++i];
        switch (arg)
        {
            case "--seed": parsed.Seed = Number(value, arg, int.MinValue, int.MaxValue); break;
            case "--sea-level": parsed.SeaLevel = SeaLevel(value); break;
            case "--shape": parsed.Shape.Kind = Choice<LandShapeKind>(value, arg); break;
            case "--land": parsed.Shape.LandPercent = Number(value, arg, LandShape.MinLandPercent, LandShape.MaxLandPercent); break;
            case "--roughness": parsed.Shape.Roughness = Number(value, arg, 0, 100); break;
            case "--islands": parsed.Shape.Islands = Number(value, arg, LandShape.MinIslands, LandShape.MaxIslands); break;
            case "--edge": parsed.Shape.PeninsulaEdge = Choice<MapEdge>(value, arg); break;
            case "--biome": parsed.OneBiome = value; break;
            case "--blend-borders": parsed.BiomeBlendWidth = Number(value, arg, 0, 256); break;
            case "--biomes":
                parsed.BiomesByHeight = value.Equals("by-height", StringComparison.OrdinalIgnoreCase);
                if (!parsed.BiomesByHeight && !(Enum.TryParse<BiomeLayoutKind>(value, ignoreCase: true, out var kind) && Enum.IsDefined(kind)))
                    throw new ArgumentException($"{arg} must be one of {string.Join(", ", Enum.GetNames<BiomeLayoutKind>().Select(n => n.ToLowerInvariant()))} or by-height; '{value}' is not.");
                parsed.Layout = parsed.BiomesByHeight ? null : Choice<BiomeLayoutKind>(value, arg);
                break;
            case "--stages": parsed.Stages = Stages(value); break;
            case "--bridge-max": parsed.BridgeMax = Number(value, arg, 20, 4000); break;
            case "--preset":
                if (value.Equals("list", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var p in BuiltInPresets.All) Console.WriteLine($"{p.Name,-16} {p.Summary}");
                    return null;
                }
                parsed.Preset = BuiltInPresets.All.FirstOrDefault(p => p.Name.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase))
                    ?? throw new ArgumentException($"No preset named '{value}'. Presets: {string.Join(", ", BuiltInPresets.All.Select(p => p.Name))}.");
                break;
            case "--project":
                parsed.Project = value.EndsWith(ProjectStore.Extension, StringComparison.OrdinalIgnoreCase) ? value
                    : throw new ArgumentException($"--project must name a {ProjectStore.Extension} file; '{value}' doesn't.");
                break;
            case "--weight":
                int eq = value.LastIndexOf('=');
                if (eq <= 0) throw new ArgumentException($"--weight must be <biome>=<share>, such as snow=0; '{value}' is not.");
                parsed.Weights.Add((value[..eq], Number(value[(eq + 1)..], $"--weight {value[..eq]}", 0, 50)));
                break;
            default: throw new ArgumentException($"Unknown option {arg}.");
        }
    }
    if (parsed.Size % 512 != 0) throw new ArgumentException($"size must be a multiple of 512; {parsed.Size} is not.");
    if (parsed.Edges.Length != 4 || parsed.Edges.ToUpperInvariant().Any(c => c is not ('L' or 'W' or 'N')))
        throw new ArgumentException($"edges must be 4 letters, each L, W or N; '{parsed.Edges}' is not.");
    if (parsed.OneBiome is not null && (parsed.Layout is not null || parsed.BiomesByHeight)) throw new ArgumentException("Use --biome or --biomes, not both.");
    if (parsed.Weights.Count > 0 && parsed.Layout is null) throw new ArgumentException("--weight needs a generated biome layout.");
    if (parsed.BiomeBlendWidth is not null && parsed.Layout is null) throw new ArgumentException("--blend-borders needs a generated biome layout.");
    if (!parsed.Generate && (parsed.Stages is not null || parsed.Preset is not null || parsed.Bridges))
        throw new ArgumentException("--stages, --preset and --bridges need --generate.");
    if (!parsed.Bridges && (parsed.BridgeMax is not null || parsed.ShortcutBridges)) throw new ArgumentException("--bridge-max and --shortcut-bridges need --bridges.");
    return parsed;
}

static (uint Color, BiomePlan? Plan) ChooseNewBiomes(NewArguments parsed, BiomeTable biomes)
{
    BiomeDefinition FindBiome(string name) =>
        biomes.Biomes.FirstOrDefault(b => b.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException($"No biome named '{name}'. Biomes: {string.Join(", ", biomes.Biomes.Select(b => b.Name))}.");
    uint color = BiomeLayout.ForestColor;
    BiomePlan? plan = null;
    if (parsed.OneBiome is not null) color = FindBiome(parsed.OneBiome).Color;
    if (parsed.Layout is { } kind)
    {
        var shares = BiomeLayout.DefaultShares(biomes);
        foreach (var (name, weight) in parsed.Weights)
        {
            var biome = FindBiome(name);
            int at = shares.FindIndex(s => s.Color == biome.Color);
            if (at < 0) throw new ArgumentException($"{biome.Name} can't be grown on land.");
            shares[at] = shares[at] with { Weight = weight };
        }
        if (shares.All(s => s.Weight <= 0)) throw new ArgumentException("Give at least one biome a share of the map.");
        plan = new BiomePlan(kind, shares);
    }
    return (color, plan);
}

static NewWorldOptions BuildNewWorldOptions(string output, NewArguments parsed, EdgeStyle[] styles, uint color, BiomePlan? plan)
{
    var shape = parsed.Shape;
    // A world to generate starts flat, as from the New World dialog: the terrain stage raises it.
    const float GenerateBaseHeight = 35;
    var options = parsed.Generate
        ? new NewWorldOptions(Path.GetFileName(output), parsed.Size, GenerateBaseHeight, NoiseAmplitude: 0, Seed: parsed.Seed, Biome: color,
            Edges: styles, BiomePlan: plan, Shape: shape.IsShaped ? shape : null, BiomesByHeight: parsed.BiomesByHeight)
        : new NewWorldOptions(Path.GetFileName(output), parsed.Size, Seed: parsed.Seed, Biome: color, Edges: styles, BiomePlan: plan,
            Shape: shape.IsShaped ? shape : null, BiomesByHeight: parsed.BiomesByHeight);
    return options with { SeaLevel = parsed.SeaLevel, KeepGroundHeight = parsed.KeepGround, BiomeBlendWidth = parsed.BiomeBlendWidth ?? 0 };
}

static GeneratorSettings BuildNewGeneratorSettings(NewArguments parsed, NewWorldOptions options, EdgeStyle[] styles, uint color, BiomePlan? plan)
{
    var shape = parsed.Shape;
    // The Generate settings, as the app keeps them for a new world.
    return GeneratorSettings.ForNewWorld(parsed.Seed, styles, options.BaseHeight, shape,
        plan is null ? null : BiomeLayoutSettings.From(plan, parsed.Seed, shape), parsed.BiomesByHeight, color,
        parsed.SeaLevel, parsed.KeepGround, options.BiomeBlendWidth);
}

static void ApplyNewPresetAndBridges(NewArguments parsed, GeneratorSettings settings, RwgMixer mixer)
{
    settings.ApplyNewWorldPreset(parsed.Preset ?? GeneratorPreset.GameDefaults, mixer);
    if (parsed.Bridges)
    {
        // Bridges are part of the join-up pass, as the app's "Bridge islands" is.
        settings.Highways.JoinUp = true;
        settings.Highways.Bridges = true;
        if (parsed.ShortcutBridges) settings.Highways.BridgeShortcuts = true;
        if (parsed.BridgeMax is { } max) settings.Highways.BridgeMax = max;
    }
}

static void PrintNewSummary(NewArguments parsed, BiomeTable biomes, uint color, BiomePlan? plan,
    World world, LevelFile.Candidate? templateSource, Stopwatch sw)
{
    var shape = parsed.Shape;
    string land = shape.Kind switch
    {
        LandShapeKind.Island => $"island, {shape.LandPercent}% land",
        LandShapeKind.Archipelago => $"several islands ({shape.Islands}), {shape.LandPercent}% land",
        LandShapeKind.Peninsula => $"peninsula on the {shape.PeninsulaEdge.ToString().ToLowerInvariant()} edge, {shape.LandPercent}% land",
        _ => $"edges {parsed.Edges.ToUpperInvariant()}",
    };
    string biomeText = parsed.BiomesByHeight ? "by height" : plan is null
        ? biomes.FindByColor(color)?.Name ?? "one biome"
        : $"{plan.Layout.ToString().ToLowerInvariant()} layout of " + string.Join(", ", plan.Shares.Where(s => s.Weight > 0)
            .Select(s => $"{s.Name} {100.0 * s.Weight / plan.Shares.Sum(t => t.Weight):0}%"));
    Console.WriteLine($"Created {parsed.Size}x{parsed.Size} world, seed {parsed.Seed}, {land}, in {sw.Elapsed.TotalSeconds:0.0} s");
    Console.WriteLine($"Biomes: {biomeText}");
    if (parsed.Generate)
        Console.WriteLine($"Generated with the \"{(parsed.Preset ?? GeneratorPreset.GameDefaults).Name}\" preset: "
                          + $"{world.Prefabs.Count:N0} prefabs, {world.Spawns.Count} spawns");
    if (parsed.Project is not null) Console.WriteLine($"Saved the project to {Path.GetFullPath(parsed.Project)}");
    Console.WriteLine(templateSource is null
        ? "Wrote a new main.ttw."
        : $"main.ttw from {templateSource.Path} ({templateSource.GameVersion})");
}

static byte SeaLevel(string value) => (byte)Number(value, "--sea-level", GeneratorSettings.MinSeaLevel, GeneratorSettings.MaxSeaLevel);

static int Generate(string project, string[] args)
{
    List<GeneratorStage>? stages = null;
    int? seed = null;
    byte? seaLevel = null;
    bool keepGround = false;
    string output = project;
    string? export = null;
    try
    {
        for (int i = 0; i < args.Length; i++)
        {
            string option = args[i];
            if (option == "--keep-ground")
            {
                keepGround = true;
                continue;
            }
            if (option is not ("--stages" or "--seed" or "--sea-level" or "--out" or "--export"))
                throw new ArgumentException($"Unknown option '{option}'.");
            if (i + 1 >= args.Length || args[i + 1].StartsWith("--"))
                throw new ArgumentException($"{option} needs a value.");
            string value = args[++i];
            switch (option)
            {
                case "--stages": stages = Stages(value, includeEarlier: false); break;
                case "--seed": seed = Number(value, option, int.MinValue, int.MaxValue); break;
                case "--sea-level": seaLevel = SeaLevel(value); break;
                case "--out":
                    if (!value.EndsWith(ProjectStore.Extension, StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException($"--out must name a {ProjectStore.Extension} file.");
                    output = value;
                    break;
                case "--export": export = value; break;
            }
        }
        if (stages is null) throw new ArgumentException("generate requires --stages <list>.");
        if (seed is not null && stages.Count != 1)
            throw new ArgumentException("--seed requires exactly one stage.");
        // Check the export folder now: the stages can take minutes, and the project is saved before the export.
        if (export is not null && File.Exists(export))
            throw new ArgumentException($"--export: '{export}' is a file. Name a new or empty folder.");
        if (export is not null && Directory.Exists(export) && Directory.EnumerateFileSystemEntries(export).Any())
            throw new ArgumentException($"--export: '{export}' is not empty. Name a new or empty folder.");
    }
    catch (ArgumentException ex)
    {
        return BadArguments(ex.Message);
    }

    var world = ProjectStore.Load(project, out var settings, out string? missingWorldFiles);
    // The save can replace the input file, so show what the load could not keep, as the app does.
    if (missingWorldFiles is not null) Console.Error.WriteLine("Warning: " + missingWorldFiles);
    foreach (string warning in world.Warnings) Console.Error.WriteLine("Warning: " + warning);
    if (settings.Generator is not { } generator)
        return BadArguments("The project has no Generate settings. Set up Generate in the editor first.");
    var install = FirstGameInstall();
    if (install is null) return MissingGenerationInstall("generate");

    try
    {
        var data = LoadGenerationData(install, world.Size) with { StoredPrefabs = settings.PrefabFacts };
        // Read the groups only when the towns stage can use them.
        if (stages.Contains(GeneratorStage.TownSites) && (generator.GroupSites.Count > 0 || generator.Towns.Groups.Any(g => g.Count > 0)))
            data = data with { Groups = [.. SavedPoiGroups.Default.ScanInstalled(install).Files
                .Select(f => new PoiGroup(f, data.Prefabs))] };
        // As the app does when it opens a project: prefabs still at ground level as read get their box Y.
        TunnelExport.AddPieces(data.Prefabs, world, settings.Tunnels, readFolder: true);
        GroundLevel.Resolve(world, data.Prefabs);
        if (seaLevel is { } level) generator.SeaLevel = level;
        if (keepGround) generator.KeepGroundHeight = true;
        GeneratorRunner.RunAgain(world, generator, data, settings.Bridges, stages, seed, PrintStageReport, tunnels: settings.Tunnels);
        // A new project file is not linked to the old one's export folder, as after Save As in the app.
        if (!string.Equals(Path.GetFullPath(output), Path.GetFullPath(project), StringComparison.OrdinalIgnoreCase))
            settings.ForgetExportForSaveAs(world.Name, output);
        // The world changed since the last export, as after an edit in the app.
        if (settings.ExportFolder is not null) settings.ExportHasChanges = true;
        if (export is not null)
        {
            // Before the save, so that the project has the same tunnel pieces as the export.
            var edits = new EditRunner(new UndoStack());
            edits.Failed += (_, e) => Console.Error.WriteLine(e.Error.Message);
            if (TunnelExport.Renew(world, settings.Tunnels, edits) is not { } renewed) return 1;
            if (TunnelExport.RenewedNote(renewed) is { } renewedNote) Console.WriteLine(renewedNote);
        }
        ProjectStore.Save(world, output, settings);
        Console.WriteLine($"Saved the project to {Path.GetFullPath(output)}");
        if (export is not null)
        {
            int result = ExportWorld(world, export, overwrite: false, data.Prefabs, install, settings.Tunnels);
            if (result != 0) return result;
            Console.WriteLine($"Export folder: {Path.GetFullPath(export)}");
        }
        return 0;
    }
    catch (InvalidOperationException ex)
    {
        Console.Error.WriteLine(ex.Message);
        return 1;
    }
}

static void PrintStageReport(StageReport report)
{
    Console.WriteLine($"  {GeneratorRunner.Name(report.Stage),-10} {report.Time.TotalSeconds,5:0.0} s  {report.Summary}");
    var changes = report.Changes;
    var removed = new List<string>();
    void Count(int count, string name)
    {
        if (count > 0) removed.Add($"{count} {name}");
    }
    Count(changes.Towns, "towns");
    Count(changes.Groups, "POI groups");
    Count(changes.Features, "features");
    Count(changes.Highways, "highways");
    Count(changes.Wilderness, "wilderness POIs");
    Count(changes.Spawns, "spawns");
    Count(changes.Tunnels, "tunnels");
    if (removed.Count > 0) Console.WriteLine($"    Took down {string.Join(", ", removed)}");
    if (changes.BridgesRebuilt + changes.BridgesDropped > 0)
        Console.WriteLine($"    {changes.BridgesRebuilt} tool bridges built again, {changes.BridgesDropped} couldn't be");
}

static GameInstall? FirstGameInstall() =>
    GameInstall.FindCandidates().FirstOrDefault() is { } path ? GameInstall.Open(path) : null;

static int MissingGenerationInstall(string command)
{
    Console.Error.WriteLine($"{command} needs the game's own stamps, prefabs and rwgmixer.xml, and no game install was found.");
    return 1;
}

static GeneratorData LoadGenerationData(GameInstall install, int size, StampLibrary? stamps = null, BiomeTable? biomes = null) =>
    new(stamps ?? StampLibrary.Load(install), RwgMixer.Load(install, size), PrefabLibrary.Load(install),
        biomes ?? BiomeTable.Load(install));

static List<GeneratorStage> Stages(string list, bool includeEarlier = true)
{
    var named = new List<GeneratorStage>();
    foreach (string name in list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
        if (name.Equals("all", StringComparison.OrdinalIgnoreCase)) return [.. GeneratorRunner.Order];
        var match = GeneratorRunner.Order.Where(s => GeneratorRunner.Name(s).Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (match.Count == 0)
            throw new ArgumentException($"--stages: no stage named '{name}'. Stages: {string.Join(", ", GeneratorRunner.Order.Select(GeneratorRunner.Name))}.");
        named.Add(match[0]);
    }
    if (named.Count == 0) throw new ArgumentException("--stages needs at least one stage.");
    if (!includeEarlier) return named.Distinct().ToList();
    // Each stage builds on the ones before it, so the run goes from terrain up to the last one named.
    var order = GeneratorRunner.Order.ToList();
    return [.. order.Take(named.Max(order.IndexOf) + 1)];
}

static int BadArguments(string message)
{
    Console.Error.WriteLine(message);
    Console.Error.WriteLine("Run mapeditor-cli --help to see the options.");
    return 2;
}

static int Number(string text, string name, int min, int max) =>
    int.TryParse(text, out int n) && n >= min && n <= max ? n
        : throw new ArgumentException($"{name} must be a whole number from {min} to {max}; '{text}' is not.");

static T Choice<T>(string text, string name) where T : struct, Enum =>
    Enum.TryParse<T>(text, ignoreCase: true, out var value) && Enum.IsDefined(value) ? value
        : throw new ArgumentException($"{name} must be one of {string.Join(", ", Enum.GetNames<T>().Select(n => n.ToLowerInvariant()))}; '{text}' is not.");

static int TopView(string output, string[] names)
{
    var installPath = GameInstall.FindCandidates().FirstOrDefault();
    if (installPath is null)
    {
        Console.Error.WriteLine("No game install found.");
        return 1;
    }
    var library = PrefabLibrary.Load(GameInstall.Open(installPath));
    const int scale = 4, gap = 8;
    var views = new List<PrefabTopView>();
    foreach (var arg in names)
    {
        var parts = arg.Split(':');
        if (library.Find(parts[0]) is not { } info)
        {
            Console.Error.WriteLine($"No prefab named {parts[0]}");
            return 1;
        }
        var sw = Stopwatch.StartNew();
        var view = PrefabTopViewReader.Read(Path.Combine(info.Folder, info.Name + ".tts"), info.YOffset);
        if (view is null)
        {
            Console.Error.WriteLine($"Could not read {info.Name}");
            return 1;
        }
        Console.WriteLine($"{info.Name}: {info.Size.X}x{info.Size.Y}x{info.Size.Z} in {sw.ElapsedMilliseconds} ms");
        var turned = view.Turned(parts.Length > 1 ? int.Parse(parts[1]) : 0);
        // The street a link road would match at each edge.
        string[] edges = ["N", "E", "S", "W"];
        Console.WriteLine("  streets: " + string.Join(", ", Enumerable.Range(0, 4).Select(d =>
            TownGenerator.StreetAcross(turned, d) is { } s ? $"{edges[d]} {s.Type} {s.Radius * 2:0.#} m" : $"{edges[d]} none")));
        views.Add(turned);
    }
    int width = views.Sum(v => v.Width * scale + gap), height = views.Max(v => v.Height) * scale;
    var image = new byte[width * height * 4];
    int left = 0;
    foreach (var v in views)
    {
        for (int y = 0; y < v.Height * scale; y++)
            for (int x = 0; x < v.Width * scale; x++)
            {
                uint c = v.Pixels[y / scale * v.Width + x / scale];
                int o = (y * width + left + x) * 4;
                (image[o], image[o + 1], image[o + 2], image[o + 3]) = c == 0 ? ((byte)40, (byte)90, (byte)40, (byte)255)
                    : ((byte)(c >> 16), (byte)(c >> 8), (byte)c, (byte)255);
            }
        left += v.Width * scale + gap;
    }
    Png.WriteRgba(output, width, height, image);
    return 0;
}

static int Render(string folder, string output, int level)
{
    var world = WorldReader.Read(folder);
    var install = GameInstall.FindCandidates().FirstOrDefault();
    var biomes = install is null ? BiomeTable.Vanilla : BiomeTable.Load(GameInstall.Open(install));
    var renderer = new MapRenderer(world, biomes);
    if (level < 0) level = Math.Max(0, renderer.Levels - 3);

    int tiles = renderer.TilesAcross(level);
    int px = (int)Math.Ceiling(world.Size / (double)MapRenderer.MetresPerPixel(level));
    var image = new byte[px * px * 4];
    var sw = Stopwatch.StartNew();
    Parallel.For(0, tiles * tiles, i =>
    {
        int tx = i % tiles, ty = i / tiles;
        var tile = new uint[MapRenderer.TileSize * MapRenderer.TileSize];
        renderer.RenderTile(level, tx, ty, MapLayers.All, tile);
        for (int y = 0; y < MapRenderer.TileSize; y++)
        {
            int iy = ty * MapRenderer.TileSize + y;
            if (iy >= px) break;
            for (int x = 0; x < MapRenderer.TileSize; x++)
            {
                int ix = tx * MapRenderer.TileSize + x;
                if (ix >= px) break;
                uint c = tile[y * MapRenderer.TileSize + x];
                int o = (iy * px + ix) * 4;
                image[o] = (byte)(c >> 16);
                image[o + 1] = (byte)(c >> 8);
                image[o + 2] = (byte)c;
                image[o + 3] = (byte)(c >> 24);
            }
        }
    });
    Console.WriteLine($"level {level}: {tiles}x{tiles} tiles, {px}x{px} px in {sw.Elapsed.TotalSeconds:0.00} s");
    Png.WriteRgba(output, px, px, image);
    return 0;
}

static int Info(string folder, string? game)
{
    var sw = Stopwatch.StartNew();
    var world = WorldReader.Read(folder);
    sw.Stop();
    var installPath = game ?? GameInstall.FindCandidates().FirstOrDefault();
    var install = installPath is null ? null : GameInstall.Open(installPath);
    var biomes = install is null ? BiomeTable.Vanilla : BiomeTable.Load(install);
    var prefabs = install is null ? PrefabLibrary.Empty : PrefabLibrary.Load(install);
    Console.Write(WorldSummaryFormatter.Format(WorldStatistics.Measure(world, biomes, prefabs)));
    Console.WriteLine($"Loaded in  {sw.Elapsed.TotalSeconds:0.00} s");
    return 0;
}

static int RoundTrip(string folder, string output, bool overwrite)
{
    var sw = Stopwatch.StartNew();
    var original = WorldReader.Read(folder);
    Console.WriteLine($"read   {sw.Elapsed.TotalSeconds,6:0.00} s");

    sw.Restart();
    WorldWriter.Write(original, output, new WorldWriteOptions { Overwrite = overwrite, CopyLevel = true });
    Console.WriteLine($"write  {sw.Elapsed.TotalSeconds,6:0.00} s");

    sw.Restart();
    var copy = WorldReader.Read(output);
    Console.WriteLine($"reread {sw.Elapsed.TotalSeconds,6:0.00} s");

    var differences = WorldComparer.Compare(original, copy);
    foreach (var d in differences) Console.WriteLine("DIFF   " + d);
    Console.WriteLine(differences.Count == 0 ? "OK     all layers identical" : $"FAIL   {differences.Count} difference(s)");
    return differences.Count == 0 ? 0 : 1;
}

static World Load(string source, out List<PlacedTunnel> tunnels)
{
    // Only a project has records of its tunnels.
    tunnels = [];
    if (!File.Exists(source) || !source.EndsWith(ProjectStore.Extension, StringComparison.OrdinalIgnoreCase)) return WorldReader.Read(source);
    var world = ProjectStore.Load(source, out var settings);
    tunnels = settings.Tunnels;
    return world;
}

static int Export(string project, string output, string[] args)
{
    bool overwrite = false;
    string? game = null;
    for (int i = 0; i < args.Length; i++)
    {
        if (args[i] == "--overwrite") overwrite = true;
        else if (args[i] == "--game" && i + 1 < args.Length && !args[i + 1].StartsWith("--")) game = args[++i];
        else return BadArguments($"Invalid export option '{args[i]}'. Use --overwrite or --game <gameFolder>.");
    }
    var world = ProjectStore.Load(project, out var settings);
    var install = game is null ? FirstGameInstall() : GameInstall.Open(game);
    var prefabs = install is null ? null : PrefabLibrary.Load(install);
    // As when the app opens a project, give prefabs still at ground level their box Y.
    if (prefabs is not null)
    {
        TunnelExport.AddPieces(prefabs, world, settings.Tunnels, readFolder: true);
        GroundLevel.Resolve(world, prefabs);
    }
    return ExportWorld(world, output, overwrite, prefabs, install, settings.Tunnels);
}

static int ExportWorld(World world, string output, bool overwrite, PrefabLibrary? prefabs, GameInstall? install, List<PlacedTunnel> tunnels)
{
    var sw = Stopwatch.StartNew();
    var preparation = PrepareWorldWrite(world, install, tunnels);
    if (preparation.Outcome != ExportPreparation.Status.Ready) return 1;
    world.Name = Path.GetFileName(Path.GetFullPath(output));
    string? folderGuid = preparation.ReadFolderGuid(output);
    // Before the world folder, so that a failure leaves that alone.
    if (!overwrite) WorldWriter.CheckEmpty(output);
    string localPrefabs = (install?.UserData ?? GameUserData.Default).LocalPrefabsDir;
    TunnelExport.WriteFiles(tunnels, localPrefabs);
    WorldWriter.Write(world, output, new WorldWriteOptions
    {
        Overwrite = overwrite, NewLevelGuid = true, Prefabs = prefabs, Install = install, LevelTemplate = preparation.Template,
    });
    Console.WriteLine($"Exported {world.Name} in {sw.Elapsed.TotalSeconds:0.0} s");
    if (preparation.SpawnMessage is { } spawnMessage) Console.WriteLine(spawnMessage);
    if (preparation.LevelMessage(world.ExtraFiles[WorldFiles.Level], folderGuid) is { } levelMessage)
        Console.WriteLine(levelMessage);
    if (preparation.TunnelMessage is { } tunnelMessage) Console.WriteLine(tunnelMessage);
    if (TunnelExport.ShareNote(tunnels, localPrefabs) is { } shareNote) Console.WriteLine(shareNote);
    return 0;
}

static ExportPreparation.Result PrepareWorldWrite(World world, GameInstall? install, List<PlacedTunnel>? tunnels = null)
{
    var edits = new EditRunner(new UndoStack());
    edits.Failed += (_, e) => Console.Error.WriteLine(e.Error.Message);
    var result = ExportPreparation.Prepare(world, edits, install, tunnels: tunnels);
    if (result.Outcome == ExportPreparation.Status.NoDryGround)
        Console.Error.WriteLine(WorldValidator.NoDrySpawnMessage);
    return result;
}

static int Validate(string source, string[] options)
{
    bool bridgesOnly = false;
    string? game = null;
    for (int i = 0; i < options.Length; i++)
    {
        switch (options[i])
        {
            case "--bridges-only": bridgesOnly = true; break;
            case "--game" when i + 1 < options.Length: game = options[++i]; break;
            default: return BadArguments($"Unknown or incomplete option {options[i]}.");
        }
    }
    if (!Directory.Exists(source) && !File.Exists(source))
        return BadArguments($"'{source}' is not a world folder or a {ProjectStore.Extension} file.");
    if (game is not null && !Directory.Exists(game))
        return BadArguments($"The game folder '{game}' does not exist.");

    World world;
    List<PlacedTunnel> tunnels;
    try
    {
        world = Load(source, out tunnels);
    }
    catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException
        or System.Xml.XmlException or FormatException or OverflowException)
    {
        return BadArguments($"Could not read '{source}': {ex.Message}");
    }

    var installPath = game ?? GameInstall.FindCandidates().FirstOrDefault();
    var library = installPath is null ? PrefabLibrary.Empty : PrefabLibrary.Load(GameInstall.Open(installPath));
    if (library.Count == 0 && bridgesOnly)
        return BadArguments("No prefabs to read: bridges are found from the game's bridge prefabs. Pass --game <gameFolder>.");
    TunnelExport.AddPieces(library, world, tunnels, readFolder: true);
    GroundLevel.Resolve(world, library);
    var biomeTable = BiomeTable.Vanilla;
    try
    {
        if (installPath is not null) biomeTable = BiomeTable.Load(GameInstall.Open(installPath));
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
    {
        // The vanilla colours still name the biomes of a world made for the base game.
    }
    var issues = WorldValidator.Validate(world, library, biomes: biomeTable, tunnels: tunnels);
    var bridges = BridgeChecks.Analyze(world, library).Bridges;
    Console.Write(ValidationReport.Format(world, issues, bridges, bridgesOnly));
    var shown = bridgesOnly ? issues.Where(i => i.Kind is not null) : issues;
    return shown.Any(i => i.Severity == IssueSeverity.Error) ? 1 : 0;
}

static int Compare(string a, string b, string? game)
{
    if (game is not null && !Directory.Exists(game))
        return BadArguments($"The game folder '{game}' does not exist.");

    var install = game is null ? FirstGameInstall() : GameInstall.Open(game);
    var library = install is null ? null : PrefabLibrary.Load(install);
    World worldA = Load(a, out var tunnelsA), worldB = Load(b, out var tunnelsB);
    if (library is not null)
    {
        TunnelExport.AddPieces(library, worldA, tunnelsA, readFolder: true);
        TunnelExport.AddPieces(library, worldB, tunnelsB, readFolder: true);
    }
    var differences = WorldComparer.Compare(worldA, worldB, library, ignoreWorldId: true);
    foreach (var d in differences) Console.WriteLine("DIFF   " + d);
    if (library is null && differences.Any(d => d.EndsWith(WorldComparer.UnknownHeight)))
        Console.WriteLine("No game install was found. Pass --game <gameFolder> to compare these heights.");
    Console.WriteLine(differences.Count == 0 ? "OK     identical" : $"FAIL   {differences.Count} difference(s)");
    return differences.Count == 0 ? 0 : 1;
}

static int Installs(string? game = null)
{
    IReadOnlyList<string> found = game is null ? GameInstall.FindCandidates() : [game];
    foreach (var path in found)
    {
        var install = GameInstall.Open(path);
        Console.WriteLine(install.Root);
        Console.WriteLine($"  Game {install.VersionLabel}");
        Console.WriteLine($"  User data: {install.UserData.Root} ({install.UserData.SourceText})");
        Console.WriteLine($"  Generated worlds: {install.UserData.GeneratedWorldsDir}");
    }
    if (found.Count == 0)
    {
        Console.WriteLine("No Steam installs found. Use --game to select a game folder.");
        Console.WriteLine("Generated worlds: " + GameUserData.Default.GeneratedWorldsDir);
    }
    return 0;
}

file sealed class NewArguments(int seed)
{
    public int Size { get; set; } = 4096;
    public int Seed { get; set; } = seed;
    public string Edges { get; set; } = "LLLL";
    public LandShape Shape { get; } = new();
    public string? OneBiome { get; set; }
    public BiomeLayoutKind? Layout { get; set; }
    public bool BiomesByHeight { get; set; }
    public int? BiomeBlendWidth { get; set; }
    public List<(string Name, int Weight)> Weights { get; } = [];
    public bool Generate { get; set; }
    public byte SeaLevel { get; set; } = StampOp.DefaultWaterLevel;
    public bool KeepGround { get; set; }
    public List<GeneratorStage>? Stages { get; set; }
    public GeneratorPreset? Preset { get; set; }
    public string? Project { get; set; }
    public bool Bridges { get; set; }
    public bool ShortcutBridges { get; set; }
    public int? BridgeMax { get; set; }
}

/// <summary>
/// Reports straight away on the reporting thread, unlike Progress&lt;T&gt;, so lines print in order. A stage may report
/// from several threads at once, so one report runs at a time.
/// </summary>
sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
{
    private readonly Lock _gate = new();

    public void Report(T value)
    {
        lock (_gate) report(value);
    }
}
