using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VictoryLauncher.Application;
using VictoryLauncher.Application.Interfaces;

namespace VictoryLauncher.Desktop.ViewModels;

public partial class MainViewModel
{
    private readonly IEngineUpdates _updates;
    private readonly IReleaseCatalog _catalog;
    [ObservableProperty] private bool updatePending;
    [ObservableProperty] private bool rollbackAvailable;
    [ObservableProperty] private bool updating;
    [ObservableProperty] private string releaseNotes = "";
    [ObservableProperty] private string releaseLabel = "";
    private EngineRelease? _selectedRelease;
    [ObservableProperty] private ReleaseEntry[] releaseHistory = [];
    [ObservableProperty] private ReleaseEntry? selectedEntry;
    [ObservableProperty] private Version? installedNumber;
    [ObservableProperty] private string referenceTag = "";
    [ObservableProperty] private string comparison = "";
    [ObservableProperty] private string referenceSource = "";
    [ObservableProperty] private string rangeNotes = "";
    [ObservableProperty] private bool checkingReleases;

    public string DetectedVersion => InstalledNumber?.ToString(InstalledNumber.Revision == 0 ? 3 : 4) ?? "—";

    partial void OnReferenceTagChanged(string value) => CompareVersions();
    partial void OnInstalledNumberChanged(Version? value)
    {
        OnPropertyChanged(nameof(DetectedVersion));
        CompareVersions();
    }

    private void CompareVersions()
    {
        RangeNotes = "";
        var manual = !string.IsNullOrWhiteSpace(ReferenceTag);
        var baseline = manual ? ReleaseEntry.ParseNumber(ReferenceTag) : InstalledNumber;
        ReferenceSource = manual ? "Manual reference" : "Installed version";
        Comparison = "";
        if (SelectedEntry == null) return;
        if (baseline == null)
        {
            Comparison = manual ? "Invalid version" : "Enter a reference version";
            return;
        }
        var target = SelectedEntry.Number;
        Comparison = target > baseline ? "Newer than reference" :
            target < baseline ? "Older than reference" : "Same version";
        if (target <= baseline) return;
        RangeNotes = string.Join("\n\n", ReleaseHistory.Where(x => x.Number > baseline && x.Number < target)
            .Select(x => $"{x.Name}\n{x.Notes}"));
    }

    partial void OnSelectedEntryChanged(ReleaseEntry? value)
    {
        _selectedRelease = value?.Package;
        OnPropertyChanged(nameof(CanInspectPackage));
        PackageMessage = value is { Package: null } ? "Notes only. ZIP unavailable." : "";
        ReleaseLabel = value?.Tag ?? "";
        ReleaseNotes = value?.Notes ?? "";
        if (_selectedRelease is { } release)
        {
            ReleaseLabel = $"VGLALALA/vodka-rdna   •   {release.Tag}   •   {release.Length / 1048576d:N1} MiB";
            ReleaseNotes = $"SHA-256   {release.Sha256}\n\n{release.Notes}";
        }
        CompareVersions();
    }
    [ObservableProperty] private string packageMessage = "";
    public bool CanInspectPackage => _selectedRelease != null && CanManageUpdates && !UpdatePending;
    [ObservableProperty] private string updateState = "";

    public bool CanManageUpdates => !CheckingReleases && CanEdit() && !PathsChanged && !_game.IsRunning;

    private void CheckJournal()
    {
        if (!_valid) return;
        try
        {
            UpdatePending = _updates.Pending(_settings);
            RollbackAvailable = !UpdatePending && _updates.CanRollback(_settings);
            UpdateState = UpdatePending ? "Recovery required" : "No pending update";
            if (UpdatePending && Status == "Ready") Status = "Recovery required";
        }
        catch (Exception ex)
        {
            UpdatePending = true;
            RollbackAvailable = false;
            UpdateState = Status = ex.Message;
        }
        UpdateCommands();
    }

    [RelayCommand]
    private Task CheckReleaseAsync() => LoadReleasesAsync(false);

    [RelayCommand]
    private Task LoadHistoryReleasesAsync() => LoadReleasesAsync(true);

    private async Task LoadReleasesAsync(bool history)
    {
        if (CheckingReleases || !CanManageUpdates) return;
        CheckingReleases = true;
        OnPropertyChanged(nameof(CanCheckSource));
        OnPropertyChanged(nameof(CanApplySource));
        OnPropertyChanged(nameof(CanManageUpdates));
        SelectedEntry = null;
        ReleaseHistory = [];
        ReleaseLabel = "Checking releases…";
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            if (history) ReleaseHistory = await _catalog.HistoryAsync(timeout.Token);
            else
            {
                var release = await _catalog.LatestAsync(timeout.Token);
                var number = ReleaseEntry.ParseNumber(release.Tag) ?? throw new FormatException("Invalid version");
                ReleaseHistory = [new(release.Tag, number, null, release.Notes, release)];
            }
            SelectedEntry = ReleaseHistory.FirstOrDefault();
            if (SelectedEntry == null) ReleaseLabel = "No stable releases";
        }
        catch (Exception ex) { ReleaseLabel = "Release check failed: " + ex.Message; }
        finally
        {
            CheckingReleases = false;
            OnPropertyChanged(nameof(CanCheckSource));
            OnPropertyChanged(nameof(CanApplySource));
            OnPropertyChanged(nameof(CanManageUpdates));
            OnPropertyChanged(nameof(CanInspectPackage));
        }
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private Task DownloadPackageAsync(CancellationToken token) => InspectPackageAsync(null, token);

    public async Task InspectPackageAsync(string? file, CancellationToken token = default)
    {
        if (!CanInspectPackage || _selectedRelease is not { } release) return;
        IsRunning = Updating = true;
        UpdateCommands();
        PackageMessage = file == null ? "Downloading and checking ZIP…" : "Verifying ZIP…";
        try
        {
            var report = file == null
                ? await _updates.DownloadAndInspectAsync(_settings, release, token)
                : await _updates.InspectAsync(_settings, release, file, token);
            if (release != _selectedRelease) return;
            PackageMessage = report.Status switch
            {
                PackageStatus.IncompatibleLayout => "ZIP matches. Unsupported layout.",
                PackageStatus.UnverifiedDependencies => "ZIP and x64 images match. Dependencies unverified.",
                PackageStatus.Verified => "Package checks passed. Nothing installed.",
                _ => "Verification failed."
            };
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            PackageMessage = "Cancelled";
        }
        catch (Exception ex)
        {
            if (release == _selectedRelease)
            {
                PackageMessage = "Verification failed.";
                RecordEvent(file == null ? ex.GetType().Name : ex.Message);
            }
        }
        finally
        {
            IsRunning = Updating = false;
            UpdateCommands();
        }
    }

    public async Task RepairUpdateAsync(bool rollback)
    {
        if (!CanManageUpdates || (rollback ? !RollbackAvailable : !UpdatePending)) return;
        PackageMessage = "";
        IsRunning = Updating = true;
        UpdateCommands();
        try
        {
            if (rollback) await _updates.RollbackAsync(_settings);
            else await _updates.RecoverAsync(_settings);
            Recommendation = null;
            GitRevision = GitMessage = GitError = "";
            Status = "Recovery complete";
        }
        catch (Exception ex) { Status = ex.Message; }
        finally
        {
            IsRunning = Updating = false;
            CheckJournal();
            await RefreshAsync();
        }
    }
}
