namespace MapEditor.Core.Layout;

/// <summary>How high the sections that fold open at the top of the Generate panel can be (DIPs), so the stage settings keep their room.</summary>
public static class GeneratePanelHeight
{
    /// <summary>For the stages, and the settings and buttons of the open one.</summary>
    private const double StageRoom = 388;

    /// <summary>The text and the buttons of the Keep areas section, above its list.</summary>
    private const double KeepAreaButtons = 80;

    /// <summary>The list shows two rows at least, or one in a low panel, and about four at most.</summary>
    private const double KeepAreaListMin = 64, KeepAreaListLow = 32, KeepAreaListMax = 128;
    private const double LowPanel = 480;
    public const double WorldSettingsMin = 48, WorldSettingsMax = 248;

    /// <param name="panel">The height of the whole panel.</param>
    public static (double WorldSettings, double KeepAreaList) Largest(double panel, bool worldSettingsOpen, bool keepAreasOpen, bool hasKeepAreas)
    {
        double room = panel - StageRoom;
        // Both open share the room.
        double list = Math.Clamp((worldSettingsOpen ? room / 2 : room) - KeepAreaButtons,
            panel < LowPanel ? KeepAreaListLow : KeepAreaListMin, KeepAreaListMax);
        double keepAreas = !keepAreasOpen ? 0 : KeepAreaButtons + (hasKeepAreas ? list : 0);
        return (Math.Clamp(room - keepAreas, WorldSettingsMin, WorldSettingsMax), list);
    }
}
