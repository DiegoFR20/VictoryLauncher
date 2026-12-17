using VictoryLauncher.Domain.Models;

namespace VictoryLauncher.Application.Interfaces;

public interface ISettingsService
{
    GameSettings Load();

    void Save(GameSettings settings);
}