namespace MapEditor.Core.Tours;

/// <summary>The editor state a tour can observe. These keys are kept out of world saves.</summary>
public enum TourCondition
{
    None, WorldOpen, OutsideLandMode, LandBoxDrawn, DrawnTerrainBuilt, TerrainGenerated,
    TownSitesGenerated, FeaturesGenerated, HighwaysGenerated, WildernessGenerated, SpawnsGenerated,
    Raised, Smoothed, TownBuilt, RoadDrawn, Validated, Exported,
    PictureImported, PictureTraced, PrefabMoved, PrefabReplaced, SpawnStageRan,
    // A world is open and its terrain shape is Drawn.
    DrawnWorldOpen,
}

/// <summary>The editor control a step describes, if any.</summary>
public enum TourTarget
{
    NewWorld, Rectangle, SelectBoxes, BuildWorld, Terrain, TownSites, Features, Highways, Wilderness, Spawns,
    Raise, Smooth, Town, Road, Validate, Export,
    ImportPicture, Picture, Trace, Brush, OpenWorld, Select, ReplacePrefab,
    None,
    LeaveLand,
}

public static class TourTargetExtensions
{
    /// <summary>Whether the target is for the kind of world change now taking place.</summary>
    public static bool MatchesWorldChange(this TourTarget target, bool creating) =>
        target == (creating ? TourTarget.NewWorld : TourTarget.OpenWorld);
}

/// <summary>A tip and the editor state that completes it or makes it unavailable.</summary>
public sealed record TourStep(string Id, string Title, string Text, TourTarget Target,
    TourCondition Done = TourCondition.None, TourCondition SkipIf = TourCondition.None)
{
    public bool ExplainDrawnTerrain { get; init; }

    internal bool IsDone(Func<TourCondition, bool> holds) =>
        Done != TourCondition.None && holds(Done) && !(ExplainDrawnTerrain && holds(TourCondition.DrawnTerrainBuilt));

    public string Body(Func<TourCondition, bool> holds) =>
        ExplainDrawnTerrain && holds(TourCondition.DrawnTerrainBuilt)
            ? "Build World made the terrain. Click Next."
            : Text;
}

/// <summary>A named sequence of guided editor steps.</summary>
public sealed record Tour(string Name, IReadOnlyList<TourStep> Steps);

/// <summary>The guided tours offered by the editor.</summary>
public static class GuidedTours
{
    private static readonly TourStep Terrain = new("terrain", "Stage 1. Terrain", "Click Generate terrain to make the terrain.",
        TourTarget.Terrain, TourCondition.TerrainGenerated);
    private static readonly TourStep Spawns = new("spawns", "Stage 6. Spawn points", "Click Generate spawns to add spawn points.",
        TourTarget.Spawns, TourCondition.SpawnsGenerated);
    private static readonly TourStep Validate = new("validate", "Validate", "Press F7 to check the world for problems.",
        TourTarget.Validate, TourCondition.Validated);
    private static readonly TourStep Export = new("export", "Export", "Press Ctrl+E to export the world to the game.",
        TourTarget.Export, TourCondition.Exported);

    private static readonly TourStep NewDrawnWorld = new("new-world", "New World",
        "Click New World, or press Ctrl+N. Under Land shape, select Draw your own, then click Start drawing land.",
        TourTarget.NewWorld, TourCondition.DrawnWorldOpen, TourCondition.DrawnWorldOpen);

    private static readonly TourStep BuildWorld = new("build-world", "Build World",
        "Click Build World to make the ground, beaches and biomes.",
        TourTarget.BuildWorld, TourCondition.DrawnTerrainBuilt, TourCondition.OutsideLandMode);

    private static readonly TourStep LeaveLand = new("leave-land", "Leave Land mode",
        "This tour uses the normal tools. Click Build World to keep your land changes, or click Cancel to discard them. Build World clears the later stages.",
        TourTarget.LeaveLand, SkipIf: TourCondition.OutsideLandMode);

    private static readonly TourStep[] DrawnWorldSteps =
    [
        BuildWorld,
        Terrain with { ExplainDrawnTerrain = true },
        new("town-sites", "Stage 2. Town sites", "Click Plan towns if there is no plan. Look at the towns on the map, then click Build towns.",
            TourTarget.TownSites, TourCondition.TownSitesGenerated),
        new("features", "Stage 3. Water & landforms", "Click Generate features.",
            TourTarget.Features, TourCondition.FeaturesGenerated),
        new("highways", "Stage 4. Highways", "Click Plan roads if there is no plan. Look at the routes, then click Build roads to join the towns.",
            TourTarget.Highways, TourCondition.HighwaysGenerated),
        new("wilderness", "Stage 5. Wilderness POIs", "Click Generate POIs.",
            TourTarget.Wilderness, TourCondition.WildernessGenerated),
        Spawns, Validate, Export,
    ];

