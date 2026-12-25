using System.Windows.Media;

namespace MapEditor.App;

/// <summary>
/// Line icons on a 24 x 24 grid, drawn as stroked paths so they scale with display DPI and take the theme's text
/// colour. Used by the ribbon, the quick-access bar and the status bar.
/// </summary>
public static class Icons
{
    public static Geometry PanelLeft { get; } = Make("M3,4 H21 V20 H3 Z M9,4 V20");
    public static Geometry PanelRight { get; } = Make("M3,4 H21 V20 H3 Z M15,4 V20");
    public static Geometry LayoutOptions { get; } = Make("M3,4 H21 V20 H3 Z M3,10 H21 M10,10 V20");
    public static Geometry IssueError { get; } = Make("M12,3 A9,9 0 1 0 12,21 A9,9 0 1 0 12,3 Z M9,9 L15,15 M15,9 L9,15");
    public static Geometry ActivityPlaced { get; } = Make("M8,6 H21 M8,12 H21 M8,18 H21 M3,6 H4 M3,12 H4 M3,18 H4");
    public static Geometry ActivityIssues { get; } = Make("M12,3 L22,21 H2 Z M12,10 V15 M12,18 V18.5");
    public static Geometry GameLink { get; } = Make("M9,3 V8 M15,3 V8 M6,8 H18 M8,8 V12 A4,4 0 0 0 16,12 V8 M12,16 V21");
    public static Geometry ActivityWorld { get; } = Make("M12,3 A9,9 0 1 0 12,21 A9,9 0 1 0 12,3 Z M3,12 H21 M12,3 C15,6 15,18 12,21 M12,3 C9,6 9,18 12,21");
    public static Geometry ActivityHistory { get; } = Make("M3,12 A9,9 0 1 1 6,19 M3,5 V12 H10 M12,7 V12 L16,14");
    public static Geometry Messages { get; } = Make("M3,4 H21 V16 H10 L5,20 V16 H3 Z M7,8 H17 M7,12 H13");
    public static Geometry Copy { get; } = Make("M7,16 H5 Q3,16 3,14 V5 Q3,3 5,3 H13 Q15,3 15,5 V6 M10,8 H19 Q21,8 21,10 V19 Q21,21 19,21 H10 Q8,21 8,19 V10 Q8,8 10,8 Z");
    public static Geometry Broom { get; } = Make("M21,3 L13,11 M9,10 Q11,8 13,10 L16,13 Q17,14 15,16 L10,21 Q6,21 3,18 Z M7,14 L13,19 M14,21 H22");
    public static Geometry Pan { get; } = Make("M12,2 V22 M2,12 H22 M9,5 L12,2 L15,5 M9,19 L12,22 L15,19 M5,9 L2,12 L5,15 M19,9 L22,12 L19,15");
    public static Geometry Raise { get; } = Make("M2,21 L9,10 L13,15 L16,12 L22,21 Z M18,9 V2 M15,5 L18,2 L21,5");
    public static Geometry Lower { get; } = Make("M2,10 L9,21 L13,16 L16,19 L22,10 M18,2 V9 M15,6 L18,9 L21,6");
    public static Geometry Flatten { get; } = Make("M2,18 H22 M6,4 V12 M3,9 L6,12 L9,9 M18,4 V12 M15,9 L18,12 L21,9");
    public static Geometry Smooth { get; } = Make("M2,15 C6,8 10,8 12,12 C14,16 18,16 22,9 M2,20 H22");
    public static Geometry Roughen { get; } = Make("M2,15 L5,8 L7,13 L10,5 L12,14 L15,7 L17,12 L19,6 L22,14 M2,20 H22");
    public static Geometry Erode { get; } = Make("M2,20 L8,10 L11,13 L15,6 L22,20 M15,6 L15,12 L18,15 L18,20 M8,10 L8,15 L6,18 V20");
    public static Geometry MountainRange { get; } = Make("M2,20 L8,10 L11,14 L16,5 L22,20 Z M13,10 L16,12 L18,10 M6,13 L8,15 L10,13");
    public static Geometry Hills { get; } = Make("M2,18 C6,18 6,9 11,9 C15,9 15,16 22,18 Z");
    // The Generate view's terrain mix: wide pictures of each kind of ground (#686).
    public static Geometry TerrainPlains { get; } = Make("M1,15 C7,9 13,13 19,10 C25,7 30,11 35,8 V15 Z");
    public static Geometry TerrainHills { get; } = Make("M1,15 C4,7 13,6 19,15 M13,9 C17,3 26,3 30,10 C32,13 34,14 35,15 M1,15 H35");
    public static Geometry TerrainMountains { get; } = Make("M1,15 L10,5 L15,10 L22,1 L35,15 Z M19,4.5 L21,6.5 L22.5,5 L24,6.5 L25.2,5.2");
    public static Geometry Highland { get; } = Make("M2,18 L7,8 H16 L22,18 Z");
    public static Geometry GentleSlope { get; } = Make("M2,16 C10,16 12,7 22,7 M2,19 H22");
    public static Geometry SteepSlope { get; } = Make("M2,16 H7 L16,6 H22 M2,19 H22");
    public static Geometry RockSteps { get; } = Make("M2,16 H8 V12 H13 V8 H18 V5 H22 M2,19 H22");
    public static Geometry MixedSlopes { get; } = Make("M2,16 C7,16 7,10 12,10 H16 L20,5 H22 M2,19 H22");
    public static Geometry Hash { get; } = Make("M9,3 L6,21 M18,3 L15,21 M4,9 H21 M3,15 H20");
    public static Geometry Dice { get; } = Make("M6,3 H18 Q21,3 21,6 V18 Q21,21 18,21 H6 Q3,21 3,18 V6 Q3,3 6,3 Z M7,7 H7.2 M17,7 H17.2 M12,12 H12.2 M7,17 H7.2 M17,17 H17.2");
    public static Geometry Stamp { get; } = Make("M9,2 H15 V8 H9 Z M12,8 V12 M4,12 H20 V17 H4 Z M3,21 H21");
    public static Geometry Biome { get; } = Make("M12,2 L5,12 H8.5 L4,18 H20 L15.5,12 H19 Z M12,18 V22");
    public static Geometry Radiation { get; } = Make("M12,12 m-2,0 a2,2 0 1,0 4,0 a2,2 0 1,0 -4,0 M12,2 a10,10 0 1,0 0.01,0 Z M12,10 L9,4.5 M13.7,13 L19.7,13 M10.3,13 L5,16.5");
    public static Geometry Water { get; } = Make("M12,2 C12,2 5,10.5 5,15 A7,7 0 0,0 19,15 C19,10.5 12,2 12,2 Z M8.5,15.5 A3.5,3.5 0 0,0 12,19");
    public static Geometry Road { get; } = Make("M8,2 L3,22 M16,2 L21,22 M12,3 V6 M12,10 V13 M12,17 V21");
    public static Geometry Bridge { get; } = Make("M2,9 H22 M2,9 V19 M22,9 V19 M2,14 C7,6 17,6 22,14 M7,9 V13 M12,9 V11 M17,9 V13 M2,19 H22");
    public static Geometry Prefab { get; } = Make("M2,11 L12,3 L22,11 M5,9 V21 H19 V9 M10,21 V15 H14 V21");
    public static Geometry Town { get; } = Make("M2,21 H22 M4,21 V10 H10 V21 M10,21 V4 H19 V21 M6,13 H8 M6,17 H8 M13,8 H16 M13,12 H16 M13,16 H16");
    public static Geometry Trader { get; } = Make("M3,3 H21 L22,9 H2 Z M2,9 C2,11.5 7,11.5 7,9 C7,11.5 12,11.5 12,9 C12,11.5 17,11.5 17,9 C17,11.5 22,11.5 22,9 M4,11 V21 H20 V11 M9,21 V15 H15 V21");
    public static Geometry Spawn { get; } = Make("M12,2 a3.5,3.5 0 1,0 0.01,0 Z M5,22 V18 C5,13 19,13 19,18 V22");
    public static Geometry Locate { get; } = Make("M12,5 A7,7 0 1 0 12,19 A7,7 0 1 0 12,5 Z M12,2 V8 M12,16 V22 M2,12 H8 M16,12 H22 M11.5,12 H12.5");
    public static Geometry Trail { get; } = Make("M3,20 H4 M8,20 H9 M12,17 V16 M12,12 V11 M15,8 H16 M20,8 L21,7 M21,3 V2");
    public static Geometry Save { get; } = Make("M3,3 H17 L21,7 V21 H3 Z M7,3 V9 H16 V3 M7,21 V14 H17 V21");
    public static Geometry Undo { get; } = Make("M8,4 L3,9 L8,14 M3,9 H15 A6,6 0 0,1 15,21 H9");
    public static Geometry Redo { get; } = Make("M16,4 L21,9 L16,14 M21,9 H9 A6,6 0 0,0 9,21 H15");
    public static Geometry Map { get; } = Make("M3,5 L9,3 15,6 21,4 V19 L15,21 9,18 3,20 Z M9,3 V18 M15,6 V21");
    public static Geometry Layers { get; } = Make("M12,3 L22,8 L12,13 L2,8 Z M2,12 L12,17 L22,12 M2,16 L12,21 L22,16");
    public static Geometry Archive { get; } = Make("M2,3 H22 V8 H2 Z M4,8 V21 H20 V8 M9,12 H15");
    public static Geometry Validate { get; } = Make("M12,2 L20,5 V11 C20,16 16,20 12,22 C8,20 4,16 4,11 V5 Z M8,12 L11,15 L16,9");
    public static Geometry Export { get; } = Make("M12,3 V15 M7,8 L12,3 L17,8 M4,13 V21 H20 V13");
    public static Geometry Download { get; } = Make("M12,3 V15 M7,10 L12,15 L17,10 M4,14 V21 H20 V14");
    public static Geometry Home { get; } = Make("M2,11 L12,3 L22,11 M5,9 V21 H10 V14 H14 V21 H19 V9");
    public static Geometry Trees { get; } = Make(
        "M9,2 L3,10 H6 L2,17 H16 L12,10 H15 Z M9,17 V22 M15,5 L17,3 L21,10 H19 L23,17 H19 M19,17 V22");
    public static Geometry TilesCheck { get; } = Make(
        "M3,3 H10 V10 H3 Z M14,3 H21 V10 H14 Z M3,14 H10 V21 H3 Z M13,17 L16,21 L22,14");
    public static Geometry PlayFromStart { get; } = Make("M3,4 V20 M9,4 L22,12 L9,20 Z");
    public static Geometry Lock { get; } = Make("M5,10 H19 V22 H5 Z M8,10 V6 A4,4 0 0 1 16,6 V10 M12,14 V18");
    public static Geometry Package { get; } = Make("M3,8 L12,3 L21,8 V17 L12,22 L3,17 Z M3,8 L12,13 L21,8 M12,13 V22");
    public static Geometry Fit { get; } = Make("M3,8 V3 H8 M16,3 H21 V8 M21,16 V21 H16 M8,21 H3 V16 M8,8 H16 V16 H8 Z");
    public static Geometry Snap { get; } = Make("M3,8 V3 H8 M16,3 H21 V8 M21,16 V21 H16 M8,21 H3 V16 M12,8 V16 M8,12 H16");
    public static Geometry Eye { get; } = Make("M2,12 C6,3.5 18,3.5 22,12 C18,20.5 6,20.5 2,12 Z M15,12 A3,3 0 1 1 9,12 A3,3 0 1 1 15,12");
    public static Geometry Cursor { get; } = Make("M5,3 L5,19 L9,15 L12,21 L14.5,20 L11.5,14 L17,14 Z");
    public static Geometry Rectangle { get; } = Make("M3,5 H21 V19 H3 Z");
    public static Geometry Outline { get; } = Make("M4,14 C2,10 7,8 9,5 C12,1 14,6 17,6 C22,6 23,13 19,15 C16,17 16,21 12,20 C9,19 10,16 4,14 Z");
    public static Geometry Circle { get; } = Make("M4,12 A8,8 0 1 0 20,12 A8,8 0 1 0 4,12 Z");
    public static Geometry Square { get; } = Make("M5,5 H19 V19 H5 Z");
    public static Geometry LinearSlope { get; } = Make("M2,16 H5 L19,7 H22 M2,19 H22");
    public static Geometry Brush { get; } = Make("M9,13 L17,3 A2.2,2.2 0 0 1 21,6 L12,16 M9,13 C5,12 4,15 4,17 C4,19 3,20 2,21 C9,22 13,19 12,16 Z");
    public static Geometry Erase { get; } = Make("M3,13 L13,3 A2,2 0 0 1 16,3 L21,8 A2,2 0 0 1 21,11 L12,20 H8 L3,15 Z M8,8 L17,15 M12,20 H22");
    public static Geometry Picture { get; } = Make("M3,4 H21 V20 H3 Z M3,17 L8,12 L12,16 L17,10 L21,14 M8,8 H10");
    public static Geometry Trash { get; } = Make("M3,6 H21 M9,6 V3 H15 V6 M5,6 L6,21 H18 L19,6 M10,10 V17 M14,10 V17");
    public static Geometry MultiSelect { get; } = Make("M3,7 V3 H7 M10,3 H14 M17,3 H21 V7 M21,10 V13 M3,10 V14 M3,17 V21 H7 M10,21 H12 M10,8 V17 L13,15 L16,21 L18,20 L15,14 H20 Z");
    public static Geometry CameraPath { get; } = Make("M2,17 L2,8 L14,8 L14,17 Z M14,11 L21,7 L21,18 L14,14 M3,21 C8,23 14,20 19,21");
    public static Geometry Ruler { get; } = Make("M2,16 L16,2 L22,8 L8,22 Z M6,12 L9,15 M9,9 L11,11 M12,6 L15,9");
    public static Geometry Selection { get; } = Make("M3,3 H7 M10,3 H14 M17,3 H21 V7 M21,10 V14 M21,17 V21 H17 M14,21 H10 M7,21 H3 V17 M3,14 V10 M3,7 V3");
    public static Geometry WorldSize { get; } = Make("M3,3 H21 V21 H3 Z M3,9 H21 M9,3 V21");
    public static Geometry Panel { get; } = Make("M3,3 H21 V21 H3 Z M15,3 V21");
    public static Geometry ZoomIn { get; } = Make("M10,3 a7,7 0 1,0 0.01,0 Z M15,15 L21,21 M7,10 H13 M10,7 V13");
    public static Geometry ZoomOut { get; } = Make("M10,3 a7,7 0 1,0 0.01,0 Z M15,15 L21,21 M7,10 H13");
    public static Geometry ChevronDown { get; } = Make("M5,9 L12,16 L19,9");
    public static Geometry ChevronUp { get; } = Make("M5,16 L12,9 L19,16");
    // A mouse, and its right button to fill in.
    public static Geometry Mouse { get; } = Make("M12,1 A7.5,7.5 0 0 1 19.5,8.5 V15.5 A7.5,7.5 0 0 1 4.5,15.5 V8.5 A7.5,7.5 0 0 1 12,1 Z M12,1 V11 M4.5,11 H19.5");
    public static Geometry MouseRightButton { get; } = Make("M12,1 A7.5,7.5 0 0 1 19.5,8.5 V11 H12 Z");
    public static Geometry Size { get; } = Make("M4,20 L20,4 M4,14 L14,4 M10,20 L20,10");
    public static Geometry Generate { get; } = Make("M3,21 L15,9 M13,7 L17,11 M8,3 V7 M6,5 H10 M18,13 V17 M16,15 H20 M19,3 V6 M17.5,4.5 H20.5");
    public static Geometry Sparkle { get; } = Make("M12,2 L14.5,9.5 22,12 14.5,14.5 12,22 9.5,14.5 2,12 9.5,9.5 Z");

