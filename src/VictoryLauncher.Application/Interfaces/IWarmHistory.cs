namespace VictoryLauncher.Application.Interfaces;

public sealed record WarmRun(Guid Id, DateTimeOffset Started, TimeSpan Duration, int Jobs,
    string Outcome, int? ExitCode, WarmProgress? Progress, string CachePath, bool LogComplete)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string Summary => $"{Started.LocalDateTime:g}   •   {Outcome}" +
        (ExitCode is int code ? $" ({code})" : "") + $"   •   {Duration:hh\\:mm\\:ss}   •   {Jobs} jobs" +
        (Progress is { } p ? $"   •   {p.Done:N0}/{p.Total:N0} pipelines" : "") +
        (LogComplete ? "" : "   •   Incomplete log");
}

public interface IWarmHistory
{
    TextWriter CreateLog(Guid id);
    Task SaveAsync(WarmRun run);
    Task<(WarmRun[] Runs, int Skipped)> RecentAsync();
    Task ExportAsync(Guid id, string destination);
}
