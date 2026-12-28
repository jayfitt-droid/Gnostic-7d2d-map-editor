// Writes a sample .7dmap (and a Generate preset) with the MapEditor.Core of one release. make-sample.ps1 builds it
// against that release's tag. FORMAT1 marks v1.2.0 and older; NO_GENERATOR marks releases before the Generate panel;
// NO_PINS marks releases before format 6 (v2.3.0 and older). The v2.4.0-rc.1 sample was made before the tool added a pin.
// NO_LAND marks v2.5.0 and older, before Land mode outlines, masks, guide pictures and empty stage marks.
// NO_GENERATED_LAND marks v2.6.0 and older, before the saved generated land (format 10).
// NO_PROJECT_DATA marks v2.7.1 and older: they have no saved game details, Land draft or road plan, or their sample was
// made before the tool added them (and before StoredPrefabInfo.IsTrader).
// NO_GROUPS marks v2.8.1 and older, before placed POI groups (format 12).
// NO_CAMERA_PATHS marks v2.9.0 and older, before several camera paths (format 13).
// NO_KEEP_AREAS marks v2.10.0 and older, before Keep areas (format 14).
// NO_TUNNELS marks v2.10.0 and older, before tunnels (format 15).
// Usage: save-samples <out.7dmap> [<out-preset.json>]
using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
#if !NO_PINS
using MapEditor.Core.GameLink;
#endif
using MapEditor.Core.IO;
using MapEditor.Core.Model;
#if !NO_GENERATOR && !NO_LAND
using MapEditor.Core.Generate;
using MapEditor.Core.Ops;
#endif

const int Size = 256;
var world = new World { Name = "Sample", Size = Size, Height = new Grid<ushort>(Size, Size) };
for (int z = 0; z < Size; z++)
    for (int x = 0; x < Size; x++)
        world.Height[x, z] = (ushort)(10000 + x * 3 + z * 5);
var biomes = new Grid<byte>(Size / 8, Size / 8);
biomes[3, 4] = 1;
biomes[5, 6] = 2;
world.Biomes = new IndexedLayer(biomes, [0x004000, 0xFFE477, 0xBA00FF]);
world.Roads = new Grid<byte>(Size, Size);
world.Roads[5, 6] = (byte)RoadType.Gravel;
world.Roads[7, 6] = (byte)RoadType.Asphalt;
world.Water = new Grid<byte>(Size, Size);
world.Water[7, 8] = 30;
world.Radiation = new Grid<byte>(Size / 32, Size / 32);
world.Radiation[1, 1] = 255;

var house = new PrefabInstance { Name = "house_old_01", Position = new Int3(-10, 37, 20), Rotation = 3, Type = "model" };
house.ExtraAttributes.Add(new("help", "x"));
world.Prefabs.Add(house);
#if FORMAT1
// Format 1 kept the game editor's ground-level flag as a plain attribute.
var ground = new PrefabInstance { Name = "store_gun_01", Position = new Int3(40, 2, -30), Rotation = 1, Type = "model" };
ground.ExtraAttributes.Add(new("y_is_groundlevel", "true"));
world.Prefabs.Add(ground);
#else
world.Prefabs.Add(new PrefabInstance { Name = "store_gun_01", Position = new Int3(40, 2, -30), Rotation = 1, Type = "model", GroundLevel = true, GroundLevelOffset = -4 });
world.Prefabs.Add(new PrefabInstance { Name = "store_book_01", Position = new Int3(60, 2, -60), Rotation = 2, Type = "model", GroundLevel = true });
#endif
#if !NO_GROUPS
// Format 12: one group that the user placed, and one that the Town sites stage placed.
var mall = new PlacedPoiGroup(new Guid("0c9b7a52-4d1e-4f38-a6b5-7e8d9c0b1a2f"), "Mall", 38, [1, 2, 3],
    new Dictionary<string, StoredPrefabInfo>
    {
        ["mall_01"] = new("mall_01", new Int3(40, 20, 30), -3, 2, ["commercial"], 4,
            HasDifficultyTier: true, IsPart: false, IsStreetTile: false),
    }, Blend: 24, Order: 5);
world.Prefabs.Add(new PrefabInstance { Name = "mall_01", Position = new Int3(-100, 35, -90), Rotation = 1, Group = mall });
world.Prefabs.Add(new PrefabInstance { Name = "mall_02", Position = new Int3(-60, 36, -90), Rotation = 2, Group = mall });
var airport = new PlacedPoiGroup(new Guid("6f2e1d0c-9b8a-4756-8342-1f0e9d8c7b6a"), "Airport", 41, [4, 5])
{
    Stage = new("rwg_group_airport.xml|TestMod", 3),
};
world.Prefabs.Add(new PrefabInstance { Name = "hangar_01", Position = new Int3(70, 41, 70), Rotation = 0, Group = airport });
#endif
world.Spawns.Add(new SpawnPoint { X = 1.5f, Y = 40, Z = -7, RotationY = 90 });
world.Spawns.Add(new SpawnPoint { X = -20.25f, Y = 41, Z = 33, RotationY = 270 });
world.ExtraFiles[WorldFiles.Level] = [1, 2, 3];
world.PassthroughImages[WorldFiles.Water] = new RgbaImage(2, 1, [1, 2, 3, 4, 5, 6, 7, 8]);
WorldXml.SetProperty(world.MapInfo, "Description", "sample");

