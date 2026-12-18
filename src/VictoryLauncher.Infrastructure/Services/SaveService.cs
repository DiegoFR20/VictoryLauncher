using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using static VictoryLauncher.Infrastructure.Services.LocalPath;
using VictoryLauncher.Application.Interfaces;
using VictoryLauncher.Domain.Models;
using VictoryLauncher.Infrastructure.Engine;

namespace VictoryLauncher.Infrastructure.Services;

public sealed partial class SaveService(string backupRoot) : ISaveService
{
    internal Action<string>? BeforePublish { get; init; }
    private sealed record Manifest(SaveBackup Backup, Dictionary<string, string> Hashes);

    public string SavePath(GameSettings settings) => ActivePath(settings);

    internal static string ActivePath(GameSettings settings) =>
        Path.GetFullPath(Path.Combine(settings.EngineDirectory, "runtime", "data", "7952987A", "saves"));

    public string BackupPath(GameSettings settings)
    {
        var source = SavePath(settings).ToUpperInvariant();
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
        var target = Path.GetFullPath(Path.Combine(backupRoot, key));
        if (Overlaps(target, source))
            throw new InvalidOperationException("Backup and save directories must be separate.");
        return target;
    }

    public Task<SaveInventory> InspectAsync(GameSettings settings) => Task.Run(() =>
    {
        var source = SavePath(settings);
        var root = BackupPath(settings);
        var hasLive = Exists(source);
        var files = hasLive ? Entries(source).OfType<FileInfo>().ToArray() : [];
        var backups = new List<SaveBackup>();
        var unreadable = 0;
        if (Exists(root))
        {
            foreach (var folder in Directory.EnumerateDirectories(root))
            {
                if (!Guid.TryParseExact(Path.GetFileName(folder), "N", out var id)) continue;
                try { backups.Add(ReadManifest(folder, id).Backup); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
                {
                    unreadable++;
                }
            }
        }
        return new SaveInventory(files.Length, files.Length == 0 ? null : files.Max(f => f.LastWriteTimeUtc),
            backups.OrderByDescending(b => b.Created).ToArray(), unreadable,
            hasLive ? null : backups.Where(b => FilePairExists(source, b.Id)).MaxBy(b => b.Created));
    });

    // Both siblings coexist only between the two renames of a restore.
    internal static bool Interrupted(GameSettings settings)
    {
        var live = ActivePath(settings);
        var parent = Path.GetDirectoryName(live)!;
        if (Directory.Exists(live) || !Directory.Exists(parent)) return false;
        return Directory.EnumerateDirectories(parent, "saves.previous-*")
            .Any(path => Guid.TryParseExact(path[(live.Length + ".previous-".Length)..], "N", out var id)
                && FilePairExists(live, id));
    }

    private static bool FilePairExists(string live, Guid id) =>
        Exists($"{live}.previous-{id:N}") && Exists($"{live}.staging-{id:N}");

    public Task<SaveBackup> BackupAsync(GameSettings settings, string name) => Task.Run(() =>
    {
        using var lease = EngineProcessManager.AcquireOperation();
        EngineUpdates.RequireIdle(settings.EngineDirectory);
        return Create(settings, string.IsNullOrWhiteSpace(name) ? "Manual backup" : name.Trim()).Backup;
    });

    public Task VerifyAsync(GameSettings settings, Guid id) => Task.Run(() =>
    {
        var folder = Path.Combine(BackupPath(settings), id.ToString("N"));
        Verify(Path.Combine(folder, "files"), ReadManifest(folder, id));
    });

    public Task RestoreAsync(GameSettings settings, Guid id) => Task.Run(() =>
    {
        using var lease = EngineProcessManager.AcquireOperation();
        EngineUpdates.RequireIdle(settings.EngineDirectory);
        var live = SavePath(settings);
        var folder = Path.Combine(BackupPath(settings), id.ToString("N"));
        var selected = ReadManifest(folder, id);
        var payload = Path.Combine(folder, "files");
        Verify(payload, selected);

        var hasCurrent = Exists(live);
        var safety = hasCurrent && Entries(live).OfType<FileInfo>().Any() ? Create(settings, "Before restore") : null;
        var nonce = (safety?.Backup.Id ?? Guid.NewGuid()).ToString("N");
        var staged = live + ".staging-" + nonce;
        var previous = live + ".previous-" + nonce;
        CopyTree(payload, staged);
        BeforePublish?.Invoke(staged);
        Verify(staged, selected);
        if (safety != null) Verify(live, safety);
        EngineProcessManager.EnsureEngineIsNotRunning();

        // Keep both renames on the same volume. Never remove the original tree.
        if (hasCurrent) Directory.Move(live, previous);
        try
        {
            if (safety != null) Verify(previous, safety);
            else if (hasCurrent && Entries(previous).OfType<FileInfo>().Any()) throw new IOException("Save files changed during restore.");
            EngineProcessManager.EnsureEngineIsNotRunning();
            Directory.Move(staged, live);
        }
        catch
        {
            if (hasCurrent)
            {
                try { Directory.Move(previous, live); }
                catch (Exception ex) { throw new IOException($"Rollback failed. Original saves preserved at {previous}", ex); }
            }
            throw;
        }
    });

    private Manifest Create(GameSettings settings, string name)
    {
        var source = SavePath(settings);
        if (!Exists(source)) throw new DirectoryNotFoundException("Save directory not found.");
        var hashes = HashTree(source);
        var count = hashes.Values.Count(hash => hash.Length != 0);
        if (count == 0) throw new InvalidDataException("No save files to back up.");
        var backup = new SaveBackup(Guid.NewGuid(), DateTimeOffset.UtcNow, name, count);
        var manifest = new Manifest(backup, hashes);
        var root = BackupPath(settings);
        Exists(root);
        var final = Path.Combine(root, backup.Id.ToString("N"));
        var temp = final + ".pending";
        var files = Path.Combine(temp, "files");
        CopyTree(source, files);
        Verify(files, manifest);
        Verify(source, manifest);
        BeforePublish?.Invoke(temp);
        File.WriteAllText(Path.Combine(temp, "manifest.json"), JsonSerializer.Serialize(manifest));
        var saved = ReadManifest(temp, backup.Id);
        Verify(files, saved);
        Directory.Move(temp, final);
        return saved;
    }

    private static Manifest ReadManifest(string folder, Guid id)
    {
        var path = Path.Combine(folder, "manifest.json");
        RejectLinks(path);
        return ParseManifest(File.ReadAllText(path), id);
    }

    private static Manifest ParseManifest(string json, Guid? id)
    {
        var manifest = JsonSerializer.Deserialize<Manifest>(json);
        if (manifest?.Backup == null || (id.HasValue && manifest.Backup.Id != id) || manifest.Hashes == null || manifest.Backup.FileCount < 1 ||
            manifest.Hashes.Values.Count(hash => !string.IsNullOrEmpty(hash)) != manifest.Backup.FileCount)
            throw new InvalidDataException("Invalid backup manifest.");
        return manifest;
    }

    // Only names discovered on disk are used for copies. Manifest keys never become paths.
    private static void Verify(string root, Manifest manifest)
    {
        var actual = HashTree(root);
        if (actual.Count != manifest.Hashes.Count ||
            actual.Any(p => !manifest.Hashes.TryGetValue(p.Key, out var expected) || p.Value != expected))
            throw new InvalidDataException("Backup verification failed. File list or SHA-256 mismatch.");
    }

    private static Dictionary<string, string> HashTree(string root)
    {
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in Entries(root))
        {
            var key = Path.GetRelativePath(root, entry.FullName);
            if (entry is DirectoryInfo) hashes.Add(key, "");
            else
            {
                using var input = File.OpenRead(entry.FullName);
                hashes.Add(key, Convert.ToHexString(SHA256.HashData(input)));
            }
        }
        return hashes;
    }

