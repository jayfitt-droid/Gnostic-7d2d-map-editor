using System.Runtime.InteropServices;
using System.Text.Json;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

/// <summary>The world, the settings and the checks of the tests that build round the Keep areas (#1006).</summary>
public abstract class KeepAreaBuildBase : IDisposable
{
    protected const int Biome = 8;

    /// <summary>The side of the world in metres.</summary>
    protected int Size { get; }

    protected RwgMixer Mixer { get; }

    private static readonly XDocument MixerXml = XDocument.Parse("""
        <rwgmixer>
          <world>
            <property name="world_size" value="0,99999"/>
            <property class="town"><property name="tiles" value="4,6"/><property name="count" value="6, 6, 6"/><property name="distance" value="2"/></property>
            <property class="forest_wilderness"><property name="count" value="12, 12, 12"/></property>
            <property class="desert_wilderness"><property name="count" value="12, 12, 12"/></property>
            <property class="mountains"><property name="scale" value="4,5"/><property name="use_biome_mask" value="true"/></property>
          </world>
          <township name="wilderness"/>
          <township name="town"><property name="outskirt_district" value="rural,0.3"/></township>
          <district name="residential"><property name="spawn_weight" value="1"/><property name="required_township" value="town"/></district>
          <district name="rural"><property name="spawn_weight" value="0.3"/><property name="required_township" value="town"/></district>
          <district name="gateway"><property name="spawn_weight" value="0"/></district>
        </rwgmixer>
        """);

    protected readonly string _dir = Directory.CreateTempSubdirectory("mapeditor-keep-build-").FullName;
    protected readonly PrefabLibrary _library;
    protected readonly PoiGroup _group;
    protected readonly GeneratorData _data;
    protected readonly World _world;
    protected readonly GeneratorSettings _settings = new();
    protected readonly List<PlacedBridge> _bridges = [];
    protected readonly List<PlacedTunnel> _tunnels = [];
    protected readonly UndoStack _undo = new(4L << 30);
    protected readonly EditRunner _edits;
    protected readonly GeneratorStages _stages;
    protected Exception? _error;

    protected KeepAreaBuildBase(int size = 3072)
    {
        Size = size;
        Mixer = RwgMixer.Parse(MixerXml, size);
        var exit = new PrefabMarker(new Int3(12, 0, 0), new Int3(6, 1, 4), MarkerType.RoadExit);
        PrefabInfo Poi(string name, int size, string tag, params PrefabMarker[] markers) =>
            new(name, "POIs", new Int3(size, 20, size), -1, 0, 0, [tag], null) { Markers = markers, DuplicateRepeatDistance = 0 };
        _library = PrefabLibrary.Of([.. OutskirtTests.MakeLibrary(_dir).All,
            Poi("cabin_01", 30, "wilderness", exit), Poi("cabin_02", 40, "wilderness", exit), Poi("trader_rekt", 60, "trader"),
            new PrefabInfo(BridgeOp.Tile, "POIs", new Int3(14, 14, 9), -1, 0, 0, ["rwgonly"], null),
            new PrefabInfo(BridgeOp.End, "POIs", new Int3(14, 14, 9), -1, 0, 0, ["rwgonly"], null)]);
        _group = new PoiGroup(new PoiGroupFile("rwg_group_farm.xml", "Test", [new("cabin_02", new(0, 50, 0), 0), new("cabin_02", new(60, 50, 0), 0)]), _library);

        WriteStamp("lake_01", (x, y) => Round(x, y) is < 1 and var d ? (0, 0.4f * (1 - d), 20) : (0, 0, 0));
        WriteStamp("canyon_01", (x, y) => Round(x, y) is < 1 and var d ? (5, 0.4f * (1 - d), 0) : (0, 0, 0));
        WriteStamp("crater_01", (x, y) => Round(x, y) is < 1 and var d ? (15, 0.5f * (1 - d), 0) : (0, 0, 0));
        WriteStamp("river_01", (_, y) => Math.Abs(y - 64) < 12 ? (15, 0.5f, Math.Abs(y - 64) < 6 ? 5 : 0) : (0, 0, 0));
        foreach (string kind in new[] { "plains", "hills", "mountains" })
            for (int k = 0; k < 3; k++)
                WriteStamp($"{kind}_0{k}", (x, y) => Round(x, y) is < 1 and var d ? (42 + (kind == "mountains" ? 40 : 8) * (1 - d) + 5 * MathF.Sin(x / 11f + k), (1 - d) * (1 + d), 0) : (0, 0, 0));
        _data = new(StampLibrary.Load(_dir), Mixer, _library, BiomeTable.Vanilla) { Groups = [_group] };

        // Gentle hills with the sea in the west, forest to the south of a border and desert to the north.
        _world = TestWorlds.Flat(Size, roads: true, water: true);
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                _world.Height[x, z] = World.MetresToHeight(47 + 3 * MathF.Sin(x / 160f) + 2 * MathF.Cos(z / 145f) - 25 * Math.Clamp((420 - x) / 120f, 0, 1));
                if (x < 420 && World.HeightToMetres(_world.Height[x, z]) < 39) _world.Water![x, z] = 40;
            }
        var biomes = new Grid<byte>(Size / Biome, Size / Biome);
        for (int i = 0; i < biomes.Data.Length; i++) biomes.Data[i] = (byte)(i / biomes.Width < 130 ? 0 : 1);
        _world.Biomes = new IndexedLayer(biomes, [BiomeLayout.ForestColor, BiomeLayout.DesertColor]);
        _world.Radiation = new Grid<byte>(Size / 32, Size / 32);

