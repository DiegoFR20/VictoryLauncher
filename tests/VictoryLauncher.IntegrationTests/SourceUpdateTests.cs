using System.Diagnostics;
using VictoryLauncher.Application.Interfaces;
using System.IO;
using VictoryLauncher.Infrastructure.Services;

namespace VictoryLauncher.IntegrationTests;

public partial class LauncherTests
{
    [Fact]
    public async Task ChangingSourceRequiresNewReviewAndOnlyVerifiedOriginPersists()
    {
        FakeInstallation();
        try
        {
            var clone = CreateClone();
            var store = new JsonSettingsService(Path.Combine(_root, "launcher.json"));
            store.Save(Settings);
            var model = new VictoryLauncher.Desktop.ViewModels.MainViewModel(
                new FakeGame(), store, new InstallationProbe(), new WarmHistory(_root),
                new FakeHardware(), Saves, new GameGraphics(), Diagnostics, new EngineUpdates(), OfflineCatalog);
            model.GitSource = clone;
            Assert.False(model.CanApplySource);
            await model.CheckSourceCommand.ExecuteAsync(null);
            Assert.True(model.CanApplySource, model.GitError);
            Assert.Equal("Unavailable", model.DetectedVersion);
            Assert.Equal(VictoryLauncher.Desktop.ViewModels.OperationState.Warning, model.Feedback);
            Assert.Equal(clone, store.Load().PortSource);
            model.GitSource = "http://example.invalid/repo";
            Assert.Empty(model.GitRevision);
            Assert.False(model.CanApplySource);
            await model.CheckSourceCommand.ExecuteAsync(null);
            Assert.False(model.CanApplySource);
            Assert.Equal(VictoryLauncher.Desktop.ViewModels.OperationState.Error, model.Feedback);
            Assert.Equal(clone, store.Load().PortSource);
            Assert.Equal("https://example.org/port.git", PortSource.Normalize("https://example.org/port.git"));
        }
        finally { ClearFixtureReadOnly(); }
    }

    [Fact]
    public async Task UnknownProductionManifestIsRejectedBeforeCompilation()
    {
        var before = FakeInstallation();
        try
        {
            var settings = Settings with { PortSource = CreateClone() };
            var updater = new EngineUpdates { Compile = (_, _, _) => throw new Exception("Must not compile") };
            var sha = await updater.ResolveSourceAsync(settings.PortSource, default);
            await Assert.ThrowsAnyAsync<IOException>(() => updater.UpdateSourceAsync(settings, sha, default));
            Assert.False(updater.Pending(settings));
            foreach (var (path, hash) in before) Assert.Equal(hash, Digest(path));
        }
        finally { ClearFixtureReadOnly(); }
    }

    private static void GitFixture(string folder, params string[] args)
    {
        var info = new ProcessStartInfo("git") { UseShellExecute = false, WorkingDirectory = folder, CreateNoWindow = true };
        info.Environment["GIT_CONFIG_GLOBAL"] = "NUL";
        info.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var git = Process.Start(info)!;
        Assert.True(git.WaitForExit(10000));
        Assert.Equal(0, git.ExitCode);
    }

    [Fact]
    public async Task FetchReportsOnlyIncreasingLocalObjectPercentagesAcrossReads()
    {
        var values = new List<int>();
        var output = new string('x', 4089) + "\rReceiving objects:  12%\rremote: Receiving objects: 99%\r" +
            "Receiving objects: 12%\rReceiving objects: 8%\rReceiving objects: 101%\rReceiving objects: 100%";
        using var reader = new System.IO.StringReader(output);
        await VictoryLauncher.Infrastructure.Services.PortSource.DrainAsync(reader, values.Add);
        Assert.Equal(new[] { 12, 100 }, values);
    }

    [Fact]
    public async Task CargoProgressUsesOnlyCompleteBuildCountsAcrossReads()
    {
        var values = new List<int>();
        var output = new string('x', 4075) + "\r    Building [=> ] 2/10: crate\r" +
            "Downloading [=> ] 9/10: ignored\rBuilding [=> ] 1/0\rBuilding [=> ] 1/10\r" +
            "Building [=> ] 11/10\rBuilding [====] 10/10\r";
        using var reader = new StringReader(output);
        await PortSource.DrainAsync(reader, values.Add, cargo: true);
        Assert.Equal(new[] { 20, 100 }, values);
    }

    [Fact]
    public void OnlyCompletedStepsShowOneHundredPercent()
    {
        var step = new VictoryLauncher.Desktop.ViewModels.MainViewModel.UpdateStep(4, "Port build", "Waiting");
        Assert.Equal(0, step.Percent);
        Assert.Equal(67, (step with { State = "Interrupted", Measured = 67 }).Percent);
        Assert.Equal(99, (step with { State = "In progress", Measured = 100 }).Percent);
        Assert.Equal(100, (step with { State = "Completed" }).Percent);
    }

    private sealed class StageLog : IProgress<SourceProgress>
    {
        internal readonly List<SourceStage> Stages = [];
        internal readonly Dictionary<SourceStage, int> Percentages = [];
        public void Report(SourceProgress value)
        {
            if (value.Percent is int percent)
            {
                Assert.InRange(percent, Percentages.GetValueOrDefault(value.Stage), 99);
                Percentages[value.Stage] = percent;
            }
            if (Stages.Count == 0 || Stages[^1] != value.Stage) Stages.Add(value.Stage);
        }
    }

