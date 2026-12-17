using System.IO;
using VictoryLauncher.Infrastructure.Services;

namespace VictoryLauncher.IntegrationTests;

public partial class LauncherTests
{
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public void RejectsFalseEntrySizeBeforeWritingExcess(int size, bool extract)
    {
        using var input = new MemoryStream([1, 2, 3]);
        using var output = new MemoryStream();
        Assert.Throws<InvalidDataException>(() => SaveService.CopyEntry(input, size, extract ? output : null));
        Assert.True(output.Length <= size);
    }

    [Fact]
    public void SettingsMigrationAndSaveShareTheSameWriter()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        const string original = """{"Language":"xx-XX","FrameRate":30}""";
        File.WriteAllText(FilePath, original);
        var other = new JsonSettingsService(FilePath);
        using (new JsonSettingsService(FilePath).AcquireWriter())
        {
            Assert.Throws<IOException>(() => other.Save(Settings));
            Assert.Throws<IOException>(() => other.Load());
            Assert.Equal(original, File.ReadAllText(FilePath));
        }
        Assert.Equal("en-US", other.Load().Language);
        Assert.Equal(30, other.Load().FrameRate);
    }

    [Fact]
    public void PathsRespectBoundariesAndBothDirections()
    {
        var root = Path.Combine(_root, "engine");
        Assert.True(LocalPath.Overlaps(root, root + "/"));
        Assert.True(LocalPath.Overlaps(root, root + "/clone"));
        Assert.True(LocalPath.Overlaps(root + "/bin", root));
        Assert.False(LocalPath.Overlaps(root, root + "-copy"));
    }

    [Theory]
    [InlineData("bin")]
    [InlineData(".victory-updates")]
    public async Task RejectsCloneInManagedDirectoryBeforeStaging(string folder)
    {
        var clone = Path.Combine(_root, folder, "clone");
        Directory.CreateDirectory(Path.Combine(clone, ".git"));
        var settings = Settings with { PortSource = clone };
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            new EngineUpdates().UpdateSourceAsync(settings, new string('a', 40), default));
        Assert.Contains("Git clone", error.Message);
        Assert.False(new EngineUpdates().Pending(settings));
    }

    [Fact]
    public void ModifiedBundledToolFailsBeforeProcessCreation()
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, "PresentMon.exe");
        File.WriteAllText(path, "fixture");
        Assert.Throws<InvalidDataException>(() => BenchmarkService.VerifyMonitor(path, _root));
        File.Delete(path);
    }

    [Fact]
    public async Task CannotExportIntoBackupRootWithTrailingSlash()
    {
        WriteSlot("test");
        var root = Path.Combine(_root, "Backups");
        var service = new SaveService(root + Path.DirectorySeparatorChar);
        var backup = await service.BackupAsync(Settings, "test");
        var path = Path.Combine(root, "copy.zip");
        await Assert.ThrowsAsync<IOException>(() => service.ExportAsync(Settings, backup.Id, path));
        Assert.False(File.Exists(path));
    }
}
