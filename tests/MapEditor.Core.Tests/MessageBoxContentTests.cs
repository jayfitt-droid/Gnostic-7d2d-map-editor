using MapEditor.Core.Messages;

namespace MapEditor.Core.Tests;

public sealed class MessageBoxContentTests
{
    [Fact]
    public void TextHasEveryPartInTheOrderItShows()
    {
        var content = new MessageBoxContent("Couldn't save", "There was a problem with ", "My_World", ".")
        {
            BoxTitle = "The disk is full.",
            Box = "0 bytes free",
            Body = "Details are in the log.",
        };
        Assert.Equal("There was a problem with My_World.", content.Line);
        Assert.Equal("Couldn't save\n\nThere was a problem with My_World.\n\nThe disk is full.\n0 bytes free\n\nDetails are in the log.",
            content.ToText());
    }

    [Fact]
    public void TextLeavesOutEmptyParts()
    {
        Assert.Equal("Stop?", new MessageBoxContent("Stop?").ToText());
        Assert.Equal("Stop?\n\nThe box", new MessageBoxContent("Stop?") { Box = "The box" }.ToText());
        Assert.Equal("Stop?\n\nThe title", new MessageBoxContent("Stop?") { BoxTitle = "The title" }.ToText());
    }

    [Fact]
    public void UpdateQuestionNamesBothVersionsAndTheRestart()
    {
        var question = UpdateQuestion.Build("2.10.0", "2.9.0");
        Assert.Equal("2.10.0", question.Name);
        Assert.Equal("Version 2.10.0 is available (you have 2.9.0).", question.Line);
        Assert.Contains("restarts", question.Body);
    }
}
