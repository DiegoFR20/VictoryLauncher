using System.IO;
using System.Text.Json;
using VictoryLauncher.Application;
using VictoryLauncher.Domain.Models;
using VictoryLauncher.Infrastructure.Services;

namespace VictoryLauncher.IntegrationTests;

public partial class LauncherTests
{
    [Fact]
    public void ChartDistinguishesZeroFromMissingAndResetsAxesBetweenRuns()
    {
        FakeInstallation();
        var model = new VictoryLauncher.Desktop.ViewModels.MainViewModel(
            new FakeGame(), new JsonSettingsService(Path.Combine(_root, "display.json")),
            new InstallationProbe(), new WarmHistory(_root), new FakeHardware(), Saves,
            new GameGraphics(), Diagnostics, new EngineUpdates(), OfflineCatalog);
        var initial = model.AxisSummary;
        model.Samples = [new LivePoint(32, 90, 51, 0, 100, null, null, [], [])];
        Assert.Contains("32", model.AxisSummary);
        Assert.Contains("90 FPS", model.AxisSummary);
        Assert.Contains("51 ms", model.AxisSummary);
        Assert.Contains($"CPU {0:F1}%", model.LiveSummary);
        Assert.Contains("GPU —", model.LiveSummary);
        var notified = false;
        model.PropertyChanged += (_, e) => notified |= e.PropertyName == nameof(model.AxisSummary);
        model.Samples = [];
        Assert.True(notified);
        Assert.Equal(initial, model.AxisSummary);
        Assert.Empty(model.LiveSummary);
    }

    [Fact]
    public void PreviewPreservesManualSettingsAcrossRestarts()
    {
        FakeInstallation();
        var store = new JsonSettingsService(Path.Combine(_root, "display.json"));
        store.Save(Settings with { PreviousDisplay = new("1920x1080", 30, .63, true) });
        var model = new VictoryLauncher.Desktop.ViewModels.MainViewModel(
            new FakeGame(), store, new InstallationProbe(), new WarmHistory(_root),
            new FakeHardware(), Saves, new GameGraphics(), Diagnostics, new EngineUpdates(), OfflineCatalog);
        Assert.True(model.CanUndoPreview);
        model.UndoTuningCommand.Execute(null);
        Assert.Equal("1920x1080", model.Resolution);
        Assert.Equal("3840x2160", store.Load().Resolution);
        model.SaveSettingsCommand.Execute(null);
        Assert.Equal(.63, store.Load().UpscalerScale);
        Assert.Null(store.Load().PreviousDisplay);
    }

    private sealed class SingleAdapter(HardwareSnapshot hardware) : VictoryLauncher.Application.Interfaces.IHardwareProbe
    {
        public Task<HardwareSnapshot> InspectAsync() => Task.FromResult(hardware);
    }

    [Fact]
    public async Task SuggestPreviewSaveAndUndoAcrossRestart()
    {
        FakeInstallation();
        var settings = Settings with { UpscalerScale = .63 };
        var hardware = new HardwareSnapshot("CPU", 32L << 30, [new("GPU", 6L << 30, "1")]);
        var service = new BenchmarkService(Path.Combine(_root, "measurements.sqlite"));
        var store = new JsonSettingsService(Path.Combine(_root, "preview.json"));
        store.Save(settings);
        VictoryLauncher.Desktop.ViewModels.MainViewModel Open() => new(
            new FakeGame(), store, new InstallationProbe(), new WarmHistory(_root), new SingleAdapter(hardware),
            Saves, new GameGraphics(), Diagnostics, new EngineUpdates(), OfflineCatalog, service);
        var model = Open();
        var run = new BenchmarkRun(Guid.NewGuid(), DateTimeOffset.UtcNow, new(1200,30,40,29,26,28,null,0,"FrameTime"),
            DisplayProfile.From(settings), hardware, await service.EngineHashAsync(settings), 25, 3200);
        model.Measurements = [run, run with { Id = Guid.NewGuid() }];
        await model.SuggestCommand.ExecuteAsync(null);
        Assert.True(model.CanPreview);
        model.PreviewTuningCommand.Execute(null);
        Assert.Equal("2560x1440", model.Resolution);
        Assert.Equal(settings.Resolution, store.Load().Resolution);
        model.SaveSettingsCommand.Execute(null);
        var reopened = Open();
        Assert.Equal("2560x1440", reopened.Resolution);
        reopened.UndoTuningCommand.Execute(null);
        reopened.SaveSettingsCommand.Execute(null);
        Assert.Equal(DisplayProfile.From(settings), DisplayProfile.From(store.Load()));
        Assert.Null(store.Load().PreviousDisplay);
    }

