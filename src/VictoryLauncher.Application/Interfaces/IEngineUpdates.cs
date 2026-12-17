using VictoryLauncher.Domain.Models;

namespace VictoryLauncher.Application.Interfaces;

public sealed record EngineRelease(string Tag, string Notes, Uri Asset, string Sha256, long Length);

public interface IReleaseCatalog
{
    Task<ReleaseEntry[]> HistoryAsync(CancellationToken token);
    Task<EngineRelease> LatestAsync(CancellationToken token);
}

public enum PackageStatus { IncompatibleLayout, UnverifiedDependencies, Verified }

public sealed record PackageInspection(PackageStatus Status, int CheckedFiles);

public interface IEngineUpdates
{
    Task<string> ResolveSourceAsync(string source, CancellationToken token);
    Task UpdateSourceAsync(GameSettings settings, string revision, CancellationToken token);
    Task<PackageInspection> DownloadAndInspectAsync(GameSettings settings, EngineRelease release, CancellationToken token);
    Task<PackageInspection> InspectAsync(GameSettings settings, EngineRelease release, string archive, CancellationToken token);
    Task InstallAsync(GameSettings settings, EngineRelease release, Stream package, CancellationToken token);
    Task RecoverAsync(GameSettings settings);
    Task RollbackAsync(GameSettings settings);
    bool Pending(GameSettings settings);
    bool CanRollback(GameSettings settings);
}
