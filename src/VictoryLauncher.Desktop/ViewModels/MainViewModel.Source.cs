using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VictoryLauncher.Application;
using VictoryLauncher.Application.Interfaces;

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
        UpdateSteps = [];
        SourceDetail = GitRevision = GitMessage = GitError = "";
        OnPropertyChanged(nameof(CanCheckSource));
        OnPropertyChanged(nameof(CanApplySource));
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private Task CheckSourceAsync(CancellationToken token) => SourceOperationAsync(false, token);

    [RelayCommand(IncludeCancelCommand = true)]
    private Task ApplySourceAsync(CancellationToken token) => SourceOperationAsync(true, token);

    [ObservableProperty] private bool sourceActive;
    [ObservableProperty] private bool sourceIndeterminate = true;
    [ObservableProperty] private int sourcePercent;
    [ObservableProperty] private string sourceDetail = "";

    public sealed record UpdateStep(int Number, string Title, string State, int Measured = 0)
    {
        public int Percent => State == "Completed" ? 100 : Math.Clamp(Measured, 0, 99);
    }
    [ObservableProperty] private UpdateStep[] updateSteps = [];

    private static readonly string[] StepTitles =
    [
        "Installation check", "Git download", "Dependency verification", "Port build",
        "Build verification", "Verified backup", "Executable replacement", "Final integrity check",
        "Update recovery"
    ];

    private async Task SourceOperationAsync(bool apply, CancellationToken token)
    {
        if (apply ? !CanApplySource : !CanCheckSource) return;
        var source = GitSource;
        var revision = GitRevision;
        UpdateSteps = [];
        var stage = SourceStage.Prepare;
        var recoveringFrom = SourceStage.Prepare;
        var result = "Failed";
        var measured = new int[StepTitles.Length];
        void ShowSteps(string state)
        {
            var count = stage == SourceStage.Recovery ? StepTitles.Length : StepTitles.Length - 1;
            UpdateSteps = StepTitles.Take(count).Select((title, index) =>
                new UpdateStep(index + 1, title, index == (int)stage ? state :
                    stage == SourceStage.Recovery && index == (int)recoveringFrom ? "Interrupted" :
                    index < (int)(stage == SourceStage.Recovery ? recoveringFrom : stage) ? "Completed" :
                    state == "In progress" && stage != SourceStage.Recovery ? "Waiting" : "Not run", measured[index])).ToArray();
        }
        UpdateSteps = [];
        SourceDetail = GitRevision = GitError = "";
        Updating = IsRunning = true;
        GitMessage = apply ? "Building and updating the port…" : "Checking Git revision…";
        Report(GitMessage, OperationState.Working);
        UpdateCommands();
        try
        {
            if (apply)
            {
                SourceIndeterminate = true;
                SourcePercent = 0;
                SourceActive = true;
                SourceDetail = revision;
                ShowSteps("In progress");
                var progress = new Progress<SourceProgress>(update =>
                {
                    if (!SourceActive || SourceDetail != revision) return;
                    if (stage != update.Stage)
                    {
                        if (update.Stage == SourceStage.Recovery) recoveringFrom = stage;
                        stage = update.Stage;
                    }
                    SourcePercent = measured[(int)stage] = Math.Clamp(update.Percent ?? 0, 0, 99);
                    ShowSteps("In progress");
                    SourceIndeterminate = update.Percent is null;
                    GitMessage = update.Stage switch
                    {
                        SourceStage.Fetch => "Fetching Git revision…",
                        SourceStage.Validate => "Checking dependencies…",
                        SourceStage.Build => "Compiling port…",
                        _ => StepTitles[(int)stage]
                    };
                });
                await _updates.UpdateSourceAsync(_settings, revision, token, progress);
                result = "Completed";
                GitMessage = "Port updated. Cache compatibility unknown.";
                Report(GitMessage, OperationState.Success);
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
                Report(GitMessage, OperationState.Warning);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            result = GitMessage = "Cancelled";
            Report(GitMessage, OperationState.Warning);
        }
        catch (DependencyMismatch ex)
        {
            GitMessage = "Dependency check blocked the update. Use a reviewed revision or request a manifest review.";
            Report(GitMessage, OperationState.Error);
            string T(string s) => Localization.Translate(s, CurrentLanguage.Tag);
            GitError = $"{ex.FileName}  ·  {revision}\n{T("Detected SHA-256")}\n{ex.Actual}\n" +
                $"{T("Accepted SHA-256")}\n{string.Join("\n", ex.Expected)}";
        }
        catch (Exception ex)
        {
            GitMessage = apply ? "Source operation failed. Check recovery status." : "Cannot read Git HEAD. Check the URL, connection or clone.";
            GitError = ex.Message;
            Report(GitMessage, OperationState.Error);
        }
        finally
        {
            SourceActive = false;
            Updating = IsRunning = false;
            CheckJournal();
            if (apply)
            {
                ShowSteps(stage == SourceStage.Recovery ? (UpdatePending ? "Failed" : "Completed") : result);
                await RefreshAsync();
            }
        }
    }
}
