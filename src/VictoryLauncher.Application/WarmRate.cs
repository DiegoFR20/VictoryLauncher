namespace VictoryLauncher.Application;

public sealed class WarmRate
{
    private WarmProgress? _first;
    private WarmProgress _last;
    private TimeSpan _start;
    private TimeSpan _lastChange;
    private int _advances;

    public void Observe(WarmProgress progress, TimeSpan now)
    {
        if (_first is null || progress.Total != _last.Total || progress.Done < _last.Done)
        {
            _first = progress;
            _start = _lastChange = now;
            _advances = 0;
        }
        else if (progress.Done > _last.Done)
        {
            _advances++;
            _lastChange = now;
        }
        _last = progress;
    }

    public (double PerSecond, TimeSpan Remaining)? Estimate(TimeSpan now)
    {
        var seconds = (_lastChange - _start).TotalSeconds;
        if (_first is not { } first || _advances < 2 || seconds < 5 ||
            now - _lastChange > TimeSpan.FromSeconds(15) || _last.Done >= _last.Total)
            return null;
        var rate = (_last.Done - first.Done) / seconds;
        var remaining = (_last.Total - _last.Done) / rate;
        return remaining < TimeSpan.MaxValue.TotalSeconds ? (rate, TimeSpan.FromSeconds(remaining)) : null;
    }
}
