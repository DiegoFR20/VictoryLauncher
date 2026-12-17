using VictoryLauncher.Domain.Models;

namespace VictoryLauncher.Application.Interfaces;

public interface IInstallationProbe
{
    string CachePath(GameSettings settings);
    Task<(string Engine, string Storage, string? ProductVersion)> InspectAsync(GameSettings settings);
}
