using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace VictoryLauncher.Desktop.ViewModels;

public partial class MainViewModel
{
    [ObservableProperty] private string gameFolder = "";
    [ObservableProperty] private string engineFolder = "";
    [ObservableProperty] private bool savingPaths;

    public bool PathsChanged => GameFolder != _settings.GameDirectory || EngineFolder != _settings.EngineDirectory;
    public bool PathsEditable => _valid && !SavingPaths && !IsRunning;
    public string PathHint => PathsChanged
        ? "Save or discard folder changes before starting the game or preparation."
        : "Choose trusted folders. Saving changes only the launcher configuration.";

    public record FolderLink(string Label, string Path);
    public IEnumerable<FolderLink> ActiveFolders
    {
        get
        {
            if (!_valid) yield break;
            var root = _settings.EngineDirectory;
            yield return new("Game", _settings.GameDirectory);
            yield return new("Engine", root);
            yield return new("Cache", CachePath);
            yield return new("Logs", Path.Combine(root, "runtime", "logs"));
            yield return new("Saves", _saves.SavePath(_settings));
            yield return new("Temp", Path.Combine(root, "temp"));
        }
    }

    partial void OnGameFolderChanged(string value) => PathsEdited();
    partial void OnEngineFolderChanged(string value) => PathsEdited();
    partial void OnIsRunningChanged(bool value) => OnPropertyChanged(nameof(PathsEditable));
    partial void OnSavingPathsChanged(bool value)
    {
        OnPropertyChanged(nameof(PathsEditable));
        UpdateCommands();
    }

    private void PathsEdited()
    {
        OnPropertyChanged(nameof(PathsChanged));
        OnPropertyChanged(nameof(PathHint));
        UpdateCommands();
    }

    [RelayCommand]
    private void RestorePaths()
    {
        if (PathsChanged && _valid && !SavingPaths && GameFolder.Length > 0) Status = "Using saved folders.";
        GameFolder = _settings.GameDirectory;
        EngineFolder = _settings.EngineDirectory;
    }

    private bool CanSavePaths() => PathsEditable && PathsChanged && !_game.IsRunning;

    private static string Normalize(string input)
    {
        var path = input.Trim().Trim('"');
        if (!Path.IsPathFullyQualified(path) || path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':')
            throw new InvalidDataException("Select a local folder with an absolute drive path.");
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    [RelayCommand(CanExecute = nameof(CanSavePaths))]
    private async Task SavePathsAsync()
    {
        if (!CanSavePaths()) return;
        SavingPaths = true;
        try
        {
            var candidate = _settings with
            {
                GameDirectory = Normalize(GameFolder),
                EngineDirectory = Normalize(EngineFolder)
            };
            if (candidate.EngineDirectory != _settings.EngineDirectory) candidate.PortSource = "";
            candidate.PreviousDisplay = null;
            candidate.Validate();
            Status = "Checking installation folders…";
            await Task.Run(() =>
            {
                if (!_game.IsInstalled(candidate))
                    throw new InvalidDataException("Check the game executable and the RDNA root containing bin\\vodka.exe.");
                _store.Save(candidate);
            });
            _settings = candidate;
            GitSource = candidate.PortSource;
            GitRevision = "";
            InstalledNumber = null;
            Recommendation = null;
            _manual = null;
            ReferenceTag = "";
            PackageMessage = "";
            ResetDiagnostics();
            ResetSaves();
            ClearDocument();
            RestorePaths();
            PathsEdited();
            OnPropertyChanged(nameof(CachePath));
            OnPropertyChanged(nameof(ActiveFolders));
            Engine = "";
            Storage = "Checking storage…";
            LastSession = "No session for these folders";
            Status = "Installation folders saved.";
        }
        catch (Exception ex) { Status = ex.Message; return; }
        finally { SavingPaths = false; }
        await RefreshAsync();
    }
}
