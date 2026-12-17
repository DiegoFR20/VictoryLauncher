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

public readonly record struct SourceProgress(SourceStage Stage, int? Percent = null);
public enum SourceStage { Prepare, Fetch, Validate, Build, VerifyBuild, Backup, Install, FinalizeUpdate, Recovery }

public interface IEngineUpdates
{
    Task<string> ResolveSourceAsync(string source, CancellationToken token);
    Task UpdateSourceAsync(GameSettings settings, string revision, CancellationToken token, IProgress<SourceProgress>? progress = null);
    Task<PackageInspection> DownloadAndInspectAsync(GameSettings settings, EngineRelease release, CancellationToken token, IProgress<long>? progress = null);
    Task<PackageInspection> InspectAsync(GameSettings settings, EngineRelease release, string archive, CancellationToken token);
    Task InstallAsync(GameSettings settings, EngineRelease release, Stream package, CancellationToken token);
    Task RecoverAsync(GameSettings settings);
    Task RollbackAsync(GameSettings settings);
    bool Pending(GameSettings settings);
    bool CanRollback(GameSettings settings);
}
