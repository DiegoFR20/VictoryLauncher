using System.IO;
using System.Text.Json.Nodes;
using VictoryLauncher.Desktop;
using VictoryLauncher.Domain.Models;
using VictoryLauncher.Infrastructure.Services;

namespace VictoryLauncher.IntegrationTests;

public class LanguageTests
{
    [Theory]
    [InlineData("en-US", "en-US")]
    [InlineData("pt-BR", "pt-BR")]
    [InlineData("es-ES", "es-ES")]
    [InlineData("xx-XX", "en-US")]
    [InlineData("", "en-US")]
    [InlineData(null, "en-US")]
    public void MigratesOnlyUnsupportedPreferences(string? tag, string expected)
    {
        var temp = Directory.CreateTempSubdirectory();
        try { CheckPreference(temp, tag, expected); }
        finally { temp.Delete(true); }
    }

    private static void CheckPreference(DirectoryInfo temp, string? tag, string expected)
    {
        var path = Path.Combine(temp.FullName, "settings.json");
        var service = new JsonSettingsService(path);
        Assert.Equal("en-US", service.Load().Language);
        var node = new JsonObject { ["language"] = tag, ["FrameRate"] = 30, ["extra"] = 123 };
        var original = node.ToJsonString();
        File.WriteAllText(path, original);
        Assert.Equal(expected, service.Load().Language);
        Assert.Equal(expected, Localization.Resolve(tag).Tag);
        var saved = File.ReadAllText(path);
        if (expected == tag) Assert.Equal(original, saved);
        node["language"] = expected;
        Assert.True(JsonNode.DeepEquals(node, JsonNode.Parse(saved)));
        Assert.Equal(30, service.Load().FrameRate);
        Assert.Equal(saved, File.ReadAllText(path));
    }

    [Fact]
    public void AllRowsResolveInSupportedLanguages()
    {
        Assert.Equal(new[] { "en-US", "pt-BR", "es-ES" }, Localization.Languages.Select(x => x.Tag));
        using var reader = new StreamReader(typeof(Localization).Assembly.GetManifestResourceStream("VictoryLauncher.Desktop.Languages.txt")!);
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var columns = line.Split('|');
            Assert.Equal(4, columns.Length);
            Assert.DoesNotContain(columns, string.IsNullOrWhiteSpace);
            for (var i = 0; i < 3; i++)
                Assert.Equal(i == 0 && columns[1] == "default" ? "Automatic (game)" : columns[i + 1], Localization.Translate(columns[1], Localization.Languages[i].Tag));
        }
    }
}
