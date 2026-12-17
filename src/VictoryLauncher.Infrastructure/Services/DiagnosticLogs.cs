using System.Text;
using VictoryLauncher.Application.Interfaces;
using VictoryLauncher.Domain.Models;

namespace VictoryLauncher.Infrastructure.Services;

public sealed class DiagnosticLogs(string warmDirectory) : IDiagnosticLogs
{
    private const int MaxBytes = 256 * 1024;
    private const int MaxLines = 1500;

    private string Folder(GameSettings settings, LogSource source) => source switch
    {
        LogSource.Engine => Path.Combine(settings.EngineDirectory, "runtime", "logs"),
        LogSource.Warm => warmDirectory,
        _ => throw new ArgumentException("Unknown log source.")
    };

    private static bool Allowed(string name) =>
        name.Length > 0 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
        name.EndsWith(".log", StringComparison.OrdinalIgnoreCase);

    public Task<(LogFile[] Files, string Warning)> ListAsync(GameSettings settings) => Task.Run(() =>
    {
        var files = new List<LogFile>();
        var warnings = new List<string>();
        foreach (var source in new[] { LogSource.Engine, LogSource.Warm })
        {
            try
            {
                var folder = Folder(settings, source);
                LocalPath.RejectLinks(folder);
                var logs = new DirectoryInfo(folder).EnumerateFiles("*.log")
                    .Where(f => Allowed(f.Name) && !f.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    .OrderByDescending(f => f.LastWriteTimeUtc).Take(30);
                files.AddRange(logs.Select(f => new LogFile(source, f.Name, f.LastWriteTimeUtc)));
            }
            catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException) { }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                warnings.Add($"{source} logs unavailable.");
            }
        }
        return (files.OrderByDescending(f => f.Modified).ToArray(), string.Join(" ", warnings));
    });

    public Task<LogSnapshot> ReadAsync(GameSettings settings, LogFile file) => Task.Run(() =>
    {
        if (!Allowed(file.Name)) throw new InvalidDataException("Invalid log name.");
        var path = Path.Combine(Folder(settings, file.Source), file.Name);
        LocalPath.RejectLinks(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var length = stream.Length;
        var offset = Math.Max(0, length - MaxBytes);
        stream.Position = offset;
        var bytes = new byte[(int)(length - offset)];
        var read = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        var text = Encoding.UTF8.GetString(bytes, 0, read).TrimStart('\uFEFF');
        using var reader = new StringReader(text);
        if (offset > 0) reader.ReadLine(); // Never show a clipped first record.
        var lines = new Queue<string>();
        var truncated = offset > 0;
        while (reader.ReadLine() is { } line)
        {
            if (lines.Count == MaxLines) { lines.Dequeue(); truncated = true; }
            lines.Enqueue(line);
        }
        return new LogSnapshot(lines.ToArray(), truncated);
    });

    public async Task ExportAsync(string destination, string report)
    {
        await using var stream = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await stream.WriteAsync(Encoding.UTF8.GetBytes(report));
    }
}