        _settings.Terrain = new() { Seed = 5, BaseHeight = 44, Weights = new(3, 3, 4) };
        _settings.EnsureBiomeLayout(BiomeTable.Vanilla);
        _settings.Towns.Rows = TownSiteStage.DefaultRows(Mixer);
        _settings.Features.Rows = [.. FeatureStage.Order.Select(kind => new FeatureRow { Kind = kind, Count = 6, ScaleMin = 1, ScaleMax = 1.4f })];
        _settings.Spawns.Min = 20;
        _stages = new(_world, _settings, _data, _bridges, tunnels: _tunnels);
        _edits = new EditRunner(_undo);
        _edits.Failed += (_, e) => _error = e.Error;
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    protected static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static float Round(int x, int y) => MathF.Sqrt((x - 64f) * (x - 64) + (y - 64f) * (y - 64)) / 62;

    private void WriteStamp(string name, Func<int, int, (float H, float A, float W)> at)
    {
        const int size = 128;
        var cells = new ushort[size * size * 3];
        for (int i = 0; i < size * size; i++)
        {
            var (h, a, w) = at(i % size, i / size);
            (cells[i * 3], cells[i * 3 + 1], cells[i * 3 + 2]) = ((ushort)(h * 257), (ushort)(Math.Clamp(a, 0, 1) * 65535), (ushort)(w * 257));
        }
        File.WriteAllBytes(Path.Combine(_dir, name + ".raw"), MemoryMarshal.AsBytes(cells.AsSpan()).ToArray());
    }

    protected void Run(Action<EditSession> edit) => Assert.True(_edits.Run(_world, "Test", edit), _error?.ToString());

    protected void Keep(params GridRect[] boxes) => Run(s =>
    {
        GeneratorEditState.Touch(s, _settings);
        _settings.KeepAreas = [.. boxes.Select(KeepArea.Box)];
    });

    private protected KeptRegion Region(bool forRoads = false) => KeptRegion.Find(_world, _settings, _bridges, _library, _data.Stamps, rebuilds: true, tunnels: _tunnels, forRoads: forRoads)!;

    // ---- comparing ----

    protected sealed record State(ushort[] Height, byte[] Roads, byte[] Water, byte[] Biomes, byte[] Radiation, string[] Prefabs, string[] Spawns, string Settings);

    protected State Take() => new([.. _world.Height.Data], [.. _world.Roads!.Data], [.. _world.Water!.Data], [.. _world.Biomes!.Indices.Data], [.. _world.Radiation!.Data],
        [.. _world.Prefabs.Select(Describe)], [.. _world.Spawns.Select(Describe)], JsonSerializer.Serialize(_settings));

    protected static string Describe(PrefabInstance p) => $"{p.Name} {p.Position} {p.Rotation}";

