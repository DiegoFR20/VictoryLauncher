using System.IO;
using VictoryLauncher.Desktop.ViewModels;
using VictoryLauncher.Infrastructure.Services;

namespace VictoryLauncher.IntegrationTests;

public partial class LauncherTests
{
    private static IOException DiskFull() => new("Simulated disk full", unchecked((int)0x80070070));

    [Fact]
    public async Task InterruptedRestoreReportsDamageAndPreservesPreviousTreeForRetry()
    {
        var baseline = FakeInstallation();
        var backup = await Saves.BackupAsync(Settings, "Before restore");
        var live = Saves.SavePath(Settings);
        var previous = $"{live}.previous-{backup.Id:N}";
        Directory.Move(live, previous);
        Directory.CreateDirectory($"{live}.staging-{backup.Id:N}");
        var payload = Path.Combine(Saves.BackupPath(Settings), backup.Id.ToString("N"), "files", "slot");
        File.WriteAllText(payload, "damaged");
        var store = new JsonSettingsService(Path.Combine(_root, "recovery-settings.json"));
        store.Save(Settings);
        var model = new MainViewModel(new FakeGame(), store, new InstallationProbe(), new WarmHistory(_root),
            new FakeHardware(), Saves, new GameGraphics(), Diagnostics, new EngineUpdates(), OfflineCatalog);
        await model.ScanSavesCommand.ExecuteAsync(null);
        Assert.Equal(OperationState.Warning, model.Feedback);
        Assert.Equal(backup.Id, model.Recovery?.Id);
        await model.RestoreBackupAsync(backup);
        Assert.Equal(OperationState.Error, model.Feedback);
        Assert.False(Directory.Exists(live));
        Assert.Equal(backup.Id, model.Recovery?.Id);
        var preserved = Path.Combine(previous, "slot");
        Assert.Equal(baseline[Path.Combine(live, "slot")], Digest(preserved));
        File.Copy(preserved, payload, true);
        await model.RestoreBackupAsync(backup);
        Assert.Equal(OperationState.Success, model.Feedback);
        Assert.Null(model.Recovery);
        foreach (var (path, hash) in baseline) Assert.Equal(hash, Digest(path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FullDiskLeavesUnpublishedCopiesIsolatedAndRetryable(bool restore)
    {
        var baseline = FakeInstallation();
        var original = await Saves.BackupAsync(Settings, "original");
        var slot = Path.Combine(Saves.SavePath(Settings), "slot");
        File.WriteAllText(slot, "later progress");
        var latest = Digest(slot);
        string? interrupted = null;
        var service = new SaveService(Path.Combine(_root, "Backups"))
        {
            BeforePublish = path =>
            {
                if (restore != path.Contains(".staging-", StringComparison.Ordinal)) return;
                interrupted = path;
                throw DiskFull();
            }
        };
        if (restore)
            await Assert.ThrowsAsync<IOException>(() => service.RestoreAsync(Settings, original.Id));
        else
            await Assert.ThrowsAsync<IOException>(() => service.BackupAsync(Settings, "partial"));

        Assert.True(Directory.Exists(interrupted));
        foreach (var (path, hash) in baseline) Assert.Equal(path == slot ? latest : hash, Digest(path));
        var restarted = Saves;
        var inventory = await restarted.InspectAsync(Settings);
        Assert.Null(inventory.Recovery);
        Assert.Equal(restore ? 2 : 1, inventory.Backups.Length);
        foreach (var backup in inventory.Backups) await restarted.VerifyAsync(Settings, backup.Id);
        var retry = await restarted.BackupAsync(Settings, "retry");
        await restarted.VerifyAsync(Settings, retry.Id);
        await restarted.RestoreAsync(Settings, original.Id);
        foreach (var (path, hash) in baseline) Assert.Equal(hash, Digest(path));
        await restarted.RestoreAsync(Settings, retry.Id);
        Assert.Equal(latest, Digest(slot));
        Assert.True(Directory.Exists(interrupted));
    }

    [Fact]
    public async Task FullDiskDuringRecoveryKeepsJournalUntilVerifiedRetry()
    {
        var baseline = FakeInstallation();
        var (release, body) = Package();
        await Assert.ThrowsAsync<SimulatedInterruption>(() =>
            StopAt("FileSwap").InstallAsync(Settings, release, body, default));
        var recovery = new EngineUpdates(Profile, step =>
        {
            if (step == "RollbackSwap") throw DiskFull();
        });
        await Assert.ThrowsAsync<IOException>(() => recovery.RecoverAsync(Settings));
        Assert.True(recovery.Pending(Settings));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Saves.BackupAsync(Settings, "blocked"));
        var restarted = new EngineUpdates(Profile);
        await restarted.RecoverAsync(Settings);
        await restarted.RecoverAsync(Settings);
        Assert.False(restarted.Pending(Settings));
        foreach (var (path, hash) in baseline) Assert.Equal(hash, Digest(path));
    }
}