var settings = new ProjectStore.ProjectSettings { ExportFolder = @"C:\out\Sample" };
#if !NO_GENERATOR
var gen = new MapEditor.Core.Generate.GeneratorSettings();
Filler.Fill(gen);
#if !NO_LAND
// Use a drawing that fits this world so loading keeps every saved layer.
int maskWidth = Size / LandField.Cell;
var cells = new sbyte[maskWidth * maskWidth];
cells[0] = 1;
cells[1] = -1;
var drawing = new LandDrawing
{
    Boxes = [new(32, 48, 144, 160, Seed: 7, Fill: 55, Roughness: 35, Order: 1)],
    Strokes =
    [
        new(false, [new(64, 64), new(192, 64), new(128, 192)]) { Order = 2 },
        new(true, [new(112, 80), new(144, 112)]) { Radius = 32, Order = 3 },
    ],
    Masks = [LandMask.FromCells(cells, maskWidth) with { Order = 4 }],
};
gen.Terrain.Shape.Kind = LandShapeKind.Drawn;
gen.Terrain.Shape.Drawing = drawing;
// Set the kind too: Filler picks an enum's last member, which may not stay Drawn.
gen.Biomes ??= new();
gen.Biomes.PlannedFor.Kind = LandShapeKind.Drawn;
gen.Biomes.PlannedFor.Drawing = drawing.Clone();
#if !NO_GENERATED_LAND
// Filler makes a drawing that loading drops (a stroke with no points), so save the sample drawing here too.
gen.GeneratedLand = gen.Terrain.Shape.Clone();
#endif

using var image = new MemoryStream();
Png.WriteRows(image, 2, 1, PngPixelFormat.Rgba8, (_, row) => row.Fill(255));
var guide = LandGuide.FromBytes(image.ToArray());
guide.X0 = 24;
guide.Z0 = 40;
guide.Width = 160;
guide.Opacity = 65;
guide.Visible = false;
settings.LandGuide = guide;

gen.RanEmpty = [GeneratorStage.Wilderness];
#if !NO_PROJECT_DATA
settings.GameFolder = @"C:\Games\7 Days To Die";
settings.GameVersion = "V 2.6 (b6)";
settings.PrefabFacts =
[
    new("store_gun_01", new Int3(25, 14, 30), -4, 1, ["commercial", "downtown"], 2,
        HasDifficultyTier: true, IsPart: false, IsStreetTile: false),
    new("house_old_01", new Int3(17, 9, 21), -2, 3, ["residential"], 0,
        HasDifficultyTier: false, IsPart: true, IsStreetTile: true, IsTrader: true),
];
settings.LandDraft = new LandDrawing
{
    Boxes = [new(40, 56, 152, 176, CutsWater: true, Seed: 13, Fill: 45, Roughness: 25, Order: 1)],
    Strokes = [new(true, [new(72, 96), new(104, 120)]) { Radius = 24, Order = 2 }],
    Masks = [LandMask.FromCells(cells, maskWidth) with { Order = 3 }],
};
// Filler skips the road plan because it has a conditional JsonIgnore attribute.
gen.RoadPlan = new RoadPlan(37, DeckWrecks: true,
    Roads:
    [
        new(HighwayKind.Bridge, [new(96, 64), new(96, 96)], [new(96, 64), new(96, 80), new(96, 96)],
            StartsAtTown: false, EndsAtTown: true, Bridge: new(AlongZ: true, Line: 96, Start: 64, Pieces: 2, Y: 58),
            Crossing: 1),
        new(HighwayKind.Country, [new(32, 64), new(96, 64)], [new(32, 64), new(64, 64), new(96, 64)],
            StartsAtTown: true, EndsAtTown: false, Crossing: 1, Removed: true, Pinned: true, JoinedByHand: true),
    ],
    Unconnected: [new(144.5f, 180)],
    Notes: ["One town exit is unconnected."]);
#endif
#endif
#if !NO_GROUPS
gen.Towns.Groups = [new("rwg_group_airport.xml|TestMod", "Airport", "TestMod", 2)];
gen.GroupSites = [new("rwg_group_airport.xml|TestMod", "Airport", 120, 130, 1, 60, 40)];
#endif
#if !NO_KEEP_AREAS
// Format 14: a rectangle and an outline that fit this world.
gen.KeepAreas =
[
    new(new Guid("3d1f6b52-8c47-4e0a-9b6d-2a5c7e9f1034"), isBox: true, [new(16, 24), new(80, 96)]),
    new(new Guid("b7a90c1e-5f23-4d68-8e14-6c0d3b2a9f75"), isBox: false, [new(128, 128), new(200, 136), new(160, 208)]),
];
#endif
settings.Generator = gen;
#endif
#if !NO_TUNNELS
// Format 15: a tunnel that fits this world.
settings.Tunnels.Add(new PlacedTunnel
{
    Line = [new(120.5f, 40, 38), new(120.5f, 100, 38.5f), new(124.25f, 160, 39)],
    Width = 9, InsideHeight = 6, Surface = RoadType.Gravel,
    Start = new(AlongZ: true, At: 60, Inward: 1, Along: 20), End = new(AlongZ: true, At: 140, Inward: -1, Along: 100.0779f),
    Grounds = [[1, 2], [3], [4, 5, 6]], GroundOrder = 7,
    Prefabs = [new() { Name = "gnostic_tunnel_0123456789abcdef", X = -16, Y = 34, Z = -68 }],
});
#endif
#if !NO_PINS
// Format 6: one playtest pin, and the receipt that waits for the next save.
var pin = new GameLinkPin(new Guid("5a3c0e7d-2f4b-4e61-9d8a-1b2c3d4e5f60"), -18.25f, 62, 49, 225, "Sample", "Test Save",
    new DateTimeOffset(2026, 11, 23, 12, 34, 56, TimeSpan.Zero), "Check the \"café\".");
