using System.Security.Cryptography;
using System.Text.Json;
using VictoryLauncher.Application.Interfaces;
using VictoryLauncher.Domain.Models;
using VictoryLauncher.Infrastructure.Engine;
using static VictoryLauncher.Infrastructure.Services.LocalPath;

namespace VictoryLauncher.Infrastructure.Services;

public sealed partial class EngineUpdates : IEngineUpdates
{
    private sealed record Change(string Name, string Before, string After);
    private sealed record Journal(Guid Id, string Tag, string PackageHash, Change[] Files, string Phase, int Position);
    private readonly Action<string>? _checkpoint;

    public EngineUpdates() { }
    internal EngineUpdates(ReleaseProfile profile, Action<string>? checkpoint = null)
    {
        _profile = profile;
        _checkpoint = checkpoint;
    }

    private static string Root(string engine) => Path.Combine(Path.GetFullPath(engine), ".victory-updates");
    private static string PendingPath(string engine) => Path.Combine(Root(engine), "pending.json");
    private static string Last(string engine) => Path.Combine(Root(engine), "installed.json");
    private static string Work(string engine, Journal journal) => Path.Combine(Root(engine), journal.Id.ToString("N"));

    public bool Pending(GameSettings settings) => HasJournal(PendingPath(settings.EngineDirectory));
    public bool CanRollback(GameSettings settings) => !Pending(settings) && HasJournal(Last(settings.EngineDirectory));

