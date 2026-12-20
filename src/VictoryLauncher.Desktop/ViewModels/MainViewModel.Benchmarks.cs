using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VictoryLauncher.Application;

namespace VictoryLauncher.Desktop.ViewModels;

public partial class MainViewModel
{
    private readonly IBenchmarkService? _benchmarks;
    [ObservableProperty] private bool gameSession;
    [ObservableProperty] private bool measuring;
    [ObservableProperty] private string monitorPath = BundledMonitor(AppContext.BaseDirectory);

    private static string BundledMonitor(string directory)
    {
        var path = System.IO.Path.Combine(directory, "PresentMon.exe");
        return System.IO.File.Exists(path) ? path : "";
    }
    [ObservableProperty] private string benchmarkStatus = "";
    [ObservableProperty] private BenchmarkRun[] measurements = [];
    [ObservableProperty] private BenchmarkRun? selectedRun;
    [ObservableProperty] private BenchmarkRun? referenceRun;
    [ObservableProperty] private DisplayProfile? recommendation;
    [ObservableProperty] private LivePoint[] samples = [];
    [ObservableProperty] private string liveSummary = "";
    [ObservableProperty] private string[] coreLoads = [];
    private DisplayProfile? _baseline;
    private DisplayProfile? _manual;
    private DisplayProfile CurrentDisplay => new(Resolution, FrameRate, SelectedScale, FrameGeneration);
    public bool CanCapture => GameSession && !Measuring && MonitorPath.Length > 0;
    public bool CanMeasure => !Measuring && _benchmarks != null;
    public bool CanTune => CanMeasure && CanManageFiles && Measurements.Length != 0;
    public bool CanPreview => CanTune && Recommendation != null;
    public bool CanUndoPreview => CanManageFiles && _manual != null && !Measuring;
    public string AdjustmentSummary => Recommendation == null ? "" : $"{_baseline?.Summary}\n→ {Recommendation.Summary}";
    public bool CanExportRun => SelectedRun != null && CanMeasure;

    partial void OnGameSessionChanged(bool value) => UpdateBenchmarkActions();
    partial void OnMeasuringChanged(bool value) => UpdateBenchmarkActions();
    partial void OnMonitorPathChanged(string value) => OnPropertyChanged(nameof(CanCapture));
    partial void OnSelectedRunChanged(BenchmarkRun? value)
    {
        Samples = value?.Metrics.Trace?.Samples ?? [];
        NotifyResults();
    }

    partial void OnSamplesChanged(LivePoint[] value)
    {
        OnPropertyChanged(nameof(AxisSummary));
        var last = value.LastOrDefault();
        CoreLoads = last?.Cores.Select((v, i) => $"CPU {i}   {v:F0}%").ToArray() ?? [];
        if (last == null) { LiveSummary = ""; return; }
        string Metric(double? n, string suffix) => n is double v ? $"{v:F1}{suffix}" : "—";
        LiveSummary = $"{last.Second:F1} s    ·    {Metric(last.Fps, " FPS")}    ·    {Metric(last.FrameMs, " ms")}\n" +
            $"CPU {Metric(last.Cpu, "%")}    GPU {Metric(last.Gpu, "%")}\n" +
            $"RAM {Metric(last.RamMiB, " MiB")}    VRAM {Metric(last.VramMiB, " MiB")}";
    }

    public string AxisSummary => $"0–{Math.Max(30, Samples.LastOrDefault()?.Second ?? 0):F1} s    ·    " +
        $"0–{Math.Max(60, Samples.Max(p => p.Fps) ?? 0):F0} FPS    ·    " +
        $"0–{Math.Max(40, Samples.Max(p => p.FrameMs) ?? 0):F0} ms";

