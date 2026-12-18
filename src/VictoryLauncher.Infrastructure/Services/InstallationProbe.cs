using System.Diagnostics;
using VictoryLauncher.Application;
using VictoryLauncher.Application.Interfaces;
using VictoryLauncher.Domain.Models;

namespace VictoryLauncher.Infrastructure.Services;

public sealed class InstallationProbe : IInstallationProbe
{
    public string CachePath(GameSettings settings) => Path.Combine(settings.EngineDirectory, "runtime", "cache");

    public Task<(string Engine, string Storage, string? ProductVersion)> InspectAsync(GameSettings settings) =>
        Task.Run<(string, string, string?)>(() =>
        {
            var bin = Path.Combine(settings.EngineDirectory, "bin");
            var exe = Path.Combine(bin, "vodka.exe");
            var metadata = File.Exists(exe) ? FileVersionInfo.GetVersionInfo(exe) : null;
            var version = metadata == null ? "Executable missing" :
                ReleaseEntry.VersionLabel(metadata.ProductVersion) ?? ReleaseEntry.VersionLabel(metadata.FileVersion)
                ?? EngineUpdates.InstalledLabel(settings.EngineDirectory, exe) ?? "Unknown version";
            var missing = new[] { "SDL3.dll", @"fsr\amd_fidelityfx_loader_dx12.dll", @"D3D12\D3D12Core.dll" }
                .Where(file => !File.Exists(Path.Combine(bin, file))).ToArray();
            var label = $"RDNA {version}";
            var engine = $"{label}   •   " +
                (missing.Length == 0 ? "SDL3, FSR loader and D3D12 core found" : "Missing: " + string.Join(", ", missing));
            var path = CachePath(settings);
            try
            {
                var drive = new DriveInfo(Path.GetPathRoot(path)!);
                var scan = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
                var size = Directory.Exists(path)
                    ? $"{new DirectoryInfo(path).EnumerateFiles("*", scan).Sum(f => f.Length) / 1048576d:N1} MiB cached"
                    : "Cache directory not found";
                return (engine, $"{size}   •   {drive.AvailableFreeSpace / 1073741824d:N1} GiB free", version);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return (engine, "Storage unavailable: " + ex.Message, version);
            }
        });
}