    private const string CsvColumns = "Application,ProcessID,SwapChainAddress,MsBetweenPresents,MsGPUBusy\n";
    private static string Csv(int n = 100) => CsvColumns +
        string.Concat(Enumerable.Repeat("\"game, test\",123,0x1,10,4.5\n", n - 1)) +
        "\"game, test\",123,0x1,110,NA\n";

    [Fact]
    public void ParsesQuotedPresentMonAndMeasuresSlowestPercent()
    {
        var csv = Csv() + "\"game, test\",123,0x2,99,1\n\"game, test\",123,0x1,NaN,0\n";
        var metrics = FrameAnalysis.Read(new StringReader(csv), null, default);
        Assert.Equal(100, metrics.Frames);
        Assert.Equal(1, metrics.Rejected);
        Assert.Equal(1.1, metrics.Seconds, 6);
        Assert.Equal(100 / 1.1, metrics.Fps, 4);
        Assert.Equal(1000d / 110, metrics.Low1, 4);
        Assert.Equal(10, metrics.P95Ms);
        Assert.Equal(10, metrics.P99Ms);
        Assert.Equal(4.5, metrics.GpuBusyMs);
    }

    [Fact]
    public void FiltersPidAndRejectsMixedProcessesAndShortCaptures()
    {
        var csv = Csv().Replace("MsBetweenPresents", "FrameTime") + "other,456,0x1,1,0\n";
        Assert.Throws<InvalidDataException>(() => FrameAnalysis.Read(new StringReader(csv), null, default));
        Assert.Equal(100, FrameAnalysis.Read(new StringReader(csv), 123, default).Frames);
        Assert.Throws<InvalidDataException>(() => FrameAnalysis.Read(new StringReader(Csv(99)), null, default));
        Assert.Throws<InvalidDataException>(() => FrameAnalysis.Read(new StringReader("wrong\n1"), null, default));
    }

