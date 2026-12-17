using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VictoryLauncher.Application;

namespace VictoryLauncher.Desktop.ViewModels;

public partial class MainViewModel
{
    [ObservableProperty] private string gitSource = "";
    [ObservableProperty] private string gitRevision = "";
    [ObservableProperty] private string gitMessage = "";
    [ObservableProperty] private string gitError = "";

    public bool CanCheckSource => CanManageUpdates && !UpdatePending && !string.IsNullOrWhiteSpace(GitSource);
    public bool CanApplySource => CanCheckSource && GitRevision.Length > 0 && _settings.PortSource == GitSource;

    partial void OnGitSourceChanged(string value)
    {
        GitRevision = GitMessage = GitError = "";
        OnPropertyChanged(nameof(CanCheckSource));
        OnPropertyChanged(nameof(CanApplySource));
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private Task CheckSourceAsync(CancellationToken token) => SourceOperationAsync(false, token);

    [RelayCommand(IncludeCancelCommand = true)]
    private Task ApplySourceAsync(CancellationToken token) => SourceOperationAsync(true, token);

    private async Task SourceOperationAsync(bool apply, CancellationToken token)
    {
        if (apply ? !CanApplySource : !CanCheckSource) return;
        var source = GitSource;
        var revision = GitRevision;
        GitRevision = GitError = "";
        Updating = IsRunning = true;
        GitMessage = apply ? "Building and updating the port…" : "Checking Git revision…";
        UpdateCommands();
        try
        {
            if (apply)
            {
                await _updates.UpdateSourceAsync(_settings, revision, token);
                GitMessage = "Port updated. Cache compatibility unknown.";
                InstalledNumber = null;
                Recommendation = null;
            }
            else
            {
                var resolved = await _updates.ResolveSourceAsync(source, token);
                if (source != GitSource) return;
                var candidate = _settings with { PortSource = source };
                _store.Save(candidate);
                _settings = candidate;
                GitRevision = resolved;
                GitMessage = "Review this commit before building.";
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { GitMessage = "Cancelled"; }
        catch (DependencyMismatch ex)
        {
            GitMessage = "Dependency check blocked the update. Use a reviewed revision or request a manifest review.";
            string T(string s) => Localization.Translate(s, CurrentLanguage.Tag);
            GitError = $"{ex.FileName}  ·  {revision}\n{T("Detected SHA-256")}\n{ex.Actual}\n" +
                $"{T("Accepted SHA-256")}\n{string.Join("\n", ex.Expected)}";
        }
        catch (Exception ex)
        {
            GitMessage = apply ? "Source operation failed. Check recovery status." : "Cannot read Git HEAD. Check the URL, connection or clone.";
            GitError = ex.Message;
        }
        finally
        {
            Updating = IsRunning = false;
            CheckJournal();
            if (apply) await RefreshAsync();
        }
    }
}
