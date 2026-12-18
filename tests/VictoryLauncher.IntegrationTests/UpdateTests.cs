using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using VictoryLauncher.Application.Interfaces;
using VictoryLauncher.Infrastructure.Engine;
using VictoryLauncher.Infrastructure.Services;

namespace VictoryLauncher.IntegrationTests;

public partial class LauncherTests
{
    private sealed class FixedRelease(EngineRelease release) : IReleaseCatalog
    {
        public Task<VictoryLauncher.Application.ReleaseEntry[]> HistoryAsync(CancellationToken token) =>
            Task.FromResult<VictoryLauncher.Application.ReleaseEntry[]>([]);
        public Task<EngineRelease> LatestAsync(CancellationToken token) => Task.FromResult(release);
    }

    private sealed class OfflineReleases : IReleaseCatalog
    {
        public Task<VictoryLauncher.Application.ReleaseEntry[]> HistoryAsync(CancellationToken token) =>
            throw new InvalidOperationException("Offline");
        public Task<EngineRelease> LatestAsync(CancellationToken token) => throw new InvalidOperationException("Offline");
    }
    private static IReleaseCatalog OfflineCatalog { get; } = new OfflineReleases();

    private sealed class AssetHandler(Stream data, string destination) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.RequestUri!.AbsoluteUri == AssetUrl)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found)
                    { RequestMessage = request, Headers = { Location = new Uri(destination) } });
            Assert.Equal("release-assets.githubusercontent.com", request.RequestUri.Host);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { RequestMessage = request, Content = new StreamContent(data) });
        }
    }

    private sealed class InterruptedAsset(byte[] bytes, CancellationTokenSource? cancel) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            if (Position == 0) return base.ReadAsync(buffer[..32], token);
            cancel?.Cancel();
            token.ThrowIfCancellationRequested();
            throw new IOException("Connection lost.");
        }
    }

    [Theory]
    [InlineData("success")]
    [InlineData("cancel")]
    [InlineData("disconnect")]
    [InlineData("redirect")]
    [InlineData("digest")]
    [InlineData("size")]
    public async Task TemporaryDownloadNeverChangesInstallation(string scenario)
    {
        var baseline = FakeInstallation();
        var temp = Directory.CreateDirectory(Path.Combine(_root, "download")).FullName;
        var (release, data) = Package();
        using var cancel = new CancellationTokenSource();
        if (scenario == "digest") release = release with { Sha256 = new string('a', 64) };
        if (scenario == "size") release = release with { Length = release.Length + 1 };
        using var client = new HttpClient(new AssetHandler(scenario is "cancel" or "disconnect"
            ? new InterruptedAsset(data.ToArray(), scenario == "cancel" ? cancel : null) : data,
            scenario == "redirect" ? "https://example.org/bad" : "https://release-assets.githubusercontent.com/test"));
        var bytes = new ByteProgress();
        var task = new EngineUpdates().DownloadAndInspectAsync(Settings, release, client, temp, cancel.Token, bytes);
        if (scenario == "success") Assert.Equal(PackageStatus.UnverifiedDependencies, (await task).Status);
        else if (scenario == "cancel") await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        else if (scenario == "disconnect") await Assert.ThrowsAsync<IOException>(() => task);
        else await Assert.ThrowsAsync<InvalidDataException>(() => task);
        if (scenario == "success") Assert.Equal(release.Length, bytes.Total);
        Assert.Empty(Directory.EnumerateFileSystemEntries(temp));
        Assert.False(Directory.Exists(UpdateRoot));
        foreach (var (path, hash) in baseline) Assert.Equal(hash, Digest(path));
    }
    private sealed class ByteProgress : IProgress<long>
    {
        public long Total { get; private set; }
        public void Report(long value) { Assert.True(value > Total); Total = value; }
    }

    private const string AssetUrl = "https://github.com/VGLALALA/vodka-rdna/releases/download/v2.0.1/vodka-rdna-win64.zip";
    // Read local build/runtime outputs only as inert test bytes. No game or RDNA files.
    private static readonly string SampleExe = Path.Combine(AppContext.BaseDirectory, "VictoryLauncher.Desktop.exe");
    private static readonly string SampleDll = Path.Combine(
        System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "hostpolicy.dll");
    private static readonly ReleaseProfile Profile = new("v2.0.1",
        new Dictionary<string, string> { ["vodka.exe"] = Digest(SampleExe), ["SDL3.dll"] = Digest(SampleDll) },
        new Dictionary<string, string>
        {
            ["fsr/provider.dll"] = Convert.ToHexString(SHA256.HashData("old bin/fsr/provider.dll"u8))
        });

    [Fact]
    public async Task IdentifiesOnlyMatchingCompletedInstallations()
    {
        FakeInstallation();
        var probe = new InstallationProbe();
        async Task<string?> Detect() => (await probe.InspectAsync(Settings)).ProductVersion;
        Assert.Equal("Unknown version", await Detect());
        Directory.CreateDirectory(UpdateRoot);
        var path = Path.Combine(UpdateRoot, "installed.json");
        void Record(string tag, string phase = "Committed") =>
            File.WriteAllText(path, JsonSerializer.Serialize(new
            {
                Id = Guid.NewGuid(), Tag = tag, Phase = phase, PackageHash = Digest(Bin("vodka.exe")),
                Files = new[] { new { Name = "vodka.exe", Before = new string('0', 64), After = Digest(Bin("vodka.exe")) } }
            }));
        Record("v2.1.0-rc.1+build");
        Assert.Equal("v2.1.0-rc.1+build", await Detect());
        var other = Settings with { EngineDirectory = Path.Combine(_root, "other") };
        Assert.Equal("Executable missing", (await probe.InspectAsync(other)).ProductVersion);
        Record("v2.1.0", "Starting");
        Assert.Equal("Unknown version", await Detect());
        Record(new string('a', 40));
        Assert.Equal("Unknown version", await Detect());
        using var record = JsonDocument.Parse(File.ReadAllText(path));
        var folder = Directory.CreateDirectory(Path.Combine(UpdateRoot, record.RootElement.GetProperty("Id").GetGuid().ToString("N")));
        var source = Path.Combine(folder.FullName, "source");
        var head = Path.Combine(Directory.CreateDirectory(Path.Combine(source, ".git")).FullName, "HEAD");
        var launcher = Path.Combine(source, "launcher");
        var tauri = Directory.CreateDirectory(Path.Combine(launcher, "src-tauri")).FullName;
        var package = Path.Combine(launcher, "package.json");
        var config = Path.Combine(tauri, "tauri.conf.json");
        File.WriteAllText(head, new string('b', 40));
        File.WriteAllText(Path.Combine(tauri, "Cargo.toml"), "[package]\nversion = \"2.3.4-pre.5\"\n");
        File.WriteAllText(package, """{"version":"2.3.4-pre.5"}""");
        File.Copy(package, config);
        Assert.Equal("Unknown version", await Detect());
        File.WriteAllText(head, new string('a', 40) + "\n");
        Assert.Equal("2.3.4-pre.5", await Detect());
        File.WriteAllText(config, """{"version":"2.3.4"}""");
        Assert.Equal("Unknown version", await Detect());
        File.Copy(package, config, true);
        File.Move(path, Path.Combine(folder.FullName, "committed.json"));
        Assert.Equal("2.3.4-pre.5", await Detect());
        File.AppendAllText(Bin("vodka.exe"), "changed");
        Assert.Equal("Unknown version", await Detect());
        File.WriteAllText(path, "{");
        Assert.Equal("Unknown version", await Detect());
        Assert.Equal("{", File.ReadAllText(path));
    }

    private sealed class SimulatedInterruption : Exception { }
    private static EngineUpdates StopAt(string checkpoint) => new(Profile, step =>
    {
        if (step == checkpoint) throw new SimulatedInterruption();
    });

    private string Bin(string name) => Path.Combine(_root, "bin", name);
    private string UpdateRoot => Path.Combine(_root, ".victory-updates");

    private Dictionary<string, string> FakeInstallation()
    {
        var files = new[] { "bin/vodka.exe", "bin/SDL3.dll", "bin/bindings.ini", "bin/fsr/provider.dll",
            "runtime/data/7952987A/settings.ini", "runtime/data/7952987A/saves/slot",
            "runtime/cache/pipelines", "config/settings.json", "play.ps1", "environment.ps1" };
        var hashes = new Dictionary<string, string>();
        foreach (var file in files)
        {
            var path = Path.GetFullPath(Path.Combine(_root, file));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "old " + file);
            hashes[path] = Digest(path);
        }
        return hashes;
    }

    private static string Digest(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static (EngineRelease Release, MemoryStream Body) Package(params string[] names)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
            foreach (var name in names.Length == 0 ? new[] { "vodka.exe", "SDL3.dll" } : names)
            {
                using var output = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
                output.Write(File.ReadAllBytes(name.EndsWith(".dll") ? SampleDll : SampleExe));
            }
        stream.Position = 0;
        return (new("v2.0.1", "Fixture", new Uri(AssetUrl),
            Convert.ToHexString(SHA256.HashData(stream.ToArray())), stream.Length), stream);
    }

    [Theory]
    [InlineData("DownloadChunk")]
    [InlineData("ArchiveRenamed")]
    [InlineData("ExtractionChunk")]
    [InlineData("BackupFile")]
    [InlineData("Prepared")]
    [InlineData("Replacing")]
    [InlineData("FileSwap")]
    [InlineData("Replaced")]
    [InlineData("Committed")]
    public async Task ReopensJournalAndRecoversWithoutMixingFiles(string point)
    {
        var baseline = FakeInstallation();
        var (release, body) = Package();
        await Assert.ThrowsAsync<SimulatedInterruption>(() => StopAt(point).InstallAsync(Settings, release, body, default));
        var restarted = new EngineUpdates(Profile);
        Assert.True(restarted.Pending(Settings));
        Assert.Throws<InvalidOperationException>(() => EngineUpdates.RequireIdle(_root));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Saves.BackupAsync(Settings, "blocked"));
        await restarted.RecoverAsync(Settings);
        await new EngineUpdates(Profile).RecoverAsync(Settings);
        Assert.False(restarted.Pending(Settings));
        if (point == "Committed")
        {
            Assert.True(restarted.CanRollback(Settings));
            Assert.Equal(Digest(SampleExe), Digest(Bin("vodka.exe")));
            var probe = new InstallationProbe();
            Assert.Equal(System.Diagnostics.FileVersionInfo.GetVersionInfo(SampleExe).ProductVersion,
                (await probe.InspectAsync(Settings)).ProductVersion);
            await restarted.RollbackAsync(Settings);
            Assert.Equal("Unknown version", (await probe.InspectAsync(Settings)).ProductVersion);
        }
        foreach (var (path, hash) in baseline) Assert.Equal(hash, Digest(path));
    }

    [Fact]
    public async Task RollbackSurvivesAnotherInterruptionAndPreservesNewSaves()
    {
        var baseline = FakeInstallation();
        var (release, body) = Package();
        await new EngineUpdates(Profile).InstallAsync(Settings, release, body, default);
        var work = Directory.GetDirectories(UpdateRoot).Single();
        var slot = Path.Combine("7952987A", "saves", "slot");
        var live = Path.Combine(_root, "runtime", "data", slot);
        Assert.Equal(baseline[live], Digest(Path.Combine(work, "data", slot)));
        File.WriteAllText(live, "player progress after upgrade");
        baseline[live] = Digest(live);
        await Assert.ThrowsAsync<SimulatedInterruption>(() => StopAt("RollbackSwap").RollbackAsync(Settings));
        var restarted = new EngineUpdates(Profile);
        await restarted.RecoverAsync(Settings);
        await restarted.RollbackAsync(Settings);
        Assert.False(restarted.CanRollback(Settings));
        foreach (var (path, hash) in baseline) Assert.Equal(hash, Digest(path));
    }

    [Theory]
    [InlineData("bad-hash")]
    [InlineData("bad-origin")]
    [InlineData("bad-path")]
    [InlineData("truncated")]
    [InlineData("cancelled")]
    public async Task RejectsInvalidAssetsBeforeActivation(string failure)
    {
        var baseline = FakeInstallation();
        var (release, body) = failure == "bad-path" ? Package("../vodka.exe", "SDL3.dll") : Package();
        using var cancel = new CancellationTokenSource();
        if (failure == "bad-hash") release = release with { Sha256 = new string('0', 64) };
        if (failure == "bad-origin") release = release with { Asset = new Uri("https://example.org/release.zip") };
        if (failure == "truncated") body.SetLength(25);
        var updater = new EngineUpdates(Profile, step => { if (step == "DownloadChunk" && failure == "cancelled") cancel.Cancel(); });
        var error = await Record.ExceptionAsync(() => updater.InstallAsync(Settings, release, body, cancel.Token));
        Assert.True(error is InvalidDataException or OperationCanceledException);
        Assert.False(updater.Pending(Settings));
        Assert.False(File.Exists(Path.Combine(_root, "vodka.exe")));
        foreach (var (path, hash) in baseline) Assert.Equal(hash, Digest(path));
    }

    [Fact]
    public async Task UnexpectedLiveFileStopsRecoveryAndKeepsEvidence()
    {
        FakeInstallation();
        var (release, body) = Package();
        await Assert.ThrowsAsync<SimulatedInterruption>(() => StopAt("FileSwap").InstallAsync(Settings, release, body, default));
        File.WriteAllText(Bin("vodka.exe"), "external change");
        var updater = new EngineUpdates(Profile);
        await Assert.ThrowsAsync<InvalidDataException>(() => updater.RecoverAsync(Settings));
        Assert.True(updater.Pending(Settings));
        Assert.Equal("external change", File.ReadAllText(Bin("vodka.exe")));
    }

    [Fact]
    public async Task LaunchWithoutCaptureRequestsNoConsole()
    {
        var helper = Helper("exit /b 0");
        Assert.Equal(0, await new EngineProcessManager().RunAsync(helper));
        Assert.True(helper.CreateNoWindow);
        Assert.False(helper.RedirectStandardOutput);
    }

    [Fact]
    public void SuggestionsAreLocalized()
    {
        Assert.Equal("Sugestão para este PC", VictoryLauncher.Desktop.Localization.Translate("Suggested for this PC", "pt-BR"));
    }

    [Fact]
    public async Task HistoryComparesStableVersionsAndKeepsUnverifiedPackagesDisabled()
    {
        var json = """
            [
              {"draft":false,"prerelease":false,"tag_name":"v1.9.0","body":"middle","assets":[]},
              {"draft":false,"prerelease":true,"tag_name":"v2.0.0"},
              {"draft":true,"prerelease":false,"tag_name":"v3.0.0"},
              {"draft":false,"prerelease":false,"tag_name":"v1.10.0","body":"latest","assets":[]}
            ]
            """;
        using var client = new HttpClient(new FakeCatalog(json, "?per_page=30"));
        var store = new JsonSettingsService(Path.Combine(_root, "history.json"));
        store.Save(Settings);
        var model = new VictoryLauncher.Desktop.ViewModels.MainViewModel(
            new FakeGame(), store, new InstallationProbe(), new WarmHistory(_root),
            new FakeHardware(), Saves, new GameGraphics(), Diagnostics, new EngineUpdates(), new ReleaseCatalog(client));
        await model.LoadHistoryReleasesCommand.ExecuteAsync(null);
        Assert.Equal(new[] { "v1.10.0", "v1.9.0" }, model.ReleaseHistory.Select(x => x.Tag));
        Assert.False(model.CanInspectPackage);
        Assert.Equal("Enter a reference version", model.Comparison);
        model.ReferenceTag = "1.8.0";
        Assert.Equal("Newer than reference", model.Comparison);
        Assert.Contains("middle", model.RangeNotes);
        Assert.DoesNotContain("latest", model.RangeNotes);
        model.ReferenceTag = "1.10.0.0";
        Assert.Equal("Same version", model.Comparison);
        Assert.Empty(model.RangeNotes);
        model.SelectedEntry = model.ReleaseHistory[1];
        Assert.Equal("v1.10.0", model.LatestVersion);
        Assert.Equal("Older than reference", model.Comparison);
        model.ReferenceTag = "invalid";
        Assert.Equal("Invalid version", model.Comparison);
    }

    private sealed class FakeCatalog(string json, string suffix = "/latest") : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal("https://api.github.com/repos/VGLALALA/vodka-rdna/releases" + suffix, request.RequestUri!.AbsoluteUri);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request, Content = new StringContent(json)
            });
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReleaseRequiresConsistentPublisherHash(bool valid)
    {
        var hash = new string('a', 64);
        var json = JsonSerializer.Serialize(new
        {
            draft = false, prerelease = false, tag_name = "v2.0.1",
            body = "SHA-256 (" + (char)96 + "vodka-rdna-win64.zip" + (char)96 + "): " + hash,
            assets = new[] { new { name = "vodka-rdna-win64.zip", size = 123, browser_download_url = AssetUrl,
                digest = "sha256:" + (valid ? hash : new string('b', 64)) } }
        });
        using var client = new HttpClient(new FakeCatalog(json));
        var catalog = new ReleaseCatalog(client);
        if (valid) Assert.Equal(hash.ToUpperInvariant(), (await catalog.LatestAsync(default)).Sha256);
        else await Assert.ThrowsAsync<InvalidDataException>(() => catalog.LatestAsync(default));
    }

    [Fact]
    public async Task CatalogToRollbackKeepsInspectionSeparateAndPreservesUserChanges()
    {
        var baseline = FakeInstallation();
        var (fixture, body) = Package();
        using var archive = body;
        var json = JsonSerializer.Serialize(new
        {
            draft = false, prerelease = false, tag_name = fixture.Tag,
            body = "SHA-256 (" + (char)96 + "vodka-rdna-win64.zip" + (char)96 + "): " + fixture.Sha256,
            assets = new[] { new { name = "vodka-rdna-win64.zip", size = archive.Length,
                browser_download_url = AssetUrl, digest = "sha256:" + fixture.Sha256 } }
        });
        using var catalog = new HttpClient(new FakeCatalog(json));
        var release = await new ReleaseCatalog(catalog).LatestAsync(default);
        var temp = Directory.CreateDirectory(Path.Combine(_root, "preview")).FullName;
        using var client = new HttpClient(new AssetHandler(new MemoryStream(archive.ToArray()),
            "https://release-assets.githubusercontent.com/test"));
        var updater = new EngineUpdates(Profile);
        var inspection = await updater.DownloadAndInspectAsync(Settings, release, client, temp, default);
        Assert.Equal(PackageStatus.Verified, inspection.Status);
        Assert.Empty(Directory.EnumerateFileSystemEntries(temp));
        Assert.False(Directory.Exists(UpdateRoot));
        foreach (var (path, hash) in baseline) Assert.Equal(hash, Digest(path));

        // Only the isolated test installer receives a separate copy of the reviewed bytes.
        await updater.InstallAsync(Settings, release, archive, default);
        var restarted = new EngineUpdates(Profile);
        Assert.False(restarted.Pending(Settings));
        Assert.True(restarted.CanRollback(Settings));
        foreach (var (path, hash) in baseline)
        {
            var expected = path == Bin("vodka.exe") ? Digest(SampleExe)
                : path == Bin("SDL3.dll") ? Digest(SampleDll) : hash;
            Assert.Equal(expected, Digest(path));
        }
        foreach (var file in new[] { "runtime/data/7952987A/settings.ini", "runtime/data/7952987A/saves/slot",
            "runtime/cache/pipelines", "config/settings.json", "play.ps1" })
        {
            var path = Path.GetFullPath(Path.Combine(_root, file));
            File.AppendAllText(path, " user edit");
            baseline[path] = Digest(path);
        }
        await restarted.RollbackAsync(Settings);
        var final = new EngineUpdates(Profile);
        Assert.False(final.Pending(Settings));
        Assert.False(final.CanRollback(Settings));
        EngineUpdates.RequireIdle(_root);
        foreach (var (path, hash) in baseline) Assert.Equal(hash, Digest(path));
    }

    [Fact]
    public async Task WriteFailureAfterOneSwapTriggersImmediateRollback()
    {
        var baseline = FakeInstallation();
        var (release, body) = Package();
        var updater = new EngineUpdates(Profile, phase =>
        {
            if (phase == "FileSwap") throw new IOException("Simulated write failure");
        });
        await Assert.ThrowsAsync<IOException>(() => updater.InstallAsync(Settings, release, body, default));
        Assert.False(updater.Pending(Settings));
        foreach (var (path, hash) in baseline) Assert.Equal(hash, Digest(path));
    }

    [Fact]
    public async Task CorruptOriginalBlocksRollbackBeforeReplacingAnything()
    {
        FakeInstallation();
        var (release, body) = Package();
        var updater = new EngineUpdates(Profile);
        await updater.InstallAsync(Settings, release, body, default);
        var installed = Digest(Bin("vodka.exe"));
        var work = Directory.GetDirectories(UpdateRoot).Single();
        File.WriteAllText(Path.Combine(work, "original", "SDL3.dll"), "corrupt");
        await Assert.ThrowsAsync<InvalidDataException>(() => updater.RollbackAsync(Settings));
        Assert.Equal(installed, Digest(Bin("vodka.exe")));
        Assert.False(updater.Pending(Settings));
        Assert.True(updater.CanRollback(Settings));
    }

    [Fact]
    public async Task CorruptJournalBlocksPlayWarmAndRecovery()
    {
        var baseline = FakeInstallation();
        Directory.CreateDirectory(Settings.GameDirectory);
        File.WriteAllText(Path.Combine(Settings.GameDirectory, "game_scarlett_master.exe"), "");
        Directory.CreateDirectory(UpdateRoot);
        File.WriteAllText(Path.Combine(UpdateRoot, "pending.json"), "{");
        var service = new RdnaGameService(new RdnaEnvironmentFactory(), new EngineProcessManager());
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.LaunchAsync(Settings));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.WarmAsync(Settings, 8, _ => { }, default));
        var updater = new EngineUpdates(Profile);
        await Assert.ThrowsAsync<JsonException>(() => updater.RecoverAsync(Settings));
        Assert.True(updater.Pending(Settings));
        foreach (var (path, hash) in baseline) Assert.Equal(hash, Digest(path));
    }

    [Fact]
    public async Task InspectionDoesNotWriteAndRequiresIndependentPins()
    {
        var baseline = FakeInstallation();
        var (release, body) = Package();
        var archive = Path.Combine(_root, "fixture.zip");
        File.WriteAllBytes(archive, body.ToArray());
        var result = await new EngineUpdates().InspectAsync(Settings, release, archive, default);
        Assert.Equal(PackageStatus.UnverifiedDependencies, result.Status);
        Assert.Equal(2, result.CheckedFiles);
        var trusted = await new EngineUpdates(Profile).InspectAsync(Settings, release, archive, default);
        Assert.Equal(PackageStatus.Verified, trusted.Status);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new EngineUpdates().InstallAsync(Settings, release, body, default));
        Assert.False(Directory.Exists(UpdateRoot));
        foreach (var (path, hash) in baseline) Assert.Equal(hash, Digest(path));
    }

    [Theory]
    [InlineData("malformed")]
    [InlineData("wrong-type")]
    [InlineData("wrong-architecture")]
    [InlineData("mixed")]
    [InlineData("truncated-image")]
    public async Task EvenMatchingZipHashDoesNotAuthorizeInvalidImages(string reason)
    {
        var baseline = FakeInstallation();
        var (_, body) = Package();
        var bytes = File.ReadAllBytes(reason == "wrong-type" ? SampleDll : SampleExe);
        if (reason == "malformed") bytes = new byte[200];
        if (reason == "mixed") bytes = [.. bytes, 1];
        if (reason == "truncated-image") bytes = bytes[..4096];
        if (reason == "wrong-architecture")
            BitConverter.GetBytes((ushort)System.Reflection.PortableExecutable.Machine.Arm64)
                .CopyTo(bytes, BitConverter.ToInt32(bytes, 60) + 4);
        using (var zip = new ZipArchive(body, ZipArchiveMode.Update, true))
        {
            zip.GetEntry("vodka.exe")!.Delete();
            using var replacement = zip.CreateEntry("vodka.exe").Open();
            replacement.Write(bytes);
        }
        body.Position = 0;
        var release = new EngineRelease(Profile.Tag, "", new Uri(AssetUrl),
            Convert.ToHexString(SHA256.HashData(body.ToArray())), body.Length);
        var updater = new EngineUpdates(Profile);
        await Assert.ThrowsAsync<InvalidDataException>(() => updater.InstallAsync(Settings, release, body, default));
        Assert.False(updater.Pending(Settings));
        foreach (var (path, hash) in baseline) Assert.Equal(hash, Digest(path));
    }

    [Fact]
    public async Task LocalDependencyChangedAfterBackupBlocksFirstSwap()
    {
        var baseline = FakeInstallation();
        var (release, body) = Package();
        var updater = new EngineUpdates(Profile, step =>
        {
            if (step == "Prepared") File.WriteAllText(Bin("fsr/provider.dll"), "external change");
        });
        await Assert.ThrowsAsync<InvalidDataException>(() => updater.InstallAsync(Settings, release, body, default));
        Assert.Equal(baseline[Bin("vodka.exe")], Digest(Bin("vodka.exe")));
        Assert.Equal(baseline[Bin("SDL3.dll")], Digest(Bin("SDL3.dll")));
        Assert.False(updater.Pending(Settings));
    }

    [Fact]
    public async Task PreviewRequiresReleaseAndDoesNotActivatePackage()
    {
        var baseline = FakeInstallation();
        var (release, body) = Package();
        var archive = Path.Combine(_root, "fixture.zip");
        File.WriteAllBytes(archive, body.ToArray());
        var store = new JsonSettingsService(Path.Combine(_root, "preview.json"));
        store.Save(Settings);
        var model = new VictoryLauncher.Desktop.ViewModels.MainViewModel(
            new FakeGame(), store, new InstallationProbe(), new WarmHistory(_root),
            new FakeHardware(), Saves, new GameGraphics(), Diagnostics, new EngineUpdates(), new FixedRelease(release));
        Assert.False(model.CanInspectPackage);
        await model.CheckReleaseCommand.ExecuteAsync(null);
        Assert.True(model.CanInspectPackage);
        await model.InspectPackageAsync(archive);
        Assert.Contains("unverified", model.PackageMessage);
        File.AppendAllText(archive, "extra");
        await model.InspectPackageAsync(archive);
        Assert.Equal("Verification failed.", model.PackageMessage);
        Assert.True(model.CanInspectPackage);
        Assert.False(Directory.Exists(UpdateRoot));
        foreach (var (path, hash) in baseline) Assert.Equal(hash, Digest(path));
    }

    [Fact]
    public async Task MatchingHashWithUnknownLayoutIsNotApproved()
    {
        FakeInstallation();
        var (release, body) = Package("bin/vodka.exe", "bin/SDL3.dll");
        var path = Path.Combine(_root, "unknown.zip");
        File.WriteAllBytes(path, body.ToArray());
        var result = await new EngineUpdates(Profile).InspectAsync(Settings, release, path, default);
        Assert.Equal(PackageStatus.IncompatibleLayout, result.Status);
        Assert.False(Directory.Exists(UpdateRoot));
    }
}