    [Fact]
    public async Task MeasurementsSurviveRestartAndExportWithoutOverwriting()
    {
        var csv = Path.Combine(_root, "frames.csv");
        var db = Path.Combine(_root, "test é.sqlite");
        File.WriteAllText(csv, Csv());
        var service = new BenchmarkService(db);
        var first = await service.ImportAsync(csv, default);
        File.WriteAllText(csv, Csv().Replace(",10,", ",20,"));
        var second = await service.ImportAsync(csv, default);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ImportAsync(csv, cancelled.Token));
        File.WriteAllText(csv, "invalid");
        await Assert.ThrowsAsync<InvalidDataException>(() => service.ImportAsync(csv, default));
        var reopened = await new BenchmarkService(db).HistoryAsync();
        Assert.Equal(new[] { second.Id, first.Id }, reopened.Select(r => r.Id));
        Assert.Null(reopened[0].Hardware);
        Assert.False(first.ComparableTo(second));
        var report = Path.Combine(_root, "report.json");
        await service.ExportAsync(report, first, second);
        using var json = JsonDocument.Parse(File.ReadAllText(report));
        Assert.True(json.RootElement.GetProperty("DeltaFps").GetDouble() > 0);
        await Assert.ThrowsAsync<IOException>(() => service.ExportAsync(report, second, null));
        Assert.DoesNotContain(_root, File.ReadAllText(report));
    }

    [Fact]
    public async Task ReopenedMeasurementsExportExactDeltasAndCompatibility()
    {
        var db = Path.Combine(_root, "measurements.sqlite");
        var history = new BenchmarkHistory(db);
        var hardware = new HardwareSnapshot("CPU", 16L << 30, [new("GPU", 8L << 30, "1")]);
        var baseline = new BenchmarkRun(Guid.NewGuid(), DateTimeOffset.UtcNow,
            new(1500, 30, 50, 35, 25, 29, null, 0, "FrameTime", 24),
            new("1920x1080", 60, 1, false), hardware, "engine", 30, 2048);
        var current = baseline with
        {
            Id = Guid.NewGuid(), At = baseline.At.AddMinutes(1),
            Metrics = new(1650, 30, 55, 33, 24, 31, null, 0, "FrameTime", 21)
        };
        history.Save(baseline);
        history.Save(current);
        Assert.Throws<IOException>(() => history.Save(current with { EngineHash = "other" }));

        var service = new BenchmarkService(db);
        var runs = await service.HistoryAsync();
        Assert.Equal(new[] { current.Id, baseline.Id }, runs.Select(r => r.Id));
        var selected = runs[0];
        var reference = runs[1];
        Assert.Equal(current.Metrics, selected.Metrics);
        Assert.Equal(current.Display, selected.Display);
        Assert.Equal(current.PeakRamMiB, selected.PeakRamMiB);
        Assert.True(selected.ComparableTo(baseline));
        Assert.False(selected.ComparableTo(reference with { EngineHash = "other" }));
        Assert.False(selected.ComparableTo(reference with { Hardware = hardware with { Processor = "other" } }));
        Assert.False(selected.ComparableTo(reference with { Metrics = reference.Metrics with { Timing = "other" } }));

        var report = Path.Combine(_root, "comparison.json");
        await service.ExportAsync(report, selected, reference);
        using var json = JsonDocument.Parse(File.ReadAllBytes(report));
        var root = json.RootElement;
        Assert.Equal(1, root.GetProperty("Schema").GetInt32());
        Assert.True(root.GetProperty("SameHardwareAndEngine").GetBoolean());
        Assert.Equal(current.Id, root.GetProperty("Selected").GetProperty("Id").GetGuid());
        Assert.Equal(baseline.Id, root.GetProperty("Reference").GetProperty("Id").GetGuid());
        Assert.Equal(5d, root.GetProperty("DeltaFps").GetDouble());
        Assert.Equal(-2d, root.GetProperty("DeltaLow1").GetDouble());
        Assert.Equal(-3d, root.GetProperty("DeltaLowPoint1").GetDouble());

        var single = Path.Combine(_root, "single.json");
        await service.ExportAsync(single, selected, null);
        using var standalone = JsonDocument.Parse(File.ReadAllBytes(single));
        Assert.False(standalone.RootElement.GetProperty("SameHardwareAndEngine").GetBoolean());
        foreach (var key in new[] { "Reference", "DeltaFps", "DeltaLow1", "DeltaLowPoint1" })
            Assert.Equal(JsonValueKind.Null, standalone.RootElement.GetProperty(key).ValueKind);
    }

    [Fact]
    public void PresentMonDoesNotLaunchTheGameOrRequestElevation()
    {
        var command = BenchmarkService.Command(SampleExe, 987);
        Assert.False(command.UseShellExecute);
        Assert.Equal(new[] { "--process_id", "987", "--timed", "30" }, command.ArgumentList.Take(4));
        Assert.Contains("--terminate_after_timed", command.ArgumentList);
        Assert.Equal("--output_stdout", command.ArgumentList.Last());
        Assert.DoesNotContain("--restart_as_admin", command.ArgumentList);
    }

    [Fact]
    public void OnlyReviewedBuildExposesKnownShaderDefaults()
    {
        const string hash = "E1D68F76CAA5A56AF31EA7D83C397016ECC397D05855A3F8009ABA0FA95278D5";
        Assert.Equal("on", GameGraphics.DefaultFor("depth_of_field", hash));
        Assert.Null(GameGraphics.DefaultFor("depth_of_field", ""));
        Assert.Null(GameGraphics.DefaultFor("lighting_quality", hash));
    }

    [Fact]
    public void CorrelationRequiresRepeatedNearbyEvidence()
    {
        var frames = Enumerable.Repeat(20d, 50).Append(80d).ToArray();
        LivePoint Point(double time, string marker) => new(time, null, null, null, null, 98, null, [], [marker]);
        var spike = Assert.Single(PerformanceAnalysis.Analyze(frames, [Point(1, "near"), Point(2.2, "far")]).Events);
        Assert.Equal(1.08, spike.Second);
        Assert.Equal(new[] { "near" }, spike.LogMarkers);
        Assert.Null(spike.Suspect);
        Assert.Equal("GPU", Assert.Single(PerformanceAnalysis.Analyze(frames, [Point(1, "a"), Point(2, "b")]).Events).Suspect);
        Assert.Empty(PerformanceAnalysis.Analyze(Enumerable.Repeat(40d, 100).ToArray()).Events);
    }

    [Fact]
    public void MeasurementsMustSupportARecommendation()
    {
        var hw = new HardwareSnapshot("Fixture CPU", 32L << 30, [new("Fixture GPU", 6L << 30, "1.0")]);
        var profile = new DisplayProfile("3840x2160", 60, 2d / 3, false);
        var run = new BenchmarkRun(Guid.NewGuid(), DateTimeOffset.UtcNow, new(1200,30,40,29,26,28,null,0,"FrameTime"),
            profile, hw, "engine", 25, 3200);
        var other = run with { Id = Guid.NewGuid() };
        Assert.Null(DisplayTuning.Recommend(hw, 12, profile, "engine", [run]));
        Assert.Null(DisplayTuning.Recommend(hw, 12, profile, "engine", [run, other with { EngineHash = "changed" }]));
        Assert.Null(DisplayTuning.Recommend(hw, 12, profile, "engine", [run, other with { Hardware = null }]));
        Assert.Null(DisplayTuning.Recommend(hw, 12, profile, "engine", [run, other with { Metrics = run.Metrics with { Fps = 59, Low1 = 51 } }]));
        Assert.Null(DisplayTuning.Recommend(hw, 12, profile, "engine", [run, run]));
        Assert.Null(DisplayTuning.Recommend(hw, 12, profile, "engine", [run, other with { Metrics = run.Metrics with { Low1 = 0 } }]));
        Assert.Null(DisplayTuning.Recommend(hw, 12, profile, "engine", [run, other with { Metrics = run.Metrics with { Rejected = 13 } }]));
        var suggestion = DisplayTuning.Recommend(hw, 12, profile, "engine", [run, other]);
        Assert.Equal(profile with { Resolution = "2560x1440" }, suggestion);
        Assert.Equal("3840x2160", profile.Resolution);
        Assert.True(run.ComparableTo(other));
    }

    [Fact]
    public async Task SourceManifestFailureIncludesFilenameAndDigests()
    {
        var baseline = FakeInstallation();
        try
        {
            var clone = CreateClone();
            var scripts = Directory.CreateDirectory(Path.Combine(clone, "scripts")).FullName;
            File.WriteAllText(Path.Combine(scripts, "get-runtimes.ps1"), "unknown manifest");
            GitFixture(clone, "add", "scripts/get-runtimes.ps1");
            GitFixture(clone, "-c", "user.name=Fixture", "-c", "user.email=fixture@example.invalid", "commit", "-qm", "manifest");
            var updates = new EngineUpdates();
            var revision = await updates.ResolveSourceAsync(clone, default);
            var error = await Assert.ThrowsAsync<DependencyMismatch>(() =>
                updates.UpdateSourceAsync(Settings with { PortSource = clone }, revision, default));
            Assert.Equal("get-runtimes.ps1", error.FileName);
            Assert.Equal(64, error.Actual.Length);
            Assert.Equal(2, error.Expected.Length);
            Assert.False(updates.Pending(Settings));
            foreach (var (path, hash) in baseline) Assert.Equal(hash, Digest(path));
        }
        finally { ClearFixtureReadOnly(); }
    }
}
