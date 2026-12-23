using CommunityToolkit.Mvvm.ComponentModel;
using MapEditor.App.Map;
using MapEditor.Core.Generate;

namespace MapEditor.App;

/// <summary>A row of the POI groups list in the town sites settings. <paramref name="group"/> is null when it isn't installed.</summary>
public sealed class GroupCountRow(PoiGroupRequest request, PoiGroupRow? group, bool scanned, string biomes) : ObservableObject
{
    public event EventHandler? Edited;

    internal PoiGroupRequest Request { get; private set; } = request;
    public PoiGroupRow? Group { get; } = group;
    public string Name => Request.Name;
    public string Mod => Request.Mod;
    public string Size => Group?.Size is { } size ? $"{size} m, {biomes}" : "";
    public string Warning => Group?.Missing ?? (scanned ? "Not installed" : "");
    public string? WarningDetail => Group is null
        ? "The saved group was renamed or removed, the mod is missing, or prefabs from mods are off in Settings. The count stays saved."
        : Group.MissingNames is { Length: > 0 } names ? names : null;

    public int Count
    {
        get => Request.Count;
        set
        {
            int count = Math.Clamp(value, 0, PoiGroupRequest.MaxCount);
            if (count != Request.Count)
            {
                Request = Request with { Count = count };
                Edited?.Invoke(this, EventArgs.Empty);
            }
            OnPropertyChanged();
        }
    }
}
