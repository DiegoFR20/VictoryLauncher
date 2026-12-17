using System.IO;
using VictoryLauncher.Application.Interfaces;
using VictoryLauncher.Desktop.ViewModels;
using VictoryLauncher.Infrastructure.Services;

namespace VictoryLauncher.IntegrationTests;

public partial class LauncherTests
{
    private DiagnosticLogs Diagnostics => new(Path.Combine(_root, "warm"));

    [Fact]
    public async Task DiagnosticsReadsActiveFilesAndBoundsPreview()
    {
        var logs = Diagnostics;
        Assert.Empty((await logs.ListAsync(Settings)).Files);
        var directory = Directory.CreateDirectory(Path.Combine(_root, "runtime", "logs"));
        var path = Path.Combine(directory.FullName, "startup.log");
        File.WriteAllText(path, new string('x', 300000) + "\n");
        File.AppendAllLines(path, Enumerable.Range(1, 1600).Select(i => $"line {i}"));
        File.WriteAllText(Path.Combine(directory.FullName, "other.ini"), "ignore");
        using var writer = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
        var file = Assert.Single((await logs.ListAsync(Settings)).Files);
        Assert.Equal(LogSource.Engine, file.Source);
        var snapshot = await logs.ReadAsync(Settings, file);
        Assert.True(snapshot.Truncated);
        Assert.Equal(1500, snapshot.Lines.Length);
        Assert.Equal("line 1600", snapshot.Lines[^1]);
        await Assert.ThrowsAsync<InvalidDataException>(() => logs.ReadAsync(Settings, file with { Name = @"..\secret.log" }));
    }

    [Fact]
    public async Task FilteredReportMasksPathsAndRefusesOverwrite()
    {
        var store = new JsonSettingsService(FilePath);
        store.Save(Settings);
        var directory = Directory.CreateDirectory(Path.Combine(_root, "warm"));
        var path = Path.Combine(directory.FullName, "test.log");
        File.WriteAllLines(path, [@"[ERROR] Shader C:\Users\Private\test", "[INFO] shader compiled", "[Error] other"]);
        var model = new MainViewModel(new FakeGame(), store, new InstallationProbe(),
            new WarmHistory(directory.FullName), new FakeHardware(), Saves, new GameGraphics(), Diagnostics, new EngineUpdates(), OfflineCatalog);
        await model.RefreshAsync();
        await model.RefreshLogsCommand.ExecuteAsync(null);
        Assert.Equal(LogSource.Warm, model.SelectedLog?.Source);
        Assert.True(model.CanExportReport);
        model.LogFilter = "SHADER";
        model.LogLevel = "Error";
        Assert.Equal("[ERROR] Shader [path hidden]", model.LogPreview);
        var destination = Path.Combine(_root, "report.txt");
        await model.ExportDiagnosticsAsync(destination);
        var report = File.ReadAllText(destination);
        Assert.Contains("Test CPU", report);
        Assert.DoesNotContain("Private", report);
        Assert.DoesNotContain("compiled", report);
        await Assert.ThrowsAsync<IOException>(() => Diagnostics.ExportAsync(destination, "overwrite"));
        Assert.Equal(report, File.ReadAllText(destination));
        model.LogFilter = "";
        model.LogLevel = "All";
        File.Move(path, path + ".rotated");
        model.SelectedLog = model.LogFiles[0];
        model.SelectedLog = model.LogFiles[1];
        await model.RefreshLogsCommand.ExecuteAsync(null);
        Assert.Equal(LogSource.Launcher, model.SelectedLog?.Source);
        model.Status = @"Failure at \\host\share\personal";
        Assert.Contains("Failure at [path hidden]", model.LogPreview);
        Assert.DoesNotContain("personal", model.LogPreview);
    }
}
