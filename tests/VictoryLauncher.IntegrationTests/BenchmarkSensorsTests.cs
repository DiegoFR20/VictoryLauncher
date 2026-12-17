using System.Diagnostics;
using System.IO;
using VictoryLauncher.Infrastructure.Services;
using Xunit.Abstractions;

namespace VictoryLauncher.IntegrationTests;

public class BenchmarkSensorsTests(ITestOutputHelper output)
{
    [Fact]
    public async Task WindowsProvidersReturnBoundedSamplesAndRespectProcessIdentity()
    {
        var hardware = await new WindowsHardwareProbe().InspectAsync();
        output.WriteLine($"CPU identified={hardware.Processor != null}, RAM identified={hardware.InstalledMemoryBytes > 0}, adapters={hardware.Adapters.Count}");
        // The desktop compositor can expose GPU counters without starting a game.
        var processes = Process.GetProcessesByName("dwm");
        int pid;
        try { pid = processes.FirstOrDefault()?.Id ?? Environment.ProcessId; }
        finally { foreach (var process in processes) process.Dispose(); }
        using var counters = new WindowsCounters(pid);
        using var absent = new WindowsCounters(-1);
        await Task.Delay(1100);
        var sample = counters.Read();
        output.WriteLine($"Logical CPUs={sample.Cores.Length}, GPU percent={sample.Gpu?.ToString() ?? "N/A"}, dedicated MiB={sample.Vram?.ToString() ?? "N/A"}");
        Assert.All(sample.Cores, value => Assert.InRange(value, 0d, 100d));
        if (sample.Gpu is double gpu) Assert.InRange(gpu, 0d, 100d);
        if (sample.Vram is long memory) Assert.True(memory >= 0);
        var missing = absent.Read();
        Assert.Null(missing.Gpu);
        Assert.Null(missing.Vram);
    }
}
