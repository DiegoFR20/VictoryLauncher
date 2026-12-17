using System.IO;
using System.Text.Json;
using VictoryLauncher.Domain.Models;

namespace VictoryLauncher.Desktop;

internal sealed record LocalProfile
{
    internal static LocalProfile Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "launch.json");
        if (!File.Exists(path)) return new();
        var profile = JsonSerializer.Deserialize<LocalProfile>(File.ReadAllText(path)) ?? throw new InvalidDataException(path);
        profile.Settings.Validate();
        if (!Path.IsPathFullyQualified(profile.BackupDirectory)) throw new InvalidDataException(path);
        return profile;
    }

    public string Title { get; init; } = "Victory Launcher";
    public string GameDirectory { get; init; } = new GameSettings().GameDirectory;
    public string EngineDirectory { get; init; } = new GameSettings().EngineDirectory;
    public string BackupDirectory { get; init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VictoryLauncher", "Backups");
    internal GameSettings Settings => new() { GameDirectory = GameDirectory, EngineDirectory = EngineDirectory };
}
