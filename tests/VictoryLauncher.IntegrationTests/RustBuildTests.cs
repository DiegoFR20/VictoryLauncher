using System.IO;
using VictoryLauncher.Infrastructure.Services;
namespace VictoryLauncher.IntegrationTests;
public partial class LauncherTests
{
    [Fact]
    public async Task RustFixtureSourceRoundTrip()
    {
        var before = FakeInstallation();
        try
        {
            var src = CreateClone();
            Directory.CreateDirectory(Path.Combine(src, "src"));
            File.WriteAllText(Path.Combine(src, "src", "main.rs"), "fn main() {}");
            File.WriteAllText(Path.Combine(src, "Cargo.toml"), "[package]\nname = \"vodka\"\nversion = \"0.1.0\"\nedition = \"2021\"\n[workspace]\n");
            File.WriteAllText(Path.Combine(src, "Cargo.lock"), "version = 3\n[[package]]\nname = \"vodka\"\nversion = \"0.1.0\"\n");
            GitFixture(src, "add", "Cargo.toml", "Cargo.lock", "src/main.rs");
            GitFixture(src, "-c", "user.name=Fixture", "-c", "user.email=fixture@example.invalid", "commit", "-qm", "compiler fixture");
            var updater = new EngineUpdates(Profile);
            var settings = Settings with { PortSource = src };
            var sha = await updater.ResolveSourceAsync(src, default);
            await updater.UpdateSourceAsync(settings, sha, default);
            Assert.NotEqual(before[Bin("vodka.exe")], Digest(Bin("vodka.exe")));
            await updater.RollbackAsync(settings);
            foreach (var (path, hash) in before) Assert.Equal(hash, Digest(path));
        }
        finally { ClearFixtureReadOnly(); }
    }
}
