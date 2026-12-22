using System.Text;

namespace MapEditor.Core.IO;

public static class BundlePickerText
{
    public static string SelectionCount(int selected, int total) => $"{selected} of {total} selected";

    public static string PrefabSummary(int selected, BundlePlan plan)
    {
        if (selected == 0) return "Pick one or more maps.";

        var text = new StringBuilder();
        text.Append($"{plan.Prefabs.Count} prefab{(plan.Prefabs.Count == 1 ? "" : "s")} from LocalPrefabs will be included ({plan.VanillaCount} of the game's own are left out).");
        if (plan.Prefabs.Count > 0) text.Append('\n').Append(string.Join(", ", plan.Prefabs.Select(p => p.Name)));
        if (plan.LeftOut.Count > 0)
        {
            text.Append("\n\nLeft out, because they aren't from LocalPrefabs.");
            if (plan.LeftOut.Any(group => group.Mod is not null))
                text.Append(" Players must install the listed mods.");
            foreach (var group in plan.LeftOut)
                text.Append('\n').Append(group.Label).Append(": ").Append(string.Join(", ", group.Prefabs));
        }
        if (plan.Missing.Count > 0)
            text.Append($"\n\nNot found anywhere, so not included ({plan.Missing.Count}): ").Append(string.Join(", ", plan.Missing));
        return text.ToString();
    }
}
