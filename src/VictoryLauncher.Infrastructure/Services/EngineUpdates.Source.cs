using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VictoryLauncher.Application;
using VictoryLauncher.Application.Interfaces;
using VictoryLauncher.Domain.Models;
using VictoryLauncher.Infrastructure.Engine;
using static VictoryLauncher.Infrastructure.Services.LocalPath;

namespace VictoryLauncher.Infrastructure.Services;

public sealed partial class EngineUpdates
{
    internal Func<string, string, CancellationToken, Task>? Compile { get; init; }

    public async Task<string> ResolveSourceAsync(string source, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        return await Task.Run(() => PortSource.ResolveAsync(source, timeout.Token), timeout.Token);
    }

    public Task UpdateSourceAsync(GameSettings settings, string revision, CancellationToken token, IProgress<SourceProgress>? progress = null) =>
        Task.Run(async () =>
        {
            progress?.Report(new(SourceStage.Prepare));
            using var lease = EngineProcessManager.AcquireOperation();
            settings.Validate();
            var engine = settings.EngineDirectory;
            RequireIdle(engine);
            if (SaveService.Interrupted(settings)) throw new IOException("Recover saves before updating.");
            var origin = PortSource.Normalize(settings.PortSource);
            if (Path.IsPathFullyQualified(origin) &&
                (Overlaps(Path.Combine(engine, "bin"), origin) || Overlaps(Root(engine), origin)))
                throw new InvalidDataException("Keep the engine installation outside the selected Git clone.");
            progress?.Report(new(SourceStage.Prepare, 33));
            var original = Inventory(engine);
            progress?.Report(new(SourceStage.Prepare, 66));
            var root = Root(engine);
            Directory.CreateDirectory(root);
            RejectLinks(root);
            var state = new Journal(Guid.NewGuid(), revision, "", [], "Fetching", 0);
            var work = Work(engine, state);
            Directory.CreateDirectory(work);
            RejectLinks(work);
            Record(engine, state, "Fetching");
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromMinutes(60));
                var ct = timeout.Token;
                var source = Directory.CreateDirectory(Path.Combine(work, "source")).FullName;
                var target = Path.Combine(work, "target");
                progress?.Report(new(SourceStage.Fetch));
                await PortSource.CheckoutAsync(origin, revision, source, ct,
                    percent => progress?.Report(new(SourceStage.Fetch, Math.Min(percent, 99))));
                progress?.Report(new(SourceStage.Validate));
                void Validate() => ValidateSourceDependencies(engine, source);
                ValidateSourceDependencies(engine, source, percent => progress?.Report(new(SourceStage.Validate, percent)));
                Record(engine, state, "Building");
                progress?.Report(new(SourceStage.Build));
                if (Compile != null) await Compile(source, target, ct);
                else await PortSource.BuildAsync(source, target, ct,
                    percent => progress?.Report(new(SourceStage.Build, Math.Min(percent, 99))));
                progress?.Report(new(SourceStage.VerifyBuild));
                ct.ThrowIfCancellationRequested();
                Validate();
                progress?.Report(new(SourceStage.VerifyBuild, 25));
                var exe = Path.Combine(target, "release", "vodka.exe");
                RejectLinks(exe);
                using (var stream = File.OpenRead(exe))
                {
                    if (stream.Length > 268435456) throw new InvalidDataException("Unexpected executable size.");
                    ValidateImage(stream, "vodka.exe");
                }
                progress?.Report(new(SourceStage.VerifyBuild, 50));
                var digest = Hash(exe);
                if (digest == original["vodka.exe"]) throw new InvalidDataException("Identical build. Nothing changed.");
                progress?.Report(new(SourceStage.VerifyBuild, 75));
                var next = Directory.CreateDirectory(Path.Combine(work, "next")).FullName;
                CopyVerified(exe, Path.Combine(next, "vodka.exe"), digest);
                // Keep every other installed binary in the integrity checks, but never replace it.
                var changes = original.Select(p => new Change(p.Key, p.Value,
                    p.Key == "vodka.exe" ? digest : p.Value)).ToArray();
                CommitChanges(engine, state with { PackageHash = digest }, changes, Validate, ct, progress);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
                or OperationCanceledException or System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                if (Pending(settings))
                {
                    progress?.Report(new(SourceStage.Recovery));
                    Recover(engine);
                }
                throw;
            }
        }, token);

    private void ValidateSourceDependencies(string engine, string source, Action<int>? report = null)
    {
        var bin = Path.Combine(engine, "bin");
        if (_profile != null)
        {
            var checkedCount = 0;
            foreach (var (path, hash) in _profile.LocalDependencies)
            {
                Check(Path.Combine(bin, path), hash);
                report?.Invoke(++checkedCount * 100 / (_profile.LocalDependencies.Count + 1));
            }
            return;
        }

        // Reviewed local runtime baseline. Never execute repository scripts or adopt new hashes from a checkout.
        static string Manifest(string path, params string[] expected)
        {
            RejectLinks(path);
            if (new FileInfo(path).Length > 1048576) throw new InvalidDataException("Oversized manifest.");
            var text = File.ReadAllText(path).Replace("\r\n", "\n");
            var actual = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
            if (!expected.Contains(actual, StringComparer.Ordinal))
                throw new DependencyMismatch(Path.GetFileName(path), actual, expected);
            return text;
        }
        const string runtimes = "5DF58D39DF23EBA4B08F8EE7A9263E53A54F6662BB6856D01DFF96A3CBADE9FF";
        const string shaders = "E4BECB26A3FE8F632E33B5E61602B581046D4074FDCF7587BBEB36ED94E9E099";
        // The second revision only removes the alternate shader mirror. DLL pins below are unchanged.
        Manifest(Path.Combine(source, "scripts", "get-runtimes.ps1"), runtimes,
            "2D0BF8DBB60CAB0138B610B233AC75D46DE487AC7719B84E98F1E1BE60FB6C53");
        report?.Invoke(25);
        var list = Manifest(Path.Combine(source, "scripts", "shader-pack.sha256"), shaders);
        report?.Invoke(50);
        Check(Path.Combine(bin, "SDL3.dll"), "66844F10251CC1C10619ED5D8E4E3224F564900EE6D69BA87D63DE782ADDAE40");
        Check(Path.Combine(bin, "D3D12", "D3D12Core.dll"), "70A6D47D335B4A15180544C01A35B84474522A369DC582D85FE057313A3AEAA0");
        Check(Path.Combine(bin, "fsr", "amd_fidelityfx_loader_dx12.dll"), "E2191D3C0828BE45EB8AFFD4E3EC0378F2293ADC345B772A7170EDCF3B021ECB");
        Check(Path.Combine(bin, "fsr", "amd_fidelityfx_upscaler_dx12.dll"), "AAD4FCCCCB29084A655F9A4F9F613BD22C8C03FB4A0F8840148CC6543B4CCACE");
        Check(Path.Combine(bin, "fsr", "amd_fidelityfx_framegeneration_dx12.dll"), "E6843252F58B0341A0D80F6A20BC0D840643EE95BC48C22CAC08745344577BB6");
        report?.Invoke(75);
        var manifest = Path.Combine(bin, "shader-pack-manifest.json");
        var folder = Path.Combine(bin, "shader-replace");
        RejectLinks(folder);
        if (HasJournal(manifest))
        {
            // Installed v0.7.6 has its own file list, distinct from the bundled fallback.
            using var stream = File.OpenRead(manifest);
            const string knownPack = "67BF726E8BAE7235179EDA23B8C84DC5056081A915A50034754FDD8E76B086EA";
            var actual = Convert.ToHexString(SHA256.HashData(stream));
            if (actual != knownPack) throw new DependencyMismatch(Path.GetFileName(manifest), actual, knownPack);
            stream.Position = 0;
            using var pack = JsonDocument.Parse(stream);
            var files = pack.RootElement.GetProperty("files");
            if (Directory.EnumerateFileSystemEntries(folder).Count() != files.EnumerateObject().Count())
                throw new InvalidDataException("Unexpected shader inventory.");
            foreach (var file in files.EnumerateObject())
                Check(Path.Combine(folder, file.Name), file.Value.GetString()!.ToUpperInvariant());
            return;
        }
        if (Directory.EnumerateFileSystemEntries(folder).Count() != list.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length)
            throw new InvalidDataException("Unexpected shader inventory.");
        foreach (var line in list.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            Check(Path.Combine(bin, "shader-replace", line[66..]), line[..64].ToUpperInvariant());
    }
}
