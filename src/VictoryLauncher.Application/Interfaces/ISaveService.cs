using VictoryLauncher.Domain.Models;

namespace VictoryLauncher.Application.Interfaces;

public sealed record SaveBackup(Guid Id, DateTimeOffset Created, string Name, int FileCount);
public sealed record SaveInventory(int Count, DateTimeOffset? LastWrite, SaveBackup[] Backups, int Unreadable, SaveBackup? Recovery);

public interface ISaveService
{
    string SavePath(GameSettings settings);
    string BackupPath(GameSettings settings);
    Task<SaveInventory> InspectAsync(GameSettings settings);
    Task<SaveBackup> BackupAsync(GameSettings settings, string name);
    Task ExportAsync(GameSettings settings, Guid id, string destination);
    Task<SaveBackup> ImportAsync(GameSettings settings, string archive);
    Task VerifyAsync(GameSettings settings, Guid id);
    Task RestoreAsync(GameSettings settings, Guid id);
}