settings.Pins.Add(pin);
settings.PendingPinAcks.Add(GameLinkPins.WorldKey(pin.World), pin.Id);
#endif
#if !NO_CAMERA_PATHS
// Format 13: two camera paths, with the second one selected.
settings.CameraPaths.Current.Points.Add(new(5, 6));
var harbour = settings.CameraPaths.Add();
(harbour.Name, harbour.Height, harbour.Speed) = ("Harbour", 90, 22);
harbour.Points.AddRange([new(12.5, 34.75), new(56, 78)]);
#endif
ProjectStore.Save(world, args[0], settings);
#if !NO_GENERATOR
if (args.Length > 1)
    File.WriteAllText(args[1], JsonSerializer.Serialize(gen.ToPreset("Sample preset"), new JsonSerializerOptions { WriteIndented = true }));
#endif
Console.WriteLine($"wrote {args[0]}");

/// <summary>
/// Sets every saved property in an object graph to a non-default value and puts one item in every collection, so a
/// saved file holds every field the release knew about.
/// </summary>
static class Filler
{
    static int _n = 1;

    public static void Fill(object target, int depth = 0)
    {
        foreach (var p in target.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (p.GetIndexParameters().Length > 0 || p.GetCustomAttribute<JsonIgnoreAttribute>() is not null) continue;
            if (p.CanWrite && p.SetMethod!.IsPublic)
            {
                if (Make(p.PropertyType, depth) is { } value) p.SetValue(target, value);
            }
            else if (p.CanRead && p.GetValue(target) is IList list && !list.IsFixedSize && ElementType(p.PropertyType) is { } et)
                list.Add(Make(et, depth));
        }
    }

    static Type? ElementType(Type t) =>
        t.IsArray ? t.GetElementType() : t.IsGenericType ? t.GetGenericArguments()[0] : null;

    public static object? Make(Type t, int depth)
    {
        var u = Nullable.GetUnderlyingType(t) ?? t;
        int n = _n++;
        if (u == typeof(int)) return 7 + n;
        if (u == typeof(long)) return 7L + n;
        if (u == typeof(uint)) return (uint)(0x100 + n);
        if (u == typeof(ushort)) return (ushort)(100 + n);
        if (u == typeof(byte)) return (byte)(1 + n % 200);
        if (u == typeof(float)) return n + 0.5f;
        if (u == typeof(double)) return n + 0.25;
        if (u == typeof(bool)) return true;
        if (u == typeof(string)) return $"s{n}";
        if (u.IsEnum)
        {
            // The last member: a reordered or removed member then changes what the file means.
            var values = Enum.GetValues(u);
            return values.GetValue(values.Length - 1);
        }
        if (depth > 6) return null;
        if (u.IsArray)
        {
            var arr = Array.CreateInstance(u.GetElementType()!, 2);
            arr.SetValue(Make(u.GetElementType()!, depth + 1), 0);
            arr.SetValue(Make(u.GetElementType()!, depth + 1), 1);
            return arr;
        }
        if (u.IsGenericType)
        {
            var def = u.GetGenericTypeDefinition();
            var args = u.GetGenericArguments();
            if (def == typeof(List<>) || def == typeof(HashSet<>))
            {
                var c = Activator.CreateInstance(u)!;
                u.GetMethod("Add")!.Invoke(c, [Make(args[0], depth + 1)]);
                return c;
            }
            if (def == typeof(Dictionary<,>))
            {
                var d = (IDictionary)Activator.CreateInstance(u)!;
                d[Make(args[0], depth + 1)!] = Make(args[1], depth + 1);
                return d;
            }
        }
        if (u.IsClass || u.IsValueType)
        {
            var ctor = u.GetConstructor(Type.EmptyTypes);
            object obj;
            if (ctor is not null || u.IsValueType)
            {
                obj = Activator.CreateInstance(u)!;
            }
            else
            {
                var best = u.GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();
                obj = best.Invoke(best.GetParameters().Select(p => Make(p.ParameterType, depth + 1)).ToArray());
                return obj; // records: the constructor set everything
            }
            Fill(obj, depth + 1);
            return obj;
        }
        return null;
    }
}
