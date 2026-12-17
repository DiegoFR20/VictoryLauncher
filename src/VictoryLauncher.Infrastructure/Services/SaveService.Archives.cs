using System.IO.Compression;
using System.Text.Json;
using VictoryLauncher.Application.Interfaces;
using VictoryLauncher.Domain.Models;
using VictoryLauncher.Infrastructure.Engine;
using static VictoryLauncher.Infrastructure.Services.LocalPath;

namespace VictoryLauncher.Infrastructure.Services;

public sealed partial class SaveService
{
    private const int MaxEntries = 10000;
    private const long MaxBytes = 1024L * 1024 * 1024;
    private const int MaxManifest = 4 * 1024 * 1024;

    public Task ExportAsync(GameSettings settings, Guid id, string destination) => Task.Run(() =>
    {
        using var lease = EngineProcessManager.AcquireOperation();
        EngineUpdates.RequireIdle(settings.EngineDirectory);
        var folder = Path.Combine(BackupPath(settings), id.ToString("N"));
        var manifest = ReadManifest(folder, id);
        var source = Path.Combine(folder, "files");
        Verify(source, manifest);
        var target = Path.GetFullPath(destination);
        if (!target.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith(SavePath(settings) + "\\", StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith(Path.GetFullPath(backupRoot) + "\\", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose a new ZIP outside saves and managed backups.");
        RejectLinks(Path.GetDirectoryName(target)!);
        var temp = target + "." + Guid.NewGuid().ToString("N") + ".partial";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                zip.CreateEntryFromFile(Path.Combine(folder, "manifest.json"), "manifest.json");
                foreach (var item in Entries(source))
                {
                    var key = "files/" + Path.GetRelativePath(source, item.FullName).Replace('\\', '/');
                    if (item is DirectoryInfo) zip.CreateEntry(key + "/");
                    else zip.CreateEntryFromFile(item.FullName, key, CompressionLevel.Fastest);
                }
            }
            using (var zip = ZipFile.OpenRead(temp))
                ReadPackage(zip, null);
            File.Move(temp, target);
        }
        finally { File.Delete(temp); }
    });

    public Task<SaveBackup> ImportAsync(GameSettings settings, string archive) => Task.Run(() =>
    {
        using var lease = EngineProcessManager.AcquireOperation();
        EngineUpdates.RequireIdle(settings.EngineDirectory);
        var root = BackupPath(settings);
        Exists(root);
        RejectLinks(Path.GetFullPath(archive));
        var id = Guid.NewGuid();
        var final = Path.Combine(root, id.ToString("N"));
        var pending = final + ".pending";
        var files = Path.Combine(pending, "files");
        using var zip = ZipFile.OpenRead(archive);
        // Reject corrupt content before creating a pending directory.
        var source = ReadPackage(zip, null);
        ReadPackage(zip, files);
        Verify(files, source);
        var backup = new SaveBackup(id, DateTimeOffset.UtcNow, $"Imported • {source.Backup.Created.LocalDateTime:g}", source.Backup.FileCount);
        File.WriteAllText(Path.Combine(pending, "manifest.json"), JsonSerializer.Serialize(new Manifest(backup, source.Hashes)));
        Verify(files, ReadManifest(pending, id));
        Directory.Move(pending, final);
        return backup;
    });

    private static Manifest ReadPackage(ZipArchive zip, string? destination)
    {
        var metadata = zip.GetEntry("manifest.json");
        if (metadata == null || metadata.Length > MaxManifest || zip.Entries.Count > MaxEntries + 1)
            throw new InvalidDataException("Missing or oversized Victory backup manifest.");
        using var reader = new StreamReader(metadata.Open());
        var manifest = ParseManifest(reader.ReadToEnd(), null);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var remaining = MaxBytes;
        var items = new List<(ZipArchiveEntry Entry, string Relative, string Hash)>();
        foreach (var entry in zip.Entries)
        {
            if (entry == metadata) continue;
            if (!entry.FullName.StartsWith("files/", StringComparison.Ordinal) ||
                (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0 ||
                ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000)
                throw new InvalidDataException("Unexpected ZIP entry or link.");
            var directory = entry.FullName.EndsWith('/');
            var name = entry.FullName[6..];
            if (directory) name = name[..^1];
            var parts = name.Split('/');
            var relative = string.Join('\\', parts);
            if (parts.Length > 64 || parts.Any(InvalidPart) || !seen.Add(relative) ||
                !manifest.Hashes.TryGetValue(relative, out var hash) || hash == null ||
                directory != (hash.Length == 0) || (directory && entry.Length != 0))
                throw new InvalidDataException("Unsafe path or unexpected file in backup.");
            remaining -= entry.Length;
            if (remaining < 0) throw new InvalidDataException("Backup exceeds 1 GiB.");
            items.Add((entry, relative, hash));
        }
        if (items.Count != manifest.Hashes.Count) throw new InvalidDataException("Incomplete backup.");
        foreach (var (entry, relative, hash) in items)
        {
            var path = destination == null ? null : Path.Combine(destination, relative);
            if (hash.Length == 0)
            {
                if (path != null) Directory.CreateDirectory(path);
                continue;
            }
            using var input = entry.Open();
            if (path != null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                input.CopyTo(output);
                if (output.Length != entry.Length) throw new InvalidDataException("Truncated file.");
            }
            else if (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(input)) != hash)
                throw new InvalidDataException("ZIP verification failed.");
        }
        return manifest;
    }

    private static bool InvalidPart(string part)
    {
        if (part.Length is 0 or > 255 || part.EndsWith('.') || part.EndsWith(' ') ||
            part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return true;
        var stem = part.Split('.')[0].TrimEnd().ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) &&
                "0123456789¹²³".Contains(stem[3]));
    }
}