    private static void CopyTree(string root, string destination)
    {
        if (Exists(destination)) throw new IOException("Destination already exists.");
        Directory.CreateDirectory(destination);
        foreach (var entry in Entries(root))
        {
            var path = Path.Combine(destination, Path.GetRelativePath(root, entry.FullName));
            if (entry is DirectoryInfo) Directory.CreateDirectory(path);
            else File.Copy(entry.FullName, path, overwrite: false);
        }
    }

    private static IEnumerable<FileSystemInfo> Entries(string folder)
    {
        RejectLinks(folder);
        foreach (var item in new DirectoryInfo(folder).EnumerateFileSystemInfos())
        {
            if (item.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("Links are not allowed in save trees.");
            yield return item;
            if (item is DirectoryInfo)
                foreach (var child in Entries(item.FullName)) yield return child;
        }
    }

    private static bool Exists(string path)
    {
        try { RejectLinks(path); return true; }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return false; }
    }

}

internal static class LocalPath
{
    internal static bool Overlaps(string first, string second)
    {
        static string Prefix(string path) =>
            Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var a = Prefix(first);
        var b = Prefix(second);
        return a.StartsWith(b, StringComparison.OrdinalIgnoreCase) ||
               b.StartsWith(a, StringComparison.OrdinalIgnoreCase);
    }

    internal static void RejectLinks(string path)
    {
        var parent = Path.GetDirectoryName(path);
        if (parent != null) RejectLinks(parent);
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("Linked directories are not allowed.");
    }
}
