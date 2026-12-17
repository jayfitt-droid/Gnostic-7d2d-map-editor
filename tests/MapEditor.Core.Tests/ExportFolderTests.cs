using System.Security.AccessControl;
using System.Security.Principal;
using MapEditor.Core.IO;

namespace MapEditor.Core.Tests;

public sealed class ExportFolderTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("mapeditor-export-");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void MissingFolderIsEmptyOrMissing() =>
        Assert.Equal(ExportFolderState.EmptyOrMissing, ExportFolder.Check(Path.Combine(_folder.FullName, "missing")));

    [Fact]
    public void EmptyFolderIsEmptyOrMissing() =>
        Assert.Equal(ExportFolderState.EmptyOrMissing, ExportFolder.Check(_folder.FullName));

    [Fact]
    public void FileAtFolderPathIsEmptyOrMissing()
    {
        string path = Path.Combine(_folder.FullName, "existing.txt");
        File.WriteAllText(path, "");
        Assert.Equal(ExportFolderState.EmptyOrMissing, ExportFolder.Check(path));
    }

    [Fact]
    public void FolderWithHeightFileHasWorld()
    {
        File.WriteAllText(Path.Combine(_folder.FullName, "other.txt"), "");
        File.WriteAllText(Path.Combine(_folder.FullName, WorldFiles.Height), "");
        Assert.Equal(ExportFolderState.HasWorld, ExportFolder.Check(_folder.FullName));
    }

    [Fact]
    public void FolderWithOtherFileHasOtherFiles()
    {
        File.WriteAllText(Path.Combine(_folder.FullName, "other.txt"), "");
        Assert.Equal(ExportFolderState.HasOtherFiles, ExportFolder.Check(_folder.FullName));
    }

    [Fact]
    public void FolderThatDeniesListingCannotBeRead()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("This test uses Windows directory access rules.");
            return;
        }

        using var identity = WindowsIdentity.GetCurrent();
        var rule = new FileSystemAccessRule(identity.User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
        DirectorySecurity security = _folder.GetAccessControl();
        security.AddAccessRule(rule);
        try
        {
            _folder.SetAccessControl(security);
            Assert.Equal(ExportFolderState.CannotRead, ExportFolder.Check(_folder.FullName));
        }
        finally
        {
            security.RemoveAccessRuleSpecific(rule);
            _folder.SetAccessControl(security);
        }
    }
}
