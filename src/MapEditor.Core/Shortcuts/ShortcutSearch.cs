using System.Text.RegularExpressions;

namespace MapEditor.Core.Shortcuts;

/// <summary>
/// Finds shortcuts by action or key. Every word must be part of the action or of a key's name; the keys of a word such as
/// "ctrl+s" must be in one combination. A word or key of one character is the exact name of a key. Only a query that finds
/// nothing in any category that way also takes one character as part of a text.
/// </summary>
public static partial class ShortcutSearch
{
    /// <summary>The groups with a match, each with only its matches. No category means all of them.</summary>
    public static IReadOnlyList<ShortcutGroup> Find(IReadOnlyList<ShortcutGroup> groups, string query, ShortcutCategory? category = null)
    {
        string[] words = SpacesAroundPlus().Replace(query.Trim(), "+")
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var found = Filter(groups, words, exactCharacters: true);
        if (found.Count == 0) found = Filter(groups, words, exactCharacters: false);
        return category is null ? found : found.Where(group => group.Category == category).ToArray();
    }

    private static IReadOnlyList<ShortcutGroup> Filter(IReadOnlyList<ShortcutGroup> groups, string[] words, bool exactCharacters) =>
        groups
            .Select(group => group with
            {
                Shortcuts = group.Shortcuts.Where(shortcut => words.All(word => Matches(shortcut, word, exactCharacters))).ToArray(),
            })
            .Where(group => group.Shortcuts.Count > 0)
            .ToArray();

    private static bool Matches(Shortcut shortcut, string word, bool exactCharacters)
    {
        if (!(exactCharacters && word.Length == 1) && shortcut.Action.Contains(word, StringComparison.OrdinalIgnoreCase))
            return true;

        // The empty names come from a combination that is still being typed ("ctrl+").
        var keys = Shortcut.SplitKeys(word).Where(key => key.Length > 0);
        return shortcut.Combinations.Any(combination => keys.All(key => combination.Any(name =>
            exactCharacters && key.Length == 1
                ? name.Equals(key, StringComparison.OrdinalIgnoreCase)
                : name.Contains(key, StringComparison.OrdinalIgnoreCase))));
    }

    // "ctrl + s" is one combination, but the "+" in "zoom +" is a key.
    [GeneratedRegex(@"(?<=\S)\s*\+\s*(?=\S)")]
    private static partial Regex SpacesAroundPlus();
}
