using MapEditor.Core.IO;
using Xunit;

namespace MapEditor.Core.Tests;

public class ExportDialogTextTests
{
    [Fact]
    public void DestinationSeparatesTheWorldNameForEmphasis()
    {
        var message = ExportDialogText.Destination(Path.Combine("worlds", "islands8k"), ExportFolderState.HasWorld);

        Assert.Equal(ExportDialogText.DestinationKind.Warning, message.Kind);
        Assert.Equal("A world named ", message.BeforeName);
        Assert.Equal("islands8k", message.Name);
        Assert.Equal(" already exists here. Exporting will replace it.", message.AfterName);
    }

    [Theory]
    [InlineData(null, ExportFolderState.EmptyOrMissing, ExportDialogText.DestinationKind.Neutral,
        "Enter a name that can be used as a folder name, and a location.")]
    [InlineData("world", ExportFolderState.EmptyOrMissing, ExportDialogText.DestinationKind.Neutral, "Exports to world")]
    [InlineData("world", ExportFolderState.HasOtherFiles, ExportDialogText.DestinationKind.Warning,
        "'world' already has files in it. The world files will be added alongside them.")]
    [InlineData("world", ExportFolderState.CannotRead, ExportDialogText.DestinationKind.Error,
        "Cannot read the folder 'world'. Choose another location or name.")]
    public void DestinationKeepsEachFolderState(string? folder, ExportFolderState state,
        ExportDialogText.DestinationKind kind, string text)
    {
        var message = ExportDialogText.Destination(folder, state);

        Assert.Equal(kind, message.Kind);
        Assert.Equal(text, message.BeforeName);
        Assert.Null(message.Name);
    }

    [Fact]
    public void NewPlaytestExplainsWhatHappensToAnExistingSave()
    {
        Assert.Equal("Gnostic backs up \u201cislands8k Playtest\u201d and deletes the old save. " +
            "The game creates a new save with the same name from the exported world. Your player starts fresh.",
            ExportDialogText.NewPlaytestNote("islands8k Playtest", saveExists: true));
        Assert.Equal("The game creates \u201cislands8k Playtest\u201d from the exported world.",
            ExportDialogText.NewPlaytestNote("islands8k Playtest", saveExists: false));
    }

    [Theory]
    [InlineData(0, 1, "0 errors", "1 warning")]
    [InlineData(1, 2, "1 error", "2 warnings")]
    public void ValidationCountsUseSingularOnlyForOne(int errors, int warnings, string errorText, string warningText) =>
        Assert.Equal((errorText, warningText), ExportDialogText.ValidationCounts(errors, warnings));
}
