using MapEditor.Core.GameData;

namespace MapEditor.Core.Tests;

public sealed class PrefabSectionStatesTests
{
    private static readonly PrefabSection Game = new(PrefabSources.Game, "Game");
    private static readonly PrefabSection Local = new(PrefabSources.Local, "LocalPrefabs");
    private static readonly PrefabSection Mod = new(PrefabSources.Mods, "Example Mod");

    [Fact]
    public void Only_game_starts_open_even_with_spaces_in_the_search_box()
    {
        var states = new PrefabSectionStates();
        states.SetSearch("   ");

        Assert.True(states.IsExpanded(Game));
        Assert.False(states.IsExpanded(Local));
        Assert.False(states.IsExpanded(Mod));
    }

    [Fact]
    public void Search_opens_sections_and_clearing_restores_session_choices()
    {
        var states = new PrefabSectionStates();
        states.SetExpanded(Game, false);
        states.SetExpanded(Mod, true);

        states.SetSearch("house");
        Assert.True(states.IsExpanded(Game));
        Assert.True(states.IsExpanded(Local));
        Assert.True(states.IsExpanded(Mod));
        states.SetExpanded(Mod, false);

        states.SetSearch("   ");
        Assert.False(states.IsExpanded(Game));
        Assert.False(states.IsExpanded(Local));
        Assert.True(states.IsExpanded(Mod));
    }

    [Fact]
    public void Closed_sections_reopen_when_the_search_words_change()
    {
        var states = new PrefabSectionStates();
        states.SetSearch("old house");
        states.SetExpanded(Mod, false);
        Assert.False(states.IsExpanded(Mod with { Title = "EXAMPLE MOD" }));

        states.SetSearch(" old  house ");
        Assert.Equal(["old", "house"], states.SearchWords);
        Assert.False(states.IsExpanded(Mod));

        states.SetSearch("old store");
        Assert.True(states.IsExpanded(Mod));
        states.SetExpanded(Mod, false);
        states.SetExpanded(Mod, true);
        Assert.True(states.IsExpanded(Mod));
    }

    [Fact]
    public void A_mod_first_seen_in_a_search_uses_its_default_after_clearing()
    {
        var states = new PrefabSectionStates();
        states.SetSearch("house");
        Assert.True(states.IsExpanded(Mod));

        states.SetSearch("");
        Assert.False(states.IsExpanded(Mod));
    }
}