    public string PerformanceEvents
    {
        get
        {
            if (SelectedRun?.Metrics.Trace is not { } trace) return "";
            var rows = trace.Events.Take(12).Select(e =>
                $"{e.Second:F3} s  ·  {Local(e.Kind)}  {e.Value:F1}{(e.Kind == "Stutter" ? " ms" : "%")}" +
                (e.Suspect == null ? "" : $"  ·  {Local("Hypothesis")} · {Local(e.Suspect)}") +
                (e.LogMarkers.Length == 0 ? "" : $"  ·  {Local("Log within ±1 s")} · {string.Join(" / ", e.LogMarkers.Select(Local))}"));
            return $"{Local("Stutter")} × {trace.Stutters}    ·    {Local("FPS drop")} × {trace.Drops}\n" + string.Join("\n", rows);
        }
    }
    partial void OnReferenceRunChanged(BenchmarkRun? value) => NotifyResults();
    partial void OnRecommendationChanged(DisplayProfile? value)
    {
        OnPropertyChanged(nameof(CanPreview));
        OnPropertyChanged(nameof(AdjustmentSummary));
    }

    private void UpdateBenchmarkActions()
    {
        OnPropertyChanged(nameof(CanCapture));
        OnPropertyChanged(nameof(CanMeasure));
        OnPropertyChanged(nameof(CanTune));
        OnPropertyChanged(nameof(CanPreview));
        OnPropertyChanged(nameof(CanUndoPreview));
        OnPropertyChanged(nameof(CanExportRun));
    }

    private void NotifyResults()
    {
        OnPropertyChanged(nameof(PerformanceEvents));
        OnPropertyChanged(nameof(ResultSummary));
        OnPropertyChanged(nameof(ComparisonSummary));
        OnPropertyChanged(nameof(CanExportRun));
    }

    private string Local(string text) => Localization.Translate(text, CurrentLanguage.Tag);

    public string ResultSummary
    {
        get
        {
            if (SelectedRun is not { } run) return Local("No measurements yet.");
            var m = run.Metrics;
            var cpu = run.CpuPercent is double usage ? $"{usage:F1}%" : "—";
            var gpu = m.GpuBusyMs is double busy ? $"{busy:F2} ms" : "—";
            var ram = run.PeakRamMiB is long memory ? $"{memory} MiB" : "—";
            return $"{m.Fps:F1} FPS     ·     1% low   {m.Low1:F1} FPS    ·    0.1% low   {m.LowPoint1?.ToString("F1") ?? "—"}\n" +
                $"P95   {m.P95Ms:F2} ms     ·     P99   {m.P99Ms:F2} ms\n" +
                $"CPU   {cpu}     ·     RAM ↑   {ram}     ·     {Local("GPU busy")}   {gpu}\n" +
                $"{m.Timing}   {m.Frames:N0} / {m.Seconds:F1} s     ·     {Local("Ignored rows")}   {m.Rejected}\n" +
                (run.Display?.Summary ?? Local("Imported CSV")) +
                (run.Hardware == null ? "" : $"\n{run.Hardware.Processor} · {string.Join(", ", run.Hardware.Adapters.Select(a => a.Name + " " + a.DriverVersion))}");
        }
    }

    public string ComparisonSummary
    {
        get
        {
            if (SelectedRun is not { } a || ReferenceRun is not { } b || a.Id == b.Id) return "";
            return $"{b.Metrics.Fps:F1} → {a.Metrics.Fps:F1} FPS    ({a.Metrics.Fps - b.Metrics.Fps:+0.0;-0.0;0})\n" +
                $"1% low   {a.Metrics.Low1 - b.Metrics.Low1:+0.0;-0.0;0} FPS    ·    P99   {a.Metrics.P99Ms - b.Metrics.P99Ms:+0.00;-0.00;0} ms\n" +
                (b.Display?.Summary ?? Local("Imported CSV")) +
                (a.ComparableTo(b) ? "" : "\n" + Local("Hardware, build or timing may differ."));
        }
    }

