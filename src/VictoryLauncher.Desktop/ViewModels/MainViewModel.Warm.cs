using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using VictoryLauncher.Application;
using VictoryLauncher.Application.Interfaces;

namespace VictoryLauncher.Desktop.ViewModels;

public partial class MainViewModel
{
    private readonly IWarmHistory _history;
    private WarmRate _rate = new();
    private WarmProgress? _progress;
    private int _historyRequest;

    [ObservableProperty] private WarmRun[] recentRuns = [];
    [ObservableProperty] private string historyNotice = "No preparations recorded.";
    [ObservableProperty] private string estimate = "";

    public async Task LoadHistoryAsync()
    {
        var request = ++_historyRequest;
        try
        {
            var (runs, skipped) = await _history.RecentAsync();
            if (request != _historyRequest) return;
            RecentRuns = runs;
            HistoryNotice = skipped > 0 ? $"Skipped {skipped} unreadable records."
                : runs.Length == 0 ? "No preparations recorded." : "Latest runs across all installations";
        }
        catch (Exception ex)
        {
            if (request == _historyRequest) HistoryNotice = "Cannot read history: " + ex.Message;
        }
    }

    public async Task ExportLogAsync(WarmRun run, string path)
    {
        try
        {
            await _history.ExportAsync(run.Id, path);
            HistoryNotice = "Log exported to " + path;
        }
        catch (Exception ex) { HistoryNotice = "Export failed: " + ex.Message; }
    }

    private async Task PrepareAsync()
    {
        var id = Guid.NewGuid();
        var started = DateTimeOffset.Now;
        var jobs = Jobs;
        var outcome = "Failed";
        int? code = null;
        string? logError = null;
        TextWriter? writer = null;
        using var cancellation = new CancellationTokenSource();
        CurrentWarm = cancellation;
        IsWarming = true;
        Elapsed = "00:00:00";
        Status = "Preparing shaders and pipelines…";
        Unknown = true;
        Percent = 0;
        Counts = "Waiting for counts";
        _progress = null;
        _rate = new();
        _tail.Clear();
        Log = "";
        _clock.Restart();
        _timer.Start();

        // The engine manager serializes callbacks from both output streams.
        void Capture(string line)
        {
            _lines.Writer.TryWrite((_clock.Elapsed, line));
            if (logError != null) return;
            try { writer?.WriteLine(line); }
            catch (Exception ex) { logError = ex.Message; }
        }

        try
        {
            try { writer = _history.CreateLog(id); }
            catch (Exception ex) { logError = ex.Message; }
            code = await _game.WarmAsync(_settings, jobs, Capture, cancellation.Token);
            if (code == 0) outcome = "Completed";
            Status = code == 0 ? "Offline preparation completed" : $"Preparation exited with code {code}";
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            outcome = "Cancelled";
            Status = "Preparation stopped. Cache may be incomplete.";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
            Capture("Launcher: " + ex.Message);
        }
        finally
        {
            _timer.Stop();
            _clock.Stop();
            Drain();
            Unknown = false;
            if (_progress == null) Counts = "No count reported";
            CurrentWarm = null;
            IsWarming = false;
            try { if (writer != null) await writer.DisposeAsync(); }
            catch (Exception ex) { logError = ex.Message; }
        }

        if (logError != null) Status += " Log incomplete: " + logError;
        try
        {
            await _history.SaveAsync(new WarmRun(id, started, _clock.Elapsed, jobs, outcome,
                code, _progress, CachePath, logError == null));
            await LoadHistoryAsync();
        }
        catch (Exception ex) { Status += " Could not save history: " + ex.Message; }
    }
}
