using System.Diagnostics;
using System.Text;
using System.Threading.Channels;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VictoryLauncher.Application;
using VictoryLauncher.Application.Interfaces;
using VictoryLauncher.Domain.Models;

namespace VictoryLauncher.Desktop.ViewModels;

public enum OperationState { Neutral, Working, Success, Warning, Error }

public partial class MainViewModel : ObservableObject
{
    [ObservableProperty] private OperationState feedback;

    private void Report(string message, OperationState state)
    {
        Status = message;
        Feedback = state;
    }

    private readonly IGameService _game;
    private readonly ISettingsService _store;
    private readonly IInstallationProbe _probe;
    private GameSettings _settings;
    private readonly Stopwatch _clock = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Channel<(TimeSpan At, string Text)> _lines = Channel.CreateBounded<(TimeSpan, string)>(
        new BoundedChannelOptions(2000) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly StringBuilder _tail = new();
    private bool _valid = true;
    internal CancellationTokenSource? CurrentWarm { get; private set; }

    [ObservableProperty] private string status = "Ready";
    [ObservableProperty] private string installation = "Checking installation…";
    [ObservableProperty] private string storage = "Checking storage…";
    [ObservableProperty] private string engine = "";
    [ObservableProperty] private bool installed;
    [ObservableProperty] private bool isRunning;
    [ObservableProperty] private bool isWarming;
    [ObservableProperty] private string resolution = "";
    [ObservableProperty] private int frameRate;
    [ObservableProperty] private bool frameGeneration;
    [NotifyPropertyChangedFor(nameof(ScaleSummary))]
    [ObservableProperty] private string quality = "";
    [ObservableProperty] private int jobs = 8;
    [ObservableProperty] private string log = "";
    [ObservableProperty] private string elapsed = "00:00:00";
    [ObservableProperty] private string counts = "No count reported";
    [ObservableProperty] private double percent;
    [ObservableProperty] private bool unknown;
    [ObservableProperty] private string lastSession = "No session this launch";

    public string CachePath => _valid ? _probe.CachePath(_settings) : "Unavailable";
    private double _originalScale;
    private double SelectedScale => Scales.GetValueOrDefault(Quality, _originalScale);
    public string ScaleSummary => $"Render scale   {SelectedScale:P1}";
    public string[] Resolutions { get; } = ["1920x1080", "2560x1440", "3840x2160"];
    public int[] FrameRates { get; } = [30, 60];
    public int[] JobOptions { get; } = [1, 2, 4, 8];
    private static readonly Dictionary<string, double> Scales = new()
    {
        ["Native"] = 1, ["Quality"] = 2d/3, ["Balanced"] = 1d/1.7, ["Performance"] = 0.5
    };
    public IEnumerable<string> QualityModes => Scales.ContainsValue(_originalScale)
        ? Scales.Keys : Scales.Keys.Append("Custom");

    public MainViewModel(IGameService game, ISettingsService store, IInstallationProbe probe, IWarmHistory history, IHardwareProbe hardware, ISaveService saves, IGameGraphics gameGraphics, IDiagnosticLogs diagnostics,
        IEngineUpdates updates, IReleaseCatalog catalog, IBenchmarkService? benchmarks = null)
    {
        _benchmarks = benchmarks;
        _updates = updates;
        _catalog = catalog;
        _diagnostics = diagnostics;
        RecordEvent("Launcher initialized");
        _saves = saves;
        _gameGraphics = gameGraphics;
        _game = game;
        _history = history;
        _hardware = hardware;
        _probe = probe;
        _store = store;
        try { _settings = store.Load(); }
        catch (Exception ex)
        {
            _settings = new();
            _valid = false;
            Status = "Check config/settings.json and restart. File preserved. " + ex.Message;
        }
        GitSource = _settings.PortSource ?? "";
        if (_settings.PreviousDisplay is { } previous)
            _manual = new(previous.Resolution, previous.Limit, previous.Scale, previous.FrameGeneration);
        _originalScale = _settings.UpscalerScale;
        CheckJournal();
        RestorePaths();
        ReadGraphics(_settings);
        _timer.Tick += (_, _) => Drain();
    }

    public UiLanguage CurrentLanguage => Localization.Resolve(_settings.Language);

    public bool ChangeLanguage(UiLanguage language)
    {
        if (!CanEdit()) return false;
        try
        {
            var candidate = _settings with { Language = language.Tag };
            _store.Save(candidate);
            _settings = candidate;
            OnPropertyChanged(nameof(CurrentLanguage));
            NotifyResults();
            return true;
        }
        catch (Exception ex) { Status = ex.Message; return false; }
    }

    private void ReadGraphics(GameSettings settings)
    {
        _originalScale = settings.UpscalerScale;
        Resolution = settings.Resolution;
        FrameRate = settings.FrameRate;
        FrameGeneration = settings.FrameGeneration;
        Quality = Scales.FirstOrDefault(x => x.Value == settings.UpscalerScale).Key ?? "Custom";
    }

    [RelayCommand]
    private void Defaults() => ReadGraphics(new());

    private bool CanEdit() => _valid && !IsRunning && !SavingPaths;
    private bool CanRun() => CanEdit() && !UpdatePending && !PathsChanged && Installed && !_game.IsRunning;

    private void UpdateCommands()
    {
        UpdateBenchmarkActions();
        OnPropertyChanged(nameof(CanCheckSource));
        OnPropertyChanged(nameof(CanApplySource));
        OnPropertyChanged(nameof(CanManageUpdates));
        OnPropertyChanged(nameof(CanInspectPackage));
        OnPropertyChanged(nameof(CanManageFiles));
        SavePathsCommand.NotifyCanExecuteChanged();
        PlayCommand.NotifyCanExecuteChanged();
        WarmCommand.NotifyCanExecuteChanged();
        SaveSettingsCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    public Task RefreshAsync() => Task.WhenAll(RefreshInstallationAsync(), RefreshHardwareAsync());

    private int _installationRequest;

    private async Task RefreshInstallationAsync()
    {
        if (!_valid) { Installation = "Configuration unavailable"; return; }
        CheckJournal();
        var request = ++_installationRequest;
        var snapshot = _settings;
        DetectedVersion = "Unavailable";
        InstalledNumber = null;
        Engine = "";
        Installed = _game.IsInstalled(snapshot);
        Installation = Installed ? "Game and RDNA found" : "Game or RDNA missing";
        UpdateCommands();
        try
        {
            var report = await _probe.InspectAsync(snapshot);
            if (request == _installationRequest && ReferenceEquals(snapshot, _settings))
            {
                (Engine, Storage) = (report.Engine, report.Storage);
                DetectedVersion = report.ProductVersion ?? "Unknown version";
                InstalledNumber = ReleaseEntry.ParseNumber(DetectedVersion.Split('-', '+')[0]);
            }
        }
        catch (Exception ex) { if (ReferenceEquals(snapshot, _settings)) Storage = "Scan unavailable: " + ex.Message; }
    }

    private void Apply()
    {
        _settings.PreviousDisplay = _manual == null ? null :
            new(_manual.Resolution, _manual.Limit, _manual.Scale, _manual.FrameGeneration);
        _settings.Resolution = Resolution;
        _settings.FrameRate = FrameRate;
        _settings.FrameGeneration = FrameGeneration;
        _settings.UpscalerScale = SelectedScale;
        _settings.Validate();
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void SaveSettings()
    {
        try { Apply(); _store.Save(_settings); Status = "Settings saved for the next launch."; }
        catch (Exception ex) { Status = ex.Message; }
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task PlayAsync() => RunAsync(false);

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task WarmAsync() => RunAsync(true);

    private async Task RunAsync(bool warm)
    {
        if (!CanRun()) return;
        IsRunning = true;
        UpdateCommands();
        try
        {
            Apply();
            if (!warm)
            {
                _store.Save(_settings);
                Status = "Running game…";
                var session = Stopwatch.StartNew();
                GameSession = true;
                var code = await _game.LaunchAsync(_settings);
                LastSession = $"Last session   {session.Elapsed:hh\\:mm\\:ss}";
                Status = code == 0 ? "Game closed" : $"Game exited with code {code}";
                return;
            }

            await PrepareAsync();
        }
        catch (Exception ex) { Status = ex.Message; }
        finally
        {
            GameSession = false;
            if (CaptureCommand.IsRunning) CaptureCommand.Cancel();
            IsRunning = false;
            UpdateCommands();
            if (!RefreshCommand.IsRunning) await RefreshCommand.ExecuteAsync(null);
        }
    }

    internal void Cancel(CancellationTokenSource? operation)
    {
        if (operation is null || operation != CurrentWarm) return;
        Status = "Stopping preparation…";
        operation.Cancel();
    }

    private void Drain()
    {
        Elapsed = _clock.Elapsed.ToString(@"hh\:mm\:ss");
        var changed = false;
        for (var i = 0; i < 2000 && _lines.Reader.TryRead(out var sample); i++)
        {
            var line = sample.Text;
            changed = true;
            _tail.AppendLine(line);
            if (_tail.Length > 64000) _tail.Remove(0, _tail.Length - 48000);
            if (WarmProgress.Parse(line) is not { } progress) continue;
            _progress = progress;
            _rate.Observe(progress, sample.At);
            Unknown = false;
            Percent = progress.Percent;
            Counts = $"{progress.Done:N0} / {progress.Total:N0}   •   {Percent:F1}%";
        }
        Estimate = _clock.IsRunning && _rate.Estimate(_clock.Elapsed) is { } estimate
            ? $"{estimate.PerSecond:N1}/s   •   ~{estimate.Remaining:g} remaining"
            : "";
        if (changed) Log = _tail.ToString();
    }
}
