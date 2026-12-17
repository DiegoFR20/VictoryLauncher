using System.Text.Json;
using System.Text.Json.Nodes;
using VictoryLauncher.Application.Interfaces;
using VictoryLauncher.Domain.Models;

namespace VictoryLauncher.Infrastructure.Services;

public sealed class JsonSettingsService : ISettingsService
{
    private readonly string _filePath;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly GameSettings _defaults;

    public JsonSettingsService(string filePath, GameSettings? defaults = null)
    {
        _filePath = Path.GetFullPath(filePath);
        _defaults = defaults ?? new GameSettings();
    }

    public GameSettings Load()
    {
        if (!File.Exists(_filePath))
            return _defaults with { };

        var json = File.ReadAllText(_filePath);

        var settings = JsonSerializer.Deserialize<GameSettings>(
            json, Options)
            ?? throw new InvalidDataException(
                "Invalid settings file.");
        settings.Validate();
        var language = GameSettings.SupportedLanguage(settings.Language);
        if (language != settings.Language)
        {
            var node = JsonNode.Parse(json)!.AsObject();
            var key = node.Select(pair => pair.Key).Last(k => k.Equals("Language", StringComparison.OrdinalIgnoreCase));
            node[key] = language;
            settings.Language = language;
            if (File.ReadAllText(_filePath) == json) Write(node.ToJsonString(Options));
        }
        return settings;
    }

    public void Save(GameSettings settings)
    {
        settings.Validate();
        if (File.Exists(_filePath)) _ = Load(); // Preserve invalid files for manual recovery.
        Write(JsonSerializer.Serialize(settings with { Language = GameSettings.SupportedLanguage(settings.Language) }, Options));
    }

    private void Write(string json)
    {
        var directory = Path.GetDirectoryName(_filePath)!;

        Directory.CreateDirectory(directory);

        var temporaryFile = _filePath + $".{Guid.NewGuid():N}.tmp";



        try
        {
            File.WriteAllText(temporaryFile, json);
            File.Move(temporaryFile, _filePath, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryFile);
        }
    }
}
