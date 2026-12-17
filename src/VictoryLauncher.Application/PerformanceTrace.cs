namespace VictoryLauncher.Application;

public sealed record LivePoint(double Second, double? Fps, double? FrameMs, double? Cpu, long? RamMiB,
    double? Gpu, long? VramMiB, double[] Cores, string[] LogMarkers);

public sealed record PerformanceEvent(double Second, string Kind, double Value, string? Suspect, string[] LogMarkers);

public sealed record PerformanceTrace(LivePoint[] Samples, PerformanceEvent[] Events, int Stutters, int Drops);

public static class PerformanceAnalysis
{
    // Compare each frame to the preceding second, not to a fixed 60 FPS assumption.
    public static PerformanceTrace Analyze(IReadOnlyList<double> frames, IReadOnlyList<LivePoint>? sensors = null)
    {
        var stutters = new List<(double At, double Ms)>();
        var seconds = new List<(double At, double Ms, int Count)>();
        var elapsed = 0d;
        var interval = 0d;
        var count = 0;
        double? baseline = null;
        foreach (var ms in frames)
        {
            elapsed += ms;
            if (baseline.HasValue && ms >= Math.Max(50, baseline.Value * 2.5) && stutters.Count < 10000)
                stutters.Add((elapsed / 1000, ms));
            count++;
            interval += ms;
            if (interval < 1000) continue;
            seconds.Add((elapsed / 1000, interval, count));
            baseline = interval / count;
            count = 0;
            interval = 0;
        }
        var data = sensors?.ToArray() ?? seconds.Take(600).Select(s =>
            new LivePoint(s.At, 1000 * s.Count / s.Ms, s.Ms / s.Count, null, null, null, null, [], [])).ToArray();
        var events = new List<PerformanceEvent>();
        void Record(double at, string kind, double value)
        {
            if (events.Count >= 300) return;
            var near = sensors?.Where(s => Math.Abs(s.Second - at) <= 1).ToArray() ?? [];
            var labels = near.SelectMany(s => s.LogMarkers).Distinct().ToArray();
            string? cause = null;
            if (near.Count(s => s.Gpu >= 95) >= 2) cause = "GPU";
            else if (near.Count(s => s.Cpu >= 85 && s.Gpu < 85) >= 2) cause = "CPU";
            else if (near.Count(s => s.Cores.Any(c => c >= 95) && s.Gpu < 85) >= 2) cause = "CPU core";
            events.Add(new(at, kind, value, cause, labels));
        }
        foreach (var spike in stutters.Take(150)) Record(spike.At, "Stutter", spike.Ms);
        var drops = 0;
        for (var i = 1; i < seconds.Count; i++)
        {
            var previous = seconds[i - 1];
            var current = seconds[i];
            var ratio = (current.Count / current.Ms) / (previous.Count / previous.Ms);
            if (ratio > .70) continue;
            drops++;
            Record(current.At, "FPS drop", (1 - ratio) * 100);
        }
        return new(data, events.OrderBy(e => e.Second).ToArray(), stutters.Count, drops);
    }
}

// One writer (CSV reader) and one sampler. Only the dominant recent swap chain feeds the live chart.
public sealed class LiveFrames
{
    private readonly Dictionary<string, (double Sum, int Count)> _intervals = new();
    public void Add(string chain, double ms)
    {
        lock (_intervals)
        {
            var current = _intervals.GetValueOrDefault(chain);
            _intervals[chain] = (current.Sum + ms, current.Count + 1);
        }
    }

    public double? Sample()
    {
        lock (_intervals)
        {
            if (_intervals.Count == 0) return null;
            var current = _intervals.Values.MaxBy(v => v.Count);
            _intervals.Clear();
            return current.Sum / current.Count;
        }
    }
}
