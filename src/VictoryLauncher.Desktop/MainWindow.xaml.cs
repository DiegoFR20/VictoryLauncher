using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using VictoryLauncher.Desktop.ViewModels;
using VictoryLauncher.Infrastructure.Engine;
using VictoryLauncher.Infrastructure.Services;

namespace VictoryLauncher.Desktop;

public partial class MainWindow : Window
{
    private static readonly System.Net.Http.HttpClient ReleaseClient = new(
        new System.Net.Http.HttpClientHandler { AllowAutoRedirect = false })
    {
        MaxResponseContentBufferSize = 2 * 1024 * 1024
    };

    public MainWindow() : this(LocalProfile.Load()) { }

    private MainWindow(LocalProfile local) : this(new MainViewModel(
        new RdnaGameService(new RdnaEnvironmentFactory(), new EngineProcessManager()),
        new JsonSettingsService(Path.Combine(AppContext.BaseDirectory, "config", "settings.json"), local.Settings), new InstallationProbe(),
        new WarmHistory(Path.Combine(AppContext.BaseDirectory, "history", "warm")), new WindowsHardwareProbe(),
        new SaveService(local.BackupDirectory), new GameGraphics(),
        new DiagnosticLogs(Path.Combine(AppContext.BaseDirectory, "history", "warm")),
        new EngineUpdates(), new ReleaseCatalog(ReleaseClient),
        new BenchmarkService(Path.Combine(AppContext.BaseDirectory, "history", "benchmarks.sqlite"))))
    {
        GameTitle.Text = local.Title;
        var icon = Path.Combine(AppContext.BaseDirectory, "launcher.ico");
        if (File.Exists(icon))
        {
            BrandIcon.Source = Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri(icon));
            BrandIcon.Visibility = Visibility.Visible;
        }
    }

    public MainWindow(MainViewModel model)
    {
        InitializeComponent();
        var workArea = SystemParameters.WorkArea;
        MinWidth = Math.Min(MinWidth, workArea.Width);
        MinHeight = Math.Min(MinHeight, workArea.Height);
        Width = Math.Min(Width, workArea.Width);
        Height = Math.Min(Height, workArea.Height);
        DataContext = model;
        Languages.ItemsSource = Localization.Languages;
        Languages.SelectedItem = model.CurrentLanguage;
        Loaded += async (_, _) => await Task.WhenAll(model.RefreshCommand.ExecuteAsync(null), model.LoadHistoryAsync());
        Closing += (_, e) =>
        {
            if (model.Measuring) { e.Cancel = true; model.CaptureCommand.Cancel(); return; }
            if (model.SavingPaths || model.EditingIni || model.Updating) { e.Cancel = true; return; }
            if (!model.IsRunning) return;
            e.Cancel = true;
            if (model.ManagingSaves) { MessageBox.Show(this, T("Wait for the save operation to finish.")); return; }
            MessageBox.Show(this, T("Wait for the game to exit or cancel preparation in Cache & Warm."));
        };
    }

    private string T(string text) => Localization.Translate(text, Language.IetfLanguageTag);

    private void LanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is not MainViewModel model || Languages.SelectedItem is not UiLanguage chosen) return;
        if (chosen != model.CurrentLanguage && !model.ChangeLanguage(chosen))
        {
            Languages.SelectedItem = model.CurrentLanguage;
            return;
        }
        Language = XmlLanguage.GetLanguage(chosen.Tag);
    }

    private void ArrangeOverview(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        var wide = e.NewSize.Width >= 760;
        OverviewGrid.ColumnDefinitions[1].Width = wide ? new GridLength(2, GridUnitType.Star) : new GridLength(0);
        Grid.SetColumn(ActionPanel, wide ? 1 : 0);
        Grid.SetRow(ActionPanel, wide ? 0 : 1);
        Grid.SetRowSpan(ActionPanel, wide ? 3 : 1);
        ActionPanel.Margin = new Thickness(wide ? 14 : 0, 0, 0, 0);
    }

    private void OpenSection(object sender, RoutedEventArgs e)
    {
        if (sender is Button { CommandParameter: ListBoxItem { IsEnabled: true } item })
        {
            Nav.SelectedItem = item;
            item.Focus();
        }
    }

    private void ScrollPage(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer page || e.Delta == 0 || Keyboard.Modifiers != ModifierKeys.None) return;
        // Keep scrolling the inner log until its edge, then let the page take over.
        for (var node = e.OriginalSource as DependencyObject; node != null && node != page;
             node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
        {
            if (node is ScrollViewer inner && (e.Delta > 0 ? inner.VerticalOffset > 0 : inner.VerticalOffset < inner.ScrollableHeight))
                return;
        }
        if (page.ScrollableHeight <= 0) return;
        page.ScrollToVerticalOffset(page.VerticalOffset - e.Delta * 1.25);
        e.Handled = true;
    }

    private void ChooseClone(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model || !model.CanManageUpdates) return;
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = T("Choose local clone") };
        if (dialog.ShowDialog(this) == true) model.GitSource = dialog.FolderName;
    }

    private async void ConfirmSource(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model || !model.CanApplySource) return;
        var revision = model.GitRevision;
        var prompt = $"{T("Trusted Git source")}\n{model.GitSource}\n\n{T("Git commit")}\n{revision}\n\n{T("Target executable")}\n{model.EngineFolder}\\bin\\vodka.exe\n\n" +
            T("Building runs code from this source and may download dependencies. Trust this revision and replace the executable?") +
            "\n\n" + T("Cache compatibility unknown");
        if (MessageBox.Show(this, prompt, T("Update port"), MessageBoxButton.YesNo, MessageBoxImage.Warning,
                MessageBoxResult.No) == MessageBoxResult.Yes && model.CanApplySource && model.GitRevision == revision)
            await model.ApplySourceCommand.ExecuteAsync(null);
    }

    private async void DownloadPackage(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model || !model.CanInspectPackage ||
            model.SelectedEntry?.Package is not { } release) return;
        if (MessageBox.Show(this, $"{T("Download temporary ZIP for inspection only?")}\n{release.Asset}\n{release.Length / 1048576d:N1} MiB",
                T("Updates"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes
            && model.SelectedEntry?.Package == release)
            await model.DownloadPackageCommand.ExecuteAsync(null);
    }

    private async void InspectPackage(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model || !model.CanInspectPackage) return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = T("Check local ZIP"),
            Filter = "ZIP (*.zip)|*.zip",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true)
            await model.InspectPackageAsync(dialog.FileName);
    }

    private async void RepairUpdate(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model || !model.CanManageUpdates) return;
        var rollback = ((Button)sender).Tag as string == "rollback";
        var action = T(rollback ? "Roll back" : "Recover update");
        if (MessageBox.Show(this, $"{action}?\n{model.EngineFolder}\n\n{T("Cache compatibility unknown")}",
                T("Updates"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
            await model.RepairUpdateAsync(rollback);
    }

    private async void OpenGameGraphics(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model || !model.CanManageFiles) return;
        Nav.SelectedIndex = 1;
        if (!model.HasDocument) await model.ReadGraphicsFileCommand.ExecuteAsync(null);
        await Dispatcher.InvokeAsync(() =>
        {
            if (Pages.Template.FindName("PageScroll", Pages) is System.Windows.Controls.ScrollViewer scroll)
            {
                scroll.UpdateLayout();
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset + GameGraphicsHeading.TranslatePoint(new Point(), scroll).Y - 16);
            }
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private async void ApplyGameGraphics(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model || !model.CanManageFiles) return;
        var changes = model.Changes();
        if (changes.Count == 0) { model.Status = T("No changes to apply."); return; }
        var summary = string.Join("\n", changes.Select(pair => $"{pair.Key} = {pair.Value}"));
        var prompt = $"{model.GraphicsInfo}\n\n{summary}\n\n" + T("A .bak copy will be kept beside the INI. Untested options may have no effect.");
        if (MessageBox.Show(this, prompt, T("Apply to game"), MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
            await model.ApplyGraphicsFileAsync();
    }

    private async void ImportSave(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model || !model.CanManageFiles) return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = T("Import ZIP"),
            Filter = T("Victory backup") + " (*.zip)|*.zip"
        };
        if (dialog.ShowDialog(this) == true) await model.ImportSaveAsync(dialog.FileName);
    }

    private async void ExportSave(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model || !model.CanManageFiles ||
            ((FrameworkElement)sender).DataContext is not VictoryLauncher.Application.Interfaces.SaveBackup backup) return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = T("Export ZIP"),
            FileName = $"victory-{backup.Created:yyyyMMdd-HHmmss}.zip",
            Filter = T("Victory backup") + " (*.zip)|*.zip",
            OverwritePrompt = false
        };
        if (dialog.ShowDialog(this) == true) await model.ExportSaveAsync(backup, dialog.FileName);
    }

    private async void RestoreSave(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model || !model.CanManageFiles ||
            ((FrameworkElement)sender).DataContext is not VictoryLauncher.Application.Interfaces.SaveBackup backup) return;
        var prompt = $"{backup.Name} ({backup.Created.LocalDateTime:g})?\n\n" +
            $"{model.SaveDirectory}\n\n" + T("This replaces the active saves. Existing files will be backed up and verified first.");
        if (MessageBox.Show(this, prompt, T("Restore saves"), MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
            await model.RestoreBackupAsync(backup);
    }

    private void ChooseMonitor(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model || !model.CanMeasure) return;
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "PresentMon Console (*.exe)|*.exe" };
        if (dialog.ShowDialog(this) == true) model.MonitorPath = dialog.FileName;
    }

    private async void StartCapture(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model || !model.CanCapture) return;
        if (MessageBox.Show(this, T("Run this trusted PresentMon executable for 30 seconds?") + "\n" + model.MonitorPath,
                "PresentMon", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
            await model.CaptureCommand.ExecuteAsync(null);
    }

    private async void ImportFrames(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model || !model.CanMeasure) return;
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "PresentMon (*.csv)|*.csv" };
        if (dialog.ShowDialog(this) == true) await model.ImportFramesAsync(dialog.FileName);
    }

    private async void ExportFrames(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model || !model.CanExportRun) return;
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "JSON (*.json)|*.json",
            FileName = $"benchmark-{DateTime.Now:yyyyMMdd-HHmmss}.json", OverwritePrompt = false };
        if (dialog.ShowDialog(this) == true) await model.ExportFramesAsync(dialog.FileName);
    }

    private async void ResetPageScroll(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (sender is not System.Windows.Controls.TabControl tabs || e.Source != tabs) return;
        if (tabs.Template?.FindName("PageScroll", tabs) is System.Windows.Controls.ScrollViewer scroll)
            scroll.ScrollToTop();
        if (tabs.SelectedItem == SavesPage && DataContext is MainViewModel model)
            model.ScanSavesCommand.Execute(null);
        if (tabs.SelectedItem == LogsPage && DataContext is MainViewModel logs)
            logs.RefreshLogsCommand.Execute(null);
        if (tabs.SelectedItem == BenchmarksPage && DataContext is MainViewModel runs)
            await runs.LoadMeasurementsAsync();
    }

    private async void ExportDiagnostics(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model || model.SelectedLog == null) return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = T("Export report"),
            FileName = $"victory-{DateTime.Now:yyyyMMdd-HHmmss}.txt",
            Filter = T("Text files") + " (*.txt)|*.txt",
            OverwritePrompt = false
        };
        if (dialog.ShowDialog(this) == true) await model.ExportDiagnosticsAsync(dialog.FileName);
    }

    private void BrowseFolder(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model || !model.PathsEditable) return;
        var game = ((FrameworkElement)sender).Tag as string == "Game";
        var current = game ? model.GameFolder : model.EngineFolder;
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = T(game ? "Game folder   ·   game_scarlett_master.exe" : @"RDNA root   ·   bin\vodka.exe"),
            InitialDirectory = Directory.Exists(current) ? current : ""
        };
        if (dialog.ShowDialog(this) != true) return;
        if (game) model.GameFolder = dialog.FolderName;
        else model.EngineFolder = dialog.FolderName;
    }

    private void OpenFolder(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is not string path) return;
        try
        {
            if (!Directory.Exists(path)) throw new DirectoryNotFoundException("Folder unavailable: " + path);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                ArgumentList = { path },
                UseShellExecute = false
            })?.Dispose();
        }
        catch (Exception ex) { MessageBox.Show(this, T(ex.Message), T("Open folder")); }
    }

    private void FollowLog(object sender, System.Windows.Controls.TextChangedEventArgs e) =>
        ((System.Windows.Controls.TextBox)sender).ScrollToEnd();

    private async void ExportLog(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model ||
            ((FrameworkElement)sender).DataContext is not VictoryLauncher.Application.Interfaces.WarmRun run) return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = T("Export log"),
            FileName = $"warm-{run.Started:yyyyMMdd-HHmmss}.log",
            Filter = T("Log files") + " (*.log)|*.log|" + T("Text files") + " (*.txt)|*.txt",
            OverwritePrompt = false
        };
        if (dialog.ShowDialog(this) == true) await model.ExportLogAsync(run, dialog.FileName);
    }

    private void CancelWarm(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model || !model.IsWarming) return;
        var operation = model.CurrentWarm;
        if (MessageBox.Show(this, T("Stopping preparation may force RDNA to exit and leave an incomplete cache. Continue?"),
            T("Cancel"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
            model.Cancel(operation);
    }
}
