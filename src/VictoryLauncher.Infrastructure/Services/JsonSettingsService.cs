using System.Text.Json;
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

    public JsonSettingsService(string filePath)
    {
        _filePath = Path.GetFullPath(filePath);
    }

    public GameSettings Load()
    {
        if (!File.Exists(_filePath))
            return new GameSettings();

        var json = File.ReadAllText(_filePath);

        var settings = JsonSerializer.Deserialize<GameSettings>(
            json, Options)
            ?? throw new InvalidDataException(
                "Invalid settings file.");
        settings.Validate();
        return settings;
    }

    public void Save(GameSettings settings)
    {
        settings.Validate();
        if (File.Exists(_filePath)) _ = Load(); // Preserve invalid files for manual recovery.
        var directory = Path.GetDirectoryName(_filePath)!;

        Directory.CreateDirectory(directory);

        var temporaryFile = _filePath + $".{Guid.NewGuid():N}.tmp";

        var json = JsonSerializer.Serialize(settings, Options);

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
