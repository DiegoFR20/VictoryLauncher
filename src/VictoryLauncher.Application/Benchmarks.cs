using System.Globalization;
using Microsoft.VisualBasic.FileIO;
using VictoryLauncher.Domain.Models;

namespace VictoryLauncher.Application;

public sealed record FrameMetrics(int Frames, double Seconds, double Fps, double Low1,
    double P95Ms, double P99Ms, double? GpuBusyMs, int Rejected, string Timing, double? LowPoint1 = null, PerformanceTrace? Trace = null);

public sealed record DisplayProfile(string Resolution, int Limit, double Scale, bool FrameGeneration)
{
    public static DisplayProfile From(GameSettings s) => new(s.Resolution, s.FrameRate, s.UpscalerScale, s.FrameGeneration);
    public string Summary => $"{Resolution} · {Limit} FPS · FSR {Scale:P0} · FG {(FrameGeneration ? "✓" : "–")}";
}

public sealed record BenchmarkRun(Guid Id, DateTimeOffset At, FrameMetrics Metrics,
    DisplayProfile? Display, HardwareSnapshot? Hardware, string? EngineHash, double? CpuPercent, long? PeakRamMiB)
{
    public string Name => $"{At.LocalDateTime:g} · {Metrics.Fps:F1} FPS · {Display?.Resolution ?? "CSV"}";
    public bool ComparableTo(BenchmarkRun other) =>
        EngineHash != null && EngineHash == other.EngineHash && Hardware != null && other.Hardware != null &&
        Hardware.Processor == other.Hardware.Processor && Hardware.InstalledMemoryBytes == other.Hardware.InstalledMemoryBytes &&
        Hardware.Adapters.SequenceEqual(other.Hardware.Adapters) && Metrics.Timing == other.Metrics.Timing;
}

public interface IBenchmarkService
{
    Task<string> EngineHashAsync(GameSettings settings);
    Task<BenchmarkRun[]> HistoryAsync();
    Task<BenchmarkRun> ImportAsync(string path, CancellationToken token);
    Task<BenchmarkRun> CaptureAsync(string tool, GameSettings settings, HardwareSnapshot machine, CancellationToken token, IProgress<LivePoint>? progress = null);
    Task ExportAsync(string path, BenchmarkRun selected, BenchmarkRun? reference);
}

public static class FrameAnalysis
{
    public static FrameMetrics Read(TextReader input, int? pid, CancellationToken token, LiveFrames? live = null) =>
        Calculate(Parse(input, pid, token, live), null);

    public sealed record Capture(double[] Frames, double? Busy, int Rejected, string Timing);

    public static Capture Parse(TextReader input, int? pid, CancellationToken token, LiveFrames? live)
    {
        using var csv = new TextFieldParser(input) { HasFieldsEnclosedInQuotes = true };
        csv.SetDelimiters(",");
        var header = csv.ReadFields() ?? throw new InvalidDataException("Empty CSV.");
        int Field(params string[] names)
        {
            foreach (var name in names)
            {
                var i = Array.FindIndex(header, h => h.TrimStart('\uFEFF').Equals(name, StringComparison.OrdinalIgnoreCase));
                if (i >= 0) return i;
            }
            return -1;
        }
        var time = Field("MsBetweenPresents", "FrameTime", "CPUFrameTime");
        var process = Field("ProcessID");
        var chain = Field("SwapChainAddress");
        var app = Field("Application");
        var busy = Field("MsGPUBusy", "GPUBusy");
        if (time < 0 || (pid != null && process < 0)) throw new InvalidDataException("Missing PresentMon columns.");
        var streams = new Dictionary<(string, string, string), List<(double Frame, double? Busy)>>();
        int rejected = 0, count = 0;
        while (!csv.EndOfData)
        {
            token.ThrowIfCancellationRequested();
            if (++count > 1_000_000) throw new InvalidDataException("CSV exceeds 1,000,000 rows.");
            var row = csv.ReadFields();
            if (row == null || row.Length != header.Length) { rejected++; continue; }
            string Value(int index) => index < 0 ? "" : row[index];
            if (pid != null && Value(process) != pid.Value.ToString(CultureInfo.InvariantCulture)) continue;
            static double? Millis(string s) =>
                double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
                    && double.IsFinite(n) && n >= 0 && n <= 60000 ? n : null;
            var frame = Millis(row[time]);
            if (frame is not >= 0.001) { rejected++; continue; }
            var key = (Value(process), Value(app), Value(chain));
            if (!streams.TryGetValue(key, out var frames))
            {
                if (streams.Count >= 256) throw new InvalidDataException("Too many streams.");
                streams[key] = frames = [];
            }
            frames.Add((frame.Value, Millis(Value(busy))));
            live?.Add(Value(chain), frame.Value);
        }
        if (streams.Keys.Select(k => (k.Item1, k.Item2)).Distinct().Count() > 1)
            throw new InvalidDataException("Use a single-process CSV.");
        var dominant = streams.Values.MaxBy(s => s.Count);
        if (dominant == null || dominant.Count < 100) throw new InvalidDataException("At least 100 valid frames required.");
        return new(dominant.Select(f => f.Frame).ToArray(), dominant.Average(f => f.Busy), rejected, header[time]);
    }

