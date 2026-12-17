using System.IO.Compression;
using VictoryLauncher.Application.Interfaces;
using static VictoryLauncher.Infrastructure.Services.LocalPath;

namespace VictoryLauncher.Infrastructure.Services;

public sealed partial class EngineUpdates
{
    // First supported layout: an exact set of existing top-level binaries. Never unpack paths from ZIP metadata.
    private static bool BinaryName(string name) =>
        !string.IsNullOrWhiteSpace(name) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
        (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));

    private static Dictionary<string, string> Inventory(string engine)
    {
        var bin = Path.Combine(engine, "bin");
        RejectLinks(bin);
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in Directory.EnumerateFiles(bin).Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(path);
            if (BinaryName(name)) files.Add(name, Hash(path));
        }
        if (!files.ContainsKey("vodka.exe")) throw new InvalidDataException("Missing vodka.exe.");
        return files;
    }

    private void Transfer(Stream input, string target, long length, string phase, CancellationToken token)
    {
        using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var buffer = new byte[81920];
        while (length > 0)
        {
            token.ThrowIfCancellationRequested();
            var count = input.Read(buffer, 0, (int)Math.Min(length, buffer.Length));
            if (count == 0) throw new InvalidDataException("Incomplete asset.");
            output.Write(buffer, 0, count);
            length -= count;
            _checkpoint?.Invoke(phase);
        }
        if (input.ReadByte() != -1) throw new InvalidDataException("Unexpected extra bytes.");
        output.Flush(true);
    }

    private void Stage(Stream package, EngineRelease release, string work, CancellationToken token)
    {
        var temp = Path.Combine(work, "download.partial");
        Transfer(package, temp, release.Length, "DownloadChunk", token);
        Check(temp, release.Sha256.ToUpperInvariant());
        File.Move(temp, Path.Combine(work, "release.zip"));
        _checkpoint?.Invoke("ArchiveRenamed");
    }

    private Change[] Extract(string work, string expected, Dictionary<string, string> original, CancellationToken token)
    {
        using var file = File.OpenRead(Path.Combine(work, "release.zip"));
        if (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file)) != expected)
            throw new InvalidDataException("Staged package changed.");
        file.Position = 0;
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);
        if (!SupportedLayout(zip, original))
            throw new InvalidDataException("Unsupported inventory. No dependencies may be omitted or added.");
        var folder = Path.Combine(work, "next");
        Directory.CreateDirectory(folder);
        var changes = new List<Change>();
        foreach (var entry in zip.Entries)
        {
            var name = entry.FullName;
            var before = original[name];
            using var input = entry.Open();
            var path = Path.Combine(folder, name);
            Transfer(input, path, entry.Length, "ExtractionChunk", token);
            using var image = File.OpenRead(path);
            ValidateImage(image, name);
            changes.Add(new Change(name, before, Hash(path)));
        }
        return changes.ToArray();
    }

    private static void CopyVerified(string source, string destination, string hash)
    {
        RejectLinks(source);
        using (var input = File.OpenRead(source))
        using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            input.CopyTo(output);
            output.Flush(true);
        }
        Check(destination, hash);
    }

    private void Backup(string engine, string work, Change[] changes, CancellationToken token,
        IProgress<SourceProgress>? progress)
    {
        var completed = 0;
        var original = Path.Combine(work, "original");
        Directory.CreateDirectory(original);
        foreach (var file in changes)
        {
            token.ThrowIfCancellationRequested();
            CopyVerified(Path.Combine(engine, "bin", file.Name), Path.Combine(original, file.Name), file.Before);
            _checkpoint?.Invoke("BackupFile");
            progress?.Report(new(SourceStage.Backup, ++completed * 100 / (changes.Length + 2)));
        }

        // User data is never a replacement target. Preserve an independent pre-update snapshot.
        var data = Path.Combine(engine, "runtime", "data");
        if (HasJournal(data)) Snapshot(data, Path.Combine(work, "data"), token);
    }

    private static void Snapshot(string source, string destination, CancellationToken token)
    {
        RejectLinks(source);
        Directory.CreateDirectory(destination);
        foreach (var entry in new DirectoryInfo(source).EnumerateFileSystemInfos())
        {
            token.ThrowIfCancellationRequested();
            RejectLinks(entry.FullName);
            var target = Path.Combine(destination, entry.Name);
            if (entry is DirectoryInfo) Snapshot(entry.FullName, target, token);
            else CopyVerified(entry.FullName, target, Hash(entry.FullName));
        }
    }
}