    public static Tour DrawIslands { get; } = new("Draw your own islands",
    [
        NewDrawnWorld,
        new("rectangle", "Rectangle", "Select Rectangle. Drag boxes on the map to make islands. Hold Alt to draw water.",
            TourTarget.Rectangle, TourCondition.LandBoxDrawn, TourCondition.OutsideLandMode),
        new("select-boxes", "Select boxes", "Click Select boxes, then click a box to move or resize it. Set Fill and Roughness in the Land panel.",
            TourTarget.SelectBoxes, SkipIf: TourCondition.OutsideLandMode),
        BuildWorld,
        new("next-tour", "Next: the generator stages",
            "To learn the generator stages, go to Help > Guided tours > Stages and tools together. Click Next to end this tour.",
            TourTarget.None),
    ]);

    public static Tour StagesAndTools { get; } = new("Stages and tools together",
    [
        new("new-world", "New World", "Click New World. Select Land to the edges, then click Create blank.",
            TourTarget.NewWorld, TourCondition.WorldOpen, TourCondition.WorldOpen),
        LeaveLand,
        Terrain,
        new("raise", "Raise", "Select Raise and drag on the map to make a hill.", TourTarget.Raise, TourCondition.Raised),
        new("smooth", "Smooth", "Select Smooth and drag over the hill to soften it.", TourTarget.Smooth, TourCondition.Smoothed),
        new("town", "Town", "Select Town and drag a rectangle to plan your own city. Press Enter to build it.",
            TourTarget.Town, TourCondition.TownBuilt),
        new("town-sites", "Stage 2. Town sites", "Click Plan towns if there is no plan. Then click Build towns. Your city stays.",
            TourTarget.TownSites, TourCondition.TownSitesGenerated),
        new("highways", "Stage 4. Highways", "Skip stage 3 for this tour. Click Plan roads if there is no plan. Then click Build roads to join your city to the other towns.",
            TourTarget.Highways, TourCondition.HighwaysGenerated),
        new("road", "Road", "Select Road. Click points on the map, then double-click to finish a road.",
            TourTarget.Road, TourCondition.RoadDrawn),
        new("wilderness", "Stage 5. Wilderness POIs", "Click Generate POIs. Gravel roads can join your road.",
            TourTarget.Wilderness, TourCondition.WildernessGenerated),
        Spawns, Validate, Export,
    ]);

    public static Tour TracePicture { get; } = new("Trace a picture",
    [
        NewDrawnWorld,
        new("import-picture", "Import picture", "Click Import picture... in the Land panel. Select a map picture or a heightmap (PNG or JPEG).",
            TourTarget.ImportPicture, TourCondition.PictureImported, TourCondition.OutsideLandMode),
        new("picture", "Picture", "Select Picture. Drag the picture to move it, or drag a corner to change its size. Set Opacity so that you can see the map.",
            TourTarget.Picture, SkipIf: TourCondition.OutsideLandMode),
        new("trace", "Trace", "Click Trace... in the Land panel. Under Find land by, select Sea colour or Heightmap. Click a wrong area in the preview to switch it. Click Apply trace.",
            TourTarget.Trace, TourCondition.PictureTraced, TourCondition.OutsideLandMode),
        new("fix-coast", "Brush and Erase", "Select Brush to paint land or Erase to paint water along the coast. Click Next when the coast looks right.",
            TourTarget.Brush, SkipIf: TourCondition.OutsideLandMode),
        .. DrawnWorldSteps,
    ]);

    public static Tour ChangeWorld { get; } = new("Change a world you have",
    [
        new("open-world", "Open a world", "Click Open... and select the map_info.xml file in a world folder from the game.",
            TourTarget.OpenWorld, TourCondition.WorldOpen, TourCondition.WorldOpen),
        LeaveLand,
        new("move-poi", "Select", "Click Select on the ribbon, then drag a POI to move it.",
            TourTarget.Select, TourCondition.PrefabMoved),
        new("replace-poi", "Replace a POI", "Click a POI. On its info card, click Replace..., select a new prefab in the Prefabs tab, then click Replace.",
            TourTarget.ReplacePrefab, TourCondition.PrefabReplaced),
        Spawns with { Text = "Click Generate spawns to make new spawn points.", Done = TourCondition.SpawnStageRan },
        Validate, Export,
    ]);
}

/// <summary>Whether new worlds should offer a tour after the user's choice.</summary>
public static class TourOffer
{
    /// <summary>Offers the islands tour before generation so the user can draw islands first.</summary>
    public static bool ForNewWorld(bool generate) => !generate;

    /// <summary>The offer closes when a Generate run starts: the islands tour is for a world that isn't built yet.</summary>
    public static bool StaysOpen(bool generateRunning) => !generateRunning;

    public static bool ShouldShow(bool dismissed) => !dismissed;

    public static bool IsDismissed(bool dismissed, bool started, bool dontShowAgain) =>
        dismissed || started || dontShowAgain;
}
