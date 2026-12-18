using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VictoryLauncher.Application.Interfaces;

namespace VictoryLauncher.Desktop.ViewModels;

public partial class MainViewModel
{
    private readonly ISaveService _saves;
    [ObservableProperty] private string backupName = "";
    [ObservableProperty] private string saveSummary = "Select Refresh to check for saves.";
    [ObservableProperty] private string historyWarning = "";
    [ObservableProperty] private SaveBackup[] saveBackups = [];
    [ObservableProperty] private bool managingSaves;
    [ObservableProperty] private SaveBackup? recovery;

    public string SaveDirectory => _valid ? _saves.SavePath(_settings) : "Unavailable";
    public string BackupDirectory => _valid ? _saves.BackupPath(_settings) : "Unavailable";
    public bool CanManageFiles => CanEdit() && !UpdatePending && !PathsChanged && !_game.IsRunning;
    public int[] RetentionOptions { get; } = [0, 5, 10, 20, 50];
    public int RetentionTarget
    {
        get => _settings.BackupRetention;
        set
        {
            if (value == RetentionTarget || !CanManageFiles || !RetentionOptions.Contains(value)) return;
            try
            {
                var candidate = _settings with { BackupRetention = value };
                _store.Save(candidate);
                _settings = candidate;
                OnPropertyChanged(nameof(ExcessBackups));
            }
            catch (Exception ex) { Status = ex.Message; }
            OnPropertyChanged();
        }
    }

    public int ExcessBackups => RetentionTarget == 0 ? 0 : Math.Max(0, SaveBackups.Length - RetentionTarget);
    partial void OnSaveBackupsChanged(SaveBackup[] value) => OnPropertyChanged(nameof(ExcessBackups));

    private void ResetSaves()
    {
        Recovery = null;
        SaveBackups = [];
        SaveSummary = "Select Refresh to check for saves.";
        HistoryWarning = BackupName = "";
        OnPropertyChanged(nameof(SaveDirectory));
        OnPropertyChanged(nameof(BackupDirectory));
    }

    [RelayCommand]
    private Task ScanSavesAsync() => ManageSavesAsync("Scanning saves…", null);

    [RelayCommand]
    private Task BackupSavesAsync() => ManageSavesAsync("Copying and verifying saves…", async () =>
    {
        var backup = await _saves.BackupAsync(_settings, BackupName);
        BackupName = "";
        return $"Backup verified • {backup.FileCount} files";
    });

    [RelayCommand]
    private Task VerifyBackupAsync(SaveBackup backup) => ManageSavesAsync("Checking SHA-256…", async () =>
    {
        await _saves.VerifyAsync(_settings, backup.Id);
        return $"SHA-256 verified • {backup.Name}";
    });

    public Task ImportSaveAsync(string path) => ManageSavesAsync("Verifying ZIP…", async () =>
    {
        var backup = await _saves.ImportAsync(_settings, path);
        return $"Imported {backup.FileCount} files into backup history. Active saves unchanged.";
    });

    public Task ExportSaveAsync(SaveBackup backup, string path) => ManageSavesAsync("Exporting and verifying ZIP…", async () =>
    {
        await _saves.ExportAsync(_settings, backup.Id, path);
        return "Verified ZIP exported.";
    });

    public Task RestoreBackupAsync(SaveBackup backup) => ManageSavesAsync("Verifying and restoring saves…", async () =>
    {
        await _saves.RestoreAsync(_settings, backup.Id);
        return $"Restored • {backup.Name}";
    });

    private async Task ManageSavesAsync(string message, Func<Task<string>>? action)
    {
        if (!CanManageFiles) return;
        ManagingSaves = IsRunning = true;
        UpdateCommands();
        Report(message, OperationState.Working);
        try
        {
            try { if (action != null) Report(await action(), OperationState.Success); }
            catch (Exception ex) { Report(ex.Message, OperationState.Error); }

            var inventory = await _saves.InspectAsync(_settings);
            Recovery = inventory.Recovery;
            SaveBackups = inventory.Backups;
            if (action == null)
            {
                if (Recovery != null) Report("Recovery required", OperationState.Warning);
                else Report("Save scan complete", OperationState.Success);
            }
            SaveSummary = inventory.LastWrite is { } last
                ? $"{inventory.Count} files   •   Last modified {last.LocalDateTime:g}" : "No save files found.";
            HistoryWarning = inventory.Unreadable > 0 ? $"{inventory.Unreadable} unreadable backups skipped." :
                SaveBackups.Length == 0 ? "No backups for this installation." : "";
        }
        catch (Exception ex)
        {
            SaveSummary = "Scan failed: " + ex.Message;
            Recovery = null;
            SaveBackups = [];
            if (Feedback != OperationState.Error) Report(SaveSummary, OperationState.Error);
        }
        finally
        {
            ManagingSaves = IsRunning = false;
            UpdateCommands();
        }
    }
}
