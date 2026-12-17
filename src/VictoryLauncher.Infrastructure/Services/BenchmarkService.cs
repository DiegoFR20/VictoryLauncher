using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using VictoryLauncher.Application;
using VictoryLauncher.Domain.Models;

namespace VictoryLauncher.Infrastructure.Services;

public sealed class BenchmarkService(string database) : IBenchmarkService
{
    private readonly BenchmarkHistory _history = new(database);

    public Task<BenchmarkRun[]> HistoryAsync() => Task.Run(_history.Recent);

    private static FrameMetrics Analyze(string path, int? pid, CancellationToken token)
    {
        using var file = File.OpenRead(path);
        if (file.Length > 128L * 1024 * 1024) throw new InvalidDataException("CSV exceeds 128 MiB.");
        using var reader = new StreamReader(file);
        return FrameAnalysis.Read(reader, pid, token);
    }

    public Task<BenchmarkRun> ImportAsync(string path, CancellationToken token) => Task.Run(() =>
    {
        var run = new BenchmarkRun(Guid.NewGuid(), DateTimeOffset.UtcNow, Analyze(path, null, token), null, null, null, null, null);
        token.ThrowIfCancellationRequested();
        _history.Save(run);
        return run;
    }, token);

    public Task ExportAsync(string path, BenchmarkRun selected, BenchmarkRun? reference) => Task.Run(() =>
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = 1, Selected = selected, Reference = reference,
            DeltaFps = selected.Metrics.Fps - reference?.Metrics.Fps,
            DeltaLow1 = selected.Metrics.Low1 - reference?.Metrics.Low1,
            DeltaLowPoint1 = selected.Metrics.LowPoint1 - reference?.Metrics.LowPoint1,
            SameHardwareAndEngine = reference != null && selected.ComparableTo(reference)
        }, new JsonSerializerOptions { WriteIndented = true });
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        file.Write(data);
    });

    public Task<string> EngineHashAsync(GameSettings settings) => Task.Run(() => EngineHash(settings));

    private static string EngineHash(GameSettings settings)
    {
        using var file = File.OpenRead(EnginePath(settings));
        return Convert.ToHexString(SHA256.HashData(file));
    }

    private static string EnginePath(GameSettings settings) =>
        Path.GetFullPath(Path.Combine(settings.EngineDirectory, "bin", "vodka.exe"));

    private static Process FindGame(string path)
    {
        var matches = new List<Process>();
        foreach (var process in Process.GetProcessesByName("vodka"))
        {
            try
            {
                if (string.Equals(process.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase))
                {
                    matches.Add(process);
                    continue;
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            process.Dispose();
        }
        if (matches.Count == 1) return matches[0];
        foreach (var match in matches) match.Dispose();
        throw new InvalidOperationException("Start one game session first.");
    }

    // Keep the bundled executable read-locked through process creation.
    internal static FileStream? VerifyMonitor(string tool, string directory)
    {
        var path = Path.GetFullPath(tool);
        if (!path.Equals(Path.Combine(directory, "PresentMon.exe"), StringComparison.OrdinalIgnoreCase))
            return null; // Explicitly selected external tool, confirmed separately by the user.
        LocalPath.RejectLinks(path);
        var file = File.OpenRead(path);
        try
        {
            var pin = typeof(BenchmarkService).Assembly
                .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
                .Cast<System.Reflection.AssemblyMetadataAttribute>().Single(a => a.Key == "PresentMonHash").Value;
            if (Convert.ToHexString(SHA256.HashData(file)) != pin)
                throw new InvalidDataException("SHA-256 mismatch: PresentMon.exe");
            return file;
        }
        catch { file.Dispose(); throw; }
    }

    internal static ProcessStartInfo Command(string tool, int pid)
    {
        if (!Path.IsPathFullyQualified(tool) || !Path.GetExtension(tool).Equals(".exe", StringComparison.OrdinalIgnoreCase)
            || !File.Exists(tool)) throw new FileNotFoundException("Select PresentMon Console.");
        var info = new ProcessStartInfo(tool)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
            RedirectStandardOutput = true, WorkingDirectory = Path.GetDirectoryName(tool)!
        };
        foreach (var arg in new[] { "--process_id", pid.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "--timed", "30", "--terminate_after_timed", "--terminate_on_proc_exit", "--no_console_stats",
            "--session_name", "Victory-" + Guid.NewGuid().ToString("N"), "--output_stdout" })
            info.ArgumentList.Add(arg);
        return info;
    }

    public Task<BenchmarkRun> CaptureAsync(string tool, GameSettings settings, HardwareSnapshot machine,
        CancellationToken token, IProgress<LivePoint>? progress = null) => Task.Run(async () =>
    {
        using var game = FindGame(EnginePath(settings));
        var id = Guid.NewGuid();
        var log = new SessionLogObserver(Path.Combine(settings.EngineDirectory, "runtime", "logs", "startup.log"));
        using var counters = new WindowsCounters(game.Id);
        var timeline = new List<LivePoint>();
        var live = new LiveFrames();
        var digest = EngineHash(settings);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        using var monitor = new Process { StartInfo = Command(tool, game.Id) };
        token.ThrowIfCancellationRequested();
        using (VerifyMonitor(tool, AppContext.BaseDirectory))
            if (!monitor.Start()) throw new IOException("PresentMon could not start.");
        try
        {
            var errors = monitor.StandardError.ReadToEndAsync();
            var output = Task.Run(() => FrameAnalysis.Parse(monitor.StandardOutput, game.Id, timeout.Token, live));
            var at = DateTimeOffset.UtcNow;
            var cpu = game.TotalProcessorTime;
            var watch = Stopwatch.StartNew();
            var lastCpu = cpu;
            var previous = 0d;
            long peak = 0;
            var exit = monitor.WaitForExitAsync(timeout.Token);
            while (!exit.IsCompleted)
            {
                timeout.Token.ThrowIfCancellationRequested();
                game.Refresh();
                if (game.HasExited) throw new IOException("Game exited during capture.");
                if (output.IsFaulted) break;
                peak = Math.Max(peak, game.WorkingSet64);
                var elapsed = watch.Elapsed.TotalSeconds;
                if (elapsed - previous >= .4)
                {
                    var total = game.TotalProcessorTime;
                    var load = (total - lastCpu).TotalSeconds * 100 / (elapsed - previous) / Environment.ProcessorCount;
                    var (cores, gpu, vram) = counters.Read();
                    var ms = live.Sample();
                    var sample = new LivePoint(elapsed, 1000d / ms, ms, Math.Clamp(load, 0, 100),
                        game.WorkingSet64 / 1048576, gpu, vram, cores, log.Poll());
                    timeline.Add(sample);
                    progress?.Report(sample);
                    previous = elapsed;
                    lastCpu = total;
                }
                await Task.WhenAny(exit, Task.Delay(500, timeout.Token));
            }
            if (output.IsFaulted && !monitor.HasExited) await output;
            await exit;
            var usage = (game.TotalProcessorTime - cpu).TotalSeconds / watch.Elapsed.TotalSeconds / Environment.ProcessorCount * 100;
            var diagnostics = await errors.WaitAsync(timeout.Token);
            if (monitor.ExitCode != 0) throw new IOException($"PresentMon ({monitor.ExitCode}) {diagnostics.Trim()}");
            var metrics = FrameAnalysis.Calculate(await output.WaitAsync(timeout.Token), timeline);
            if (metrics.Seconds < 15 || metrics.Seconds > watch.Elapsed.TotalSeconds + 2)
                throw new InvalidDataException("Incomplete PresentMon capture.");
            var run = new BenchmarkRun(id, at, metrics, DisplayProfile.From(settings), machine, digest,
                Math.Clamp(usage, 0, 100), peak / 1048576);
            timeout.Token.ThrowIfCancellationRequested();
            _history.Save(run);
            return run;
        }
        finally
        {
            if (!monitor.HasExited)
            {
                try { monitor.Kill(true); }
                catch (InvalidOperationException) { }
                await monitor.WaitForExitAsync();
            }

        }
    }, token);
}
