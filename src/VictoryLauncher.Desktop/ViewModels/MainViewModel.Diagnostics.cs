using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VictoryLauncher.Application;
using VictoryLauncher.Application.Interfaces;

namespace VictoryLauncher.Desktop.ViewModels;

public partial class MainViewModel
{
    private readonly IDiagnosticLogs _diagnostics;
    private readonly Queue<string> _session = new();
    private static readonly LogFile SessionFile = new(LogSource.Launcher, "", default);
    private Task _pendingRead = Task.CompletedTask;
    private int _scanId;
    private int _readId;
    private (string Text, string Level)[] _records = [];
    private bool _clipped;
    private int _events;

    public string[] Levels { get; } = ["All", "Error", "Warning", "Info", "Debug", "Other"];
    [ObservableProperty] private LogFile[] logFiles = [SessionFile];
    [ObservableProperty] private LogFile? selectedLog;
    [ObservableProperty] private string logFilter = "";
    [ObservableProperty] private string logLevel = "All";
    [ObservableProperty] private string logPreview = "";
    [ObservableProperty] private string logNotice = "";
    [ObservableProperty] private string logWarning = "";
    [ObservableProperty] private bool canExportReport;
    [ObservableProperty] private string exportNotice = "";

    partial void OnStatusChanged(string value)
    {
        Feedback = OperationState.Neutral;
        RecordEvent(value);
    }

    private void RecordEvent(string value)
    {
        if (_session.Count == 300) _session.Dequeue();
        _session.Enqueue($"[{DateTimeOffset.Now:HH:mm:ss.fff zzz}] {value}");
        _events++;
        if (SelectedLog == SessionFile) ShowSession();
    }

    private void ResetDiagnostics()
    {
        _scanId++;
        _readId++;
        SelectedLog = null;
        LogFiles = [SessionFile];
        LogWarning = ExportNotice = "";
    }

    [RelayCommand]
    private async Task RefreshLogsAsync()
    {
        var scan = ++_scanId;
        if (!_valid) { SelectedLog = SessionFile; return; }
        try
        {
            var (files, warning) = await _diagnostics.ListAsync(_settings);
            if (scan != _scanId) return;
            var prior = SelectedLog;
            LogWarning = warning;
            SelectedLog = null;
            LogFiles = [SessionFile, .. files];
            SelectedLog = LogFiles.FirstOrDefault(x => x.Source == prior?.Source && x.Name == prior.Name)
                ?? files.FirstOrDefault() ?? SessionFile;
            await _pendingRead;
        }
        catch (Exception ex)
        {
            if (scan == _scanId) LogWarning = DiagnosticText.HidePaths(ex.Message);
        }
    }

    partial void OnSelectedLogChanged(LogFile? value)
    {
        var request = ++_readId;
        CanExportReport = false;
        _pendingRead = Task.CompletedTask;
        _records = [];
        LogPreview = LogNotice = ExportNotice = "";
        if (value == null) return;
        if (value == SessionFile) ShowSession();
        else _pendingRead = LoadLogAsync(value, request);
    }

    private async Task LoadLogAsync(LogFile file, int request)
    {
        LogNotice = "Reading log…";
        try
        {
            var snapshot = await _diagnostics.ReadAsync(_settings, file);
            if (request != _readId) return;
            Display(snapshot.Lines, snapshot.Truncated);
        }
        catch (Exception ex)
        {
            if (request == _readId) LogNotice = "Read failed: " + DiagnosticText.HidePaths(ex.Message);
        }
    }

    private void ShowSession() => Display(_session, _events > _session.Count);

    private void Display(IEnumerable<string> lines, bool clipped)
    {
        _records = lines.Select(line => (DiagnosticText.HidePaths(line), DiagnosticText.Level(line))).ToArray();
        _clipped = clipped;
        CanExportReport = true;
        FilterLogs();
    }

    partial void OnLogFilterChanged(string value) => FilterLogs();
    partial void OnLogLevelChanged(string value) => FilterLogs();

    private void FilterLogs()
    {
        if (!CanExportReport) return;
        var matches = _records.Where(r => (LogLevel == "All" || r.Level == LogLevel)
            && r.Text.Contains(LogFilter, StringComparison.OrdinalIgnoreCase)).Select(r => r.Text).ToArray();
        LogPreview = string.Join(Environment.NewLine, matches);
        LogNotice = $"{matches.Length} of {_records.Length} lines" + (_clipped ? "   •   Recent excerpt only" : "");
        ExportNotice = "";
    }

    public async Task ExportDiagnosticsAsync(string destination)
    {
        if (!CanExportReport || SelectedLog is not { } source) return;
        var hardware = string.Join(Environment.NewLine, HardwareRows.Select(row => $"{row.Label}: {row.Value}"));
        var report = $"Victory Launcher   •   {DateTimeOffset.Now:O}\n{Installation}\n{Engine}\n{hardware}\n" +
            $"Source: {source.Source}   •   Level: {LogLevel}   •   {LogNotice}\n\n{LogPreview}";
        try
        {
            await _diagnostics.ExportAsync(destination, DiagnosticText.HidePaths(report));
            ExportNotice = "Report exported. Review before sharing.";
        }
        catch (Exception ex) { ExportNotice = "Export failed: " + DiagnosticText.HidePaths(ex.Message); }
    }
}