    private static bool HasJournal(string path)
    {
        try { RejectLinks(path); return true; }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return false; }
    }

    internal static void RequireIdle(string engine)
    {
        if (HasJournal(PendingPath(engine)))
            throw new InvalidOperationException("Pending update. Recover it in Updates before continuing.");
    }

    private static string Hash(string path)
    {
        RejectLinks(path);
        using var input = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(input));
    }

    private static void Check(string path, string expected)
    {
        if (Hash(path) != expected) throw new InvalidDataException("SHA-256 mismatch: " + Path.GetFileName(path));
    }

    private static void Persist(string path, Journal value)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(file, value);
            file.Flush(true);
        }
        File.Move(temp, path, true);
    }

    internal static string? InstalledLabel(string engine, string exe)
    {
        try
        {
            if (File.Exists(PendingPath(engine)) || !Directory.Exists(Root(engine))) return null;
            if (File.Exists(Last(engine))) return Match(Read(Last(engine)), Hash(exe));

            // Rollback removes installed.json. Only an unambiguous prior commit can identify the restored file.
            RejectLinks(Root(engine));
            string? digest = null;
            string? label = null;
            foreach (var folder in Directory.EnumerateDirectories(Root(engine)))
            {
                if (!Guid.TryParseExact(Path.GetFileName(folder), "N", out var id)) continue;
                var path = Path.Combine(folder, "committed.json");
                if (!File.Exists(path)) continue;
                var state = Read(path);
                if (state.Id != id || Match(state, digest ??= Hash(exe)) is not { } candidate) continue;
                if (label != null && label != candidate) return null;
                label = candidate;
            }
            return label;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException)
        {
            return null;
        }

        string? Match(Journal state, string digest)
        {
            var binary = state.Files.SingleOrDefault(f => f.Name.Equals("vodka.exe", StringComparison.OrdinalIgnoreCase));
            if (state.Phase != "Committed" || binary == null || binary.After != digest) return null;
            return state.Tag is { Length: 40 } tag && tag.All(char.IsAsciiHexDigit)
                ? SourceVersion(Path.Combine(Work(engine, state), "source"), tag)
                : VictoryLauncher.Application.ReleaseEntry.VersionLabel(state.Tag);
        }
    }

    // The port's release process checks these manifests. The root workspace has a separate crate version.
    private static string? SourceVersion(string source, string revision)
    {
        static string ReadText(string path)
        {
            RejectLinks(path);
            if (new FileInfo(path).Length > 1024 * 1024) throw new InvalidDataException("Unexpected manifest size.");
            return File.ReadAllText(path);
        }

        static string? JsonVersion(string path)
        {
            using var document = JsonDocument.Parse(ReadText(path));
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object && root.TryGetProperty("version", out var value)
                && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }

        if (!revision.Equals(ReadText(Path.Combine(source, ".git", "HEAD")).Trim(), StringComparison.OrdinalIgnoreCase))
            return null;
        var launcher = Path.Combine(source, "launcher");
        var tauri = Path.Combine(launcher, "src-tauri");
        var version = JsonVersion(Path.Combine(launcher, "package.json"));
        if (version == null || version != JsonVersion(Path.Combine(tauri, "tauri.conf.json"))) return null;
        var manifest = ReadText(Path.Combine(tauri, "Cargo.toml"));
        var match = System.Text.RegularExpressions.Regex.Match(manifest,
            """(?m)^version[ \t]*=[ \t]*"([^"\r\n]+)"[ \t]*\r?$""");
        return match.Success && match.Groups[1].Value == version
            ? VictoryLauncher.Application.ReleaseEntry.VersionLabel(version) : null;
    }

    private static Journal Read(string path)
    {
        RejectLinks(path);
        var state = JsonSerializer.Deserialize<Journal>(File.ReadAllBytes(path));
        if (state == null || state.Id == Guid.Empty || state.Files == null ||
            state.Files.Any(f => f == null || !BinaryName(f.Name) || f.Before?.Length != 64 || f.After?.Length != 64) ||
            state.Files.Select(f => f.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != state.Files.Length)
            throw new InvalidDataException("Invalid update journal. Manual inspection required.");
        return state;
    }

    private void Record(string engine, Journal state, string phase, int position = 0)
    {
        Persist(PendingPath(engine), state with { Phase = phase, Position = position });
        _checkpoint?.Invoke(phase);
    }

    public Task InstallAsync(GameSettings settings, EngineRelease release, Stream package, CancellationToken token) =>
        Task.Run(() =>
        {
            using var lease = EngineProcessManager.AcquireOperation();
            settings.Validate();
            var engine = settings.EngineDirectory;
            RequireIdle(engine);
            if (SaveService.Interrupted(settings)) throw new IOException("Recover saves before updating.");
            ReleaseCatalog.Validate(release);
            RequireProfile(release);
            var original = Inventory(engine);
            var root = Root(engine);
            Directory.CreateDirectory(root);
            RejectLinks(root);
            var state = new Journal(Guid.NewGuid(), release.Tag, release.Sha256.ToUpperInvariant(), [], "Starting", 0);
            var work = Work(engine, state);
            Directory.CreateDirectory(work);
            RejectLinks(work);
            Record(engine, state, "Downloading");
            try
            {
                Stage(package, release, work, token);
                Record(engine, state, "Downloaded");
                var changes = Extract(work, state.PackageHash, original, token);
                ValidateProfile(engine, release, changes);
                CommitChanges(engine, state, changes, () => ValidateProfile(engine, release, changes), token);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException)
            {
                if (Pending(settings)) Recover(engine);
                throw;
            }
        }, token);

    private void CommitChanges(string engine, Journal state, Change[] changes, Action validate, CancellationToken token,
        IProgress<SourceProgress>? progress = null)
    {
        var work = Work(engine, state);
        state = state with { Files = changes };
        progress?.Report(new(SourceStage.Backup));
        Record(engine, state, "BackingUp");
        Backup(engine, work, changes, token, progress);
        Record(engine, state, "Prepared");
        progress?.Report(new(SourceStage.Backup, (changes.Length + 1) * 100 / (changes.Length + 2)));
        validate();
        progress?.Report(new(SourceStage.Install));
        Switch(engine, state, false, token, progress);
        progress?.Report(new(SourceStage.FinalizeUpdate));
        validate();
        progress?.Report(new(SourceStage.FinalizeUpdate, 33));
        // Commit point: recovery must now complete publication, never revert a committed version.
        Record(engine, state, "Committed");
        progress?.Report(new(SourceStage.FinalizeUpdate, 66));
        Publish(engine, state);
    }

    public Task RecoverAsync(GameSettings settings) => Task.Run(() =>
    {
        using var lease = EngineProcessManager.AcquireOperation();
        if (Pending(settings)) Recover(settings.EngineDirectory);
    });

    public Task RollbackAsync(GameSettings settings) => Task.Run(() =>
    {
        using var lease = EngineProcessManager.AcquireOperation();
        var engine = settings.EngineDirectory;
        RequireIdle(engine);
        if (SaveService.Interrupted(settings)) throw new IOException("Recover saves before rollback.");
        if (!HasJournal(Last(engine))) return;
        var state = Read(Last(engine));
        RejectLinks(Work(engine, state));
        if (state.Phase != "Committed") throw new InvalidDataException("Unexpected rollback record.");
        ValidateSet(engine, state, false);
        foreach (var file in state.Files) Check(Path.Combine(Work(engine, state), "original", file.Name), file.Before);
        Record(engine, state, "RollbackRequested");
        Recover(engine);
    });

    private void Recover(string engine)
    {
        var state = Read(PendingPath(engine));
        RejectLinks(Work(engine, state));
        switch (state.Phase)
        {
            case "Fetching": case "Building": case "Downloading": case "Downloaded": case "BackingUp": case "Prepared":
                // These phases never change active files. Keep staging for inspection.
                break;
            case "Replacing": case "Replaced": case "Reverting": case "Reverted": case "RollbackRequested":
                Switch(engine, state, true, CancellationToken.None);
                if (HasJournal(Last(engine)) && Read(Last(engine)).Id == state.Id) File.Delete(Last(engine));
                break;
            case "Committed":
                Publish(engine, state);
                return;
            default:
                throw new InvalidDataException("Unknown update state. Manual inspection required.");
        }
        Persist(Path.Combine(Work(engine, state), "recovered.json"), state with { Phase = "Recovered" });
        File.Delete(PendingPath(engine));
    }

    private static void Publish(string engine, Journal state)
    {
        ValidateSet(engine, state, false);
        var committed = state with { Phase = "Committed" };
        Persist(Path.Combine(Work(engine, state), "committed.json"), committed);
        Persist(Last(engine), committed);
        File.Delete(PendingPath(engine));
    }

    private static void ValidateSet(string engine, Journal state, bool original)
    {
        var current = Inventory(engine);
        if (current.Count != state.Files.Length || state.Files.Any(f =>
            !current.TryGetValue(f.Name, out var value) || value != (original ? f.Before : f.After)))
            throw new InvalidDataException("Engine files differ from the verified inventory.");
    }

    private void Switch(string engine, Journal state, bool revert, CancellationToken token, IProgress<SourceProgress>? progress = null)
    {
        var work = Work(engine, state);
        RejectLinks(work);
        var current = Inventory(engine);
        progress?.Report(new(SourceStage.Install, 25));
        if (current.Count != state.Files.Length) throw new InvalidDataException("Engine file list changed.");
        foreach (var file in state.Files)
        {
            if (!current.TryGetValue(file.Name, out var hash) || (hash != file.Before && hash != file.After))
                throw new InvalidDataException("Unknown engine state. Preserving all copies.");
            Check(Path.Combine(work, "original", file.Name), file.Before);
        }
        progress?.Report(new(SourceStage.Install, 50));
        for (var i = 0; i < state.Files.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var file = state.Files[i];
            var target = Path.Combine(engine, "bin", file.Name);
            var desired = revert ? file.Before : file.After;
            var actual = Hash(target);
            if (actual == desired) continue;
            if (actual != (revert ? file.After : file.Before)) throw new IOException("Engine changed during update.");
            var source = Path.Combine(work, revert ? "original" : "next", file.Name);
            var temp = Path.Combine(work, Guid.NewGuid().ToString("N") + ".swap");
            CopyVerified(source, temp, desired);
            Record(engine, state, revert ? "Reverting" : "Replacing", i);
            EngineProcessManager.EnsureEngineIsNotRunning();
            Check(target, actual);
            File.Replace(temp, target, null);
            _checkpoint?.Invoke(revert ? "RollbackSwap" : "FileSwap");
            Check(target, desired);
            Record(engine, state, revert ? "Reverted" : "Replaced", i);
        }
        progress?.Report(new(SourceStage.Install, 75));
        ValidateSet(engine, state, revert);
    }
}
