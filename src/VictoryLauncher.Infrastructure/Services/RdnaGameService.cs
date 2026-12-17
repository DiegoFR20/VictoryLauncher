using VictoryLauncher.Application.Interfaces;
using VictoryLauncher.Domain.Models;
using VictoryLauncher.Infrastructure.Engine;

namespace VictoryLauncher.Infrastructure.Services;

public sealed class RdnaGameService : IGameService
{
    private readonly RdnaEnvironmentFactory _environmentFactory;
    private readonly EngineProcessManager _processManager;

    public RdnaGameService(
        RdnaEnvironmentFactory environmentFactory,
        EngineProcessManager processManager)
    {
        _environmentFactory = environmentFactory;
        _processManager = processManager;
    }

    public bool IsRunning => _processManager.IsBusy;

    public bool IsInstalled(GameSettings settings)
    {
        var engine = Path.Combine(
            settings.EngineDirectory, "bin", "vodka.exe");

        var game = GetGameExecutable(settings);

        return File.Exists(engine) && File.Exists(game);
    }

    public Task<int> LaunchAsync(GameSettings settings) =>
        RunAsync(settings, _environmentFactory.CreateLaunch(settings), null, default);

    public Task<int> WarmAsync(GameSettings settings, int jobs, Action<string> output, CancellationToken token) =>
        RunAsync(settings, _environmentFactory.CreateWarm(settings, jobs), output, token);

    private Task<int> RunAsync(GameSettings settings, System.Diagnostics.ProcessStartInfo info,
        Action<string>? output, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!IsInstalled(settings))
            throw new FileNotFoundException("Game or RDNA executable not found.");

        if (SaveService.Interrupted(settings))
            throw new InvalidOperationException("Interrupted restore detected. Open Saves and recover before starting RDNA.");

        EngineUpdates.RequireIdle(settings.EngineDirectory);
        Directory.CreateDirectory(Path.Combine(settings.EngineDirectory, "temp"));
        Directory.CreateDirectory(Path.Combine(settings.EngineDirectory, "runtime", "logs"));
        return _processManager.RunAsync(info, output, token, () => EngineUpdates.RequireIdle(settings.EngineDirectory));
    }

    private static string GetGameExecutable(GameSettings settings)
    {
        return Path.Combine(
            settings.GameDirectory,
            "game_scarlett_master.exe");
    }
}
