using MapEditor.Core.GameData;
using MapEditor.Core.Model;

namespace MapEditor.Core.Tests;

/// <summary>Which prefab or trader stays selected after a game folder loads (#910).</summary>
public sealed class PrefabSelectionTests
{
    /// <summary>A new entry each time, as when a game folder is read again: its lists make it differ from an older one.</summary>
    private static PrefabInfo Read(string name) =>
        new(name, "POIs", new Int3(20, 10, 20), -1, 2, 1, new List<string> { "rural" }, null);

    [Theory]
    [InlineData("trader_jen")]
    [InlineData("Trader_Jen")]
    public void Selects_the_new_folders_own_entry_with_the_same_name(string previousName)
    {
        PrefabInfo[] choices = [Read("trader_bob"), Read("trader_jen"), Read("trader_rekt")];
        var previous = Read(previousName);
        Assert.DoesNotContain(previous, choices);

        Assert.Same(choices[1], PrefabLibrary.ChooseSelection(choices, previous));
    }

    [Fact]
    public void Selects_nothing_when_the_name_is_missing() =>
        Assert.Null(PrefabLibrary.ChooseSelection([Read("trader_bob")], Read("trader_jen")));

    [Fact]
    public void Selects_nothing_when_nothing_was_selected() =>
        Assert.Null(PrefabLibrary.ChooseSelection([Read("trader_bob")], null));

    /// <summary>A folder loads with all its prefabs first, then with only the sources that are turned on.</summary>
    [Fact]
    public void Keeps_the_selection_only_while_its_source_is_on()
    {
        var all = PrefabLibrary.Of([Read("house_01"), Read("trader_jen")]);
        var kept = PrefabLibrary.ChooseSelection(all.All, Read("house_01"));
        Assert.Same(all.Find("house_01"), kept);

        Assert.Same(kept, PrefabLibrary.ChooseSelection(all.ForGenerator(PrefabSources.Game).All, kept));
        Assert.Null(PrefabLibrary.ChooseSelection(all.ForGenerator(PrefabSources.Mods).All, kept));
    }
}
