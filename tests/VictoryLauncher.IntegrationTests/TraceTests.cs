using System.IO;
using VictoryLauncher.Application;
using VictoryLauncher.Infrastructure.Services;

namespace VictoryLauncher.IntegrationTests;

public partial class LauncherTests
{
    [Fact]
    public void TraceConnectsFrameSpikesDropsAndSensorEvidence()
    {
        var frames = Enumerable.Repeat(10d, 100).Concat([120d]).Concat(Enumerable.Repeat(20d, 44)).ToArray();
        var samples = new[]
        {
            new LivePoint(1, 100, 10, 31, 200, 98, 400, [10, 30], ["Shader"]),
            new LivePoint(1.5, 50, 20, 42, 220, 99, 401, [40, 30], ["Warning"]),
            new LivePoint(5, 50, 20, 45, 225, 99, 410, [50, 30], ["Error"])
        };
        var trace = PerformanceAnalysis.Analyze(frames, samples);
        Assert.Equal(1, trace.Stutters);
        Assert.Equal(1, trace.Drops);
        Assert.Equal("Stutter", trace.Events[0].Kind);
        Assert.Equal(120, trace.Events[0].Value);
        Assert.Equal("GPU", trace.Events[0].Suspect);
        Assert.Equal(new[] { "Shader", "Warning" }, trace.Events[0].LogMarkers);
        Assert.Equal("FPS drop", trace.Events[1].Kind);
        Assert.Equal(55, trace.Events[1].Value, 3);
        Assert.Null(PerformanceAnalysis.Analyze(frames).Events[0].Suspect);
    }

    [Fact]
    public void LiveSeriesAndPointOneLowRequireRealObservations()
    {
        var live = new LiveFrames();
        Assert.Null(live.Sample());
        var metric = FrameAnalysis.Read(new StringReader(Csv(1000)), 123, default, live);
        Assert.Equal(1000d / 110, metric.LowPoint1!.Value, 5);
        Assert.Equal(10.1, live.Sample()!.Value, 5);
        Assert.Null(live.Sample());
        Assert.Null(FrameAnalysis.Read(new StringReader(Csv(999)), 123, default).LowPoint1);
        Assert.Empty(PerformanceAnalysis.Analyze(Enumerable.Repeat(16d, 1200).ToArray()).Events);
    }

    [Fact]
    public void LogCorrelationNeverStoresPathsOrHistoricalLines()
    {
        var path = Path.Combine(_root, "startup.log");
        File.WriteAllText(path, "[ERROR] old entry\n");
        var log = new SessionLogObserver(path);
        Assert.Empty(log.Poll());
        File.AppendAllText(path, "[WARN] shader compiled for " + _root + "\n");
        var markers = log.Poll();
        Assert.Equal(new[] { "Warning", "Shader" }, markers);
        Assert.Empty(log.Poll());
        File.WriteAllText(path, "cache\n");
        Assert.Equal("Cache", Assert.Single(log.Poll()));
    }

    [Fact]
    public async Task CpuCountersReportLogicalProcessorsWithoutRunningEngine()
    {
        using var counters = new WindowsCounters(Environment.ProcessId);
        await Task.Delay(550);
        var (cores, gpu, memory) = counters.Read();
        Assert.NotEmpty(cores);
        Assert.All(cores, load => Assert.InRange(load, 0, 100));
        if (gpu.HasValue) Assert.InRange(gpu.Value, 0, 100);
        if (memory.HasValue) Assert.True(memory >= 0);
    }

    [Fact]
    public void TracePersistsAndFlagsCpuOrSingleThreadSaturation()
    {
        double[] frames = [.. Enumerable.Repeat(10d, 100), 110];
        var point = new LivePoint(1, 100, 10, 92, 200, 60, null, [97, 10], []);
        var readings = new[] { point, point with { Second = 1.5 } };
        var metrics = FrameAnalysis.Calculate(new(frames, null, 0, "FrameTime"), readings);
        Assert.Equal("CPU", metrics.Trace!.Events[0].Suspect);
        Assert.Equal("CPU core", PerformanceAnalysis.Analyze(frames,
            readings.Select(p => p with { Cpu = 30 }).ToArray()).Events[0].Suspect);
        var history = new BenchmarkHistory(Path.Combine(_root, "trace.sqlite"));
        history.Save(new(Guid.NewGuid(), DateTimeOffset.UtcNow, metrics, null, null, null, null, null));
        var loaded = Assert.Single(history.Recent());
        Assert.Equal(97, loaded.Metrics.Trace!.Samples[0].Cores[0]);
        Assert.Equal("CPU", loaded.Metrics.Trace.Events[0].Suspect);
    }
}