    protected static string Describe(SpawnPoint s) => $"{s.X} {s.Y} {s.Z} {s.RotationY}";

    protected static void AssertSame(State expected, State now)
    {
        Assert.True(expected.Height.AsSpan().SequenceEqual(now.Height), "The heights differ.");
        Assert.True(expected.Roads.AsSpan().SequenceEqual(now.Roads), "The roads differ.");
        Assert.True(expected.Water.AsSpan().SequenceEqual(now.Water), "The water differs.");
        Assert.True(expected.Biomes.AsSpan().SequenceEqual(now.Biomes), "The biomes differ.");
        Assert.True(expected.Radiation.AsSpan().SequenceEqual(now.Radiation), "The radiation differs.");
        Assert.Equal(expected.Prefabs, now.Prefabs);
        Assert.Equal(expected.Spawns, now.Spawns);
        Assert.Equal(expected.Settings, now.Settings);
    }

    private protected string[] ItemsIn(KeptRegion region) => [.. _world.Prefabs.Where(p => region.Overlaps(PlacedGroupSites.Footprint(_world, p, _library))).Select(Describe).Order(),
        .. _world.Spawns.Where(s => region.Contains(_world, s)).Select(Describe).Order()];

    /// <summary>How many cells of the region differ in each layer, and the first item that came or went.</summary>
    private protected (int Height, int Roads, int Water, int Biomes, int Items) Changes(KeptRegion region, State before, string[] items)
    {
        int height = 0, roads = 0, water = 0, biomes = 0;
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                if (!region.Contains(x, z)) continue;
                int i = x + z * Size, b = x / Biome + z / Biome * (Size / Biome);
                if (before.Height[i] != _world.Height.Data[i]) height++;
                if (before.Roads[i] != _world.Roads!.Data[i]) roads++;
                if (before.Water[i] != _world.Water!.Data[i]) water++;
                if (before.Biomes[b] != _world.Biomes!.Indices.Data[b]) biomes++;
            }
        var now = ItemsIn(region);
        return (height, roads, water, biomes, items.Except(now).Count() + now.Except(items).Count());
    }

    /// <summary>
    /// The edit changes nothing in the areas, also after Undo and Redo and when it is cancelled partway. Without the areas it does change
    /// what <paramref name="pressure"/> looks at.
    /// </summary>
    protected void AssertKeepsOut(GridRect[] areas, Action<EditSession> edit, Func<(int Height, int Roads, int Water, int Biomes, int Items), bool> pressure)
    {
        Keep(areas);
        var region = Region();
        var before = Take();
        string[] items = ItemsIn(region);

        Keep();
        Run(edit);
        var free = Changes(region, before, items);
        Assert.True(pressure(free), $"Without the areas nothing was built there: {free}.");
        _undo.Undo();
        _undo.Undo();
        AssertSame(before, Take());

        Assert.False(_edits.Run(_world, "Test", s =>
        {
            edit(s);
            throw new OperationCanceledException();
        }));
        Assert.IsType<OperationCanceledException>(_error);
        AssertSame(before, Take());

        Run(edit);
        Assert.Equal((0, 0, 0, 0, 0), Changes(region, before, items));
        var after = Take();
        _undo.Undo();
        AssertSame(before, Take());
        _undo.Redo();
        AssertSame(after, Take());
    }

    /// <summary>Stops a stage as soon as it has got this far.</summary>
    protected sealed class StopAt(double share, CancellationTokenSource cancel) : IProgress<double>
    {
        public void Report(double value)
        {
            if (value >= share) cancel.Cancel();
        }
    }

    protected bool LeadsToHighway(float[] from)
    {
        var seen = new HashSet<(int X, int Z)> { ((int)from[0], (int)from[1]) };
        var open = new Stack<(int X, int Z)>(seen);
        while (open.TryPop(out var c))
        {
            if (_world.Roads![c.X, c.Z] == (byte)RoadType.Asphalt) return true;
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                    if (RoadPaint.IsRoad(_world.Roads[c.X + dx, c.Z + dz]) && seen.Add((c.X + dx, c.Z + dz))) open.Push((c.X + dx, c.Z + dz));
        }
        return false;
    }
}