    private async Task WithMeasurementAsync(Func<Task> operation)
    {
        if (!CanMeasure) return;
        Measuring = true;
        BenchmarkStatus = "";
        try { await operation(); }
        catch (OperationCanceledException) { BenchmarkStatus = "Capture interrupted or timed out."; }
        catch (Exception ex) { BenchmarkStatus = ex.Message; }
        finally { Measuring = false; }
    }

    private async Task ReadHistoryAsync()
    {
        Measurements = await _benchmarks!.HistoryAsync();
        SelectedRun = Measurements.FirstOrDefault();
        ReferenceRun = Measurements.Skip(1).FirstOrDefault();
        Recommendation = null;
    }

    public Task LoadMeasurementsAsync() => WithMeasurementAsync(ReadHistoryAsync);

    public Task ImportFramesAsync(string path) => WithMeasurementAsync(async () =>
    {
        await _benchmarks!.ImportAsync(path, CancellationToken.None);
        await ReadHistoryAsync();
    });

    public Task ExportFramesAsync(string path) => WithMeasurementAsync(async () =>
    {
        if (SelectedRun == null) return;
        await _benchmarks!.ExportAsync(path, SelectedRun, ReferenceRun?.Id == SelectedRun.Id ? null : ReferenceRun);
        BenchmarkStatus = "Report exported. Review before sharing.";
    });

    [RelayCommand(IncludeCancelCommand = true)]
    private Task CaptureAsync(CancellationToken token) => !CanCapture ? Task.CompletedTask : WithMeasurementAsync(async () =>
    {
        BenchmarkStatus = "Measuring for 30 seconds…";
        var snapshot = _settings with { };
        var hardware = await _hardware.InspectAsync();
        token.ThrowIfCancellationRequested();
        if (!GameSession) throw new OperationCanceledException();
        var points = new List<LivePoint>();
        Samples = [];
        var updates = new Progress<LivePoint>(point =>
        {
            if (!CaptureCommand.IsRunning) return;
            points.Add(point);
            Samples = points.ToArray();
        });
        await _benchmarks!.CaptureAsync(MonitorPath, snapshot, hardware, token, updates);
        await ReadHistoryAsync();
        BenchmarkStatus = "Completed";
    });

    [RelayCommand]
    private Task SuggestAsync() => !CanTune ? Task.CompletedTask : WithMeasurementAsync(async () =>
    {
        Recommendation = null;
        var active = _settings;
        var hardware = await _hardware.InspectAsync();
        var hash = await _benchmarks!.EngineHashAsync(active);
        if (!CanManageFiles || active != _settings) return;
        _baseline = CurrentDisplay;
        Recommendation = DisplayTuning.Recommend(hardware, Environment.ProcessorCount, _baseline, hash, Measurements);
        BenchmarkStatus = Recommendation == null ? "No supported change for these measurements." :
            "Review the proposed change before testing.";
    });

    [RelayCommand]
    private void PreviewTuning()
    {
        if (!CanPreview || Recommendation == null) return;
        if (CurrentDisplay != _baseline)
        {
            Recommendation = null;
            BenchmarkStatus = "Settings changed. Recalculate.";
            return;
        }
        _manual ??= CurrentDisplay;
        ReadProfile(Recommendation);
        Recommendation = null;
        BenchmarkStatus = "Preview changes in Graphics. Save or play to keep them.";
        UpdateBenchmarkActions();
    }

    [RelayCommand]
    private void UndoTuning()
    {
        if (!CanUndoPreview || _manual == null) return;
        ReadProfile(_manual);
        _manual = null;
        Recommendation = null;
        BenchmarkStatus = "Preview changes in Graphics. Save or play to keep them.";
        UpdateBenchmarkActions();
    }

    private void ReadProfile(DisplayProfile profile) => ReadGraphics(_settings with
    {
        Resolution = profile.Resolution, UpscalerScale = profile.Scale,
        FrameRate = profile.Limit, FrameGeneration = profile.FrameGeneration
    });
}
