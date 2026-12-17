using System.IO;
using System.IO.Compression;
using VictoryLauncher.Infrastructure.Services;
using VictoryLauncher.Infrastructure.Engine;

namespace VictoryLauncher.IntegrationTests;

public partial class LauncherTests
{
    private SaveService Saves => new(Path.Combine(_root, "Backups"));

    [Fact]
    public async Task TransferBetweenInstallationsPreservesBothHistories()
    {
        var source = WriteSlot("source");
        var relative = Path.Combine("perfil á", "二.dat");
        var binary = Path.Combine(Saves.SavePath(Settings), relative);
        Directory.CreateDirectory(Path.GetDirectoryName(binary)!);
        byte[] bytes = [0, 255, 13, 10, 0];
        File.WriteAllBytes(binary, bytes);
        var original = await Saves.BackupAsync(Settings, "transfer");
        var zip = Path.Combine(_root, "transfer.zip");
        await Saves.ExportAsync(Settings, original.Id, zip);
        var package = File.ReadAllBytes(zip);
        File.WriteAllText(source, "later");
        var newer = await Saves.BackupAsync(Settings, "later");
        await Assert.ThrowsAsync<IOException>(() => Saves.ExportAsync(Settings, newer.Id, zip));
        Assert.Equal(package, File.ReadAllBytes(zip));
        Assert.Empty(Directory.GetFiles(_root, "*.partial"));

        var target = Settings with { EngineDirectory = Path.Combine(_root, "target") };
        var live = Saves.SavePath(target);
        Directory.CreateDirectory(live);
        var current = Path.Combine(live, "current.dat");
        File.WriteAllText(current, "local");
        var imported = await Saves.ImportAsync(target, zip);
        Assert.NotEqual(original.Id, imported.Id);
        Assert.Equal("local", File.ReadAllText(current));
        File.Delete(zip);
        await Saves.VerifyAsync(target, imported.Id);
        await Saves.RestoreAsync(target, imported.Id);
        Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(live, relative)));
        Assert.Equal("source", File.ReadAllText(Path.Combine(live, "profile", "slot.dat")));
        Assert.False(File.Exists(current));
        var safety = Assert.Single((await Saves.InspectAsync(target)).Backups, b => b.Id != imported.Id);
        await Saves.RestoreAsync(target, safety.Id);
        Assert.Equal("local", File.ReadAllText(current));
        Assert.False(File.Exists(Path.Combine(live, relative)));
        Assert.Equal("later", File.ReadAllText(source));
        Assert.Equal(2, (await Saves.InspectAsync(Settings)).Backups.Length);
        await Saves.VerifyAsync(Settings, original.Id);
        await Saves.VerifyAsync(Settings, newer.Id);
    }

    [Fact]
    public async Task RetentionIsAdvisoryAndPreservesEveryBackup()
    {
        WriteSlot("original");
        for (var i = 0; i < 6; i++) await Saves.BackupAsync(Settings, $"copy {i}");
        var store = new JsonSettingsService(Path.Combine(_root, "retention.json"));
        store.Save(Settings);
        var model = new VictoryLauncher.Desktop.ViewModels.MainViewModel(
            new FakeGame(), store, new InstallationProbe(), new WarmHistory(_root),
            new FakeHardware(), Saves, new GameGraphics(), Diagnostics, new EngineUpdates(), OfflineCatalog);
        Assert.Equal(0, model.RetentionTarget);
        model.RetentionTarget = 5;
        await model.ScanSavesCommand.ExecuteAsync(null);
        Assert.Equal(1, model.ExcessBackups);
        Assert.Equal(5, store.Load().BackupRetention);
        model.RetentionTarget = 0;
        Assert.Equal(0, model.ExcessBackups);
        Assert.Equal(6, model.SaveBackups.Length);
        foreach (var backup in model.SaveBackups) await Saves.VerifyAsync(Settings, backup.Id);
    }

    private string WriteSlot(string data)
    {
        var slot = Path.Combine(Saves.SavePath(Settings), "profile", "slot.dat");
        Directory.CreateDirectory(Path.GetDirectoryName(slot)!);
        File.WriteAllText(slot, data);
        return slot;
    }

    [Fact]
    public async Task RestorePreservesCurrentFilesAndVerifiesSafetyCopy()
    {
        var slot = WriteSlot("first");
        var first = await Saves.BackupAsync(Settings, "../display only");
        File.WriteAllText(slot, "second");
        var extra = Path.Combine(Saves.SavePath(Settings), "extra.dat");
        File.WriteAllText(extra, "new");
        await Saves.RestoreAsync(Settings, first.Id);
        Assert.Equal("first", File.ReadAllText(slot));
        Assert.False(File.Exists(extra));
        var inventory = await Saves.InspectAsync(Settings);
        Assert.Equal(1, inventory.Count);
        Assert.NotNull(inventory.LastWrite);
        var safety = Assert.Single(inventory.Backups, b => b.Id != first.Id);
        Assert.Equal(2, safety.FileCount);
        await Saves.VerifyAsync(Settings, safety.Id);
        await Saves.RestoreAsync(Settings, safety.Id);
        Assert.Equal("second", File.ReadAllText(slot));
        Assert.Equal("new", File.ReadAllText(extra));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RestoreRejectsModifiedOrExtraFiles(bool extra)
    {
        var slot = WriteSlot("original");
        var backup = await Saves.BackupAsync(Settings, "save");
        var files = Path.Combine(Saves.BackupPath(Settings), backup.Id.ToString("N"), "files");
        File.WriteAllText(Path.Combine(files, "profile", extra ? "extra.dat" : "slot.dat"), "modified");
        await Assert.ThrowsAsync<InvalidDataException>(() => Saves.VerifyAsync(Settings, backup.Id));
        await Assert.ThrowsAsync<InvalidDataException>(() => Saves.RestoreAsync(Settings, backup.Id));
        Assert.Equal("original", File.ReadAllText(slot));
        Assert.Single((await Saves.InspectAsync(Settings)).Backups);
    }

    [Fact]
    public async Task NoSaveScanIsReadOnlyAndBackupRootsAreIsolated()
    {
        Assert.Empty((await Saves.InspectAsync(Settings)).Backups);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_root));
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => Saves.BackupAsync(Settings, ""));
        var slot = WriteSlot("A");
        var backup = await Saves.BackupAsync(Settings, "");
        var other = Settings with { EngineDirectory = Path.Combine(_root, "other") };
        Assert.Empty((await Saves.InspectAsync(other)).Backups);
        Directory.Move(Saves.SavePath(Settings), Path.Combine(_root, "moved"));
        await Saves.RestoreAsync(Settings, backup.Id);
        Assert.Equal("A", File.ReadAllText(slot));
    }

    [Fact]
    public async Task BackupAndRestoreBlockedWhileEngineIsBusy()
    {
        WriteSlot("A");
        var backup = await Saves.BackupAsync(Settings, "A");
        var manager = new EngineProcessManager();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var operation = manager.RunAsync(Helper("ping.exe -n 12 127.0.0.1"), _ => { }, stop.Token);
        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => Saves.BackupAsync(Settings, ""));
            await Assert.ThrowsAsync<InvalidOperationException>(() => Saves.RestoreAsync(Settings, backup.Id));
        }
        finally
        {
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
        }
    }

    [Fact]
    public async Task PortableBackupMakesNewVerifiedCopyWithoutReplacingLiveFiles()
    {
        var slot = WriteSlot("first");
        var empty = Path.Combine(Saves.SavePath(Settings), "empty");
        Directory.CreateDirectory(empty);
        var backup = await Saves.BackupAsync(Settings, "portable");
        var archive = Path.Combine(_root, "transfer.zip");
        await Saves.ExportAsync(Settings, backup.Id, archive);
        await Assert.ThrowsAsync<IOException>(() => Saves.ExportAsync(Settings, backup.Id, archive));
        File.WriteAllText(slot, "later");
        var other = Settings with { EngineDirectory = Path.Combine(_root, "another") };
        var imported = await Saves.ImportAsync(other, archive);
        Assert.NotEqual(backup.Id, imported.Id);
        Assert.False(Directory.Exists(Saves.SavePath(other)));
        await Saves.VerifyAsync(other, imported.Id);
        await Saves.RestoreAsync(other, imported.Id);
        Assert.Equal("first", File.ReadAllText(Path.Combine(Saves.SavePath(other), "profile", "slot.dat")));
        Assert.True(Directory.Exists(Path.Combine(Saves.SavePath(other), "empty")));
        Assert.Equal("later", File.ReadAllText(slot));
    }

    [Theory]
    [InlineData("files/../escape.txt")]
    [InlineData("files/CON")]
    [InlineData("files/PROFILE/SLOT.DAT")]
    [InlineData("corrupted")]
    public async Task InvalidZipDoesNotPublishBackup(string entry)
    {
        var slot = WriteSlot("original");
        var backup = await Saves.BackupAsync(Settings, "good");
        var archive = Path.Combine(_root, "bad.zip");
        await Saves.ExportAsync(Settings, backup.Id, archive);
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Update))
        {
            if (entry == "corrupted")
            {
                entry = "files/profile/slot.dat";
                zip.GetEntry(entry)!.Delete();
            }
            using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
            writer.Write("changed");
        }
        await Assert.ThrowsAsync<InvalidDataException>(() => Saves.ImportAsync(Settings, archive));
        Assert.Equal("original", File.ReadAllText(slot));
        Assert.Single((await Saves.InspectAsync(Settings)).Backups);
        Assert.False(File.Exists(Path.Combine(Saves.BackupPath(Settings), "escape.txt")));
    }

    [Fact]
    public async Task InterruptedSwapFindsMatchingSafetyBackup()
    {
        var slot = WriteSlot("keep");
        var backup = await Saves.BackupAsync(Settings, "Before restore");
        var live = Saves.SavePath(Settings);
        Directory.Move(live, $"{live}.previous-{backup.Id:N}");
        Directory.CreateDirectory($"{live}.staging-{backup.Id:N}");
        var inventory = await Saves.InspectAsync(Settings);
        Assert.Equal(backup.Id, inventory.Recovery?.Id);
        Directory.CreateDirectory(Settings.GameDirectory);
        Directory.CreateDirectory(Path.Combine(_root, "bin"));
        File.WriteAllText(Path.Combine(Settings.GameDirectory, "game_scarlett_master.exe"), "");
        File.WriteAllText(Path.Combine(_root, "bin", "vodka.exe"), "");
        var engine = new RdnaGameService(new RdnaEnvironmentFactory(), new EngineProcessManager());
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.LaunchAsync(Settings));
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.WarmAsync(Settings, 8, _ => { }, default));
        await Saves.RestoreAsync(Settings, backup.Id);
        Assert.Null((await Saves.InspectAsync(Settings)).Recovery);
        Assert.Equal("keep", File.ReadAllText(slot));
    }
}
