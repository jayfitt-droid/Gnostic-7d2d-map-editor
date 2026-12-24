using MapEditor.Core.GameData;
using MapEditor.Core.Model;

namespace MapEditor.Core.Tests;

public sealed class PlacedPrefabOrderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mapeditor-placed-sections-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Sections_come_in_list_order_with_not_installed_before_the_game()
    {
        var rows = Order(Library(), At("a_game"), At("b_missing"), At("z_local"), At("c_beta"), At("d_alpha"));

        Assert.Equal(["LocalPrefabs", "Alpha", "Beta", "Not in the game folder", "Game"], rows.Select(r => r.Section.Title));
        Assert.Equal(["z_local", "d_alpha", "c_beta", "b_missing", "a_game"], rows.Select(r => r.Name));
    }

    [Fact]
    public void Rows_in_a_section_sort_by_name_then_x_then_z_whatever_the_case()
    {
        var rows = Order(Library(), At("a_game", 5, 9), At("A_GAME", 5, 2), At("a_game", -3, 7), At("b_game", 0, 0));

        Assert.Equal([(-3, 7), (5, 2), (5, 9), (0, 0)],
            rows.Select(r => (r.Instance.Position.X, r.Instance.Position.Z)));
    }

    [Fact]
    public void Mods_whose_titles_differ_only_in_case_share_one_section()
    {
        var rows = Order(Library(), At("f_upper"), At("d_alpha"), At("e_alpha"), At("c_beta"));

        Assert.Equal(["d_alpha", "e_alpha", "f_upper", "c_beta"], rows.Select(r => r.Name));
        Assert.Equal(2, rows.Select(r => r.Section).Distinct().Count());
    }

    [Fact]
    public void A_name_in_another_case_finds_its_section()
    {
        var rows = Order(Library(), At("D_ALPHA"), At("Z_Local"), At("A_Game"));

        Assert.Equal([PrefabSources.Local, PrefabSources.Mods, PrefabSources.Game], rows.Select(r => r.Section.Source));
    }

    [Fact]
    public void A_prefab_that_is_not_installed_is_not_the_games()
    {
        var library = Library();

        Assert.Equal(PrefabSection.NotInstalled, library.PlacedSectionFor("b_missing"));
        Assert.Equal(PrefabSection.NotInstalled, PrefabLibrary.Empty.PlacedSectionFor("a_game"));
        Assert.Equal("Game", library.SectionFor("b_missing").Title);
        Assert.False(new PrefabSectionStates().IsExpanded(PrefabSection.NotInstalled));
    }

    private static List<PlacedPrefabRow> Order(PrefabLibrary library, params PrefabInstance[] placed) =>
        PlacedPrefabRow.InListOrder(placed.Select(p => new PlacedPrefabRow(p, library.Find(p.Name), null)), library);

    private static PrefabInstance At(string name, int x = 0, int z = 0) => new() { Name = name, Position = new Int3(x, 0, z) };

    private PrefabLibrary Library()
    {
        string game = Path.Combine(_root, "game"), profile = Path.Combine(_root, "profile");
        Write(Path.Combine(game, "Data", "Config", "biomes.xml"), "<biomes />");
        Write(Path.Combine(game, "Data", "Config", "rwgmixer.xml"), "<rwgmixer />");
        WritePrefabs(Path.Combine(game, "Data", "Prefabs"), "a_game", "b_game");
        WriteMod(game, "Mod1", "Beta", "c_beta");
        WriteMod(game, "Mod2", "Alpha", "d_alpha", "e_alpha");
        WriteMod(game, "Mod3", "ALPHA", "f_upper");
        WritePrefabs(Path.Combine(profile, "LocalPrefabs"), "z_local");
        return PrefabLibrary.Load(GameInstall.Open(game, profile));
    }

    private static void WriteMod(string game, string folder, string title, params string[] prefabs)
    {
        string mod = Path.Combine(game, "Mods", folder);
        Write(Path.Combine(mod, "ModInfo.xml"), $"<xml><Name value=\"{folder}\" /><DisplayName value=\"{title}\" /></xml>");
        WritePrefabs(Path.Combine(mod, "Prefabs"), prefabs);
    }

    private static void WritePrefabs(string folder, params string[] names)
    {
        foreach (string name in names)
        {
            Write(Path.Combine(folder, name + ".xml"), "<prefab><property name=\"PrefabSize\" value=\"30,20,30\" /></prefab>");
            Write(Path.Combine(folder, name + ".tts"), "");
        }
    }

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
