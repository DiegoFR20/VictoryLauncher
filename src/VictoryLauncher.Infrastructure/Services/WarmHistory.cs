using System.Text.Json;
using VictoryLauncher.Application.Interfaces;

namespace VictoryLauncher.Infrastructure.Services;

public sealed class WarmHistory(string directory) : IWarmHistory
{
    private string LogPath(Guid id) => Path.Combine(directory, $"{id:N}.log");

    public TextWriter CreateLog(Guid id)
    {
        Directory.CreateDirectory(directory);
        return new StreamWriter(new FileStream(LogPath(id), FileMode.CreateNew, FileAccess.Write, FileShare.Read));
    }

    public async Task SaveAsync(WarmRun run)
    {
        Directory.CreateDirectory(directory);
        var target = Path.Combine(directory, $"{run.Id:N}.json");
        var temp = target + ".tmp";
        await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            await JsonSerializer.SerializeAsync(stream, run);
        File.Move(temp, target);
    }

    public Task<(WarmRun[] Runs, int Skipped)> RecentAsync() => Task.Run(() =>
    {
        var runs = new List<WarmRun>();
        var skipped = 0;
        if (Directory.Exists(directory))
        {
            foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
            {
                if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var id)) continue;
                try
                {
                    var run = JsonSerializer.Deserialize<WarmRun>(File.ReadAllText(path));
                    if (run is null || run.Id != id || run.Started == default || string.IsNullOrWhiteSpace(run.Outcome))
                        skipped++;
                    else runs.Add(run);
                }
                catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
                {
                    skipped++;
                }
            }
        }
        return (runs.OrderByDescending(x => x.Started).Take(20).ToArray(), skipped);
    });

    public async Task ExportAsync(Guid id, string destination)
    {
        await using var source = File.OpenRead(LogPath(id));
        await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await source.CopyToAsync(output);
    }
}
