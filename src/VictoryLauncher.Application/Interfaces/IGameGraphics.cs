using VictoryLauncher.Domain.Models;

namespace VictoryLauncher.Application.Interfaces;

public sealed record GameOption(string Key, string Label, string Group, string[] Choices, string Value, string? KnownDefault = null);
public sealed record GraphicsDocument(string Path, string Revision, GameOption[] Options);

public interface IGameGraphics
{
    Task<GraphicsDocument> LoadAsync(GameSettings settings);
    Task<string> ApplyAsync(GameSettings settings, string revision, IReadOnlyDictionary<string, string> changes);
}
