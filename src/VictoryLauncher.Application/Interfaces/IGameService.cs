using VictoryLauncher.Domain.Models;

namespace VictoryLauncher.Application.Interfaces;

public interface IGameService
{
    bool IsInstalled(GameSettings settings);

    bool IsRunning { get; }

    Task<int> LaunchAsync(GameSettings settings);

    Task<int> WarmAsync(GameSettings settings, int jobs, Action<string> output, CancellationToken token);
}
