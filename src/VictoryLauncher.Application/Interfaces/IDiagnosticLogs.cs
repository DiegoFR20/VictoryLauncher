using VictoryLauncher.Domain.Models;

namespace VictoryLauncher.Application.Interfaces;

public enum LogSource { Launcher, Engine, Warm }

public sealed record LogFile(LogSource Source, string Name, DateTimeOffset Modified)
{
    public string Caption => Source == LogSource.Launcher ? "Launcher   •   Current session"
        : $"{Source}   •   {Modified:yyyy-MM-dd HH:mm:ss zzz}   •   {Name}";
}

public sealed record LogSnapshot(string[] Lines, bool Truncated);

public interface IDiagnosticLogs
{
    Task<(LogFile[] Files, string Warning)> ListAsync(GameSettings settings);
    Task<LogSnapshot> ReadAsync(GameSettings settings, LogFile file);
    Task ExportAsync(string destination, string report);
}