    public static Geometry Resize { get; } = Make("M4,9 V4 H9 M15,4 H20 V9 M20,15 V20 H15 M9,20 H4 V15 M4,20 L20,4");
    public static Geometry Waves { get; } = Make("M2,6 Q4.5,3 7,6 T12,6 T17,6 T22,6 M2,12 Q4.5,9 7,12 T12,12 T17,12 T22,12 M2,18 Q4.5,15 7,18 T12,18 T17,18 T22,18");
    public static Geometry PoiPin { get; } = Make("M12,22 C9,19 4,14 4,10 A8,8 0 0 1 20,10 C20,14 15,19 12,22 Z M15,10 A3,3 0 1 1 9,10 A3,3 0 1 1 15,10");
    public static Geometry StreetTiles { get; } = Make("M3,3 H10 V10 H3 Z M14,3 H21 V10 H14 Z M3,14 H10 V21 H3 Z M14,14 H21 V21 H14 Z");
    public static Geometry Flag { get; } = Make("M4,22 V4 C10,0 14,8 20,4 V15 C14,19 10,11 4,15");
    public static Geometry GravelRoad { get; } = Make("M8,2 L3,22 M16,2 L21,22 M12,5 V5.3 M14,10 V10.3 M10,12 V12.3 M12,17 V17.3 M15,19 V19.3");
    public static Geometry Files { get; } = Make("M7,3 H14 L19,8 V18 H7 Z M14,3 V8 H19 M3,7 V22 H16");
    public static Geometry Search { get; } = Make("M10,3 A7,7 0 1 0 10,17 A7,7 0 1 0 10,3 Z M15,15 L21,21");
    public static Geometry Sliders { get; } = Make("M3,6 H7 M11,6 H21 M7,6 A2,2 0 1 0 11,6 A2,2 0 1 0 7,6 M3,12 H14 M18,12 H21 M14,12 A2,2 0 1 0 18,12 A2,2 0 1 0 14,12 M3,18 H7 M11,18 H21 M7,18 A2,2 0 1 0 11,18 A2,2 0 1 0 7,18");
    public static Geometry Gamepad { get; } = Make("M7,6 H17 Q20,6 21,10 L22,16 Q23,21 19,19 L16,16 H8 L5,19 Q1,21 2,16 L3,10 Q4,6 7,6 Z M5.5,11 H10.5 M8,8.5 V13.5 M16,10 H16.2 M18.5,12.5 H18.7");
    public static Geometry Palette { get; } = Make("M12,21 C6,21 3,17 3,12 A9,9 0 0 1 21,11 C21,14 17,15 15,15 H13 Q10,15 11,17 Q14,21 12,21 Z M7,11 H7.2 M10,7 H10.2 M15,7 H15.2 M17,11 H17.2");
    public static Geometry Refresh { get; } = Make("M21,4 V10 H15 M21,10 A9,9 0 0 0 4,8 M3,20 V14 H9 M3,14 A9,9 0 0 0 20,16");
    public static Geometry Puzzle { get; } = Make("M4,5 H9 A3,3 0 1 1 15,5 H20 V10 A2.5,2.5 0 1 0 20,15 V20 H15 A3,3 0 1 0 9,20 H4 V15 A2.5,2.5 0 1 1 4,10 Z");
    public static Geometry Info { get; } = Make("M21,12 A9,9 0 1 1 3,12 A9,9 0 1 1 21,12 M12,11 V16 M12,8 V8.2");
    public static Geometry Monitor { get; } = Make("M3,4 H21 V16 H3 Z M12,16 V20 M8,20 H16");
    public static Geometry Sun { get; } = Make("M17,12 A5,5 0 1 1 7,12 A5,5 0 1 1 17,12 M12,2 V4 M12,20 V22 M2,12 H4 M20,12 H22 M5,5 L6.5,6.5 M17.5,17.5 L19,19 M5,19 L6.5,17.5 M17.5,6.5 L19,5");
    public static Geometry Moon { get; } = Make("M21,14 A9,9 0 1 1 10,3 A8,8 0 0 0 21,14 Z");
    public static Geometry Check { get; } = Make("M5,12 L10,17 L19,7");
    public static Geometry Plus { get; } = Make("M12,3 V21 M3,12 H21");
    public static Geometry TracePicture { get; } = Make("M3,8 V3 H8 M16,3 H21 V8 M21,16 V21 H16 M8,21 H3 V16 M6,16 L11,8 L14,12 L16,10 L18,16 Z");
    public static Geometry Close { get; } = Make("M5,5 L19,19 M19,5 L5,19");
    public static Geometry Folder { get; } = Make("M2,7 Q2,5 4,5 H9 L12,8 H20 Q22,8 22,10 V18 Q22,20 20,20 H4 Q2,20 2,18 Z M2,11 H22");
    public static Geometry CheckCircle { get; } = Make("M21,12 A9,9 0 1 1 3,12 A9,9 0 1 1 21,12 M8,12 L11,15 L16,9");
    public static Geometry ChevronRight { get; } = Make("M9,5 L16,12 L9,19");
    public static Geometry TurnLeft { get; } = Make("M4,7 A9,9 0 1 1 3,13 M4,2 V7 H9");
    public static Geometry TurnRight { get; } = Make("M20,7 A9,9 0 1 0 21,13 M20,2 V7 H15");
    public static Geometry ArrowUp { get; } = Make("M12,20 V4 M4,12 L12,4 L20,12");
    public static Geometry ArrowDown { get; } = Make("M12,4 V20 M4,12 L12,20 L20,12");
    public static Geometry Swap { get; } = Make("M3,8 H21 M17,4 L21,8 M21,16 H3 M7,20 L3,16");
    public static Geometry Star { get; } = Make("M12,3 L14.8,8.7 L21,9.6 L16.5,14 L17.6,20.2 L12,17.2 L6.4,20.2 L7.5,14 L3,9.6 L9.2,8.7 Z");
    public static Geometry Tag { get; } = Make("M3,3 H12 L21,12 L12,21 L3,12 Z M7.5,7.5 H7.7");
    public static Geometry OpenExternal { get; } = Make("M13,4 H6 Q4,4 4,6 V18 Q4,20 6,20 H18 Q20,20 20,18 V11 M10,14 L21,3 M15,3 H21 V9");
    // As wide as it is high, so it turns around its middle.
    public static Geometry Facing { get; } = Make("M12,3 L21,21 L12,16.5 L3,21 Z");

    private static Geometry Make(string data)
    {
        var g = Geometry.Parse(data);
        g.Freeze();
        return g;
    }
}