    public static FrameMetrics Calculate(Capture capture, IReadOnlyList<LivePoint>? samples)
    {
        var ordered = capture.Frames.Order().ToArray();
        var seconds = ordered.Sum() / 1000;
        double Percentile(double p) => ordered[(int)Math.Ceiling(p * ordered.Length) - 1];
        var slow = (int)Math.Ceiling(ordered.Length * 0.01);
        return new(ordered.Length, seconds, ordered.Length / seconds, 1000 / ordered.TakeLast(slow).Average(),
            Percentile(.95), Percentile(.99), capture.Busy, capture.Rejected, capture.Timing,
            ordered.Length >= 1000 ? 1000 / ordered.TakeLast((int)Math.Ceiling(ordered.Length * .001)).Average() : null,
            PerformanceAnalysis.Analyze(capture.Frames, samples));
    }
}

public static class DisplayTuning
{
    public static DisplayProfile? Recommend(HardwareSnapshot hardware, int threads, DisplayProfile current,
        string engineHash, IReadOnlyList<BenchmarkRun> history)
    {
        // Avoid guessing which adapter renders the game on a multi-GPU system.
        if (string.IsNullOrWhiteSpace(engineHash) || hardware.Adapters.Count != 1 || string.IsNullOrWhiteSpace(hardware.Processor) ||
            hardware.InstalledMemoryBytes is not > 0 || threads <= 0) return null;
        var adapter = hardware.Adapters[0];
        if (string.IsNullOrWhiteSpace(adapter.DriverVersion) || string.IsNullOrWhiteSpace(adapter.Name)
            || adapter.VideoMemoryBytes is not > 0) return null;
        var runs = history.Where(r => r.Display == current && r.EngineHash == engineHash && r.Hardware != null &&
            r.Hardware.Processor == hardware.Processor && r.Hardware.InstalledMemoryBytes == hardware.InstalledMemoryBytes &&
            r.Hardware.Adapters.SequenceEqual(hardware.Adapters) && r.Metrics.Seconds >= 15 && !current.FrameGeneration &&
            r.Metrics.Frames > 0 && r.Metrics.Fps > 0 && double.IsFinite(r.Metrics.Fps) &&
            r.Metrics.Low1 > 0 && double.IsFinite(r.Metrics.Low1) &&
            r.Metrics.Rejected >= 0 && r.Metrics.Rejected <= r.Metrics.Frames * .01)
            .DistinctBy(r => r.Id).OrderByDescending(r => r.At).Take(3).ToArray();
        if (runs.Length < 2 || runs.Any(r => r.Metrics.Fps >= current.Limit * .90 && r.Metrics.Low1 >= current.Limit * .70))
            return null;

        // Change one display control per trial. Never toggle frame generation or change the game INI.
        if (adapter.VideoMemoryBytes < 8L << 30 && current.Resolution != "1920x1080")
            return current with { Resolution = current.Resolution == "3840x2160" ? "2560x1440" : "1920x1080" };
        if ((hardware.InstalledMemoryBytes < 16L << 30 || threads < 8) && current.Limit == 60)
            return current with { Limit = 30 };
        if (current.Scale > 1d / 1.7) return current with { Scale = 1d / 1.7 };
        if (current.Scale > .5) return current with { Scale = .5 };
        return null;
    }
}
