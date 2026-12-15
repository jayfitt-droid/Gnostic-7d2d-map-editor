using MapEditor.Core.Edit;
using MapEditor.Core.IO;

namespace MapEditor.Core.Tests;

public sealed class AutosaveStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mapeditor-autosave-").FullName;
    private string RecoveryFolder => Path.Combine(_dir, "autosave");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public async Task Autosave_finishing_after_a_save_cannot_leave_a_recovery_copy()
    {
        using var store = new AutosaveStore(RecoveryFolder);
        var world = TestWorlds.Blank(512, "Saved");
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var autosave = store.SaveAsync(async path =>
        {
            await finish.Task;
            ProjectStore.Save(world, path);
        });

        string savedPath = Path.Combine(_dir, "Saved" + ProjectStore.Extension);
        ProjectStore.Save(world, savedPath);
        store.Discard();
        finish.SetResult();

        Assert.False(await autosave);
        Assert.False(File.Exists(store.CopyPath));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(store.CopyPath)!, "autosave.*"));
        Assert.Equal("Saved", ProjectStore.Load(savedPath).Name);
    }

    [Fact]
    public async Task Autosave_finishing_after_close_cannot_leave_a_recovery_copy()
    {
        using var store = new AutosaveStore(RecoveryFolder);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var autosave = store.SaveAsync(async path =>
        {
            ProjectStore.Save(TestWorlds.Blank(512, "Closing"), path);
            await finish.Task;
        });

        Assert.False(File.Exists(store.CopyPath));
        store.Discard();
        store.Dispose();
        finish.SetResult();

        Assert.False(await autosave);
        Assert.False(File.Exists(store.CopyPath));
        Assert.False(Directory.Exists(Path.GetDirectoryName(store.CopyPath)));
    }

    [Fact]
    public async Task Replacing_a_world_clears_its_recovery_and_rejects_its_pending_write()
    {
        using var store = new AutosaveStore(RecoveryFolder);
        var oldWorld = TestWorlds.Blank(512, "Old");
        using var oldSnapshot = WorldSnapshot.Take(oldWorld);
        Assert.True(await store.SaveAsync(oldSnapshot, new()));

        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var oldWrite = store.SaveAsync(async path =>
        {
            await finish.Task;
            ProjectStore.Save(oldWorld, path);
        });

        store.Discard();
        Assert.False(File.Exists(store.CopyPath));

        using var newSnapshot = WorldSnapshot.Take(TestWorlds.Blank(512, "New"));
        Assert.True(await store.SaveAsync(newSnapshot, new()));
        finish.SetResult();

        Assert.False(await oldWrite);
        Assert.Equal(store.CopyPath, Assert.Single(Directory.GetFiles(Path.GetDirectoryName(store.CopyPath)!, "autosave.*")));
        Assert.Equal("New", ProjectStore.Load(store.CopyPath).Name);
    }

    [Fact]
    public async Task Autosaving_unsaved_work_leaves_one_recoverable_copy()
    {
        using var store = new AutosaveStore(RecoveryFolder);
        var world = TestWorlds.Blank(512, "Unsaved");
        using (var first = WorldSnapshot.Take(world))
            Assert.True(await store.SaveAsync(first, new()));

        world.Height[0, 0] = 1234;
        using var second = WorldSnapshot.Take(world);
        Assert.True(await store.SaveAsync(second, new()));

        using var other = new AutosaveStore(RecoveryFolder);
        using (var liveClaim = other.ClaimRecovery())
            Assert.Null(liveClaim);
        store.Dispose();

        using var recovery = other.ClaimRecovery();
        Assert.NotNull(recovery);
        Assert.Equal(store.CopyPath, recovery.File.FullName);
        Assert.Equal(1234, ProjectStore.Load(recovery.File.FullName).Height[0, 0]);
    }

    [Fact]
    public void Recovery_finds_the_newest_copy_including_the_legacy_name()
    {
        using var store = new AutosaveStore(RecoveryFolder);
        string legacy = Path.Combine(RecoveryFolder, "autosave" + ProjectStore.Extension);
        string other = Path.Combine(RecoveryFolder, "autosave-2" + ProjectStore.Extension);
        ProjectStore.Save(TestWorlds.Blank(512, "Legacy"), legacy);
        ProjectStore.Save(TestWorlds.Blank(512, "Other"), other);
        var now = DateTime.UtcNow;
        File.SetLastWriteTimeUtc(legacy, now.AddMinutes(-2));
        File.SetLastWriteTimeUtc(other, now.AddMinutes(-1));

        using (var recovery = store.ClaimRecovery())
            Assert.Equal(other, recovery?.File.FullName);
        File.SetLastWriteTimeUtc(legacy, now);
        using (var recovery = store.ClaimRecovery())
            Assert.Equal(legacy, recovery?.File.FullName);

        store.Discard();

        Assert.Equal(new[] { legacy, other }.Order(), Directory.GetFiles(RecoveryFolder).Order());
    }

    [Fact]
    public void Discard_keeps_a_saved_project_in_the_recovery_folder()
    {
        using var store = new AutosaveStore(RecoveryFolder);
        string saved = Path.Combine(RecoveryFolder, "autosave-notes" + ProjectStore.Extension);
        string recovery = Path.Combine(RecoveryFolder, "autosave" + ProjectStore.Extension);
        ProjectStore.Save(TestWorlds.Blank(512, "Saved"), saved);
        ProjectStore.Save(TestWorlds.Blank(512, "Recovery"), recovery);

        store.Discard();

        using var claimed = store.ClaimRecovery();
        Assert.NotNull(claimed);
        claimed.Discard();
        Assert.Equal(saved, Assert.Single(Directory.GetFiles(RecoveryFolder)));
        Assert.Equal("Saved", ProjectStore.Load(saved).Name);
    }

    [Fact]
    public void FindRecovery_ignores_a_newer_saved_project_in_the_recovery_folder()
    {
        using var store = new AutosaveStore(RecoveryFolder);
        string saved = Path.Combine(RecoveryFolder, "autosave-notes" + ProjectStore.Extension);
        string recovery = Path.Combine(RecoveryFolder, "autosave-2" + ProjectStore.Extension);
        ProjectStore.Save(TestWorlds.Blank(512, "Saved"), saved);
        ProjectStore.Save(TestWorlds.Blank(512, "Recovery"), recovery);
        var now = DateTime.UtcNow;
        File.SetLastWriteTimeUtc(saved, now);
        File.SetLastWriteTimeUtc(recovery, now.AddMinutes(-1));

        using (var claim = store.ClaimRecovery())
            Assert.Equal(recovery, claim?.File.FullName);
        File.Delete(recovery);
        Assert.Null(store.ClaimRecovery());
    }

    [Fact]
    public void FindRecovery_deletes_only_old_autosave_staging_files()
    {
        using var store = new AutosaveStore(RecoveryFolder);
        Directory.CreateDirectory(RecoveryFolder);
        var now = DateTime.UtcNow;
        string prefix = "autosave" + ProjectStore.Extension;
        string oldPending = $"{prefix}.{Guid.NewGuid():N}.pending";
        string newPending = $"{prefix}.{Guid.NewGuid():N}.pending";
        string[] abandoned = [oldPending, oldPending + ".tmp", prefix + ".tmp"];
        string[] unrelated = [prefix + ".notes.pending", $"project.7dmap.{Guid.NewGuid():N}.pending.tmp"];
        string[] recent = [newPending, newPending + ".tmp"];
        foreach (string name in abandoned.Concat(unrelated).Concat(recent))
        {
            string path = Path.Combine(RecoveryFolder, name);
            File.WriteAllText(path, "staged");
            File.SetLastWriteTimeUtc(path, recent.Contains(name) ? now : now.AddHours(-2));
        }

        Assert.Null(store.ClaimRecovery());

        Assert.Equal(unrelated.Concat(recent).Order(), Directory.GetFiles(RecoveryFolder).Select(Path.GetFileName).Order());
    }

    [Fact]
    public async Task Opening_a_recovery_copy_keeps_it_until_the_work_is_saved_or_discarded()
    {
        using var store = new AutosaveStore(RecoveryFolder);
        string legacy = Path.Combine(RecoveryFolder, "autosave" + ProjectStore.Extension);
        string recovered = Path.Combine(RecoveryFolder, "autosave-2" + ProjectStore.Extension);
        ProjectStore.Save(TestWorlds.Blank(512, "Legacy"), legacy);
        ProjectStore.Save(TestWorlds.Blank(512, "Recovered"), recovered);
        File.SetLastWriteTimeUtc(legacy, DateTime.UtcNow.AddMinutes(-5));

        using var claim = store.ClaimRecovery();
        Assert.NotNull(claim);
        string owned = claim.MoveTo(store);
        store.Discard(owned);
        Assert.True(File.Exists(owned));
        Assert.False(File.Exists(recovered));
        using var other = new AutosaveStore(RecoveryFolder);
        using (var next = other.ClaimRecovery())
            Assert.Equal(legacy, next?.File.FullName);

        using var snapshot = WorldSnapshot.Take(TestWorlds.Blank(512, "Edited"));
        Assert.True(await store.SaveAsync(snapshot, new()));
        Assert.Equal("Edited", ProjectStore.Load(owned).Name);

        store.Discard();
        Assert.False(File.Exists(owned));
        Assert.Equal(legacy, Assert.Single(Directory.GetFiles(RecoveryFolder)));
    }

    [Fact]
    public async Task Two_windows_never_replace_or_discard_each_others_copies()
    {
        using var first = new AutosaveStore(RecoveryFolder);
        using var second = new AutosaveStore(RecoveryFolder);
        using var snapshot = WorldSnapshot.Take(TestWorlds.Blank(512, "First"));
        using var otherSnapshot = WorldSnapshot.Take(TestWorlds.Blank(512, "Second"));
        Assert.True(await first.SaveAsync(snapshot, new()));
        Assert.True(await second.SaveAsync(otherSnapshot, new()));
        Assert.Equal("First", ProjectStore.Load(first.CopyPath).Name);
        Assert.Equal("Second", ProjectStore.Load(second.CopyPath).Name);

        second.Discard();
        second.Dispose();

        Assert.False(Directory.Exists(Path.GetDirectoryName(second.CopyPath)));
        Assert.Equal("First", ProjectStore.Load(first.CopyPath).Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Releasing_a_claim_leaves_the_copy_available_for_the_next_start(bool legacy)
    {
        using var first = new AutosaveStore(RecoveryFolder);
        using var second = new AutosaveStore(RecoveryFolder);
        string path;
        if (legacy)
        {
            path = Path.Combine(RecoveryFolder, "autosave.7dmap");
            ProjectStore.Save(TestWorlds.Blank(512, "Legacy"), path);
        }
        else
        {
            using var abandoned = new AutosaveStore(RecoveryFolder);
            using var snapshot = WorldSnapshot.Take(TestWorlds.Blank(512, "Abandoned"));
            Assert.True(await abandoned.SaveAsync(snapshot, new()));
            path = abandoned.CopyPath;
        }

        var before = File.GetLastWriteTimeUtc(path);
        using (var claim = first.ClaimRecovery())
        {
            Assert.Equal(path, claim?.File.FullName);
            using var concurrentClaim = second.ClaimRecovery();
            Assert.Null(concurrentClaim);
        }
        Assert.Equal(before, File.GetLastWriteTimeUtc(path));
        using var next = second.ClaimRecovery();
        Assert.Equal(path, next?.File.FullName);
    }

    [Fact]
    public async Task Discarding_the_newest_copy_leaves_other_recovery_copies()
    {
        using var old = new AutosaveStore(RecoveryFolder);
        using var latest = new AutosaveStore(RecoveryFolder);
        using var snapshot = WorldSnapshot.Take(TestWorlds.Blank(512, "Abandoned"));
        Assert.True(await old.SaveAsync(snapshot, new()));
        Assert.True(await latest.SaveAsync(snapshot, new()));
        File.SetLastWriteTimeUtc(old.CopyPath, DateTime.UtcNow.AddMinutes(-5));
        latest.Dispose();
        using var finder = new AutosaveStore(RecoveryFolder);
        using var newest = finder.ClaimRecovery();
        Assert.Equal(latest.CopyPath, newest?.File.FullName);
        old.Dispose();

        newest!.Discard();

        Assert.False(Directory.Exists(Path.GetDirectoryName(latest.CopyPath)));
        using var remaining = finder.ClaimRecovery();
        Assert.Equal(old.CopyPath, remaining?.File.FullName);
    }

    [Fact]
    public async Task Recovering_a_copy_from_a_window_folder_moves_it_and_removes_the_old_folder()
    {
        using var store = new AutosaveStore(RecoveryFolder);
        string oldFolder;
        using (var abandoned = new AutosaveStore(RecoveryFolder))
        {
            using var snapshot = WorldSnapshot.Take(TestWorlds.Blank(512, "Abandoned"));
            Assert.True(await abandoned.SaveAsync(snapshot, new()));
            oldFolder = Path.GetDirectoryName(abandoned.CopyPath)!;
            File.WriteAllText(abandoned.CopyPath + $".{Guid.NewGuid():N}.pending", "staged");
        }

        using var claim = store.ClaimRecovery();
        Assert.NotNull(claim);
        string owned = claim.MoveTo(store);

        Assert.Equal(store.CopyPath, owned);
        Assert.Equal("Abandoned", ProjectStore.Load(owned).Name);
        Assert.False(Directory.Exists(oldFolder));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_second_window_claims_the_next_copy_while_the_newest_is_claimed(bool legacy)
    {
        using var first = new AutosaveStore(RecoveryFolder);
        using var second = new AutosaveStore(RecoveryFolder);
        string older;
        using (var abandoned = new AutosaveStore(RecoveryFolder))
        {
            using var snapshot = WorldSnapshot.Take(TestWorlds.Blank(512, "Older"));
            Assert.True(await abandoned.SaveAsync(snapshot, new()));
            older = abandoned.CopyPath;
        }
        string newer;
        if (legacy)
        {
            newer = Path.Combine(RecoveryFolder, "autosave" + ProjectStore.Extension);
            ProjectStore.Save(TestWorlds.Blank(512, "Newer"), newer);
        }
        else
        {
            using var abandoned = new AutosaveStore(RecoveryFolder);
            using var snapshot = WorldSnapshot.Take(TestWorlds.Blank(512, "Newer"));
            Assert.True(await abandoned.SaveAsync(snapshot, new()));
            newer = abandoned.CopyPath;
        }
        var now = DateTime.UtcNow;
        File.SetLastWriteTimeUtc(older, now.AddMinutes(-5));
        File.SetLastWriteTimeUtc(newer, now);

        using var newest = first.ClaimRecovery();
        Assert.Equal(newer, newest?.File.FullName);
        using var next = second.ClaimRecovery();
        Assert.Equal(older, next?.File.FullName);
    }

    [Fact]
    public void Failed_recovery_load_leaves_the_copy_available()
    {
        using var finder = new AutosaveStore(RecoveryFolder);
        string path = Path.Combine(RecoveryFolder, "autosave.7dmap");
        File.WriteAllText(path, "Incomplete copy");

        using (var claim = finder.ClaimRecovery())
        {
            Assert.NotNull(claim);
            Assert.Throws<InvalidDataException>(() => ProjectStore.Load(claim.File.FullName));
        }

        using var next = finder.ClaimRecovery();
        Assert.Equal(path, next?.File.FullName);
    }

    [Fact]
    public void Recovery_scan_cleans_abandoned_staging_and_empty_folders_but_skips_live_folders()
    {
        using var finder = new AutosaveStore(RecoveryFolder);
        using var live = new AutosaveStore(RecoveryFolder);
        string free = Directory.CreateDirectory(Path.Combine(RecoveryFolder, Guid.NewGuid().ToString("N"))).FullName;
        string staged = live.CopyPath + $".{Guid.NewGuid():N}.pending.tmp";
        string abandoned = Path.Combine(free, Path.GetFileName(staged));
        foreach (string path in new[] { staged, abandoned })
        {
            File.WriteAllText(path, "staged");
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-2));
        }

        Assert.Null(finder.ClaimRecovery());
        Assert.False(Directory.Exists(free));
        Assert.True(File.Exists(staged));
        live.Discard();
        Assert.False(File.Exists(staged));
    }

    [Fact]
    public void The_recovery_folder_and_everything_in_it_are_recovery_paths()
    {
        using var store = new AutosaveStore(RecoveryFolder);
        Assert.True(store.IsRecoveryPath(RecoveryFolder));
        Assert.True(store.IsRecoveryPath(RecoveryFolder + Path.DirectorySeparatorChar));
        Assert.True(store.IsRecoveryPath(Path.Combine(RecoveryFolder.ToUpperInvariant(), "Mine" + ProjectStore.Extension)));
        Assert.True(store.IsRecoveryPath(Path.Combine(RecoveryFolder, "old", "Mine" + ProjectStore.Extension)));
        Assert.False(store.IsRecoveryPath(RecoveryFolder + "-old"));
        Assert.False(store.IsRecoveryPath(_dir));
        Assert.False(store.IsRecoveryPath(Path.Combine(_dir, "Mine" + ProjectStore.Extension)));
    }
}