    private string CreateClone()
    {
        var root = Directory.CreateDirectory(Path.Combine(_root, "local clone")).FullName;
        GitFixture(root, "init", "--quiet", "--template=");
        File.WriteAllText(Path.Combine(root, "input.txt"), "committed");
        GitFixture(root, "add", "input.txt");
        GitFixture(root, "-c", "user.name=Fixture", "-c", "user.email=fixture@example.invalid", "commit", "-qm", "fixture");
        File.WriteAllText(Path.Combine(root, "input.txt"), "uncommitted");
        return root;
    }

    private static Task FakeCompile(string source, string target, CancellationToken token)
    {
        Assert.Equal("committed", File.ReadAllText(Path.Combine(source, "input.txt")));
        Directory.CreateDirectory(Path.Combine(target, "release"));
        File.Copy(SampleExe, Path.Combine(target, "release", "vodka.exe"));
        return Task.CompletedTask;
    }

    private void ClearFixtureReadOnly()
    {
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            if (File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly)) File.SetAttributes(file, FileAttributes.Normal);
    }

    [Theory]
    [InlineData("success")]
    [InlineData("Fetching")]
    [InlineData("Building")]
    [InlineData("BackupFile")]
    [InlineData("FileSwap")]
    [InlineData("Committed")]
    public async Task SourceUpdateRecoversWithoutChangingCloneOrData(string scenario)
    {
        var before = FakeInstallation();
        try
        {
            var settings = Settings with { PortSource = CreateClone() };
            var updater = new EngineUpdates(Profile, step => { if (step == scenario) throw new SimulatedInterruption(); })
                { Compile = FakeCompile };
            var revision = await updater.ResolveSourceAsync(settings.PortSource, default);
            var log = new StageLog();
            var task = updater.UpdateSourceAsync(settings, revision, default, log);
            var restarted = new EngineUpdates();
            if (scenario == "success")
            {
                await task;
                Assert.Equal(new[] { SourceStage.Prepare, SourceStage.Fetch, SourceStage.Validate,
                    SourceStage.Build, SourceStage.VerifyBuild, SourceStage.Backup, SourceStage.Install,
                    SourceStage.FinalizeUpdate }, log.Stages);
                foreach (var stage in log.Stages.Except([SourceStage.Fetch, SourceStage.Build]))
                    Assert.True(log.Percentages[stage] > 0);
            }
            else
            {
                await Assert.ThrowsAsync<SimulatedInterruption>(() => task);
                Assert.True(restarted.Pending(settings));
                await restarted.RecoverAsync(settings);
                await restarted.RecoverAsync(settings);
            }
            Assert.False(restarted.Pending(settings));
            if (scenario is "success" or "Committed")
            {
                Assert.Equal(Digest(SampleExe), Digest(Bin("vodka.exe")));
                Assert.Equal(before[Bin("SDL3.dll")], Digest(Bin("SDL3.dll")));
                await restarted.RollbackAsync(settings);
            }
            Assert.Equal("uncommitted", File.ReadAllText(Path.Combine(settings.PortSource, "input.txt")));
            foreach (var (path, hash) in before) Assert.Equal(hash, Digest(path));
        }
        finally { ClearFixtureReadOnly(); }
    }

    [Theory]
    [InlineData("changed")]
    [InlineData("missing")]
    [InlineData("cancel")]
    [InlineData("compiler")]
    [InlineData("invalid")]
    [InlineData("dependencies")]
    public async Task UnsafeSourceBuildDoesNotReplaceInstalledFiles(string scenario)
    {
        var before = FakeInstallation();
        try
        {
            var settings = Settings with { PortSource = CreateClone() };
            using var cancel = new CancellationTokenSource();
            var updater = new EngineUpdates(scenario == "dependencies" ? Profile with
                { LocalDependencies = new Dictionary<string, string> { ["SDL3.dll"] = new string('0', 64) } } : Profile)
            {
                Compile = (src, output, token) =>
                {
                    if (scenario == "compiler") throw new IOException("Compiler failed");
                    if (scenario == "cancel") cancel.Cancel();
                    if (scenario == "invalid")
                    {
                        Directory.CreateDirectory(Path.Combine(output, "release"));
                        File.WriteAllText(Path.Combine(output, "release", "vodka.exe"), "invalid");
                    }
                    else if (scenario != "missing") return FakeCompile(src, output, token);
                    return Task.CompletedTask;
                }
            };
            var revision = await updater.ResolveSourceAsync(settings.PortSource, default);
            if (scenario == "changed") GitFixture(settings.PortSource, "-c", "user.name=Fixture", "-c",
                "user.email=fixture@example.invalid", "commit", "-qam", "changed");
            var log = new StageLog();
            var task = updater.UpdateSourceAsync(settings, revision, cancel.Token, log);
            if (scenario == "cancel")
            {
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
                Assert.Equal(SourceStage.Recovery, log.Stages.Last());
                Assert.DoesNotContain(SourceStage.Install, log.Stages);
            }
            else if (scenario is "compiler" or "missing") await Assert.ThrowsAnyAsync<IOException>(() => task);
            else await Assert.ThrowsAsync<InvalidDataException>(() => task);
            Assert.False(updater.Pending(settings));
            Assert.False(updater.CanRollback(settings));
            foreach (var (path, hash) in before) Assert.Equal(hash, Digest(path));
        }
        finally { ClearFixtureReadOnly(); }
    }

    [Theory]
    [InlineData("https://user:secret@example.org/a")]
    [InlineData("https://example.org/a?token=secret")]
    [InlineData("http://example.org/repo")]
    [InlineData("file:///C:/repo")]
    [InlineData("--upload-pack=foo")]
    [InlineData(@"\\server\share")]
    public void InvalidSourcesAreRejected(string source) =>
        Assert.Throws<InvalidDataException>(() => PortSource.Normalize(source));
}
