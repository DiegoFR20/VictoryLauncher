using System.IO;
using System.Text;
using VictoryLauncher.Desktop.ViewModels;
using VictoryLauncher.Infrastructure.Services;

namespace VictoryLauncher.IntegrationTests;

public partial class LauncherTests
{
    private string WriteGraphics(string text)
    {
        var parent = Path.GetDirectoryName(Saves.SavePath(Settings))!;
        Directory.CreateDirectory(parent);
        var path = Path.Combine(parent, "settings.ini");
        File.WriteAllText(path, text, new UTF8Encoding(true));
        return path;
    }

    [Theory]
    [InlineData(8, 2, "low")]
    [InlineData(11, 8, "low")]
    [InlineData(16, 3, "low")]
    [InlineData(15, 8, "medium")]
    [InlineData(16, 7, "medium")]
    [InlineData(12, 4, "medium")]
    [InlineData(16, 8, "high")]
    public void MemoryBudgetSelectsAConcreteOption(int ram, int vram, string expected)
    {
        var pc = new VictoryLauncher.Domain.Models.HardwareSnapshot("CPU", (long)ram << 30,
            [new("GPU", (long)vram << 30, "test")]);
        var choice = VictoryLauncher.Application.GraphicsSuggestion.Select(
            new("lighting_quality", "Lighting", "test", ["default", "low", "medium", "high"], "default"), pc);
        Assert.Equal(expected, choice);
    }

    [Theory]
    [InlineData(0, "low", "off", "off")]
    [InlineData(4, "medium", "off", "on")]
    [InlineData(8, "high", "on", "on")]
    public async Task SuggestionsRoundTripAllSupportedFields(int vram, string quality, string shadows, string effects)
    {
        string[] qualities = ["directional_shadow_quality", "local_shadow_quality", "shadow_soft_shadows",
            "shadow_grass_shadows", "lighting_quality", "global_illumination_quality", "volumetrics_lighting_quality",
            "reflection_quality", "mirror_quality", "particle_quality", "texture_quality", "volumetrics_quality", "water_quality"];
        string[] picture = ["motion_blur", "depth_of_field", "vignette", "dark_edges", "heat_haze"];
        var input = "[untested]\n" + string.Concat(qualities.Select(k => $"{k}=default\n")) +
            "shadow_long_shadows=default\n[picture]\n" + string.Concat(picture.Select(k => $"{k}=default\n"));
        var path = WriteGraphics(input);
        var editor = new GameGraphics();
        var doc = await editor.LoadAsync(Settings);
        Assert.Equal(19, doc.Options.Length);
        var pc = new VictoryLauncher.Domain.Models.HardwareSnapshot("CPU", 16L << 30,
            [new("GPU", (long)vram << 30, "test")]);
        var changes = doc.Options.ToDictionary(o => o.Key, o => VictoryLauncher.Application.GraphicsSuggestion.Select(o, pc));
        Assert.All(qualities, key => Assert.Equal(quality, changes[key]));
        Assert.Equal(shadows, changes["shadow_long_shadows"]);
        Assert.All(picture, key => Assert.Equal(key == "motion_blur" ? "off" : effects, changes[key]));
        Assert.Equal(input, File.ReadAllText(path));
        await editor.ApplyAsync(Settings, doc.Revision, changes);
        var saved = await editor.LoadAsync(Settings);
        Assert.Equal(19, saved.Options.Length);
        Assert.All(saved.Options, o => Assert.Equal(changes[o.Key], o.Value));
    }

    [Fact]
    public async Task GameEditorPreservesCommentsUnknownFieldsBomAndOriginalBackup()
    {
        const string input = "; versão\r\n[picture]\r\nmotion_blur = default ; note\r\nother = xyz\r\n" +
            "[untested]\r\nlighting_quality = low\r\ndirectional_shadow_quality = high";
        var path = WriteGraphics(input);
        var original = File.ReadAllBytes(path);
        var store = new JsonSettingsService(FilePath);
        store.Save(Settings);
        var model = new MainViewModel(new FakeGame(), store, new InstallationProbe(),
            new WarmHistory(_root), new FakeHardware(), Saves, new GameGraphics(), Diagnostics, new EngineUpdates(), OfflineCatalog);
        await model.ReadGraphicsFileCommand.ExecuteAsync(null);
        var options = model.Groups.SelectMany(g => g.Items).ToArray();
        Assert.Equal(3, options.Length);
        Assert.All(options, item =>
        {
            Assert.DoesNotContain("default", item.Values);
            Assert.Contains(item.Selected, item.Values);
        });
        var shadows = options.Single(x => x.Option.Key == "directional_shadow_quality");
        Assert.Equal("high", shadows.Selected);
        Assert.Equal("Saved in INI", shadows.DefaultHint);
        var custom = shadows.Values.First(v => v != shadows.Recommendation && v != shadows.Option.Value);
        shadows.Selected = custom;
        Assert.Equal("Custom draft", shadows.DefaultHint);
        shadows.Selected = "high";
        Assert.Contains(options, x => x.Option.Value == "default" && x.DefaultHint == "Suggested for this PC");
        options.Single(x => x.Option.Key == "motion_blur").Selected = "off";
        options.Single(x => x.Option.Key == "lighting_quality").Selected = "ultra";
        model.SaveSettingsCommand.Execute(null);
        Assert.Equal(original, File.ReadAllBytes(path));
        await model.ApplyGraphicsFileAsync();
        Assert.Equal(input.Replace("default", "off").Replace("low", "ultra"), File.ReadAllText(path));
        Assert.True(File.ReadAllBytes(path).AsSpan().StartsWith(Encoding.UTF8.Preamble));
        var backup = Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.bak"));
        Assert.Equal(original, File.ReadAllBytes(backup));
        Assert.Empty(model.Changes());
    }

    [Fact]
    public async Task EditorRejectsStaleAndUnsupportedChanges()
    {
        var path = WriteGraphics("[untested]\nreflection_quality = default");
        var graphics = new GameGraphics();
        var document = await graphics.LoadAsync(Settings);
        await Assert.ThrowsAsync<InvalidDataException>(() => graphics.ApplyAsync(Settings, document.Revision,
            new Dictionary<string, string> { ["reflection_quality"] = "Extreme" }));
        File.AppendAllText(path, "\n; F10 change");
        await Assert.ThrowsAsync<IOException>(() => graphics.ApplyAsync(Settings, document.Revision,
            new Dictionary<string, string> { ["reflection_quality"] = "high" }));
        Assert.EndsWith("; F10 change", File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.bak"));
    }
}
