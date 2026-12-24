namespace MapEditor.Core.GameLink;

/// <summary>One pin in the Pins list of the Issues tab.</summary>
public sealed class PinRow(GameLinkPin pin)
{
    public GameLinkPin Pin { get; } = pin;
    public string Note => Pin.Note.Length == 0 ? "Pin" : Pin.Note;
    public string Coordinates => $"X {Pin.X:0.##}, Y {Pin.Y:0.##}, Z {Pin.Z:0.##}";
    public string Time => Pin.Time.ToLocalTime().ToString("g");

    /// <summary>What a screen reader says for the row.</summary>
    public string AccessibleName => $"{Note}, {Coordinates}";
}
