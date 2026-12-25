namespace MapEditor.Core.Messages;

/// <summary>
/// What a message box says: a heading, a short line, a coloured box for what is lost or what went wrong, and more text
/// below it. Name is the part of the line that the box shows in the accent colour, such as a world's name.
/// </summary>
public sealed record MessageBoxContent(string Heading, string LineStart = "", string Name = "", string LineEnd = "")
{
    /// <summary>The strong first line in the coloured box.</summary>
    public string BoxTitle { get; init; } = "";

    public string Box { get; init; } = "";
    public string Body { get; init; } = "";

    public string Line => LineStart + Name + LineEnd;

    /// <summary>All of it as plain text, in the order it shows.</summary>
    public string ToText() => string.Join("\n\n",
        new[] { Heading, Line, BoxTitle.Length > 0 && Box.Length > 0 ? $"{BoxTitle}\n{Box}" : BoxTitle + Box, Body }.Where(t => t.Length > 0));
}
